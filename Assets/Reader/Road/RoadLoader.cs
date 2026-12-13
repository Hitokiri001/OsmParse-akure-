using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Streams road chunks around the player using OSM tile PBF data.
///
/// Optimisations vs original:
///   - TileCache.Instance shared with LandLoader — each PBF file read once
///   - Spawn rate limiter — staggers background thread starts
///   - _keysBuffer reused every frame — zero GC alloc (was allocating per frame)
///   - Frame time budget for uploads
/// </summary>
public class RoadLoader
{
    public int   LoadRadius        { get; set; } = 2;
    public int   UnloadRadius      { get; set; } = 4;
    public float UploadBudgetMs    { get; set; } = 1.0f;
    public int   MaxSpawnsPerFrame { get; set; } = 2; // roads are lighter than terrain

    private readonly float     _chunkSize;
    private readonly Transform _parent;
    private readonly Material  _material;
    private readonly OsmLoader _osmLoader;

    private readonly Dictionary<Vector2Int, RoadChunk> _chunks      = new();
    private readonly HashSet<Vector2Int>               _pending     = new();
    private readonly Queue<PendingUpload>              _uploadQueue = new();
    private readonly object                            _lock        = new();
    private          CancellationTokenSource           _cts         = new();
    private readonly List<Vector2Int>                  _keysBuffer  = new(64);
    private readonly Stopwatch                         _uploadTimer = new();
    private readonly Dictionary<Vector2Int, int>       _requestIds = new();
    private readonly Dictionary<Vector2Int, float>     _retryAfter = new();
    private const float                                RetryDelaySeconds = 3f;
    private int                                         _nextRequestId;

    public int ChunkCount   => _chunks.Count;
    public int PendingCount => _pending.Count;

    public RoadLoader(float chunkSize, Transform parent, Material material, OsmLoader osmLoader)
    {
        _chunkSize = chunkSize;
        _parent    = parent;
        _material  = material;
        _osmLoader = osmLoader;
    }

    public void Update(Vector3 playerPos)
    {
        if (SRTMHeightmap.Instance == null || !SRTMHeightmap.Instance.IsLoaded)
            return;

        DrainUploads();

        Vector2Int center = ChunkBounds.WorldToGrid(
            new Vector2(playerPos.x, playerPos.z), _chunkSize);

        float maxDistance = Mathf.Min(_chunkSize * UnloadRadius, RoadChunk.CullDistance);
        float maxDistanceSquared = maxDistance * maxDistance;
        int spawnsThisFrame = 0;
        for (int x = center.x - LoadRadius; x <= center.x + LoadRadius; x++)
        for (int y = center.y - LoadRadius; y <= center.y + LoadRadius; y++)
        {
            if (spawnsThisFrame >= MaxSpawnsPerFrame) break;

            var coord = new Vector2Int(x, y);
            if (_chunks.ContainsKey(coord) || _pending.Contains(coord)) continue;

            ChunkBounds bounds = ChunkBounds.FromGrid(coord.x, coord.y, _chunkSize);
            float dx = bounds.WorldCenter.x - playerPos.x;
            float dz = bounds.WorldCenter.y - playerPos.z;
            if (dx * dx + dz * dz > maxDistanceSquared) continue;

            if (_retryAfter.TryGetValue(coord, out float retryAt))
            {
                if (Time.realtimeSinceStartup < retryAt) continue;
                _retryAfter.Remove(coord);
            }

            SpawnAsync(coord, bounds, playerPos);
            spawnsThisFrame++;
        }

        // Reuse buffer — fixes the new List allocation that was here before
        _keysBuffer.Clear();
        foreach (var key in _chunks.Keys)
            _keysBuffer.Add(key);

        foreach (var key in _keysBuffer)
        {
            if (!_chunks.TryGetValue(key, out RoadChunk chunk)) continue;

            float dist = chunk.DistanceTo(playerPos);

            if (dist > _chunkSize * UnloadRadius || dist > RoadChunk.CullDistance)
            {
                _pending.Remove(key);
                _requestIds.Remove(key);
                chunk.Destroy();
                _chunks.Remove(key);
                continue;
            }

            int terrainLOD = LandChunk.GetLODForDistance(dist);
            int heightLOD = SRTMHeightmap.Instance.GetLODIndexForDistance(dist);
            if (chunk.State == ChunkState.Loaded &&
                chunk.EvaluateLOD(dist, terrainLOD, heightLOD))
                RebuildAsync(key, chunk.Bounds, chunk.CurrentLOD, dist, terrainLOD, heightLOD);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        foreach (var c in _chunks.Values) c.Destroy();
        _chunks.Clear();
        _pending.Clear();
        _requestIds.Clear();
        _retryAfter.Clear();
        lock (_lock) _uploadQueue.Clear();
    }

    // -----------------------------------------------------------------------
    // Private
    // -----------------------------------------------------------------------

    private void SpawnAsync(Vector2Int coord, ChunkBounds bounds, Vector3 playerPos)
    {
        var chunk = new RoadChunk(bounds, _parent, _material);
        float dist = chunk.DistanceTo(playerPos);
        int lod = RoadChunk.GetLODForDistance(dist);
        int terrainLOD = LandChunk.GetLODForDistance(dist);
        int heightLOD = SRTMHeightmap.Instance.GetLODIndexForDistance(dist);

        _chunks[coord] = chunk;
        chunk.SetPending();
        QueueRoadBuild(coord, bounds, lod, dist, terrainLOD, heightLOD);
    }

    private void RebuildAsync(
        Vector2Int coord, ChunkBounds bounds, int lod, float distanceFromPlayer,
        int terrainLOD, int heightLOD)
    {
        if (!_chunks.TryGetValue(coord, out RoadChunk chunk)) return;
        chunk.SetPending();
        QueueRoadBuild(coord, bounds, lod, distanceFromPlayer, terrainLOD, heightLOD);
    }

    private void QueueRoadBuild(
        Vector2Int coord,
        ChunkBounds bounds,
        int lod,
        float distanceFromPlayer,
        int terrainLOD,
        int heightLOD)
    {
        _pending.Add(coord);
        int requestId = ++_nextRequestId;
        _requestIds[coord] = requestId;

        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            if (token.IsCancellationRequested) return;

            var result = new PendingUpload
            {
                Coord = coord,
                Lod = lod,
                TerrainLOD = terrainLOD,
                HeightLOD = heightLOD,
                RequestId = requestId
            };

            try
            {
                // Get from shared cache — free if LandLoader already loaded this tile
                TileData tile = await TileCache.Instance.GetAsync(coord, _osmLoader);
                var roads = tile?.Roads ?? new List<ParsedWay>();
                result.Roads = RoadMesher.Build(
                    roads, bounds, lod, distanceFromPlayer, terrainLOD);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                result.Error = e.ToString();
            }

            lock (_lock)
            {
                if (!token.IsCancellationRequested)
                    _uploadQueue.Enqueue(result);
            }
        });
    }

    private void DrainUploads()
    {
        _uploadTimer.Restart();

        while (_uploadTimer.Elapsed.TotalMilliseconds < UploadBudgetMs)
        {
            PendingUpload u;
            lock (_lock)
            {
                if (_uploadQueue.Count == 0) break;
                u = _uploadQueue.Dequeue();
            }

            if (!_requestIds.TryGetValue(u.Coord, out int requestId) ||
                requestId != u.RequestId)
                continue;

            _pending.Remove(u.Coord);
            _requestIds.Remove(u.Coord);

            if (!_chunks.TryGetValue(u.Coord, out RoadChunk chunk)) continue;
            if (!string.IsNullOrEmpty(u.Error))
            {
                UnityEngine.Debug.LogError($"[RoadLoader] Failed to build road chunk {u.Coord}: {u.Error}");
                chunk.Destroy();
                _chunks.Remove(u.Coord);
                _retryAfter[u.Coord] = Time.realtimeSinceStartup + RetryDelaySeconds;
                continue;
            }

            if (u.Roads == null || u.Roads.Count == 0)
            {
                chunk.SetEmpty(u.Lod, u.TerrainLOD, u.HeightLOD);
                continue;
            }

            chunk.ApplyRoads(u.Roads, u.Lod, u.TerrainLOD, u.HeightLOD);
        }
    }

    private struct PendingUpload
    {
        public Vector2Int         Coord;
        public List<RoadMeshData> Roads;
        public int                Lod;
        public int                TerrainLOD;
        public int                HeightLOD;
        public int                RequestId;
        public string             Error;
    }
}

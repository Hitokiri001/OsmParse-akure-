using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A single road chunk. One parent GameObject with one child per road way.
/// Each child has a road ribbon mesh from RoadMesher, a MeshRenderer, and
/// a MeshCollider so the player/vehicles can physically stand on the road
/// surface (and its shoulder slope) rather than only the terrain beneath it.
/// Sits above terrain by RoadYOffset so no z-fighting.
/// </summary>
public class RoadChunk
{
    public ChunkBounds Bounds     { get; private set; }
    public GameObject  Root       { get; private set; }
    public ChunkState  State      { get; private set; }
    public int         CurrentLOD { get; private set; }
    public int         CurrentTerrainLOD { get; private set; } = -1;
    public int         CurrentHeightLOD { get; private set; } = -1;

    public static float[] LODDistances = { 600f, 1500f, 3000f };
    public static float   CullDistance = 4000f;

    private Material         _material;
    private List<GameObject> _roadObjects = new List<GameObject>();
    private List<Mesh>       _meshes      = new List<Mesh>();

    public RoadChunk(ChunkBounds bounds, Transform parent, Material material)
    {
        Bounds    = bounds;
        State     = ChunkState.Unloaded;
        CurrentLOD = -1;
        _material = material;

        Root = new GameObject($"Roads_{bounds.ChunkX}_{bounds.ChunkY}");
        Root.transform.SetParent(parent, false);
        Root.transform.position = Vector3.zero;
        Root.SetActive(false);
    }

    public void ApplyRoads(List<RoadMeshData> roads, int lodLevel)
    {
        ApplyRoads(roads, lodLevel, -1, -1);
    }

    public void ApplyRoads(List<RoadMeshData> roads, int lodLevel, int terrainLOD, int heightLOD)
    {
        ClearRoads();

        foreach (var road in roads)
        {
            if (road.MeshData == null) continue;

            Mesh mesh = RoadMesher.Upload(road.MeshData);
            if (mesh == null) continue;

            string objectName = road.IsJunction
                ? $"Junction_{road.JunctionNodeId}"
                : $"Road_{road.OsmId}";
            var go = new GameObject(objectName);
            go.transform.SetParent(Root.transform, false);

            var mf             = go.AddComponent<MeshFilter>();
            var mr             = go.AddComponent<MeshRenderer>();
            mf.sharedMesh      = mesh;
            mr.sharedMaterial  = _material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Non-convex MeshCollider — fine for static road geometry (no
            // rigidbody requirement). Gives the player/CharacterController
            // real collision with the road ribbon and its shoulder slope,
            // rather than only the terrain surface beneath it.
            var mc        = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;

            _roadObjects.Add(go);
            _meshes.Add(mesh);
        }

        CurrentLOD       = lodLevel;
        CurrentTerrainLOD = terrainLOD;
        CurrentHeightLOD  = heightLOD;
        State             = ChunkState.Loaded;
        Root.SetActive(_roadObjects.Count > 0);
    }

    private void ClearRoads()
    {
        foreach (var go   in _roadObjects) if (go)   Object.Destroy(go);
        foreach (var mesh in _meshes)      if (mesh) Object.Destroy(mesh);
        _roadObjects.Clear();
        _meshes.Clear();
    }

    public void SetPending() => State = ChunkState.Pending;
    public void SetEmpty() => SetEmpty(CurrentLOD, CurrentTerrainLOD, CurrentHeightLOD);

    public void SetEmpty(int lodLevel, int terrainLOD, int heightLOD)
    {
        ClearRoads();
        Root.SetActive(false);
        CurrentLOD        = lodLevel;
        CurrentTerrainLOD = terrainLOD;
        CurrentHeightLOD  = heightLOD;
        State             = ChunkState.Loaded;
    }

    public bool EvaluateLOD(float dist)
    {
        return EvaluateLOD(dist, CurrentTerrainLOD, CurrentHeightLOD);
    }

    public bool EvaluateLOD(float dist, int terrainLOD, int heightLOD)
    {
        int target = GetLODForDistance(dist);
        if (target == CurrentLOD &&
            terrainLOD == CurrentTerrainLOD &&
            heightLOD == CurrentHeightLOD)
            return false;

        CurrentLOD = target;
        CurrentTerrainLOD = terrainLOD;
        CurrentHeightLOD = heightLOD;
        return true;
    }

    /// <summary>
    /// Horizontal (XZ) distance only — see LandChunk.DistanceTo for why this
    /// deliberately excludes Y. Same bug, same fix: a full 3D distance here
    /// meant a player falling far from Y=0 could push every road chunk's
    /// apparent distance past UnloadRadius/CullDistance simultaneously,
    /// unloading everything at once regardless of actual XZ proximity.
    /// </summary>
    public float DistanceTo(Vector3 pos)
    {
        float dx = Bounds.WorldCenter.x - pos.x;
        float dz = Bounds.WorldCenter.y - pos.z; // WorldCenter.y holds world Z, not world Y
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    public void Destroy()
    {
        ClearRoads();
        if (Root != null) Object.Destroy(Root);
        State = ChunkState.Unloaded;
    }

    public static int GetLODForDistance(float dist)
    {
        for (int i = 0; i < LODDistances.Length; i++)
            if (dist <= LODDistances[i]) return i;
        return LODDistances.Length - 1;
    }
}

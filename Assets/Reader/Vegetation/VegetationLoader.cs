// VegetationLoader.cs
// Streaming vegetation system — mirrors the RoadLoader architecture.
//
// Billboards are baked 4-plane cross prefabs (BillboardAssetBaker, URP/Lit shader) —
// assigned per species via BillboardPrefabs below — see that field's tooltip for
// how to get them here after exporting from the baker project.
//
// Attach to the same GameObject as WorldStreamer.
// WorldStreamer must call Initialize() in its Start() after its own setup.
//
// Flow per chunk:
//   1. Main thread: detect chunk needed → read splatmap PNG → enqueue Task
//   2. Background thread: VegetationMesher.Build → produce TreePlacement list
//   3. Main thread (next frame): VegetationChunk.Build → instantiate tree GOs
//
// Rate-limited to MaxSpawnsPerFrame to avoid frame spikes.
//
// Initial load:
//   Initialize() kicks off InitialLoadRoutine, which (1) prewarms the pool
//   per species so the first real fill mostly hits pooled instances instead
//   of paying cold Instantiate + shader-compile cost per tree, then
//   (2) temporarily removes all steady-state throttling via SetFastLoadMode
//   so the first LoadRadius pass finishes as fast as possible, then
//   (3) restores steady-state limits and flips IsWorldReady — poll this (or
//   hook LoadingScreenController to it) to know when it's safe to reveal
//   the world.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

public class VegetationLoader : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Billboards — baked 4-plane cross prefabs, URP/Lit shader")]
    [Tooltip("One baked billboard prefab per species, from BillboardAssetBaker's " +
             "'Export Package' output (import the .unitypackage, then drag the " +
             "generated 'TreeName Billboard Cross.prefab' assets in here per species " +
             "slot). Each prefab is 4 static planes crossed 45° apart, each already " +
             "carrying its own mesh and baked Material — no runtime angle-switching " +
             "script, no separate material or size array needed.")]
    public GameObject[] BillboardPrefabs = new GameObject[8];

    [Header("Visibility Distance (metres)")]
    public float BillDistance = 800f;

    [Header("Streaming")]
    public int LoadRadius   = 2;
    public int UnloadRadius = 4;

    [Tooltip("Max chunks unloaded (and their trees returned to the pool) per " +
             "frame. Without this, every chunk that crosses UnloadRadius in " +
             "the same frame — common when moving in a straight line, since " +
             "several roughly-equidistant chunks age out together — gets " +
             "destroyed in a single Update() pass. Profiler data showed this " +
             "producing bursts of hundreds of VegetationPool.Return calls (and " +
             "matching Transform.SetParent calls) in one frame. Chunks that " +
             "don't get an unload slot this frame simply get picked up on a " +
             "later frame instead — UnloadRadius already has margin for this.")]
    public int MaxUnloadsPerFrame = 3;

    [Header("Density")]
    [Range(0f, 1f)]
    public float DensityScale = 1f;

    [Header("Density Shaping")]
    [Tooltip("Splatmap Forest/Shrubland (G channel) value above which a cell is " +
             "eligible for forest-density placement at all. Higher = only the " +
             "most clearly wooded cells count as forest.")]
    [Range(0f, 1f)]
    public float ForestThreshold = 0.55f;

    [Tooltip("Splatmap Grassland/Cropland (R channel) value above which sparse, " +
             "scattered trees are placed even outside real forest cells. This is " +
             "the channel most likely to read as 'grass' rather than 'trees' — " +
             "raise it (or lower CropDensityMultiplier) if grassland/farmland is " +
             "spawning too many trees.")]
    [Range(0f, 1f)]
    public float CropThreshold = 0.45f;

    [Tooltip("Shapes how forest density scales with G once past ForestThreshold. " +
             "1 = linear (a cell just past the threshold already looks dense). " +
             "Whole-number steps above 1 push mid-range cells toward sparse and " +
             "reserve full density for only the highest-G cells — 2 = squared " +
             "falloff, 3 = cubed, etc.")]
    [Range(1, 4)]
    public int DensityCurvePower = 2;

    [Tooltip("Max trees placed per splatmap cell (~30m) at full density. " +
             "Directly caps how dense even the densest patches can look.")]
    [Range(1, 6)]
    public int MaxTreesPerCell = 2;

    [Tooltip("Cropland/grassland trees read as scattered savanna trees, not " +
             "forest — this multiplies their density independently of the " +
             "forest curve, so grass-classified land stays sparse even at high " +
             "DensityScale.")]
    [Range(0f, 1f)]
    public float CropDensityMultiplier = 0.15f;

    [Tooltip("Minimum distance in metres between any two placed trees. Larger " +
             "values thin out visually 'touching' canopy even at the same " +
             "per-cell tree count.")]
    [Range(3f, 20f)]
    public float MinTreeSpacing = 10f;

    [Header("Initial Load")]
    [Tooltip("Billboard GOs pre-instantiated per species, inactive, before the first " +
             "real spawn pass runs. Pays the cold Instantiate + shader/material-variant " +
             "compile cost once up front (intended to run behind a loading screen) so " +
             "the initial fill pulls from the pool instead of every tree in the first " +
             "burst paying that cost individually. Size this to roughly cover one " +
             "LoadRadius worth of chunks for the densest species; excess prewarmed " +
             "instances just sit in the pool until needed, same as any other pool entry.")]
    public int PrewarmPerSpecies = 150;

    [Tooltip("How many prewarm Instantiate calls happen per frame before yielding. " +
             "Keeps the prewarm pass itself from being one giant hitch even though " +
             "it's meant to run behind a loading screen.")]
    public int PrewarmPerFrame = 50;

    [Header("Steady-State Pool Top-Up")]
    [Tooltip("Target minimum pooled (inactive, ready-to-rent) instances per " +
             "species maintained during normal gameplay, not just the initial " +
             "prewarm. Prewarm only covers the area visible at load time — once " +
             "the player roams further out, chunks return trees to the pool " +
             "only in bursts (on unload), so newly-explored chunks in between " +
             "would otherwise fall straight back to per-tree cold Instantiate. " +
             "This keeps a small buffer topped up ahead of demand instead.")]
    public int MinPooledPerSpecies = 60;

    [Tooltip("How many top-up Instantiate calls run per frame outside fast-load " +
             "mode. Deliberately small — this is a background trickle spread " +
             "across many frames, not a burst.")]
    public int TopUpPerFrame = 2;

    [Header("Adaptive Steady-State Budget")]
    [Tooltip("Target total frame time in ms the game aims for (33.3 = 30fps). " +
             "Vegetation's cold-Instantiate budget each frame scales between " +
             "MinTreesPerFrame and MaxTreesPerFrame based on how much headroom " +
             "the PREVIOUS frame had under this target — streaming into new " +
             "territory speeds up on frames with spare time and backs off on " +
             "frames that are already busy (terrain/road building, physics, " +
             "etc.), instead of spending a fixed amount regardless of what " +
             "else is happening that frame.")]
    public float TargetFrameMs = 33.3f;

    [Tooltip("Cold-Instantiate budget used on a fully loaded frame with zero " +
             "headroom — the floor. Steady-state cost should never exceed what " +
             "this produces, so it's safe to leave at or below whatever fixed " +
             "value you were using before.")]
    public int MinTreesPerFrame = 3;

    [Tooltip("Cold-Instantiate budget used only when the previous frame finished " +
             "well under TargetFrameMs — lets streaming opportunistically catch " +
             "up faster using genuinely spare time instead of idling.")]
    public int MaxTreesPerFrame = 16;

    // ── Runtime wiring (set by WorldStreamer.Initialize) ──────────────────

    [HideInInspector] public TileCache     TileCache;
    [HideInInspector] public OsmLoader     OsmLoader;
    [HideInInspector] public SRTMHeightmap Heightmap;
    [HideInInspector] public Transform     Player;
    [HideInInspector] public float         ChunkSize     = 1000f;
    [HideInInspector] public string        SplatmapFolder;   // StreamingAssets/Splatmaps

    // ── Internal state ────────────────────────────────────────────────────

    readonly Dictionary<Vector2Int, VegetationChunk> _chunks  = new();
    readonly HashSet<Vector2Int>                      _loading = new();

    // Background threads enqueue results here; main thread dequeues in Update
    readonly ConcurrentQueue<PendingChunk> _pending = new();

    readonly List<Vector2Int> _keysBuffer = new(); // pre-allocated, avoids GC

    // ── Build concurrency control ───────────────────────────────────────────
    // Only a handful of chunks actively build trees at once. Without this,
    // every chunk that finishes mesh generation immediately starts its own
    // BuildCoroutine, all sharing VegetationChunk's global tree budget — with
    // e.g. 22 chunks in flight each getting ~1 tree/frame, a chunk can take
    // hundreds of frames to finish, easily longer than it takes the player to
    // walk out of UnloadRadius. The chunk then gets destroyed mid-build,
    // leaving only a sparse partial patch of trees. Capping concurrency means
    // each active build finishes in a small fraction of the time.
    public int MaxConcurrentBuilds = 4;

    readonly List<(Vector2Int coord, List<VegetationMesher.TreePlacement> placements)> _buildQueue = new();
    readonly Dictionary<Vector2Int, Coroutine> _activeBuilds = new();

    struct PendingChunk
    {
        public Vector2Int                              Coord;
        public List<VegetationMesher.TreePlacement>   Placements; // null = tile missing
    }

    // How many background-thread results get pulled into the build queue
    // per frame. Also bumped by SetFastLoadMode — see below.
    public int MaxSpawnsPerFrame = 1;

    [Tooltip("Cap used for VegetationChunk.TreesPerFrame while fast-load mode is " +
             "active. NOT unlimited — a fully unbounded budget means BuildCoroutine " +
             "never yields at all during the initial fill, so the entire initial " +
             "tree count runs synchronously inside a single Unity frame. Behind a " +
             "loading screen that just looks like a long freeze in the Editor, but " +
             "on an actual Android device a multi-second unyielding main thread " +
             "risks the OS killing the app with an ANR — a loading screen on top " +
             "does not protect against that, since ANR triggers on main-thread " +
             "block duration, not on what's visibly on screen. This should be as " +
             "high as you're comfortable with while still yielding every frame.")]
    public int FastLoadTreesPerFrame = 200;

    // ── Fast-load mode (for loading screens) ────────────────────────────
    // Steady-state throttling (TreesPerFrame=30, MaxConcurrentBuilds=4,
    // MaxSpawnsPerFrame=1) exists to avoid frame spikes DURING gameplay,
    // where the player can see and feel every hitch. None of that matters
    // while a loading screen is covering the screen — so while it's up,
    // crank every limiter as high as it'll go and get the initial area
    // built as fast as possible instead of trickling it in over several
    // seconds of gameplay.
    bool  _fastLoadActive;
    int   _steadyTreesPerFrame;
    int   _steadyMaxConcurrentBuilds;
    int   _steadyMaxSpawnsPerFrame;

    bool      _initialised;
    Transform _vegRoot;
    int       _topUpSpeciesCursor;

    /// Call with true right before showing the world (e.g. when the loading
    /// screen appears), and false right before hiding the loading screen /
    /// handing control to the player. Safe to call multiple times.
    public void SetFastLoadMode(bool enabled)
    {
        if (enabled == _fastLoadActive) return;
        _fastLoadActive = enabled;

        if (enabled)
        {
            _steadyTreesPerFrame       = VegetationChunk.TreesPerFrame;
            _steadyMaxConcurrentBuilds = MaxConcurrentBuilds;
            _steadyMaxSpawnsPerFrame   = MaxSpawnsPerFrame;

            VegetationChunk.TreesPerFrame = FastLoadTreesPerFrame; // large but finite — still yields every frame
            MaxConcurrentBuilds           = 64;            // build everything queued at once
            MaxSpawnsPerFrame             = 64;            // drain background results immediately
        }
        else
        {
            VegetationChunk.TreesPerFrame = _steadyTreesPerFrame;
            MaxConcurrentBuilds           = _steadyMaxConcurrentBuilds;
            MaxSpawnsPerFrame             = _steadyMaxSpawnsPerFrame;
        }
    }

    /// True once every chunk requested so far has finished building —
    /// nothing left pending, queued, or actively under construction.
    /// Poll this from a loading-screen controller to know when it's safe
    /// to call SetFastLoadMode(false) and reveal the world.
    /// Note: chunks not yet scheduled (outside the very first LoadRadius
    /// pass) won't count against this — check right after Initialize(),
    /// before the player can move and expand what's "needed".
    public bool IsInitialLoadIdle =>
        _pending.IsEmpty && _buildQueue.Count == 0 && _activeBuilds.Count == 0 && _loading.Count == 0;

    /// True once InitialLoadRoutine has finished: prewarm done, the first
    /// LoadRadius pass has been scheduled and fully built, and steady-state
    /// throttling has been restored. This is the single flag a loading
    /// screen needs — see LoadingScreenController.
    public bool IsWorldReady { get; private set; }

    bool _hasScheduledAnyChunk;

    // ── Initialisation ────────────────────────────────────────────────────

    /// Called by WorldStreamer.Start() after its own setup.
    public void Initialize(
        TileCache     tileCache,
        OsmLoader     osmLoader,
        SRTMHeightmap heightmap,
        Transform     player,
        float         chunkSize,
        string        splatmapFolder)
    {
        TileCache     = tileCache;
        OsmLoader     = osmLoader;
        Heightmap     = heightmap;
        Player        = player;
        ChunkSize     = chunkSize;
        SplatmapFolder = splatmapFolder;
        _vegRoot = new GameObject("VegetationChunks").transform;
        _vegRoot.SetParent(transform);
        _initialised  = true;

        // Push visibility distance to VegetationChunk
        VegetationChunk.BillDistance = BillDistance;

        // Push density-shaping knobs to VegetationMesher — kept as Inspector
        // fields here (rather than hardcoded in the static utility class) so
        // they can be iterated on live in Play mode.
        VegetationMesher.ForestThreshold       = ForestThreshold;
        VegetationMesher.CropThreshold         = CropThreshold;
        VegetationMesher.DensityCurvePower     = DensityCurvePower;
        VegetationMesher.MaxTreesPerCell       = MaxTreesPerCell;
        VegetationMesher.CropDensityMultiplier = CropDensityMultiplier;
        VegetationMesher.MinTreeSpacing        = MinTreeSpacing;

        StartCoroutine(InitialLoadRoutine());

        // Diagnostic logging — VegetationChunk/VegetationPool have no
        // success-path logs at all (only error-path), so a device build log
        // previously showed nothing either way for vegetation, working or
        // not. These lines cover the two most likely on-device failure
        // points: a BillboardPrefabs array that didn't survive whatever
        // prefab/export step packaged this build, and a missing Player
        // reference (nothing streams without one).
        int assignedPrefabs = 0;
        if (BillboardPrefabs != null)
            foreach (var p in BillboardPrefabs)
                if (p != null) assignedPrefabs++;

        Debug.Log($"[VegetationLoader] Initialize — " +
                  $"{assignedPrefabs}/{(BillboardPrefabs?.Length ?? 0)} BillboardPrefabs assigned, " +
                  $"ChunkSize={ChunkSize}, LoadRadius={LoadRadius}, " +
                  $"Player={(Player != null ? Player.name : "NULL")}");

        if (assignedPrefabs == 0)
            Debug.LogError("[VegetationLoader] BillboardPrefabs is empty or fully null — " +
                           "every tree placement will be silently skipped (VegetationChunk.BuildCoroutine " +
                           "checks 'if (prefab != null)' with no error). This is the most likely cause " +
                           "of vegetation working in the Editor but not in a build if the prefab " +
                           "references didn't survive an export/import step.");
    }

    /// Prewarms the pool, fast-loads the first LoadRadius pass, then restores
    /// steady-state throttling and flips IsWorldReady. Runs once per session.
    IEnumerator InitialLoadRoutine()
    {
        yield return VegetationPool.PrewarmCoroutine(BillboardPrefabs, PrewarmPerSpecies, PrewarmPerFrame);
        Debug.Log("[VegetationLoader] Prewarm complete — starting initial fast-load pass.");

        SetFastLoadMode(true);

        // IsInitialLoadIdle is trivially true before Update() has scheduled
        // anything at all (empty queues by default) — wait for at least one
        // chunk to actually be scheduled before trusting "idle" to mean
        // "finished" rather than "hasn't started yet".
        yield return new WaitUntil(() => _hasScheduledAnyChunk);
        yield return new WaitUntil(() => IsInitialLoadIdle);

        SetFastLoadMode(false);
        IsWorldReady = true;
        Debug.Log($"[VegetationLoader] IsWorldReady = true — {_chunks.Count} chunks built.");
    }

    // ── Update loop ───────────────────────────────────────────────────────

    void Update()
    {
        if (!_initialised || Player == null) return;

        // Adaptive steady-state budget — uses last frame's actual cost as a
        // cheap proxy for how much spare time this frame likely has, and
        // scales the cold-Instantiate allowance accordingly. Skipped during
        // fast-load, which already uses its own larger fixed budget for the
        // initial burst (see SetFastLoadMode).
        if (!_fastLoadActive)
            VegetationChunk.TreesPerFrame = ComputeAdaptiveTreesBudget();

        int spawnsThisFrame = 0;

        // ── 1. Upload pending results from background threads ──
        // Placements are queued, not spawned immediately — actual spawning
        // is gated by the concurrency cap below (step 2b).
        while (_pending.TryDequeue(out var item))
        {
            if (item.Placements != null && item.Placements.Count > 0)
                _buildQueue.Add((item.Coord, item.Placements));
            else
                _loading.Remove(item.Coord); // tile missing — nothing to build

            if (++spawnsThisFrame >= MaxSpawnsPerFrame) break;
        }

        // ── 2a. Drop queued builds for chunks the player has already left ──
        // Without this, a chunk queued while nearby but not yet started could
        // sit waiting for a free build slot long after the player has moved
        // past UnloadRadius — wasted work for trees that would be removed
        // again immediately.
        for (int i = _buildQueue.Count - 1; i >= 0; i--)
        {
            if (DistToChunkCentre(_buildQueue[i].coord, Player.position) > UnloadRadius * ChunkSize)
            {
                _loading.Remove(_buildQueue[i].coord);
                _buildQueue.RemoveAt(i);
            }
        }

        // ── 2b. Promote queued chunks into active builds, up to the cap ──
        // Keeping only a few chunks building at once means each gets a much
        // larger share of VegetationChunk's shared per-frame tree budget,
        // so it finishes in a fraction of the time instead of crawling
        // alongside a dozen other half-finished chunks.
        while (_activeBuilds.Count < MaxConcurrentBuilds && _buildQueue.Count > 0)
        {
            var (coord, placements) = _buildQueue[0];
            _buildQueue.RemoveAt(0);
            SpawnChunk(coord, placements);
        }

        // ── 3. Schedule loads for nearby chunks ──
        var playerChunk = WorldToChunk(Player.position);

        for (int dx = -LoadRadius; dx <= LoadRadius; dx++)
        for (int dz = -LoadRadius; dz <= LoadRadius; dz++)
        {
            var coord = new Vector2Int(playerChunk.x + dx, playerChunk.y + dz);
            if (!_chunks.ContainsKey(coord) && !_loading.Contains(coord))
                ScheduleLoad(coord);
        }

        // ── 4. LOD update + unload distant chunks ──
        _keysBuffer.Clear();
        _keysBuffer.AddRange(_chunks.Keys);

        int unloadsThisFrame = 0;

        foreach (var coord in _keysBuffer)
        {
            float dist = DistToChunkCentre(coord, Player.position);

            if (dist > UnloadRadius * ChunkSize)
            {
                // Cap how many chunks unload in one frame — several chunks
                // often cross UnloadRadius on the same frame when moving in
                // a straight line, and unloading them all at once meant
                // every tree in every one of them got returned to the pool
                // in a single Update() pass. Chunks that miss the cap this
                // frame just get picked up on a later frame; UnloadRadius
                // already has margin built in for that.
                if (unloadsThisFrame >= MaxUnloadsPerFrame)
                    continue;

                // Stop a still-running build cleanly instead of letting it
                // error out against a destroyed GameObject next iteration —
                // that error previously killed the coroutine mid-placement,
                // leaving only a sparse partial patch of trees behind.
                if (_activeBuilds.TryGetValue(coord, out var handle))
                {
                    StopCoroutine(handle);
                    _activeBuilds.Remove(coord);
                }
                _chunks[coord].Remove();
                _chunks.Remove(coord);
                unloadsThisFrame++;
            }
            else
            {
                // Coarse per-chunk early-out before the expensive per-tree
                // pass: with LoadRadius*ChunkSize typically larger than
                // BillDistance, a good chunk of loaded chunks have zero
                // visible trees at any given moment, yet UpdateLOD was
                // previously walking every tree in them every frame just to
                // find that out. ChunkDiagonalHalf covers the worst case
                // (a tree sitting right at the chunk's near corner) so this
                // never incorrectly skips a chunk that actually has
                // something visible.
                if (dist - ChunkDiagonalHalf <= BillDistance)
                    _chunks[coord].UpdateLOD(Player.position);
            }
        }

        // ── 5. Steady-state pool top-up ──
        // Not run during fast-load mode — that phase already floods the
        // pool via prewarm, and the fast-load budget is already unbounded.
        if (!_fastLoadActive)
            TopUpPools();
    }

    /// Keeps a small buffer of pre-instantiated GOs per species ahead of
    /// demand, round-robining across species so no one species hogs the
    /// per-frame budget indefinitely. Called every frame but does almost
    /// nothing once every species is at MinPooledPerSpecies — cost is only
    /// paid while genuinely topping up.
    void TopUpPools()
    {
        if (BillboardPrefabs == null || BillboardPrefabs.Length == 0) return;

        int budget = TopUpPerFrame;
        int species = _topUpSpeciesCursor;

        for (int i = 0; i < BillboardPrefabs.Length && budget > 0; i++)
        {
            species = (species + 1) % BillboardPrefabs.Length;

            var prefab = BillboardPrefabs[species];
            if (prefab == null) continue;

            int have = VegetationPool.GetPoolCount(species);
            if (have >= MinPooledPerSpecies) continue;

            int give = Mathf.Min(budget, MinPooledPerSpecies - have);
            VegetationPool.TopUp(prefab, species, give);
            budget -= give;
        }

        _topUpSpeciesCursor = species;
    }

    // ── Load scheduling ───────────────────────────────────────────────────

    void ScheduleLoad(Vector2Int coord)
    {
        _loading.Add(coord);
        _hasScheduledAnyChunk = true;

        Rect  worldBounds  = ChunkWorldRect(coord);
        float densScale    = DensityScale;
        int   speciesCount = BillboardPrefabs != null ? BillboardPrefabs.Length : 1;
        uint  seed         = (uint)(coord.x * 73856093 ^ coord.y * 19349663);

        var osmLoader = OsmLoader;
        var heightmap = Heightmap;
        var pending   = _pending;

        _ = LoadChunkAsync(coord, worldBounds, densScale, speciesCount, seed, osmLoader, heightmap, pending);
    }

    async Task LoadChunkAsync(
        Vector2Int coord, Rect worldBounds, float densScale, int speciesCount, uint seed,
        OsmLoader osmLoader, SRTMHeightmap heightmap, ConcurrentQueue<PendingChunk> pending)
    {
        try
        {
            // Splatmap read+decode must happen on the main thread (Texture2D
            // is a main-thread-only API). ScheduleLoad calls this method
            // directly (not via Task.Run), so this await resumes on the main
            // thread via Unity's synchronization context on both Android
            // (StreamingAssetsReader hops through a coroutine) and
            // Editor/Desktop (synchronous File read under the hood, no hop
            // needed). This used to be a direct File.Exists/File.ReadAllBytes
            // call that silently returned null on Android — the actual
            // reason density-fallback placement (most of a chunk's trees)
            // produced nothing on-device while working fine in the Editor.
            Color32[] splatmap = await LoadSplatmapPixelsAsync(coord);

            // Tile fetch + placement math is CPU-bound with no main-thread
            // requirement — offload to a background thread as before.
            var placements = await Task.Run(async () =>
            {
                var tileData = await TileCache.Instance.GetAsync(coord, osmLoader);
                if (tileData == null) return null;

                return VegetationMesher.Build(
                    tileData,
                    splatmap,
                    worldBounds,
                    (x, z) => heightmap.GetElevation(x, z),
                    speciesCount,
                    densScale,
                    seed);
            });

            pending.Enqueue(new PendingChunk { Coord = coord, Placements = placements });
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[VegetationLoader] Chunk {coord}: {e.Message}");
            pending.Enqueue(new PendingChunk { Coord = coord, Placements = null });
        }
    }

    // ── Chunk spawning ────────────────────────────────────────────────────

    void SpawnChunk(Vector2Int coord, List<VegetationMesher.TreePlacement> placements)
    {
        if (_chunks.ContainsKey(coord)) return;

        var go    = new GameObject($"VegChunk_{coord.x}_{coord.y}");
        var chunk = go.AddComponent<VegetationChunk>();
        go.transform.SetParent(_vegRoot);

        // Wrapped so StopCoroutine(handle) on unload fully cancels the build,
        // including the nested BuildCoroutine — yielding the IEnumerator
        // directly (rather than nesting another StartCoroutine call) keeps
        // it all as one coroutine Unity can stop in one call.
        var handle = StartCoroutine(RunBuild(coord, chunk, placements));
        _activeBuilds[coord] = handle;
        _chunks[coord] = chunk;
        _loading.Remove(coord);
    }

    IEnumerator RunBuild(
        Vector2Int coord,
        VegetationChunk chunk,
        List<VegetationMesher.TreePlacement> placements)
    {
        yield return chunk.BuildCoroutine(placements, BillboardPrefabs);
        _activeBuilds.Remove(coord); // frees a concurrency slot for the queue
    }

    // ── Splatmap reading (Android-safe via StreamingAssetsReader) ──────────

    async Task<Color32[]> LoadSplatmapPixelsAsync(Vector2Int coord)
    {
        if (string.IsNullOrEmpty(SplatmapFolder)) return null;

        string path = Path.Combine(SplatmapFolder, $"splatmap_{coord.x}_{coord.y}.png");
        byte[] bytes = await StreamingAssetsReader.ReadBytesAsync(path);
        if (bytes == null) return null;

        try
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear: true);
            if (!tex.LoadImage(bytes)) { Destroy(tex); return null; }
            var pixels = tex.GetPixels32();
            Destroy(tex);    // free immediately — we only need the raw Color32 array
            return pixels;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[VegetationLoader] Splatmap decode failed {coord}: {e.Message}");
            return null;
        }
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    void OnDestroy()
    {
        // Deliberately NOT returning trees to VegetationPool here. Pool
        // returns call GetContainer(), which creates a new GameObject if
        // the pool's container was already destroyed — and during Play
        // Mode exit / scene teardown, that container (DontDestroyOnLoad)
        // can be torn down before this OnDestroy runs, causing exactly
        // Unity's "spawned new GameObjects from OnDestroy" warning.
        // There's no future session to reuse pooled GOs for at shutdown
        // anyway — just destroy everything directly.
        if (_vegRoot != null)
            Destroy(_vegRoot.gameObject); // cascades to every chunk + tree
        _chunks.Clear();
        _activeBuilds.Clear();
        _buildQueue.Clear();
        VegetationPool.Clear(); // only destroys already-pooled GOs, creates nothing
    }

    // ── Coordinate helpers ────────────────────────────────────────────────

    Rect ChunkWorldRect(Vector2Int coord) =>
        new(coord.x * ChunkSize, coord.y * ChunkSize, ChunkSize, ChunkSize);

    Vector2Int WorldToChunk(Vector3 worldPos) =>
        new(Mathf.FloorToInt(worldPos.x / ChunkSize),
            Mathf.FloorToInt(worldPos.z / ChunkSize));

    float DistToChunkCentre(Vector2Int coord, Vector3 playerPos)
    {
        float cx = (coord.x + 0.5f) * ChunkSize;
        float cz = (coord.y + 0.5f) * ChunkSize;
        float dx = cx - playerPos.x;
        float dz = cz - playerPos.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    // Half the chunk's diagonal — the maximum possible distance from the
    // chunk's centre to any tree inside it. Used to conservatively decide
    // whether ANY tree in the chunk could be within BillDistance without
    // having to check them individually.
    float ChunkDiagonalHalf => ChunkSize * 0.70711f; // ChunkSize * sqrt(2) / 2

    /// Scales the per-frame cold-Instantiate budget between MinTreesPerFrame
    /// and MaxTreesPerFrame based on how much headroom the previous frame had
    /// under TargetFrameMs. A cheap reactive proxy, not true look-ahead — but
    /// a run of already-expensive frames (terrain building, physics spikes,
    /// etc.) automatically throttles vegetation back, while genuinely idle
    /// frames let it burn through backlog faster instead of trickling in at
    /// a fixed rate regardless of what else is going on.
    int ComputeAdaptiveTreesBudget()
    {
        float lastFrameMs = Time.unscaledDeltaTime * 1000f;
        float headroom    = Mathf.Clamp01(1f - (lastFrameMs / TargetFrameMs));
        return Mathf.RoundToInt(Mathf.Lerp(MinTreesPerFrame, MaxTreesPerFrame, headroom));
    }
}

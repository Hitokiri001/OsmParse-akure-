using UnityEngine;

/// <summary>
/// Wires LandLoader (SRTM terrain) and RoadLoader (OSM roads) together.
/// Terrain and roads are completely separate meshes.
/// Roads sit RoadYOffset above terrain — no z-fighting.
/// Chunk edges are gap-free via integer-snapped border vertices in TerrainMesher.
///
/// REQUIRED SCENE COMPONENTS (same GameObject):
///   SRTMHeightmap, SplatmapLoader, UnityMainThread, WorldStreamer
///
/// REQUIRED STREAMING ASSETS:
///   StreamingAssets/SRTM/       — akure_srtm_lod*.raw + meta JSON
///   StreamingAssets/OsmTiles/   — tile_X_Y.pbf files from splitter.py
///   StreamingAssets/Splatmaps/  — splatmap_X_Y.png from worldcover_splatmap.py
/// </summary>
public class WorldStreamer : MonoBehaviour
{
    [Header("OSM Tiles")]
    public string OsmTilesFolder = "Assets/StreamingAssets/OsmTiles";

    [Header("Origin (match splitter.py)")]
    public double OriginLatitude  = 7.275;
    public double OriginLongitude = 5.215;

    [Header("Chunk Settings")]
    public float ChunkSize = 1000f;

    [Header("Load Radii")]
    public int LandLoadRadius   = 3;
    public int LandUnloadRadius = 5;
    public int RoadLoadRadius   = 3;
    public int RoadUnloadRadius = 5;

    [Header("LOD — Terrain")]
    public float[] LandLODDistances = { 800f, 2000f, 4000f };

    [Header("LOD — Roads")]
    public float[] RoadLODDistances = { 600f, 1500f, 3000f };
    public float   RoadCullDistance = 4000f;

    [Header("Road Geometry")]
    [Tooltip("Metres the road ribbon sits above terrain — prevents z-fighting. " +
             "Tune alongside RoadShoulderWidth: a bigger offset needs a wider " +
             "shoulder to still look grounded instead of floating.")]
    public float RoadYOffset = 0.08f;

    [Tooltip("Width in metres of the sloped shoulder wing that carves down to " +
             "real terrain height at each road edge. 0 disables it (flat ribbon).")]
    public float RoadShoulderWidth = 8f;

    [Tooltip("Small vertical gap between the road mesh and terrain road bed. " +
             "Keeps the surfaces from flickering without making a trench.")]
    [Range(0f, 0.1f)] public float RoadTerrainClearance = 0.025f;

    [Tooltip("UV orientation for road textures. True tiles length along U — " +
             "flip if lane markings render running across the road instead of " +
             "along it.")]
    public bool RoadUVLengthwise = true;

    [Header("Materials")]
    [Tooltip("Terrain — URP Shader Graph with _Splatmap property")]
    public Material LandMaterial;
    [Tooltip("Road — simple asphalt colour or texture")]
    public Material RoadMaterial;

    [Header("Player")]
    public Transform PlayerTransform;

    [Header("Performance")]
    [Tooltip("Explicit frame rate target. QualitySettings.vSyncCount is 0 " +
             "across every quality level in this project already, but without " +
             "an explicit Application.targetFrameRate the engine has no upper " +
             "bound to aim for and platform-default frame pacing (which varied " +
             "device-to-device and landed at an unintended ~30fps here) takes " +
             "over instead. -1 means uncapped.")]
    public int TargetFrameRate = 60;

    [Header("Debug")]
    public bool ShowDebugLogs = false;

    private LandLoader _land;
    private RoadLoader _road;
    private OsmLoader  _osm;
    private Transform  _landRoot;
    private Transform  _roadRoot;

    private void Start()
    {
        Application.targetFrameRate = TargetFrameRate;

        // Unity's built-in Development Console (the "Display Stats" /
        // "Bottlenecks" panel — not our own DeviceStatsOverlay) is enabled
        // by default in every Development Build and triggers off a
        // multi-finger touch gesture. With several on-screen buttons
        // clustered in the corners, normal multi-finger contact while
        // holding the phone in landscape easily satisfies that gesture by
        // accident — this has nothing to do with any specific button being
        // wired wrong. Disabling it here since it's not something we want
        // interrupting gameplay during testing.
        Debug.developerConsoleEnabled = false;

        Mercator.SetOrigin(OriginLatitude, OriginLongitude);

        LandChunk.LODDistances = LandLODDistances;
        RoadChunk.LODDistances = RoadLODDistances;
        RoadChunk.CullDistance = RoadCullDistance;

        LandLOD.Configure(LandLODDistances);

        // Road mesh geometry/material tunables — pushed to RoadMesher's
        // static fields so they're Inspector-editable without a recompile.
        RoadMesher.RoadYOffset   = RoadYOffset;
        RoadMesher.ShoulderWidth = RoadShoulderWidth;
        RoadMesher.LengthwiseU   = RoadUVLengthwise;
        TerrainMesher.ShoulderWidth     = RoadShoulderWidth;
        TerrainMesher.RoadSurfaceOffset = RoadYOffset;
        TerrainMesher.RoadBedClearance  = RoadTerrainClearance;

        _landRoot = new GameObject("LandChunks").transform;
        _landRoot.SetParent(transform);

        _roadRoot = new GameObject("RoadChunks").transform;
        _roadRoot.SetParent(transform);

        string tilesPath = ResolveTilesPath();
        _osm = new OsmLoader(tilesPath);

        _land = new LandLoader(ChunkSize, _landRoot, LandMaterial, _osm)
        {
            LoadRadius   = LandLoadRadius,
            UnloadRadius = LandUnloadRadius
        };

        _road = new RoadLoader(ChunkSize, _roadRoot, RoadMaterial, _osm)
        {
            LoadRadius   = RoadLoadRadius,
            UnloadRadius = RoadUnloadRadius
        };

        // ── Vegetation ──────────────────────────────────────────────────────
        var vegLoader = GetComponent<VegetationLoader>();
        if (vegLoader != null)
        {
            vegLoader.Initialize(
                TileCache.Instance,
                _osm,
                GetComponent<SRTMHeightmap>(),
                PlayerTransform,
                ChunkSize,
                System.IO.Path.Combine(
                    Application.streamingAssetsPath, "Splatmaps"));
        }
        else
        {
            Debug.LogWarning("[WorldStreamer] No VegetationLoader on this GameObject — " +
                             "vegetation will not spawn. Add one if it's expected to.");
        }

        if (!(SRTMHeightmap.Instance?.IsLoaded ?? false))
            Debug.LogWarning("[WorldStreamer] SRTMHeightmap not loaded yet — " +
                             "terrain will populate once StreamingAssets/SRTM/ finishes loading " +
                             "(this is now asynchronous; see SRTMHeightmap.cs).");

        Debug.Log($"[WorldStreamer] Ready — tiles: {tilesPath}");
    }

    private void Update()
    {
        if (PlayerTransform == null) return;
        Vector3 pos = PlayerTransform.position;
        _land.Update(pos);
        _road.Update(pos);

        if (ShowDebugLogs && Time.frameCount % 300 == 0)
            Debug.Log($"[WorldStreamer] Land: {_land.ChunkCount} ({_land.PendingCount} pending) | " +
                      $"Road: {_road.ChunkCount} ({_road.PendingCount} pending)");
    }

    private void OnDestroy()
    {
        _land?.Dispose();
        _road?.Dispose();
    }

    public float GetElevationAt(float worldX, float worldZ)
        => SRTMHeightmap.Instance?.GetElevation(worldX, worldZ) ?? 0f;

    public int PendingChunks
        => (_land?.PendingCount ?? 0) + (_road?.PendingCount ?? 0);

    private string ResolveTilesPath()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        return System.IO.Path.Combine(Application.streamingAssetsPath, "OsmTiles");
#else
        return OsmTilesFolder;
#endif
    }
}

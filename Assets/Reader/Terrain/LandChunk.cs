using UnityEngine;

/// <summary>
/// A single terrain chunk. One GameObject, one mesh from TerrainMesher,
/// one material instance with its own splatmap texture.
///
/// MeshCollider is only active within ColliderRadius chunks of the player.
/// Chunks further away have their collider disabled — reduces PhysX cost
/// from 112ms (49 active colliders) to near zero (only ~9 active at a time).
///
/// Splatmap texture assignment is fire-and-forget async (see ApplyMesh) —
/// SplatmapLoader.GetSplatmapAsync now reads via StreamingAssetsReader
/// (Android-safe; System.IO can't read StreamingAssets inside the APK), so
/// it can't be a synchronous call anymore. Mesh/geometry still applies and
/// the chunk still activates immediately regardless — only the texture
/// fills in a moment later once the read completes.
/// </summary>
public class LandChunk
{
    public ChunkBounds Bounds     { get; private set; }
    public GameObject  Root       { get; private set; }
    public ChunkState  State      { get; private set; }
    public int         CurrentLOD { get; private set; }
    public int         CurrentRoadLOD { get; private set; } = -1;
    public int         CurrentHeightLOD { get; private set; } = -1;

    public static float[] LODDistances    = { 800f, 2000f, 4000f };
    public static float   ColliderRadius  = 1200f; // only chunks within this distance get a collider

    private MeshFilter    _meshFilter;
    private MeshRenderer  _meshRenderer;
    private MeshCollider  _meshCollider;
    private Material      _matInstance;
    private Mesh          _mesh;
    private bool          _colliderActive;

    public LandChunk(ChunkBounds bounds, Transform parent, Material sharedMat)
    {
        Bounds     = bounds;
        State      = ChunkState.Unloaded;
        CurrentLOD = -1;

        Root = new GameObject($"Land_{bounds.ChunkX}_{bounds.ChunkY}");
        Root.transform.SetParent(parent, false);
        Root.transform.position = Vector3.zero;

        _meshFilter   = Root.AddComponent<MeshFilter>();
        _meshRenderer = Root.AddComponent<MeshRenderer>();

        // MeshCollider added once but enabled/disabled by distance
        _meshCollider         = Root.AddComponent<MeshCollider>();
        _meshCollider.enabled = false;
        _colliderActive       = false;

        _matInstance                    = new Material(sharedMat);
        _meshRenderer.sharedMaterial    = _matInstance;
        _meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _meshRenderer.receiveShadows    = true;

        Root.SetActive(false);
    }

    public void ApplyMesh(Mesh mesh, int lodLevel, int roadLOD, int heightLOD)
    {
        if (_mesh != null) Object.Destroy(_mesh);
        _mesh            = mesh;
        _mesh.name       = $"Land_{Bounds.ChunkX}_{Bounds.ChunkY}_LOD{lodLevel}";
        _meshFilter.mesh = _mesh;
        CurrentLOD       = lodLevel;
        CurrentRoadLOD  = roadLOD;
        CurrentHeightLOD = heightLOD;
        State            = ChunkState.Loaded;

        // Only assign collider mesh when it is actually active
        // Assigning it when disabled avoids PhysX cooking the mesh immediately
        if (_colliderActive)
            _meshCollider.sharedMesh = _mesh;

        Root.SetActive(true);

        // Fire-and-forget: the mesh above already applies and activates
        // immediately regardless of how long the splatmap read takes. The
        // per-frame upload budget in LandLoader.DrainUploads must not stall
        // waiting on a texture read, so this deliberately doesn't await here.
        if (SplatmapLoader.Instance != null)
            _ = ApplySplatmapAsync();
    }

    private async System.Threading.Tasks.Task ApplySplatmapAsync()
    {
        var coord = new Vector2Int(Bounds.ChunkX, Bounds.ChunkY);
        Texture2D splat = await SplatmapLoader.Instance.GetSplatmapAsync(coord);

        // The chunk may have been unloaded (player moved away) while the
        // read was in flight — Destroy() calls Object.Destroy(_matInstance),
        // and Unity's overloaded null-check on a destroyed Object correctly
        // evaluates this false without needing to explicitly null the field.
        if (splat != null && _matInstance != null)
            _matInstance.SetTexture("_Splatmap", splat);
    }

    /// <summary>
    /// Called every frame by LandLoader to enable or disable the MeshCollider
    /// based on distance. Only the closest chunks have active physics.
    /// </summary>
    public void UpdateCollider(float dist)
    {
        bool shouldBeActive = dist <= ColliderRadius && State == ChunkState.Loaded && _mesh != null;

        if (shouldBeActive == _colliderActive) return; // no change

        _colliderActive = shouldBeActive;

        if (shouldBeActive)
        {
            // Cook the mesh into PhysX now that the player is close enough
            _meshCollider.sharedMesh = _mesh;
            _meshCollider.enabled    = true;
        }
        else
        {
            _meshCollider.enabled    = false;
            _meshCollider.sharedMesh = null; // release PhysX memory for distant chunks
        }
    }

    public void SetPending() => State = ChunkState.Pending;
    public void SetEmpty(int lodLevel, int roadLOD, int heightLOD)
    {
        Root.SetActive(false);
        CurrentLOD = lodLevel;
        CurrentRoadLOD = roadLOD;
        CurrentHeightLOD = heightLOD;
        State = ChunkState.Loaded;
    }

    public bool EvaluateLOD(float dist, int roadLOD, int heightLOD)
    {
        int target = GetLODForDistance(dist);
        if (target == CurrentLOD &&
            roadLOD == CurrentRoadLOD &&
            heightLOD == CurrentHeightLOD)
            return false;

        CurrentLOD = target;
        CurrentRoadLOD = roadLOD;
        CurrentHeightLOD = heightLOD;
        return true;
    }

    /// <summary>
    /// Horizontal (XZ) distance only. Deliberately does NOT use
    /// Vector3.Distance against the raw pos (which would include Y) — if the
    /// player's Y ever deviates far from ~0 (e.g. falling with nothing to
    /// catch them, or standing on tall terrain), a 3D distance calculation
    /// can push EVERY chunk's apparent distance past UnloadRadius at once,
    /// since a large vertical delta alone is enough regardless of how close
    /// the player actually is on the map. That unloads every chunk
    /// simultaneously, and any freshly-spawned chunk fails the identical
    /// check on its very next Update() and unloads again — an unrecoverable
    /// loop where falling causes the ground to vanish, guaranteeing there's
    /// nothing left anywhere to land on.
    /// </summary>
    public float DistanceTo(Vector3 pos)
    {
        float dx = Bounds.WorldCenter.x - pos.x;
        float dz = Bounds.WorldCenter.y - pos.z; // WorldCenter.y holds world Z, not world Y
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    public void Destroy()
    {
        if (SplatmapLoader.Instance != null)
            SplatmapLoader.Instance.Release(new Vector2Int(Bounds.ChunkX, Bounds.ChunkY));
        if (_matInstance != null) Object.Destroy(_matInstance);
        if (_mesh        != null) Object.Destroy(_mesh);
        if (Root         != null) Object.Destroy(Root);
        State = ChunkState.Unloaded;
    }

    public static int GetLODForDistance(float dist)
    {
        for (int i = 0; i < LODDistances.Length; i++)
            if (dist <= LODDistances[i]) return i;
        return LODDistances.Length - 1;
    }
}

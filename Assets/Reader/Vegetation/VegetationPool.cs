// VegetationPool.cs  (v3 — shared instantiate helper + prewarm)
// Static object pool for vegetation billboard GameObjects.
// Survives chunk load/unload cycles — lives for the lifetime of the app.
//
// When a chunk unloads:
//   Trees are unparented, deactivated, pushed back to the pool.
//   The chunk GameObject itself is destroyed, but the tree GOs live on.
//
// When a chunk loads:
//   BuildCoroutine pops from the pool first.
//   If pool is empty, a new GO is created (first-time cost only).
//
// Pool cap (MaxPerSpecies):
//   Prevents unbounded memory if the player never revisits an area.
//   Excess GOs beyond the cap are destroyed normally.
//
// Prewarming:
//   During the very first fill, the pool starts empty for every species —
//   there's nothing to rent yet because nothing has unloaded. That means
//   every tree in the initial burst pays a full cold Instantiate (including
//   first-time shader/material variant compilation for that species).
//   PrewarmCoroutine front-loads a batch of instances per species, inactive,
//   before streaming starts — so the initial fill mostly hits the pool
//   instead of paying that cost per tree. Call this once, early, behind a
//   loading screen (see VegetationLoader.Initialize).

using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

public static class VegetationPool
{
    static readonly ProfilerMarker _rentMarker    = new("VegetationPool.Rent");
    static readonly ProfilerMarker _returnMarker  = new("VegetationPool.Return");
    static readonly ProfilerMarker _createMarker  = new("VegetationPool.CreateInstance");

    /// Maximum pooled billboard GOs per species.
    /// With LoadRadius=2 (~25 active chunks, ~500 trees each) 800 covers
    /// roughly 3–4 chunks worth without wasting memory.
    public static int MaxPerSpecies = 800;

    // Keyed by species index — grow on demand as species slots are used
    static readonly List<Stack<GameObject>> _billPools = new();

    // Single container — all dormant pooled GOs live here, not at scene root
    static Transform _container;
    static Transform GetContainer()
    {
        if (_container != null) return _container;
        var go = new GameObject("[VegetationPool]");
        Object.DontDestroyOnLoad(go);
        _container = go.transform;
        return _container;
    }

    // ── Instance creation (shared by pool-miss rent and prewarm) ───────────

    /// Instantiates a fresh billboard GO from the given species prefab, with
    /// the standard one-time setup (name, shadow casting off). This is the
    /// single place that pays the cost of a cold Instantiate — both the
    /// per-tree pool-miss path and PrewarmCoroutine funnel through here so
    /// there's exactly one thing to optimise if that cost ever needs
    /// attention again (e.g. GPU instancing, addressables, etc.).
    public static GameObject CreateInstance(GameObject prefab, int species)
    {
        using var _ = _createMarker.Auto();

        var go = Object.Instantiate(prefab);
        go.name = $"Bill_s{species}";

        var renderer = go.GetComponent<MeshRenderer>();
        if (renderer != null)
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        return go;
    }

    // ── Billboard pool ────────────────────────────────────────────────────

    /// Return a billboard GO for this species, or null if pool is empty.
    public static GameObject RentBill(int species)
    {
        using var _ = _rentMarker.Auto();
        var pool = GetOrCreate(_billPools, species);
        // Skip past any stale references left over from a previous Play
        // session (possible if Domain Reload is disabled) — a destroyed
        // GameObject would otherwise be handed back and silently fail to
        // render or reparent.
        while (pool.Count > 0)
        {
            var go = pool.Pop();
            if (go != null) return go;
        }
        return null;
    }

    /// Return a billboard GO to the pool. Unparents and deactivates it.
    public static void ReturnBill(int species, GameObject go)
    {
        using var _ = _returnMarker.Auto();
        if (go == null) return;
        var pool = GetOrCreate(_billPools, species);
        if (pool.Count >= MaxPerSpecies)
        {
            Object.Destroy(go);
            return;
        }
        go.transform.SetParent(GetContainer(), false);
        go.SetActive(false);
        pool.Push(go);
    }

    /// Pre-instantiates `perSpecies` inactive GOs for every non-null prefab
    /// slot and parks them in the pool, spread across frames (`perFrame`
    /// instantiates before yielding) so this doesn't itself become a single
    /// giant hitch. Intended to run once, early, behind a loading screen —
    /// after this completes, the real initial spawn pass should be mostly
    /// pool hits instead of cold Instantiate calls.
    public static IEnumerator PrewarmCoroutine(GameObject[] prefabs, int perSpecies, int perFrame = 50)
    {
        if (prefabs == null || perSpecies <= 0) yield break;

        int sinceYield = 0;

        for (int species = 0; species < prefabs.Length; species++)
        {
            var prefab = prefabs[species];
            if (prefab == null) continue;

            var pool = GetOrCreate(_billPools, species);

            for (int i = 0; i < perSpecies; i++)
            {
                var go = CreateInstance(prefab, species);
                go.transform.SetParent(GetContainer(), false);
                go.SetActive(false);
                pool.Push(go);

                if (++sinceYield >= perFrame)
                {
                    sinceYield = 0;
                    yield return null;
                }
            }
        }
    }

    // ── Steady-state top-up ─────────────────────────────────────────────
    // PrewarmCoroutine only covers the area visible at load time. Once the
    // player roams past that, chunks return trees to the pool in bursts
    // (only on unload), not a steady trickle — so newly-explored chunks in
    // between still pay full cold-Instantiate cost. GetPoolCount lets a
    // caller (VegetationLoader) check how low a species' buffer has gotten;
    // TopUp tops it back up a few at a time, called from Update() with a
    // small per-frame budget so it never itself causes a spike.

    public static int GetPoolCount(int species)
    {
        if (species < 0 || species >= _billPools.Count) return 0;
        return _billPools[species].Count;
    }

    public static void TopUp(GameObject prefab, int species, int count)
    {
        if (prefab == null || count <= 0) return;
        var pool = GetOrCreate(_billPools, species);
        for (int i = 0; i < count; i++)
        {
            var go = CreateInstance(prefab, species);
            go.transform.SetParent(GetContainer(), false);
            go.SetActive(false);
            pool.Push(go);
        }
    }

    // ── Stats (for debugging) ─────────────────────────────────────────────

    public static string GetStats()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < _billPools.Count; i++)
            sb.Append($"Species{i}: bill={_billPools[i].Count}  ");
        return sb.ToString();
    }

    /// Destroys all pooled GOs and clears the pool. Call on scene unload.
    /// Only destroys existing entries — never creates anything, so this is
    /// always safe to call during teardown/OnDestroy.
    public static void Clear()
    {
        foreach (var pool in _billPools)
            while (pool.Count > 0) Object.Destroy(pool.Pop());
        _billPools.Clear();
        _container = null;
    }

    // ── Private ───────────────────────────────────────────────────────────

    static Stack<GameObject> GetOrCreate(List<Stack<GameObject>> pools, int species)
    {
        while (pools.Count <= species)
            pools.Add(new Stack<GameObject>());
        return pools[species];
    }
}

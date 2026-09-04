// VegetationChunk.cs  (v7 — pool-miss creation routed through VegetationPool.CreateInstance)
// One vegetation chunk — parent GameObject holding all trees for one 1000m×1000m tile.
//
// Consumes billboard prefabs authored directly by hand (the automated baker tooling
// explored earlier was abandoned — see handoff doc). Whatever mesh/shader/material setup
// each prefab uses is opaque to this script; it only requires a MeshFilter/MeshRenderer
// on the prefab root so shadowCastingMode can be set. Every instance of a species
// instantiates from the SAME prefab (same shared Material), so SRP Batcher can still
// merge their draw calls.
//
// All tree GameObjects are rented from VegetationPool and returned on Remove().
// On a pool miss, creation goes through VegetationPool.CreateInstance — the same
// path VegetationPool.PrewarmCoroutine uses — so there's one place that owns the
// cost of a cold Instantiate, whether it happens here (streaming) or ahead of time
// during the initial-load prewarm pass (see VegetationLoader.Initialize).
//
// Visibility:
//   dist < BillDistance → billboard active
//   dist > BillDistance → culled (inactive)

using System.Collections;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

[RequireComponent(typeof(Transform))]
public class VegetationChunk : MonoBehaviour
{
    // Manual markers so we can see where BuildCoroutine's time actually goes
    // without needing full Deep Profile (which instruments every method call
    // project-wide and can make the Editor unusably slow on large projects).
    static readonly ProfilerMarker _billTreeMarker = new("VegChunk.BillTree");

    // ── Shared settings ───────────────────────────────────────────────────
    public static float BillDistance = 800f;

    /// Total trees instantiated per frame, shared across ALL concurrently
    /// running BuildCoroutines (not per-coroutine). Without this shared cap,
    /// N chunks loading at once each do their own 30/frame independently,
    /// giving N*30 instantiates in a single frame — this is what caused the
    /// 723ms / 420-Instantiate startup spike (14 chunks in flight * 30).
    ///
    /// Set to int.MaxValue during VegetationLoader's initial-load fast path
    /// (see SetFastLoadMode) — the cap exists to protect steady-state frame
    /// time during gameplay, not the one-time loading-screen fill.
    ///
    /// Only gates cold Instantiate misses (see BuildCoroutine) — pool hits
    /// are cheap and uncapped. Lowered from 30: profiler data showed cold
    /// Instantiate costing ~2ms median per call with real billboard prefabs
    /// (the 30 default predates that — it was tuned against placeholder
    /// prefabs that cost near-zero). 30 misses/frame was ~60ms, well past
    /// mobile frame budget. With VegetationLoader's steady-state pool
    /// top-up keeping the pool stocked ahead of the player, misses should
    /// now be the rare case rather than the norm — so a lower cap here is
    /// mainly a safety net for when the player outruns the top-up.
    public static int TreesPerFrame = 6;

    static int _globalBudgetUsed;
    static int _globalBudgetFrame = -1;

    /// Shared across all coroutines. Returns true if this call may proceed
    /// to instantiate one tree this frame; false if the frame's global
    /// budget is already spent (caller should yield and retry).
    static bool TryConsumeGlobalBudget()
    {
        int frame = Time.frameCount;
        if (frame != _globalBudgetFrame)
        {
            _globalBudgetFrame = frame;
            _globalBudgetUsed  = 0;
        }
        if (_globalBudgetUsed >= TreesPerFrame) return false;
        _globalBudgetUsed++;
        return true;
    }

    /// Overall per-frame cap on trees PROCESSED, regardless of whether each
    /// one is a cheap pool hit or an expensive cold Instantiate. Pool hits
    /// skip TreesPerFrame's wait entirely (see BuildCoroutine), which is
    /// correct for the individual cost — but profiler data showed
    /// Transform.SetParent spiking into four figures in a single frame when
    /// a well-stocked pool serviced a large chunk all in one go. This is a
    /// much larger ceiling than TreesPerFrame (pool hits are legitimately
    /// cheap) but still bounded, so no single frame processes an unbounded
    /// number of trees just because none of them happened to be misses.
    public static int MaxTreesProcessedPerFrame = 80;

    static int _throughputBudgetUsed;
    static int _throughputBudgetFrame = -1;

    static bool TryConsumeThroughputBudget()
    {
        int frame = Time.frameCount;
        if (frame != _throughputBudgetFrame)
        {
            _throughputBudgetFrame = frame;
            _throughputBudgetUsed  = 0;
        }
        if (_throughputBudgetUsed >= MaxTreesProcessedPerFrame) return false;
        _throughputBudgetUsed++;
        return true;
    }

    struct TreeEntry
    {
        public GameObject BillGO;
        public Vector3    Position;
        public int        Species;   // needed so Remove() can return to correct pool
        public bool       Visible;   // last known active state
    }

    readonly List<TreeEntry> _trees = new();

    // ── BuildCoroutine ────────────────────────────────────────────────────
    // Rents from VegetationPool first; only creates a new GO on cache miss.

    public IEnumerator BuildCoroutine(
        List<VegetationMesher.TreePlacement> placements,
        GameObject[]                          billboardPrefabs)
    {
        for (int i = 0; i < placements.Count; i++)
        {
            // Overall throughput cap — applies to EVERY tree, hit or miss.
            // Individually a pool hit is cheap, but a frame where RentBill
            // succeeds hundreds of times in a row still pays hundreds of
            // SetParent/position-set calls; this keeps every frame's total
            // vegetation work bounded, not just the cold-Instantiate path.
            while (!TryConsumeThroughputBudget())
                yield return null;

            var p  = placements[i];
            int si = Mathf.Clamp(p.SpeciesIndex, 0, billboardPrefabs.Length - 1);

            var prefab = si < billboardPrefabs.Length ? billboardPrefabs[si] : null;

            GameObject billGO = null;
            if (prefab != null)
            {
                billGO = VegetationPool.RentBill(si);

                // Pool miss — this is the expensive path (profiler showed
                // ~2ms median per cold Instantiate, far more than a pool
                // hit's cheap reparent/position-set). Only misses consume
                // the shared per-frame budget. IMPORTANT: this wait must
                // happen BEFORE the ProfilerMarker scope below — yielding
                // mid-scope leaves a Begin sample with no matching End in
                // that profiler frame, which is exactly what threw
                // "Non-matching EndSample" here previously.
                if (billGO == null)
                {
                    while (!TryConsumeGlobalBudget())
                        yield return null;
                }

                using (_billTreeMarker.Auto())
                {
                    // Same creation path the prewarm/top-up passes use, so
                    // this cost is only paid here if pooling didn't
                    // provision enough instances of this species.
                    if (billGO == null)
                        billGO = VegetationPool.CreateInstance(prefab, si);

                    // Reset parent and position regardless of origin
                    billGO.transform.SetParent(transform, false);
                    billGO.transform.position = p.WorldPosition;
                    billGO.SetActive(false);
                }
            }

            _trees.Add(new TreeEntry
            {
                BillGO   = billGO,
                Position = p.WorldPosition,
                Species  = si,
                Visible  = false // forces correct SetActive on first UpdateLOD
            });
        }
    }

    // ── Visibility update ────────────────────────────────────────────────
    // SetActive only called on state change — no redundant calls per frame.

    public void UpdateLOD(Vector3 playerPos)
    {
        float sqrBill = BillDistance * BillDistance;

        for (int i = 0; i < _trees.Count; i++)
        {
            var entry = _trees[i];

            float dx  = entry.Position.x - playerPos.x;
            float dz  = entry.Position.z - playerPos.z;
            float sqr = dx * dx + dz * dz;

            bool shouldBeVisible = sqr < sqrBill;
            if (shouldBeVisible == entry.Visible) continue;

            entry.BillGO?.SetActive(shouldBeVisible);

            var updated = entry;
            updated.Visible = shouldBeVisible;
            _trees[i] = updated;
        }
    }

    // ── Remove ────────────────────────────────────────────────────────────
    // Returns all tree GOs to the pool before destroying this chunk GO.

    public void Remove()
    {
        for (int i = 0; i < _trees.Count; i++)
        {
            var entry = _trees[i];
            VegetationPool.ReturnBill(entry.Species, entry.BillGO);
        }
        _trees.Clear();
        Destroy(gameObject);
    }
}

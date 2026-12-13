using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds road ribbon meshes from clipped OSM polyline data.
/// Road vertex Y elevation is sampled directly from SRTMHeightmap.
/// Roads are completely separate from terrain — no z-fighting because
/// roads sit RoadYOffset metres above the terrain surface.
///
/// Shoulder geometry (when ShoulderWidth > 0) extends the ribbon beyond the
/// drivable road bed and slopes down to REAL terrain height at its outer
/// edge — this is what makes the road look like it's sitting in a carved
/// slope instead of floating above a gap. The same treatment is applied at
/// genuine road ENDS (dead-ends / cul-de-sacs) via end-cap fans, but
/// deliberately NOT at segment edges created by per-chunk clipping — those
/// are streaming artifacts, not real road termini, and the neighbouring
/// chunk's copy of the same way continues seamlessly there. See
/// MatchesWayEndpoint.
///
/// This is purely a road-mesh concern: SampleTerrainY only READS
/// SRTMHeightmap to know where to slope to. It never touches TerrainMesher
/// or terrain geometry — the terrain's own road-blend carve
/// (TerrainMesher.ApplyRoadBlending) is a separate, independent feature.
///
/// Safe to call on a background thread.
/// </summary>
public static class RoadMesher
{
    private static readonly Dictionary<string, float> HalfWidths
        = new Dictionary<string, float>
    {
        { "motorway",      8f    },
        { "trunk",         7f    },
        { "primary",       6f    },
        { "secondary",     5f    },
        { "tertiary",      4f    },
        { "residential",   3.5f  },
        { "living_street", 3f    },
        { "service",       2.5f  },
        { "unclassified",  3f    },
        { "track",         2f    },
        { "footway",       1f    },
        { "cycleway",      1f    },
        { "path",          0.8f  },
        { "steps",         1f    },
    };

    private const float DefaultHalfWidth = 3f;

    // --- Tunable via WorldStreamer (pushed in WorldStreamer.Start()) ---

    /// <summary>
    /// Road ribbon sits this far above the terrain surface to prevent
    /// z-fighting. Needs to be large enough to clear the largest terrain
    /// polygon slope — at LOD2 (17x17 over 1000m) polygons are ~62m wide so
    /// even a shallow slope causes several meters of height variation
    /// across one polygon.
    /// </summary>
    public static float RoadYOffset = 0.08f;

    /// <summary>
    /// Width in metres of the sloped shoulder wing extending beyond each
    /// side of the road bed (and, at genuine road ends, beyond the end),
    /// blending down to real terrain height at its outer edge. Set to 0 to
    /// disable — plain flat ribbon, no shoulder geometry, no end caps.
    /// </summary>
    public static float ShoulderWidth = 8f;

    /// <summary>
    /// UV orientation. True puts the length-tiling coordinate on U (matches
    /// a texture whose lane-marking dash is painted along the image's long
    /// axis). If lane markings render running ACROSS the road instead of
    /// along it, flip this to false.
    /// </summary>
    public static bool LengthwiseU = true;

    /// <summary>
    /// Builds road meshes with elevation scaling to match scaled terrain.
    /// Must use the same baseElevation and scale as TerrainMesher.BuildScaled.
    /// Safe to call on a background thread.
    /// </summary>
    public static List<RoadMeshData> BuildScaled(
        List<ParsedWay> ways,
        ChunkBounds     chunk,
        int             lodLevel,
        float           baseElevation,
        float           scale)
    {
        var results = new List<RoadMeshData>();
        bool hasSRTM = SRTMHeightmap.Instance != null && SRTMHeightmap.Instance.IsLoaded;

        foreach (ParsedWay way in ways)
        {
            if (way.Points == null || way.Points.Count < 2) continue;

            List<List<Vector2>> segments = Clipper.ClipPolyline(way.Points, chunk);
            if (segments == null || segments.Count == 0) continue;

            float halfWidth = GetHalfWidth(way.Tags);
            int   step      = GetStep(lodLevel);

            foreach (List<Vector2> segment in segments)
            {
                if (segment.Count < 2) continue;
                List<Vector2> simplified = ApplyStep(segment, step);
                if (simplified.Count < 2) continue;

                // Only cap where this segment's end coincides with the
                // ORIGINAL way's actual first/last point — see class doc.
                bool capStart = MatchesWayEndpoint(simplified[0], way.Points);
                bool capEnd   = MatchesWayEndpoint(simplified[simplified.Count - 1], way.Points);

                var centerline3D = new List<Vector3>(simplified.Count);
                foreach (Vector2 p in simplified)
                {
                    // GetElevation returns 0-relative (0=min elevation, ElevRange=max)
                    // so only apply scale — same logic as TerrainMesher.BuildScaled
                    float rawY    = hasSRTM
                        ? SRTMHeightmap.Instance.GetElevation(p.x, p.y)
                        : 0f;
                    float scaledY = rawY * scale + RoadYOffset;
                    centerline3D.Add(new Vector3(p.x, scaledY, p.y));
                }

                MeshData meshData = BuildRibbon(centerline3D, halfWidth, hasSRTM, capStart, capEnd);
                if (meshData == null) continue;

                results.Add(new RoadMeshData
                {
                    OsmId      = way.Id,
                    Tags       = way.Tags,
                    MeshData   = meshData,
                    Centerline = centerline3D
                });
            }
        }

        return results;
    }

    /// <summary>
    /// Builds road meshes at real-world SRTM elevation (no scaling).
    /// Safe to call on a background thread.
    /// </summary>
    public static List<RoadMeshData> Build(
        List<ParsedWay> ways,
        ChunkBounds     chunk,
        int             lodLevel)
    {
        var results = new List<RoadMeshData>();

        bool hasSRTM = SRTMHeightmap.Instance != null &&
                       SRTMHeightmap.Instance.IsLoaded;

        foreach (ParsedWay way in ways)
        {
            if (way.Points == null || way.Points.Count < 2) continue;

            // Clip polyline to chunk bounds
            List<List<Vector2>> segments = Clipper.ClipPolyline(way.Points, chunk);
            if (segments == null || segments.Count == 0) continue;

            float halfWidth = GetHalfWidth(way.Tags);
            int   step      = GetStep(lodLevel);

            foreach (List<Vector2> segment in segments)
            {
                if (segment.Count < 2) continue;

                // Apply LOD step reduction
                List<Vector2> simplified = ApplyStep(segment, step);
                if (simplified.Count < 2) continue;

                // Only cap where this segment's end coincides with the
                // ORIGINAL way's actual first/last point — a real dead-end
                // or cul-de-sac. A segment edge created by chunk clipping
                // will NOT match (Clipper synthesizes a new point there
                // that generally doesn't coincide with either endpoint of
                // way.Points), so those stay uncapped and continue
                // seamlessly into the neighbouring chunk's copy of the way.
                bool capStart = MatchesWayEndpoint(simplified[0], way.Points);
                bool capEnd   = MatchesWayEndpoint(simplified[simplified.Count - 1], way.Points);

                // Build 3D centerline with SRTM elevation
                var centerline3D = new List<Vector3>(simplified.Count);
                foreach (Vector2 p in simplified)
                {
                    float y = hasSRTM
                        ? SRTMHeightmap.Instance.GetElevation(p.x, p.y) + RoadYOffset
                        : RoadYOffset;
                    centerline3D.Add(new Vector3(p.x, y, p.y));
                }

                MeshData meshData = BuildRibbon(centerline3D, halfWidth, hasSRTM, capStart, capEnd);
                if (meshData == null) continue;

                results.Add(new RoadMeshData
                {
                    OsmId      = way.Id,
                    Tags       = way.Tags,
                    MeshData   = meshData,
                    Centerline = centerline3D
                });
            }
        }

        return results;
    }

    public static List<RoadMeshData> Build(
        List<ParsedWay> ways,
        ChunkBounds     chunk,
        int             lodLevel,
        float           distanceFromPlayer,
        int             terrainLOD)
    {
        var results = Build(ways, chunk, lodLevel);
        results.AddRange(RoadJunctionMesher.Build(
            ways, chunk, distanceFromPlayer, 1f));
        return results;
    }

    /// <summary>
    /// Uploads MeshData to a Unity Mesh. Must be called on the main thread.
    /// </summary>
    public static Mesh Upload(MeshData data)
    {
        if (data == null) return null;

        var mesh = new Mesh();
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(data.Vertices);
        mesh.SetTriangles(data.Triangles, 0);
        mesh.SetUVs(0, data.UVs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // --- Private ---

    // Road Architect's square asphalt texture repeats every six metres in
    // both directions, independently of the rendered road width.
    private const float RoadTextureTileLength = 6f;

    // Distinguishes a genuine way endpoint from a point Clipper synthesized
    // at a chunk boundary. Must be bigger than Clipper's own Epsilon
    // (0.001f) but small enough that two real, distinct road vertices never
    // false-positive — road vertices are normally metres apart.
    private const float EndpointMatchEpsilon = 0.05f;

    private static bool MatchesWayEndpoint(Vector2 p, List<Vector2> wayPoints) =>
        Vector2.Distance(p, wayPoints[0]) < EndpointMatchEpsilon ||
        Vector2.Distance(p, wayPoints[wayPoints.Count - 1]) < EndpointMatchEpsilon;

    /// <summary>
    /// Builds the ribbon mesh. With ShoulderWidth > 0, each cross-section
    /// row has 4 vertices (outerLeft, roadLeft, roadRight, outerRight)
    /// instead of 2 — the outer pair slopes down to real terrain height,
    /// digging the shoulder into the ground beside the road bed. With
    /// ShoulderWidth == 0, falls back to the old plain 2-vertex ribbon and
    /// end caps are skipped regardless of capStart/capEnd.
    ///
    /// When shoulders are active, capStart/capEnd additionally fan the
    /// shoulder ring at that end out to a single tip vertex sloped to real
    /// terrain height, closing off what would otherwise be an open,
    /// see-through edge at a genuine road terminus.
    /// </summary>
    private static MeshData BuildRibbon(
        List<Vector3> centerline, float halfWidth, bool hasSRTM,
        bool capStart, bool capEnd)
    {
        int  n         = centerline.Count;
        bool shoulders = ShoulderWidth > 0.01f;
        int  perRow    = shoulders ? 4 : 2; // outerLeft, roadLeft, roadRight, outerRight

        var verts = new List<Vector3>(n * perRow + 10);
        var uvs   = new List<Vector2>(n * perRow + 10);
        var tris  = new List<int>((n - 1) * (shoulders ? 18 : 6) + 18);

        // Cumulative distance along centerline for length-tiling
        float cumulative = 0f;
        var   lengths    = new float[n];
        lengths[0]       = 0f;
        for (int i = 1; i < n; i++)
        {
            cumulative += Vector3.Distance(centerline[i - 1], centerline[i]);
            lengths[i]  = cumulative;
        }

        float crossLeft = -halfWidth / RoadTextureTileLength;
        float crossRight = halfWidth / RoadTextureTileLength;
        float shoulderUV = ShoulderWidth / RoadTextureTileLength;

        for (int i = 0; i < n; i++)
        {
            Vector3 fwd   = GetForwardXZ(centerline, i);
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x).normalized;

            Vector3 roadLeft  = centerline[i] - right * halfWidth;
            Vector3 roadRight = centerline[i] + right * halfWidth;
            float   t         = lengths[i] / RoadTextureTileLength; // length-tiling coordinate

            if (shoulders)
            {
                Vector3 outerLeft  = centerline[i] - right * (halfWidth + ShoulderWidth);
                Vector3 outerRight = centerline[i] + right * (halfWidth + ShoulderWidth);

                // Outer edge drops to REAL terrain height (no RoadYOffset)
                // — this is the slope that carves the shoulder into the
                // ground. Read-only query against SRTMHeightmap.
                outerLeft.y  = SampleTerrainY(outerLeft.x,  outerLeft.z,  hasSRTM, roadLeft.y);
                outerRight.y = SampleTerrainY(outerRight.x, outerRight.z, hasSRTM, roadRight.y);

                verts.Add(outerLeft);  uvs.Add(CrossUV(t, crossLeft - shoulderUV));
                verts.Add(roadLeft);   uvs.Add(CrossUV(t, crossLeft));
                verts.Add(roadRight);  uvs.Add(CrossUV(t, crossRight));
                verts.Add(outerRight); uvs.Add(CrossUV(t, crossRight + shoulderUV));
            }
            else
            {
                verts.Add(roadLeft);  uvs.Add(CrossUV(t, crossLeft));
                verts.Add(roadRight); uvs.Add(CrossUV(t, crossRight));
            }
        }

        for (int i = 0; i < n - 1; i++)
        {
            int row0 = i * perRow;
            int row1 = (i + 1) * perRow;

            if (shoulders)
            {
                AddQuad(tris, row0 + 0, row1 + 0, row0 + 1, row1 + 1); // left shoulder — slopes into terrain
                AddQuad(tris, row0 + 1, row1 + 1, row0 + 2, row1 + 2); // road bed
                AddQuad(tris, row0 + 2, row1 + 2, row0 + 3, row1 + 3); // right shoulder — slopes into terrain
            }
            else
            {
                AddQuad(tris, row0 + 0, row1 + 0, row0 + 1, row1 + 1); // road bed only
            }
        }

        if (shoulders)
        {
            if (capStart)
            {
                Vector3 fwd0   = GetForwardXZ(centerline, 0);
                Vector3 right0 = new Vector3(fwd0.z, 0f, -fwd0.x).normalized;
                AddEndCap(verts, uvs, tris, centerline[0], fwd0, right0,
                          capAhead: false, halfWidth, t: 0f, hasSRTM);
            }

            if (capEnd)
            {
                int     last   = n - 1;
                Vector3 fwdN   = GetForwardXZ(centerline, last);
                Vector3 rightN = new Vector3(fwdN.z, 0f, -fwdN.x).normalized;
                float   tLast  = lengths[last] / RoadTextureTileLength;
                AddEndCap(verts, uvs, tris, centerline[last], fwdN, rightN,
                          capAhead: true, halfWidth, t: tLast, hasSRTM);
            }
        }

        if (verts.Count < 4) return null;

        return new MeshData
        {
            Vertices  = verts.ToArray(),
            Triangles = tris.ToArray(),
            UVs       = uvs.ToArray()
        };
    }

    /// <summary>
    /// Fans the shoulder ring at one end of the ribbon out to a single tip
    /// vertex, ShoulderWidth further past the end and sloped down to real
    /// terrain height — the same "carve into the ground" treatment as the
    /// side shoulders, applied lengthwise. Closes off what would otherwise
    /// be an open, see-through edge at a genuine road terminus.
    ///
    /// Winding differs between the two ends because the tip sits on
    /// opposite sides of the ring relative to the direction of travel —
    /// see the inline comments for the up-facing-normal derivation.
    /// </summary>
    private static void AddEndCap(
        List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 centerPos, Vector3 fwd, Vector3 right, bool capAhead,
        float halfWidth, float t, bool hasSRTM)
    {
        Vector3 roadLeft   = centerPos - right * halfWidth;
        Vector3 roadRight  = centerPos + right * halfWidth;
        Vector3 outerLeft  = centerPos - right * (halfWidth + ShoulderWidth);
        Vector3 outerRight = centerPos + right * (halfWidth + ShoulderWidth);
        outerLeft.y  = SampleTerrainY(outerLeft.x,  outerLeft.z,  hasSRTM, roadLeft.y);
        outerRight.y = SampleTerrainY(outerRight.x, outerRight.z, hasSRTM, roadRight.y);

        Vector3 tipDir = capAhead ? fwd : -fwd;
        Vector3 tip    = centerPos + tipDir * ShoulderWidth;
        tip.y = SampleTerrainY(tip.x, tip.z, hasSRTM, centerPos.y);

        int baseIdx = verts.Count;
        float crossLeft = -halfWidth / RoadTextureTileLength;
        float crossRight = halfWidth / RoadTextureTileLength;
        float shoulderUV = ShoulderWidth / RoadTextureTileLength;
        verts.Add(outerLeft);  uvs.Add(CrossUV(t, crossLeft - shoulderUV));
        verts.Add(roadLeft);   uvs.Add(CrossUV(t, crossLeft));
        verts.Add(roadRight);  uvs.Add(CrossUV(t, crossRight));
        verts.Add(outerRight); uvs.Add(CrossUV(t, crossRight + shoulderUV));
        float tipT = t + (capAhead ? shoulderUV : -shoulderUV);
        verts.Add(tip);        uvs.Add(CrossUV(tipT, 0f));

        int ol = baseIdx, rl = baseIdx + 1, rr = baseIdx + 2, orr = baseIdx + 3, tipIdx = baseIdx + 4;

        if (capAhead)
        {
            // Tip sits ahead of this row (larger t). Right-to-left-to-tip
            // keeps the fan's normal pointing up — the opposite pair order
            // to the capStart case below, because reversing which side of
            // the ring the tip sits on flips the cross-product sign.
            tris.Add(orr); tris.Add(rr); tris.Add(tipIdx);
            tris.Add(rr);  tris.Add(rl); tris.Add(tipIdx);
            tris.Add(rl);  tris.Add(ol); tris.Add(tipIdx);
        }
        else
        {
            // Tip sits behind this row (smaller t). Left-to-right-to-tip
            // keeps the fan's normal pointing up.
            tris.Add(ol); tris.Add(rl); tris.Add(tipIdx);
            tris.Add(rl); tris.Add(rr); tris.Add(tipIdx);
            tris.Add(rr); tris.Add(orr); tris.Add(tipIdx);
        }
    }

    /// <summary>
    /// Maps length and cross-road distances, both in six-metre texture tiles,
    /// to a UV. LengthwiseU chooses which axis carries the length coordinate.
    /// </summary>
    private static Vector2 CrossUV(float t, float cross) =>
        LengthwiseU ? new Vector2(t, cross) : new Vector2(cross, t);

    /// <summary>
    /// Adds two triangles forming a quad between two cross-section rows.
    /// bl/br are the row-i (near) verts, tl/tr are the row-i+1 (far) verts,
    /// left-to-right across the quad.
    /// </summary>
    private static void AddQuad(List<int> tris, int bl, int tl, int br, int tr)
    {
        tris.Add(bl); tris.Add(tl); tris.Add(br);
        tris.Add(br); tris.Add(tl); tris.Add(tr);
    }

    /// <summary>
    /// Read-only terrain height query for shoulder outer edges. Falls back
    /// to fallbackY (matching the road's own elevation) if SRTM isn't
    /// loaded, so a missing heightmap degrades to a flat shoulder rather
    /// than a broken one.
    /// </summary>
    private static float SampleTerrainY(float worldX, float worldZ, bool hasSRTM, float fallbackY) =>
        hasSRTM ? SRTMHeightmap.Instance.GetElevation(worldX, worldZ) : fallbackY;

    private static Vector3 GetForwardXZ(List<Vector3> pts, int i)
    {
        Vector3 dir;
        if (i == 0)
            dir = pts[1] - pts[0];
        else if (i == pts.Count - 1)
            dir = pts[i] - pts[i - 1];
        else
            dir = pts[i + 1] - pts[i - 1];

        dir.y = 0f;
        return dir == Vector3.zero ? Vector3.forward : dir.normalized;
    }

    private static float GetHalfWidth(Dictionary<string, string> tags)
    {
        if (tags != null && tags.TryGetValue("highway", out string hw) &&
            HalfWidths.TryGetValue(hw, out float w))
            return w;
        return DefaultHalfWidth;
    }

    private static int GetStep(int lod) => Mathf.Max(1, lod + 1);

    private static List<Vector2> ApplyStep(List<Vector2> pts, int step)
    {
        if (step <= 1) return pts;
        var result = new List<Vector2>();
        for (int i = 0; i < pts.Count; i += step)
            result.Add(pts[i]);
        if (result[result.Count - 1] != pts[pts.Count - 1])
            result.Add(pts[pts.Count - 1]);
        return result;
    }
}

public class RoadMeshData
{
    public long                       OsmId;
    public long                       JunctionNodeId;
    public Dictionary<string, string> Tags;
    public MeshData                   MeshData;
    public List<Vector3>              Centerline;
    public bool                       IsJunction;
}

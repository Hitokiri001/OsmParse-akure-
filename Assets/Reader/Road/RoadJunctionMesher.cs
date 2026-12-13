using System.Collections.Generic;
using OsmParse.RoadCore;
using UnityEngine;

/// <summary>
/// Builds shared-node road junction surfaces, keeping grade-separated roads
/// apart by OSM layer.
/// </summary>
public static class RoadJunctionMesher
{
    private const float UvTileSize = 6f;

    public static List<RoadMeshData> Build(
        List<ParsedWay> ways,
        ChunkBounds chunk,
        float distanceFromPlayer,
        float elevationScale)
    {
        var results = new List<RoadMeshData>();
        if (ways == null || ways.Count < 2) return results;

        var arms = new List<RoadJunctionArm>();
        foreach (ParsedWay way in ways)
        {
            if (way == null || way.Points == null || way.NodeIds == null ||
                way.Points.Count < 2 || way.NodeIds.Count != way.Points.Count)
                continue;

            int layer = RoadLaneParser.ReadLayer(way.Tags);
            float halfWidth = RoadSurfaceProfile.GetHalfWidth(way.Tags);
            for (int i = 0; i < way.Points.Count; i++)
            {
                Vector2 position = way.Points[i];
                if (i > 0)
                    arms.Add(CreateArm(way, way.NodeIds[i], position,
                        way.Points[i - 1], layer, halfWidth));
                if (i + 1 < way.Points.Count)
                    arms.Add(CreateArm(way, way.NodeIds[i], position,
                        way.Points[i + 1], layer, halfWidth));
            }
        }

        List<RoadJunctionPolygon> polygons = RoadJunctionGeometry.BuildPolygons(arms);
        foreach (RoadJunctionPolygon polygon in polygons)
        {
            var boundary = new List<Vector2>(polygon.Vertices);
            List<Vector2> clipped = Clipper.ClipPolygon(boundary, chunk);
            if (clipped == null || clipped.Count < 3) continue;

            MeshData meshData = BuildSurface(
                clipped, polygon.Center, distanceFromPlayer, elevationScale);
            if (meshData == null) continue;

            results.Add(new RoadMeshData
            {
                OsmId = polygon.NodeId,
                JunctionNodeId = polygon.NodeId,
                MeshData = meshData,
                IsJunction = true
            });
        }

        return results;
    }

    private static RoadJunctionArm CreateArm(
        ParsedWay way,
        long nodeId,
        Vector2 position,
        Vector2 neighbor,
        int layer,
        float halfWidth)
    {
        return new RoadJunctionArm
        {
            NodeId = nodeId,
            WayId = way.Id,
            Position = position,
            Neighbor = neighbor,
            Layer = layer,
            HalfWidth = halfWidth
        };
    }

    private static MeshData BuildSurface(
        List<Vector2> polygon,
        Vector2 center,
        float distanceFromPlayer,
        float elevationScale)
    {
        if (RoadJunctionGeometry.PolygonArea(polygon) < 0.25f) return null;

        float elevation = 0f;
        if (SRTMHeightmap.Instance != null && SRTMHeightmap.Instance.IsLoaded)
        {
            elevation = SRTMHeightmap.Instance.GetElevationLOD(
                center.x, center.y, distanceFromPlayer);
        }

        float y = elevation * elevationScale +
                  RoadSurfaceProfile.SurfaceOffset +
                  RoadSurfaceProfile.JunctionSurfaceOffset;
        var vertices = new Vector3[polygon.Count];
        var uvs = new Vector2[polygon.Count];
        for (int i = 0; i < polygon.Count; i++)
        {
            Vector2 point = polygon[i];
            vertices[i] = new Vector3(point.x, y, point.y);
            uvs[i] = new Vector2(point.x / UvTileSize, point.y / UvTileSize);
        }

        var triangles = new int[(polygon.Count - 2) * 3];
        int triangleIndex = 0;
        for (int i = 1; i < polygon.Count - 1; i++)
        {
            triangles[triangleIndex++] = 0;
            triangles[triangleIndex++] = i + 1;
            triangles[triangleIndex++] = i;
        }

        return new MeshData
        {
            Vertices = vertices,
            Triangles = triangles,
            UVs = uvs
        };
    }
}

using System.Collections.Generic;
using OsmParse.RoadCore;
using UnityEngine;

/// <summary>
/// Shared road dimensions and terrain-corridor grading used by road and
/// terrain mesh generation.
/// </summary>
public static class RoadSurfaceProfile
{
    public const float SurfaceOffset = 0.15f;
    public const float JunctionSurfaceOffset = 0.01f;
    public const float LaneWidthMeters = 3.25f;

    private static readonly Dictionary<string, float> HalfWidths =
        new Dictionary<string, float>
        {
            { "motorway", 8f },
            { "trunk", 7f },
            { "primary", 6f },
            { "secondary", 5f },
            { "tertiary", 4f },
            { "residential", 3.5f },
            { "living_street", 3f },
            { "service", 2.5f },
            { "unclassified", 3f },
            { "track", 2f },
            { "footway", 1f },
            { "cycleway", 1f },
            { "path", 0.8f },
            { "steps", 1f }
        };

    public static float GetHalfWidth(Dictionary<string, string> tags)
    {
        float fallbackHalfWidth = 3f;
        if (tags != null &&
            tags.TryGetValue("highway", out string highway) &&
            HalfWidths.TryGetValue(highway, out float halfWidth))
            fallbackHalfWidth = halfWidth;

        float roadWidth = RoadLaneParser.GetRoadWidthMeters(
            tags, fallbackHalfWidth * 2f, GetLaneWidth(tags));
        return roadWidth * 0.5f;
    }

    private static float GetLaneWidth(Dictionary<string, string> tags)
    {
        if (tags == null || !tags.TryGetValue("highway", out string highway))
            return LaneWidthMeters;

        switch (highway)
        {
            case "motorway":
            case "trunk":
            case "primary":
                return 3.5f;
            case "residential":
            case "living_street":
            case "service":
            case "unclassified":
                return 3f;
            case "footway":
            case "cycleway":
            case "path":
            case "steps":
                return 1.5f;
            default:
                return LaneWidthMeters;
        }
    }

    public static float GetSampleSpacing(ChunkBounds chunk, int gridSize)
    {
        return chunk.WorldSize / (gridSize - 1);
    }

    public static float BlendElevation(
        float terrainElevation,
        float roadElevation,
        float distanceFromRoad,
        float halfWidth,
        float shoulderWidth)
    {
        if (distanceFromRoad <= halfWidth)
            return roadElevation;

        if (shoulderWidth <= 0f || distanceFromRoad >= halfWidth + shoulderWidth)
            return terrainElevation;

        float t = Mathf.Clamp01((distanceFromRoad - halfWidth) / shoulderWidth);
        t = t * t * (3f - 2f * t);
        return Mathf.Lerp(roadElevation, terrainElevation, t);
    }

    public static List<Vector2> Resample(List<Vector2> points, float maxStep)
    {
        var result = new List<Vector2>();
        if (points == null || points.Count < 2)
            return result;

        maxStep = Mathf.Max(1f, maxStep);
        result.Add(points[0]);

        for (int i = 1; i < points.Count; i++)
        {
            Vector2 start = points[i - 1];
            Vector2 end = points[i];
            float length = Vector2.Distance(start, end);
            if (length <= 0.001f)
                continue;

            int subdivisions = Mathf.Max(1, Mathf.CeilToInt(length / maxStep));
            for (int step = 1; step <= subdivisions; step++)
                result.Add(Vector2.Lerp(start, end, step / (float)subdivisions));
        }

        return result;
    }
}

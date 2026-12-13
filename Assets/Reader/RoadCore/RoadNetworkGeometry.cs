using System;
using System.Collections.Generic;
using UnityEngine;

namespace OsmParse.RoadCore
{
    public sealed class RoadLaneWay
    {
        public long Id;
        public string Highway;
        public bool IsOneWay;
        public bool IsReverseOneWay;
        public bool IsExplicitlyDivided;
        public int Layer;
        public List<Vector2> Points;
    }

    public static class DualCarriagewayDetector
    {
        public const float MinimumSeparation = 6f;
        public const float MaximumSeparation = 80f;
        public const float MinimumParallelLength = 40f;
        private const float MinimumSegmentLength = 2f;
        private const float MinimumSegmentOverlap = 1f;
        private const float MaximumSegmentLength = 40f;
        private const float OpposingAlignment = -0.85f;

        public static HashSet<long> FindDividedWays(IList<RoadLaneWay> ways)
        {
            var divided = new HashSet<long>();
            if (ways == null) return divided;

            for (int i = 0; i < ways.Count; i++)
                if (ways[i] != null && ways[i].IsExplicitlyDivided)
                    divided.Add(ways[i].Id);

            var segments = new List<RoadSegment>();
            var spatialIndex = new Dictionary<SegmentBucketKey, List<int>>();
            for (int i = 0; i < ways.Count; i++)
            {
                RoadLaneWay a = ways[i];
                if (a == null || a.Points == null || a.Points.Count < 2) continue;
                if (!a.IsOneWay || string.IsNullOrEmpty(a.Highway)) continue;

                for (int pointIndex = 0; pointIndex < a.Points.Count - 1; pointIndex++)
                {
                    Vector2 start = a.Points[pointIndex];
                    Vector2 end = a.Points[pointIndex + 1];
                    float length = Vector2.Distance(start, end);
                    int subdivisions = Mathf.Max(1, Mathf.CeilToInt(length / MaximumSegmentLength));
                    for (int subdivision = 0; subdivision < subdivisions; subdivision++)
                    {
                        Vector2 pieceStart = Vector2.Lerp(start, end, subdivision / (float)subdivisions);
                        Vector2 pieceEnd = Vector2.Lerp(start, end, (subdivision + 1f) / subdivisions);
                        Vector2 delta = pieceEnd - pieceStart;
                        float pieceLength = delta.magnitude;
                        if (pieceLength < MinimumSegmentLength) continue;

                        Vector2 axis = delta / pieceLength;
                        Vector2 flow = a.IsReverseOneWay ? -axis : axis;
                        Vector2 midpoint = (pieceStart + pieceEnd) * 0.5f;
                        var cell = new SpatialCell(
                            Mathf.FloorToInt(midpoint.x / MaximumSeparation),
                            Mathf.FloorToInt(midpoint.y / MaximumSeparation));
                        var bucketKey = new SegmentBucketKey(cell, a.Highway, a.Layer);
                        int segmentIndex = segments.Count;
                        segments.Add(new RoadSegment(i, pieceStart, pieceEnd, axis, flow, pieceLength));
                        if (!spatialIndex.TryGetValue(bucketKey, out List<int> bucket))
                        {
                            bucket = new List<int>();
                            spatialIndex.Add(bucketKey, bucket);
                        }
                        bucket.Add(segmentIndex);
                    }
                }
            }

            var matchedSegments = new Dictionary<WayPair, Dictionary<int, float>>();
            for (int segmentIndex = 0; segmentIndex < segments.Count; segmentIndex++)
            {
                RoadSegment aSegment = segments[segmentIndex];
                RoadLaneWay a = ways[aSegment.WayIndex];
                Vector2 midpoint = (aSegment.Start + aSegment.End) * 0.5f;
                int cellX = Mathf.FloorToInt(midpoint.x / MaximumSeparation);
                int cellY = Mathf.FloorToInt(midpoint.y / MaximumSeparation);

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (!spatialIndex.TryGetValue(
                                new SegmentBucketKey(
                                    new SpatialCell(cellX + dx, cellY + dy),
                                    a.Highway,
                                    a.Layer),
                                out List<int> bucket))
                            continue;

                        foreach (int candidateIndex in bucket)
                        {
                            RoadSegment bSegment = segments[candidateIndex];
                            if (bSegment.WayIndex <= aSegment.WayIndex) continue;
                            RoadLaneWay b = ways[bSegment.WayIndex];
                            if (b.Id == a.Id || a.Layer != b.Layer ||
                                !string.Equals(a.Highway, b.Highway, StringComparison.Ordinal) ||
                                !TryGetOpposingParallelOverlap(
                                    aSegment, bSegment, out float overlap))
                                continue;

                            var pair = new WayPair(aSegment.WayIndex, bSegment.WayIndex);
                            if (!matchedSegments.TryGetValue(
                                    pair, out Dictionary<int, float> matching))
                            {
                                matching = new Dictionary<int, float>();
                                matchedSegments.Add(pair, matching);
                            }
                            if (!matching.TryGetValue(segmentIndex, out float previous) ||
                                overlap > previous)
                                matching[segmentIndex] = overlap;
                        }
                    }
                }
            }

            foreach (var match in matchedSegments)
            {
                float matchedLength = 0f;
                foreach (float overlap in match.Value.Values)
                    matchedLength += overlap;

                if (matchedLength < MinimumParallelLength) continue;
                divided.Add(ways[match.Key.First].Id);
                divided.Add(ways[match.Key.Second].Id);
            }

            return divided;
        }

        private static bool TryGetOpposingParallelOverlap(
            RoadSegment a,
            RoadSegment b,
            out float overlap)
        {
            overlap = 0f;
            if (Vector2.Dot(a.Flow, b.Flow) > OpposingAlignment) return false;

            Vector2 midpointDelta =
                (b.Start + b.End - a.Start - a.End) * 0.5f;
            float separation = Mathf.Abs(a.Axis.x * midpointDelta.y -
                                         a.Axis.y * midpointDelta.x);
            if (separation < MinimumSeparation || separation > MaximumSeparation)
                return false;

            float bProjection0 = Vector2.Dot(b.Start - a.Start, a.Axis);
            float bProjection1 = Vector2.Dot(b.End - a.Start, a.Axis);
            overlap = Mathf.Min(a.Length, Mathf.Max(bProjection0, bProjection1)) -
                      Mathf.Max(0f, Mathf.Min(bProjection0, bProjection1));
            return overlap >= MinimumSegmentOverlap;
        }

        private struct RoadSegment
        {
            public readonly int WayIndex;
            public readonly Vector2 Start;
            public readonly Vector2 End;
            public readonly Vector2 Axis;
            public readonly Vector2 Flow;
            public readonly float Length;

            public RoadSegment(
                int wayIndex,
                Vector2 start,
                Vector2 end,
                Vector2 axis,
                Vector2 flow,
                float length)
            {
                WayIndex = wayIndex;
                Start = start;
                End = end;
                Axis = axis;
                Flow = flow;
                Length = length;
            }
        }

        private struct SpatialCell : IEquatable<SpatialCell>
        {
            private readonly int _x;
            private readonly int _y;

            public SpatialCell(int x, int y)
            {
                _x = x;
                _y = y;
            }

            public bool Equals(SpatialCell other)
            {
                return _x == other._x && _y == other._y;
            }

            public override bool Equals(object obj)
            {
                return obj is SpatialCell other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked { return (_x * 397) ^ _y; }
            }
        }

        private struct SegmentBucketKey : IEquatable<SegmentBucketKey>
        {
            private readonly SpatialCell _cell;
            private readonly string _highway;
            private readonly int _layer;

            public SegmentBucketKey(SpatialCell cell, string highway, int layer)
            {
                _cell = cell;
                _highway = highway;
                _layer = layer;
            }

            public bool Equals(SegmentBucketKey other)
            {
                return _cell.Equals(other._cell) &&
                       _layer == other._layer &&
                       string.Equals(_highway, other._highway, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is SegmentBucketKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _cell.GetHashCode();
                    hash = (hash * 397) ^ (_highway?.GetHashCode() ?? 0);
                    return (hash * 397) ^ _layer;
                }
            }
        }

        private struct WayPair : IEquatable<WayPair>
        {
            public readonly int First;
            public readonly int Second;

            public WayPair(int first, int second)
            {
                First = first;
                Second = second;
            }

            public bool Equals(WayPair other)
            {
                return First == other.First && Second == other.Second;
            }

            public override bool Equals(object obj)
            {
                return obj is WayPair other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked { return (First * 397) ^ Second; }
            }
        }
    }

    public struct RoadJunctionArm
    {
        public long NodeId;
        public long WayId;
        public Vector2 Position;
        public Vector2 Neighbor;
        public int Layer;
        public float HalfWidth;
    }

    public struct RoadJunctionPolygon
    {
        public long NodeId;
        public int Layer;
        public Vector2 Center;
        public Vector2[] Vertices;
    }

    public static class RoadJunctionGeometry
    {
        private const float PointEpsilon = 0.001f;
        private const float MinimumArea = 0.25f;

        public static List<RoadJunctionPolygon> BuildPolygons(IList<RoadJunctionArm> arms)
        {
            var grouped = new Dictionary<JunctionKey, List<RoadJunctionArm>>();
            if (arms == null) return new List<RoadJunctionPolygon>();

            foreach (RoadJunctionArm arm in arms)
            {
                var key = new JunctionKey(arm.NodeId, arm.Layer);
                if (!grouped.TryGetValue(key, out List<RoadJunctionArm> group))
                {
                    group = new List<RoadJunctionArm>();
                    grouped.Add(key, group);
                }
                group.Add(arm);
            }

            var results = new List<RoadJunctionPolygon>();
            foreach (var item in grouped)
            {
                var wayIds = new HashSet<long>();
                var boundary = new List<Vector2>();
                foreach (RoadJunctionArm arm in item.Value)
                {
                    Vector2 direction = arm.Neighbor - arm.Position;
                    if (direction.sqrMagnitude < PointEpsilon * PointEpsilon ||
                        arm.HalfWidth <= 0f)
                        continue;

                    wayIds.Add(arm.WayId);
                    direction.Normalize();
                    Vector2 normal = new Vector2(direction.y, -direction.x);
                    boundary.Add(arm.Position + normal * arm.HalfWidth);
                    boundary.Add(arm.Position - normal * arm.HalfWidth);
                }

                if (wayIds.Count < 2) continue;

                List<Vector2> hull = ConvexHull(boundary);
                if (hull.Count < 3 || PolygonArea(hull) < MinimumArea) continue;

                results.Add(new RoadJunctionPolygon
                {
                    NodeId = item.Key.NodeId,
                    Layer = item.Key.Layer,
                    Center = item.Value[0].Position,
                    Vertices = hull.ToArray()
                });
            }

            return results;
        }

        public static float PolygonArea(IList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3) return 0f;
            float area = 0f;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[(i + 1) % polygon.Count];
                area += a.x * b.y - b.x * a.y;
            }
            return Mathf.Abs(area) * 0.5f;
        }

        private static List<Vector2> ConvexHull(List<Vector2> points)
        {
            points.Sort((a, b) =>
            {
                int x = a.x.CompareTo(b.x);
                return x != 0 ? x : a.y.CompareTo(b.y);
            });

            var unique = new List<Vector2>(points.Count);
            foreach (Vector2 point in points)
            {
                if (unique.Count == 0 ||
                    (point - unique[unique.Count - 1]).sqrMagnitude >
                    PointEpsilon * PointEpsilon)
                    unique.Add(point);
            }
            if (unique.Count < 3) return unique;

            var lower = new List<Vector2>();
            foreach (Vector2 point in unique)
            {
                while (lower.Count >= 2 &&
                       Cross(lower[lower.Count - 2], lower[lower.Count - 1], point) <= PointEpsilon)
                    lower.RemoveAt(lower.Count - 1);
                lower.Add(point);
            }

            var upper = new List<Vector2>();
            for (int i = unique.Count - 1; i >= 0; i--)
            {
                Vector2 point = unique[i];
                while (upper.Count >= 2 &&
                       Cross(upper[upper.Count - 2], upper[upper.Count - 1], point) <= PointEpsilon)
                    upper.RemoveAt(upper.Count - 1);
                upper.Add(point);
            }

            lower.RemoveAt(lower.Count - 1);
            upper.RemoveAt(upper.Count - 1);
            lower.AddRange(upper);
            return lower;
        }

        private static float Cross(Vector2 origin, Vector2 a, Vector2 b)
        {
            return (a.x - origin.x) * (b.y - origin.y) -
                   (a.y - origin.y) * (b.x - origin.x);
        }

        private struct JunctionKey : IEquatable<JunctionKey>
        {
            public readonly long NodeId;
            public readonly int Layer;

            public JunctionKey(long nodeId, int layer)
            {
                NodeId = nodeId;
                Layer = layer;
            }

            public bool Equals(JunctionKey other)
            {
                return NodeId == other.NodeId && Layer == other.Layer;
            }

            public override bool Equals(object obj)
            {
                return obj is JunctionKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked { return (NodeId.GetHashCode() * 397) ^ Layer; }
            }
        }
    }
}

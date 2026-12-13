using System.Collections.Generic;
using NUnit.Framework;
using OsmParse.RoadCore;
using UnityEngine;

public class RoadLaneAndJunctionTests
{
    [Test]
    public void TwoWayTwoLaneTagsAreNotClassifiedAsDivided()
    {
        RoadLaneInfo info = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "highway", "secondary" },
            { "lanes", "2" },
            { "oneway", "no" }
        });

        Assert.AreEqual(2, info.LaneCount);
        Assert.IsTrue(info.IsTwoLaneRoad);
        Assert.IsFalse(info.IsDivided);
    }

    [Test]
    public void MissingLaneTagsRemainUnknownInsteadOfGuessing()
    {
        RoadLaneInfo info = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "highway", "residential" }
        });

        Assert.AreEqual(0, info.LaneCount);
        Assert.IsFalse(info.HasExplicitLaneCount);
        Assert.IsFalse(info.IsTwoLaneRoad);
    }

    [Test]
    public void DirectionalLaneTagsIncludeSharedTurningLane()
    {
        RoadLaneInfo info = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "highway", "primary" },
            { "lanes:forward", "2" },
            { "lanes:backward", "1" },
            { "lanes:both_ways", "1" }
        });

        Assert.AreEqual(4, info.LaneCount);
        Assert.AreEqual(2, info.ForwardLaneCount);
        Assert.AreEqual(1, info.BackwardLaneCount);
        Assert.IsTrue(info.DirectionSplitKnown);
    }

    [Test]
    public void PartialDirectionalTagsDoNotUnderstateTwoWayRoadWidth()
    {
        RoadLaneInfo incomplete = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "oneway", "no" },
            { "lanes:forward", "2" }
        });
        RoadLaneInfo complete = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "lanes", "4" },
            { "lanes:forward", "2" }
        });

        Assert.AreEqual(0, incomplete.LaneCount);
        Assert.AreEqual(4, complete.LaneCount);
        Assert.AreEqual(2, complete.BackwardLaneCount);
        Assert.IsTrue(complete.DirectionSplitKnown);
    }

    [Test]
    public void TaggedLaneCountsDriveRoadWidthAndIncompleteTagsUseFallback()
    {
        float twoLaneWidth = RoadLaneParser.GetRoadWidthMeters(
            new Dictionary<string, string> { { "lanes", "2" } },
            7f,
            3.25f);
        float incompleteWidth = RoadLaneParser.GetRoadWidthMeters(
            new Dictionary<string, string>
            {
                { "oneway", "no" },
                { "lanes:forward", "2" }
            },
            7f,
            3.25f);

        Assert.AreEqual(6.5f, twoLaneWidth, 0.001f);
        Assert.AreEqual(7f, incompleteWidth, 0.001f);
    }

    [Test]
    public void OneWayTagDoesNotByItselfImplyDualCarriageway()
    {
        RoadLaneInfo info = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "highway", "primary" },
            { "lanes", "2" },
            { "oneway", "yes" }
        });

        Assert.AreEqual(2, info.LaneCount);
        Assert.IsTrue(info.IsOneWay);
        Assert.IsFalse(info.IsDivided);
    }

    [Test]
    public void ReverseOneWayAndExplicitWidthAreInterpreted()
    {
        RoadLaneInfo info = RoadLaneParser.Parse(new Dictionary<string, string>
        {
            { "lanes", "2" },
            { "oneway", "-1" }
        });

        Assert.IsTrue(info.IsOneWay);
        Assert.IsTrue(info.IsReverseOneWay);
        Assert.AreEqual(2, info.BackwardLaneCount);
        Assert.IsTrue(RoadLaneParser.TryReadWidth(
            new Dictionary<string, string> { { "width", "10 ft" } }, out float width));
        Assert.AreEqual(3.048f, width, 0.001f);
    }

    [Test]
    public void BridgeAndTunnelTagsInferSeparateLevelsWhenLayerIsMissing()
    {
        Assert.AreEqual(1, RoadLaneParser.ReadLayer(
            new Dictionary<string, string> { { "bridge", "viaduct" } }));
        Assert.AreEqual(-1, RoadLaneParser.ReadLayer(
            new Dictionary<string, string> { { "tunnel", "building_passage" } }));
        Assert.AreEqual(0, RoadLaneParser.ReadLayer(new Dictionary<string, string>
        {
            { "layer", "0" },
            { "bridge", "yes" }
        }));
    }

    [Test]
    public void OpposingParallelOneWayWaysAreDetectedAsDualCarriageway()
    {
        var roads = new List<RoadLaneWay>
        {
            CreateLaneWay(11, false, 0,
                new Vector2(0f, 0f), new Vector2(100f, 0f)),
            CreateLaneWay(12, false, 0,
                new Vector2(100f, 15f), new Vector2(0f, 15f))
        };

        HashSet<long> divided = DualCarriagewayDetector.FindDividedWays(roads);

        CollectionAssert.AreEquivalent(new long[] { 11, 12 }, divided);
    }

    [Test]
    public void SameDirectionWaysAreNotPairedAsDualCarriageway()
    {
        var roads = new List<RoadLaneWay>
        {
            CreateLaneWay(21, false, 0,
                new Vector2(0f, 0f), new Vector2(100f, 0f)),
            CreateLaneWay(22, false, 0,
                new Vector2(100f, 15f), new Vector2(0f, 15f))
        };
        roads[1].IsReverseOneWay = true;

        HashSet<long> divided = DualCarriagewayDetector.FindDividedWays(roads);

        Assert.IsEmpty(divided);
    }

    [Test]
    public void OpposingWaysOnDifferentLayersAreNotPaired()
    {
        var roads = new List<RoadLaneWay>
        {
            CreateLaneWay(31, false, 0,
                new Vector2(0f, 0f), new Vector2(100f, 0f)),
            CreateLaneWay(32, false, 1,
                new Vector2(100f, 15f), new Vector2(0f, 15f))
        };

        Assert.IsEmpty(DualCarriagewayDetector.FindDividedWays(roads));
    }

    [Test]
    public void TIntersectionProducesSharedJunctionPolygon()
    {
        List<RoadJunctionPolygon> polygons = RoadJunctionGeometry.BuildPolygons(
            new[]
            {
                Arm(1, 100, new Vector2(-20f, 0f), 0),
                Arm(1, 100, new Vector2(20f, 0f), 0),
                Arm(1, 101, new Vector2(0f, 20f), 0)
            });

        Assert.AreEqual(1, polygons.Count);
        Assert.Greater(RoadJunctionGeometry.PolygonArea(polygons[0].Vertices), 1f);
    }

    [Test]
    public void GradeSeparatedRoadsDoNotShareJunctionPolygon()
    {
        List<RoadJunctionPolygon> polygons = RoadJunctionGeometry.BuildPolygons(
            new[]
            {
                Arm(2, 200, new Vector2(-20f, 0f), 0),
                Arm(2, 200, new Vector2(20f, 0f), 0),
                Arm(2, 201, new Vector2(0f, -20f), 1),
                Arm(2, 201, new Vector2(0f, 20f), 1)
            });

        Assert.IsEmpty(polygons);
    }

    [Test]
    public void FourWayIntersectionProducesSingleJunctionPolygon()
    {
        List<RoadJunctionPolygon> polygons = RoadJunctionGeometry.BuildPolygons(
            new[]
            {
                Arm(3, 300, new Vector2(-20f, 0f), 0),
                Arm(3, 300, new Vector2(20f, 0f), 0),
                Arm(3, 301, new Vector2(0f, -20f), 0),
                Arm(3, 301, new Vector2(0f, 20f), 0)
            });

        Assert.AreEqual(1, polygons.Count);
        Assert.AreEqual(4, polygons[0].Vertices.Length);
    }

    private static RoadLaneWay CreateLaneWay(
        long id,
        bool reverse,
        int layer,
        Vector2 start,
        Vector2 end)
    {
        return new RoadLaneWay
        {
            Id = id,
            Highway = "primary",
            IsOneWay = true,
            IsReverseOneWay = reverse,
            Layer = layer,
            Points = new List<Vector2> { start, end }
        };
    }

    private static RoadJunctionArm Arm(long nodeId, long wayId, Vector2 neighbor, int layer)
    {
        return new RoadJunctionArm
        {
            NodeId = nodeId,
            WayId = wayId,
            Position = Vector2.zero,
            Neighbor = neighbor,
            Layer = layer,
            HalfWidth = 3f
        };
    }
}

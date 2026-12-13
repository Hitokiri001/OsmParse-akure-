using System.Collections.Generic;
using OsmParse.RoadCore;

/// <summary>
/// Resolves per-way lane tags and identifies paired, opposite-direction
/// carriageways from their geometry.
/// </summary>
public static class RoadLaneClassifier
{
    public static Dictionary<long, RoadLaneInfo> Analyze(List<ParsedWay> ways)
    {
        var result = new Dictionary<long, RoadLaneInfo>();
        if (ways == null) return result;

        var oneWayCandidates = new List<RoadLaneWay>();
        foreach (ParsedWay way in ways)
        {
            if (way == null) continue;

            RoadLaneInfo info = RoadLaneParser.Parse(way.Tags);
            result[way.Id] = info;

            if (!info.IsOneWay || way.Points == null || way.Points.Count < 2)
                continue;

            string highway = null;
            if (way.Tags != null)
                way.Tags.TryGetValue("highway", out highway);
            oneWayCandidates.Add(new RoadLaneWay
            {
                Id = way.Id,
                Highway = highway,
                IsOneWay = info.IsOneWay,
                IsReverseOneWay = info.IsReverseOneWay,
                IsExplicitlyDivided = info.IsDivided,
                Layer = RoadLaneParser.ReadLayer(way.Tags),
                Points = way.Points
            });
        }

        HashSet<long> dividedWays =
            DualCarriagewayDetector.FindDividedWays(oneWayCandidates);
        foreach (long wayId in dividedWays)
        {
            if (result.TryGetValue(wayId, out RoadLaneInfo info))
                result[wayId] = info.MarkDivided();
        }

        return result;
    }
}

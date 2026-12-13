using System;
using System.Collections.Generic;
using System.Globalization;

namespace OsmParse.RoadCore
{
    public struct RoadLaneInfo
    {
        public int LaneCount { get; private set; }
        public int ForwardLaneCount { get; private set; }
        public int BackwardLaneCount { get; private set; }
        public bool DirectionSplitKnown { get; private set; }
        public bool HasExplicitLaneCount { get; private set; }
        public bool IsOneWay { get; private set; }
        public bool IsReverseOneWay { get; private set; }
        public bool IsDivided { get; private set; }

        public bool IsTwoLaneRoad => LaneCount == 2 && !IsOneWay && !IsDivided;

        public RoadLaneInfo(
            int laneCount,
            int forwardLaneCount,
            int backwardLaneCount,
            bool directionSplitKnown,
            bool hasExplicitLaneCount,
            bool isOneWay,
            bool isReverseOneWay,
            bool isDivided)
        {
            LaneCount = laneCount;
            ForwardLaneCount = forwardLaneCount;
            BackwardLaneCount = backwardLaneCount;
            DirectionSplitKnown = directionSplitKnown;
            HasExplicitLaneCount = hasExplicitLaneCount;
            IsOneWay = isOneWay;
            IsReverseOneWay = isReverseOneWay;
            IsDivided = isDivided;
        }

        public RoadLaneInfo MarkDivided()
        {
            return new RoadLaneInfo(
                LaneCount,
                ForwardLaneCount,
                BackwardLaneCount,
                DirectionSplitKnown,
                HasExplicitLaneCount,
                IsOneWay,
                IsReverseOneWay,
                true);
        }
    }

    public static class RoadLaneParser
    {
        private const int MaxLaneCount = 32;

        public static RoadLaneInfo Parse(IDictionary<string, string> tags)
        {
            int totalLanes = ReadPositiveInt(tags, "lanes");
            int forwardLanes = ReadPositiveInt(tags, "lanes:forward");
            int backwardLanes = ReadPositiveInt(tags, "lanes:backward");
            int bothWaysLanes = ReadPositiveInt(tags, "lanes:both_ways");

            bool hasForward = forwardLanes > 0;
            bool hasBackward = backwardLanes > 0;
            bool hasTotal = totalLanes > 0;
            bool explicitOneWay = TryRead(tags, "oneway", out string oneWayValue);
            bool isOneWay = explicitOneWay
                ? IsTrue(oneWayValue) ||
                  string.Equals(oneWayValue, "-1", StringComparison.OrdinalIgnoreCase)
                : IsRoundabout(tags);
            bool isReverse = isOneWay && string.Equals(
                oneWayValue, "-1", StringComparison.OrdinalIgnoreCase);

            int laneCount;
            if (hasForward && hasBackward)
                laneCount = forwardLanes + backwardLanes + bothWaysLanes;
            else if (hasTotal)
                laneCount = totalLanes;
            else if (isOneWay)
                laneCount = forwardLanes + backwardLanes + bothWaysLanes;
            else
                laneCount = 0;

            if (laneCount > MaxLaneCount)
                laneCount = 0;

            bool splitKnown = hasForward && hasBackward;
            if (isOneWay && laneCount > 0)
            {
                if (!hasForward && !hasBackward)
                {
                    if (isReverse)
                        backwardLanes = laneCount;
                    else
                        forwardLanes = laneCount;
                }
                splitKnown = true;
            }
            else if (!isOneWay && hasTotal && bothWaysLanes <= totalLanes)
            {
                int directionalTotal = totalLanes - bothWaysLanes;
                if (hasForward && !hasBackward &&
                    directionalTotal > forwardLanes)
                {
                    backwardLanes = directionalTotal - forwardLanes;
                    splitKnown = true;
                }
                else if (hasBackward && !hasForward &&
                         directionalTotal > backwardLanes)
                {
                    forwardLanes = directionalTotal - backwardLanes;
                    splitKnown = true;
                }
            }

            bool divided = HasTrue(tags, "dual_carriageway") ||
                           HasTrue(tags, "divided") ||
                           HasValue(tags, "carriageway", "dual") ||
                           HasValue(tags, "divider", "median");

            return new RoadLaneInfo(
                laneCount,
                forwardLanes,
                backwardLanes,
                splitKnown,
                laneCount > 0,
                isOneWay,
                isReverse,
                divided);
        }

        public static int ReadLayer(IDictionary<string, string> tags)
        {
            if (TryRead(tags, "layer", out string value) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int layer))
                return Math.Max(-10, Math.Min(10, layer));

            bool bridge = IsEnabledTag(tags, "bridge");
            bool tunnel = IsEnabledTag(tags, "tunnel");
            if (bridge != tunnel) return bridge ? 1 : -1;
            return 0;
        }

        public static bool TryReadWidth(IDictionary<string, string> tags, out float widthMeters)
        {
            widthMeters = 0f;
            if (!TryRead(tags, "width", out string value)) return false;

            string number = value.Trim();
            float scale = 1f;
            if (number.EndsWith("ft", StringComparison.OrdinalIgnoreCase))
            {
                number = number.Substring(0, number.Length - 2).Trim();
                scale = 0.3048f;
            }
            else if (number.EndsWith("m", StringComparison.OrdinalIgnoreCase))
            {
                number = number.Substring(0, number.Length - 1).Trim();
            }
            else if (number.EndsWith("'", StringComparison.Ordinal))
            {
                number = number.Substring(0, number.Length - 1).Trim();
                scale = 0.3048f;
            }

            if (!float.TryParse(
                    number, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                return false;

            parsed *= scale;
            if (parsed < 0.5f || parsed > 200f) return false;

            widthMeters = parsed;
            return true;
        }

        public static float GetRoadWidthMeters(
            IDictionary<string, string> tags,
            float fallbackWidthMeters,
            float laneWidthMeters)
        {
            if (TryReadWidth(tags, out float taggedWidth))
                return taggedWidth;

            RoadLaneInfo laneInfo = Parse(tags);
            if (laneInfo.LaneCount > 0 && laneWidthMeters > 0f)
                return laneInfo.LaneCount * laneWidthMeters;

            return fallbackWidthMeters;
        }

        private static int ReadPositiveInt(IDictionary<string, string> tags, string key)
        {
            if (!TryRead(tags, key, out string value) ||
                !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ||
                count < 1 || count > MaxLaneCount)
                return 0;

            return count;
        }

        private static bool IsRoundabout(IDictionary<string, string> tags)
        {
            return HasValue(tags, "junction", "roundabout") ||
                   HasValue(tags, "junction", "circular");
        }

        private static bool HasTrue(IDictionary<string, string> tags, string key)
        {
            return TryRead(tags, key, out string value) && IsTrue(value);
        }

        private static bool IsEnabledTag(IDictionary<string, string> tags, string key)
        {
            if (!TryRead(tags, key, out string value)) return false;
            return !string.Equals(value, "no", StringComparison.OrdinalIgnoreCase) &&
                   !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) &&
                   value != "0";
        }

        private static bool IsTrue(string value)
        {
            return string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                   value == "1";
        }

        private static bool HasValue(IDictionary<string, string> tags, string key, string expected)
        {
            return TryRead(tags, key, out string value) &&
                   string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryRead(IDictionary<string, string> tags, string key, out string value)
        {
            value = null;
            if (tags == null || !tags.TryGetValue(key, out value) ||
                string.IsNullOrWhiteSpace(value))
                return false;

            value = value.Trim();
            return true;
        }
    }
}

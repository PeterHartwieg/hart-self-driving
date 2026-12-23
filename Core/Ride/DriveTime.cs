using System;
using System.Collections.Generic;
using DrivenRides.Core.Routing;

namespace DrivenRides.Core.Ride
{
    public readonly struct SkippedStretch
    {
        public readonly double From, To, Metres;

        public SkippedStretch(double from, double to, double metres)
        {
            From = from;
            To = to;
            Metres = metres;
        }
    }

    public sealed class DriveTime
    {
        public const double CellMetres = 2;

        private readonly double cell;
        private readonly double[] secondsLeft;
        private readonly IReadOnlyList<SkippedStretch> skips;

        private DriveTime(double cell, double[] secondsLeft, IReadOnlyList<SkippedStretch> skips)
        {
            this.cell = cell;
            this.secondsLeft = secondsLeft;
            this.skips = skips;
        }

        public double SecondsLeft(double along)
        {
            var at = Math.Max(0, Math.Min(secondsLeft.Length - 1, along / cell));
            var k = Math.Min(secondsLeft.Length - 2, (int)at);
            return secondsLeft[k] + (secondsLeft[k + 1] - secondsLeft[k]) * (at - k);
        }

        public double SkippedMetresLeft(double along)
        {
            var metres = 0.0;
            foreach (var skip in skips) if (along < skip.To) metres += skip.Metres;
            return metres;
        }

        public static DriveTime ForPath(IReadOnlyList<Vec3> points, Func<int, double> speedMs, double topMs, double accel, double brake,
            IReadOnlyList<SkippedStretch>? skips = null)
        {
            var along = AlongPath(points);
            var limits = new Builder(along[along.Length - 1], topMs);
            for (var k = 0; k + 1 < points.Count; k++) limits.Limit(along[k], along[k + 1], (speedMs(k) + speedMs(k + 1)) / 2);
            return limits.Build(accel, brake, skips);
        }

        public static double[] AlongPath(IReadOnlyList<Vec3> points)
        {
            if (points.Count == 0) throw new ArgumentException("A path needs at least one point.", nameof(points));
            var along = new double[points.Count];
            for (var k = 1; k < points.Count; k++) along[k] = along[k - 1] + Distance(points[k - 1], points[k]);
            return along;
        }

        public static List<SkippedStretch> Skips(IReadOnlyList<Vec3> points, Func<int, double> alongOf, Func<int, bool> skipped)
        {
            var found = new List<SkippedStretch>();
            for (var k = 0; k + 1 < points.Count; k++)
            {
                if (!skipped(k)) continue;
                var land = k + 1;
                while (land + 1 < points.Count && skipped(land)) land++;
                found.Add(new SkippedStretch(alongOf(k), alongOf(land), Distance(points[k], points[land])));
                k = land;
            }
            return found;
        }

        private static double Distance(Vec3 a, Vec3 b)
        {
            double x = (double)a.X - b.X, y = (double)a.Y - b.Y, z = (double)a.Z - b.Z;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        public sealed class Builder
        {
            private readonly double cell;
            private readonly double[] limits;

            public Builder(double lengthMetres, double topMs)
            {
                var length = Math.Max(1, lengthMetres);
                limits = new double[Math.Max(2, (int)Math.Ceiling(length / CellMetres))];
                cell = length / limits.Length;
                for (var k = 0; k < limits.Length; k++) limits[k] = Math.Max(MinMs, topMs);
            }

            private const double MinMs = 1;

            public void Limit(double from, double to, double ms)
            {
                if (to < 0) return;
                var last = Math.Min(limits.Length - 1, (int)Math.Ceiling(to / cell) - 1);
                for (var k = (int)(Math.Max(0, from) / cell); k <= last; k++) limits[k] = Math.Min(limits[k], Math.Max(MinMs, ms));
            }

            public DriveTime Build(double accel, double brake, IReadOnlyList<SkippedStretch>? skips = null)
            {
                skips ??= Array.Empty<SkippedStretch>();
                var n = limits.Length;
                var skipped = new bool[n];
                var squared = new double[n + 1];
                for (var k = 1; k < n; k++) squared[k] = Math.Pow(Math.Min(limits[k - 1], limits[k]), 2);
                foreach (var skip in skips)
                {
                    var first = Math.Max(0, (int)Math.Round(skip.From / cell));
                    var land = Math.Min(n, (int)Math.Round(skip.To / cell));
                    for (var k = first; k < land; k++) skipped[k] = true;
                    if (land > first) squared[land] = 0;
                }
                for (var k = n - 1; k >= 0; k--)
                    if (!skipped[k]) squared[k] = Math.Min(squared[k], squared[k + 1] + 2 * brake * cell);
                for (var k = 0; k < n; k++)
                    if (!skipped[k]) squared[k + 1] = Math.Min(squared[k + 1], squared[k] + 2 * accel * cell);
                var restToRest = Math.Sqrt(2 * cell * (1 / accel + 1 / brake));
                var left = new double[n + 1];
                for (var k = n - 1; k >= 0; k--)
                {
                    var speeds = Math.Sqrt(squared[k]) + Math.Sqrt(squared[k + 1]);
                    left[k] = left[k + 1] + (skipped[k] ? 0 : speeds > 0 ? 2 * cell / speeds : restToRest);
                }
                return new DriveTime(cell, left, skips);
            }
        }
    }
}

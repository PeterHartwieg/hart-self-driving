#nullable enable
using System;
using DrivenRides.Core.Drive;
using DrivenRides.Core.Ride;
using UnityEngine;

namespace DrivenRides
{
    internal sealed partial class Ride
    {
        private const float DayMinutes = 1440f;
        private readonly ArrivalEstimate arrival = new ArrivalEstimate();
        private object? clearPath;
        private DriveTime? clearTime;
        private double firstEstimate = -1;
        private double skippedMetresLeft;
        private bool arrivalFailed;

        public static (double Estimated, double Driven) LastEstimate { get; set; }

        public bool ArrivalKnown => firstEstimate >= 0 && !arrivalFailed && PanelStatus == null;
        public double PanelMinutesLeft => arrival.SecondsLeft / Math.Max(1f, rideSpeed) / 60.0;
        public double PanelArrivalMinute => NowMinutes() +
            ArrivalEstimate.GameMinutes(arrival.SecondsLeft, skippedMetresLeft, PlayerPrefSettings.GameSpeed, Options.ClockFactor);

        public static string ClockText(double minute)
        {
            var ofDay = (int)Math.Round(minute % DayMinutes);
            return TimeHelper.GetFormattedTime(ofDay / 60 % 24, ofDay % 60);
        }

        private void UpdateArrival()
        {
            if (kind == Kind.Test || arrivalFailed || outcome != Outcome.None) return;
            try
            {
                var clear = nwh != null ? nwhDrive!.ClearTime : GleyClearTime();
                var along = nwh != null ? nwhDrive!.Along : progress!.AlongMetres;
                arrival.Update(clear, Time.deltaTime, clear.SecondsLeft(along));
                skippedMetresLeft = clear.SkippedMetresLeft(along);
                if (firstEstimate < 0) firstEstimate = arrival.SecondsLeft;
            }
            catch (Exception ex)
            {
                arrivalFailed = true;
                Log.Error("Arrival estimate, off for this ride: " + ex);
            }
        }

        private DriveTime GleyClearTime()
        {
            if (clearTime != null && ReferenceEquals(clearPath, path)) return clearTime;
            var graph = GleyGraph.Graph!;
            var points = Points(path);
            var along = DriveTime.AlongPath(points);
            var top = TopSpeed / 3.6f;
            clearTime = DriveTime.ForPath(points,
                k => Math.Min(graph.SpeedMs(path[k]), (uTurnPath.Contains(k) && carLength >= LongCarMetres ? UTurnSpeed : slowPath.Contains(k) ? TurnSpeed : TopSpeed) / 3.6f),
                top, top / AccelerationSeconds, PursuitDriver.Decel, DriveTime.Skips(points, k => along[k], k => Bridges.Skips(path[k])));
            clearPath = path;
            return clearTime;
        }

        private void RecordArrival()
        {
            if (firstEstimate < 0) return;
            LastEstimate = (firstEstimate, arrival.SecondsSpent);
            Log.Trace($"Arrival estimate: {firstEstimate:0} s of driving at departure, {arrival.SecondsSpent:0} s driven, {arrival.SecondsLeft:0} s left at the end.");
        }
    }
}

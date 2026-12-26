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
        private double clockShare, sliderShare;

        private const double TestMetresPerSecond = 8;
        private const double LoggedWaitSeconds = 5;
        private float testHoldRed;
        private double testPanelMetres;
        private (double At, double Along, double Left, double Minute)? wait;

        public static (double Estimated, double Driven) LastEstimate { get; set; }
        public static (int Percent, double Share, double MinutesPerSecond) LastClock { get; set; }
        public static (double Seconds, double Metres, double LeftBefore, double LeftAfter, double ArrivalBefore, double ArrivalAfter) LongestWait { get; set; }

        public void SetTestPanel(float holdRedSeconds, double panelKm)
        {
            testHoldRed = Mathf.Max(0f, holdRedSeconds);
            testPanelMetres = Math.Max(0, panelKm * 1000);
            if (nwhDrive != null) nwhDrive.HoldRedSeconds = testHoldRed;
        }

        public double PanelMetres => testPanelMetres > 0 ? testPanelMetres : PanelLeftMetres;

        public bool ArrivalKnown => firstEstimate >= 0 && !arrivalFailed && PanelStatus == null;
        public double PanelMinutesLeft => (testPanelMetres > 0 ? testPanelMetres / TestMetresPerSecond : arrival.SecondsLeft) / Math.Max(1f, rideSpeed) / 60.0;
        public double PanelArrivalMinute => NowMinutes() +
            ArrivalEstimate.GameMinutes(arrival.SecondsLeft, skippedMetresLeft, PlayerPrefSettings.GameSpeed, clockShare);

        public double PanelSliderShare => sliderShare;
        public double PanelSeconds => unpausedSeconds;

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
                sliderShare = GameClock.RideShare();
                clockShare = GameClock.Share(sliderShare);
                if (firstEstimate < 0)
                {
                    firstEstimate = arrival.SecondsLeft;
                    LogClock("at departure");
                }
                TrackWait(along);
            }
            catch (Exception ex)
            {
                arrivalFailed = true;
                Log.Error("Arrival estimate, off for this ride: " + ex);
            }
        }

        private void TrackWait(double along)
        {
            var standing = IsWaitingStill();
            if (standing && wait == null)
            {
                wait = (arrival.SecondsSpent, along, arrival.SecondsLeft, PanelArrivalMinute);
                Log.Trace($"Arrival wait: standing at {along:0} m, {arrival.SecondsLeft:0} s left, arrival {ClockText(PanelArrivalMinute)}.");
            }
            else if (!standing && wait is var (at, from, left, minute))
            {
                wait = null;
                var seconds = arrival.SecondsSpent - at;
                if (seconds < LoggedWaitSeconds) return;
                Log.Trace($"Arrival wait: stood {seconds:0} s, moved {along - from:0.0} m, left {left:0} to {arrival.SecondsLeft:0} s, arrival {ClockText(minute)} to {ClockText(PanelArrivalMinute)}.");
                if (seconds > LongestWait.Seconds)
                    LongestWait = (seconds, along - from, left, arrival.SecondsLeft, minute, PanelArrivalMinute);
            }
        }

        private bool IsWaitingStill() => nwh != null
            ? nwhDrive!.WaitingNow
            : car.rb != null && car.rb.velocity.magnitude < 0.5f && IsWaiting();

        private void LogClock(string when)
        {
            LastClock = (Options.ClockPercent, clockShare, PlayerPrefSettings.GameSpeed);
            Log.Trace($"Arrival clock {when}: slider {Options.ClockPercent}%, clock running at {clockShare * 100:0.0}% of {PlayerPrefSettings.GameSpeed:0.##} game minutes a second.");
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
            LogClock("at the end");
            Log.Trace($"Arrival estimate: {firstEstimate:0} s of driving at departure, {arrival.SecondsSpent:0} s driven, {arrival.SecondsLeft:0} s left at the end.");
        }
    }
}

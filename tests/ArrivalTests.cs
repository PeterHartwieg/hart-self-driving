using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DrivenRides.Core.Drive;
using DrivenRides.Core.Ride;
using DrivenRides.Core.Routing;
using DrivenRides.Core.Testing;
using Xunit;
using Xunit.Abstractions;

namespace DrivenRides.Core.Tests;

public sealed class ArrivalTests
{
    private readonly ITestOutputHelper output;
    public ArrivalTests(ITestOutputHelper output) => this.output = output;

    private static DriveTime Straight(double length, double top, IReadOnlyList<SkippedStretch>? skips = null) =>
        new DriveTime.Builder(length, top).Build(2, 4, skips);

    [Fact]
    public void StraightRoadMatchesTheTrapezoid()
    {
        var expected = 5 + 2.5 + (1000 - 25 - 12.5) / 10;
        Assert.InRange(Straight(1000, 10).SecondsLeft(0), expected - 0.5, expected + 0.5);
    }

    [Fact]
    public void ShortRoadNeverReachesTopSpeed()
    {
        var peak = Math.Sqrt(2 * 24 / (1 / 2.0 + 1 / 4.0));
        Assert.InRange(Straight(24, 50).SecondsLeft(0), 0.97 * peak * 0.75, 1.1 * peak * 0.75);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    [InlineData(3)]
    [InlineData(4)]
    public void TinyRoadsStayFinite(double length)
    {
        var time = Straight(length, 10, new[] { new SkippedStretch(0, length / 2, 5) });
        Assert.InRange(time.SecondsLeft(0), 0, 5);
        Assert.Equal(0, time.SecondsLeft(100));
    }

    [Fact]
    public void ASlowStretchCostsTimeAndTimeLeftOnlyFalls()
    {
        var limits = new DriveTime.Builder(500, 15);
        limits.Limit(200, 300, 5);
        var slowed = limits.Build(3, 3);
        Assert.InRange(slowed.SecondsLeft(0) - Straight(500, 15).SecondsLeft(0), 10, 20);
        for (var along = 0; along < 500; along++) Assert.True(slowed.SecondsLeft(along + 1) < slowed.SecondsLeft(along));
        Assert.Equal(0, slowed.SecondsLeft(500));
    }

    [Fact]
    public void ABridgeSkipCostsNoDrivingButKeepsItsMetresUntilPassed()
    {
        var time = Straight(3000, 10, new[] { new SkippedStretch(500, 2500, 1900) });
        var driven = Straight(500, 10).SecondsLeft(0) + Straight(500, 10).SecondsLeft(0);
        Assert.InRange(time.SecondsLeft(0), driven - 4, driven + 1);
        Assert.Equal(time.SecondsLeft(600), time.SecondsLeft(2400), 6);
        Assert.Equal(1900, time.SkippedMetresLeft(0));
        Assert.Equal(0, time.SkippedMetresLeft(2500));
    }

    [Fact]
    public void SkipsRunFromTheTriggerToTheLanding()
    {
        var points = Enumerable.Range(0, 7).Select(k => new Vec3(k * 100, 0, 0)).ToList();
        var along = DriveTime.AlongPath(points);
        var skipped = new HashSet<int> { 1, 2, 3, 5 };
        var found = DriveTime.Skips(points, k => along[k], skipped.Contains);
        Assert.Equal(new[] { (100.0, 400.0, 300.0), (500.0, 600.0, 100.0) }, found.Select(s => (s.From, s.To, s.Metres)));
        Assert.Empty(DriveTime.Skips(points, k => along[k], _ => false));
    }

    [Fact]
    public void PathTimeUsesTheLaneSpeeds()
    {
        var points = Enumerable.Range(0, 11).Select(k => new Vec3(0, 0, k * 100)).ToList();
        var quick = DriveTime.ForPath(points, _ => 15, 20, 3, 3).SecondsLeft(0);
        var slow = DriveTime.ForPath(points, _ => 7.5, 20, 3, 3).SecondsLeft(0);
        Assert.InRange(quick, 1000 / 15.0, 1000 / 15.0 + 7);
        Assert.InRange(slow, 1000 / 7.5, 1000 / 7.5 + 4);
        Assert.InRange(DriveTime.ForPath(points, _ => 50, 10, 3, 3).SecondsLeft(0), 100, 105);
    }

    [Fact]
    public void ClearTimeMatchesTheDriverOnRecordedRoutes()
    {
        var folder = TrafficScenarioJson.Folder();
        Assert.NotNull(folder);
        var compared = 0;
        foreach (var file in Directory.GetFiles(folder!, "*.json", SearchOption.AllDirectories))
        {
            var scenario = TrafficScenarioJson.Load(File.ReadAllText(file));
            var ride = scenario.Ride;
            if (ride.Line.Count < 2) continue;
            var line = ride.BuildLine(scenario.BuildGraph(), out _);
            if (line.Line.Length < 150) continue;
            var driver = ride.BuildDriver(line);
            var clear = driver.ClearTime();
            var car = ride.BuildCar();
            var from = driver.Step(car.Input(TrafficSim.Dt)).Along;
            car.Speed = 0;
            var seconds = 0.0;
            while (driver.Along + driver.FrontAhead < driver.Length - 3f && seconds < 1200)
            {
                car.Step(driver.Step(car.Input(TrafficSim.Dt)), TrafficSim.Dt);
                seconds += TrafficSim.Dt;
            }
            var predicted = clear.SecondsLeft(from) - clear.SecondsLeft(driver.Along);
            if (driver.Along - from < 100) continue;
            compared++;
            output.WriteLine($"{Path.GetFileName(file)}: {driver.Along - from:0} m, driven {seconds:0.0} s, predicted {predicted:0.0} s");
            Assert.InRange(predicted / seconds, 0.85, 1.15);
        }
        Assert.True(compared >= 10, $"only {compared} routes compared");
    }

    [Fact]
    public void EstimateStartsAtTheTypicalPaceAndLearnsTheRide()
    {
        var plan = new object();
        var clearRide = new ArrivalEstimate();
        var jammed = new ArrivalEstimate();
        for (var t = 0; t <= 200; t++) clearRide.Update(plan, t == 0 ? 0 : 1, 300 - t);
        for (var t = 0; t <= 200; t++) jammed.Update(plan, t == 0 ? 0 : 3, 300 - t);
        var fresh = new ArrivalEstimate();
        fresh.Update(plan, 0, 300);
        Assert.Equal(300 * ArrivalEstimate.TypicalPace, fresh.SecondsLeft, 6);
        Assert.InRange(clearRide.SecondsLeft, 100, 150);
        Assert.InRange(jammed.SecondsLeft, 240, 300);
        Assert.Equal(200, clearRide.SecondsSpent, 6);
    }

    [Fact]
    public void StandingRaisesTheEstimateAndAPauseDoesNot()
    {
        var plan = new object();
        var estimate = new ArrivalEstimate();
        estimate.Update(plan, 0, 100);
        var before = estimate.SecondsLeft;
        estimate.Update(plan, 0, 100);
        Assert.Equal(before, estimate.SecondsLeft);
        estimate.Update(plan, 30, 100);
        Assert.InRange(estimate.SecondsLeft, before + 10, before + 60);
        for (var k = 0; k < 100; k++) estimate.Update(plan, 30, 100);
        Assert.Equal(100 * ArrivalEstimate.MaxPace, estimate.SecondsLeft, 6);
    }

    [Fact]
    public void AReplanChangesTheRouteWithoutCountingItAsDriven()
    {
        var estimate = new ArrivalEstimate();
        estimate.Update("first", 0, 200);
        var pace = estimate.Pace;
        estimate.Update("shorter", 0, 50);
        Assert.Equal(pace, estimate.Pace, 6);
        Assert.Equal(50 * pace, estimate.SecondsLeft, 6);
        estimate.Update("longer", 0, 400);
        Assert.Equal(400 * pace, estimate.SecondsLeft, 6);
    }

    [Fact]
    public void ArrivalReachesZeroAndRejectsNonsense()
    {
        var estimate = new ArrivalEstimate();
        Assert.Equal(0, estimate.SecondsLeft);
        estimate.Update(this, 0, 10);
        estimate.Update(this, 12, 0);
        Assert.Equal(0, estimate.SecondsLeft);
        Assert.Throws<ArgumentOutOfRangeException>(() => estimate.Update(this, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => estimate.Update(this, 0, double.NaN));
    }

    [Theory]
    [InlineData(120, 0, 1, 0.33, 39.6)]
    [InlineData(120, 0, 1, 0, 0)]
    [InlineData(120, 1000, 1, 0, 40)]
    [InlineData(60, 1000, 0.5, 1, 50)]
    public void GameMinutesFollowTheClockSliderAndTheBridgeCharge(double seconds, double skipped, double perSecond, double clock, double expected) =>
        Assert.Equal(expected, ArrivalEstimate.GameMinutes(seconds, skipped, perSecond, clock), 6);

    [Fact]
    public void ShownNumbersDontFlicker()
    {
        var minutes = new SteadyNumber(1, 0.7);
        Assert.Equal(3, minutes.Show(2.6));
        Assert.Equal(3, minutes.Show(2.4));
        Assert.Equal(3, minutes.Show(3.6));
        Assert.Equal(2, minutes.Show(2.2));
        Assert.Equal(0, minutes.Show(0.4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SteadyNumber(5, 1));
    }

    private static List<(double Seconds, double Arrival)> Ride(string name, double clockShare)
    {
        var file = Path.Combine(TrafficScenarioJson.Folder()!, "..", "arrival-traces", name + ".csv");
        var rows = File.ReadAllLines(file).Skip(1).Select(line => line.Split(',').Select(cell => double.Parse(cell, CultureInfo.InvariantCulture)).ToArray()).ToList();
        var estimate = new ArrivalEstimate();
        var frames = new List<(double, double)>();
        var seconds = 0.0;
        for (var k = 0; k + 1 < rows.Count; k++)
            for (; seconds < rows[k + 1][0]; seconds += Frame)
            {
                var part = (seconds - rows[k][0]) / (rows[k + 1][0] - rows[k][0]);
                estimate.Update(rows, frames.Count == 0 ? 0 : Frame, rows[k][2] + (rows[k + 1][2] - rows[k][2]) * part);
                frames.Add((seconds, 480 + seconds * clockShare + ArrivalEstimate.GameMinutes(estimate.SecondsLeft, 0, 1, clockShare)));
            }
        return frames;
    }

    private const double Frame = 0.05;

    private static int Flips(IEnumerable<(double Seconds, double Shown)> texts, double within)
    {
        var changes = new List<(double Seconds, double Shown)>();
        foreach (var text in texts) if (changes.Count == 0 || changes[^1].Shown != text.Shown) changes.Add(text);
        var flips = 0;
        for (var k = 2; k < changes.Count; k++)
            if (changes[k].Shown == changes[k - 2].Shown && changes[k].Seconds - changes[k - 1].Seconds <= within) flips++;
        return flips;
    }

    [Theory]
    [InlineData("two-reds-near-the-end", 1)]
    [InlineData("eleven-waits", 1)]
    [InlineData("three-late-reds", 1)]
    [InlineData("two-reds-near-the-end", 1 / 3.0)]
    [InlineData("eleven-waits", 1 / 3.0)]
    [InlineData("three-late-reds", 1 / 3.0)]
    public void ARecordedRideNeverFlicksBackWithinTenSeconds(string name, double clockShare)
    {
        var ride = Ride(name, clockShare);
        var before = new SteadyNumber(5, 3);
        Assert.True(Flips(ride.Select(f => (f.Seconds, before.Show(f.Arrival))), 10) > 0, "the old rounding no longer flickers on this ride");
        var arrival = new SteadyArrival();
        var shown = ride.Select(f => (f.Seconds, Shown: arrival.Show(f.Arrival, clockShare, f.Seconds))).ToList();
        Assert.Equal(0, Flips(shown, 10));
        var off = shown.Zip(ride, (text, f) => Math.Abs(text.Shown - f.Arrival)).ToList();
        output.WriteLine($"{name} at {clockShare:0.00}: off by {off.Average():0.0} on average, {off.Max():0.0} at most");
        Assert.InRange(off.Average(), 0, 8);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(20)]
    public void AnOscillatingEstimateDoesNotFlicker(double swing)
    {
        foreach (var period in new[] { 1.0, 3, 6, 10, 16 })
        {
            var arrival = new SteadyArrival();
            var shown = Enumerable.Range(0, 6000).Select(k => k * Frame)
                .Select(t => (t, arrival.Show(860 + swing * Math.Sin(2 * Math.PI * t / period), 1, t)));
            Assert.Equal(0, Flips(shown, 10));
        }
    }

    [Fact]
    public void ALongRedMovesTheArrivalLaterAndNeverBack()
    {
        var arrival = new SteadyArrival();
        for (var t = 0.0; t < 20; t += Frame) arrival.Show(900 - t, 1, t);
        var last = 0.0;
        for (var t = 20.0; t < 80; t += Frame)
        {
            var estimate = 880 + 1.5 * (t - 20);
            var shown = arrival.Show(estimate, 1, t);
            Assert.True(shown >= last);
            if (t > 20 + SteadyArrival.TurnSeconds) Assert.InRange(shown, estimate - 5.1, estimate + 5.1);
            last = shown;
        }
        Assert.InRange(last, 960, 975);
    }

    [Fact]
    public void ASliderDragShowsAtOnceEvenBackAndForth()
    {
        var arrival = new SteadyArrival();
        Assert.Equal(550, arrival.Show(550, 0.33, 7));
        Assert.Equal(775, arrival.Show(775, 1, 7));
        Assert.Equal(545, arrival.Show(545, 0.31, 7));
        Assert.Equal(445, arrival.Show(445, 0, 7));
        Assert.Equal(775, arrival.Show(775, 1, 7));
        Assert.Equal(775, arrival.Show(771, 1, 9));
    }
}

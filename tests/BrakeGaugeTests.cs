using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DrivenRides.Core.Drive;
using DrivenRides.Core.Ride;
using DrivenRides.Core.Routing;
using Xunit;
using Xunit.Abstractions;

namespace DrivenRides.Core.Tests;

public sealed class BrakeGaugeTests
{
    private const float Dt = 0.02f;
    private const float FrontAhead = 5f;
    private readonly ITestOutputHelper output;
    public BrakeGaugeTests(ITestOutputHelper output) => this.output = output;

    private sealed record Pedals(float PerInput, float Drag, float Lag);

    private static readonly Pedals DashCar = new(8.2f, 0.6f, 0.18f);
    private static readonly Pedals WeakCar = new(7.5f, 0.5f, 0.18f);
    private static readonly Pedals WeakestCar = new(5f, 0.4f, 0.18f);

    [Theory]
    [InlineData("mersaididash", 7f, 10f, 6.2f)]
    [InlineData("umcdesert", 8f, 11f, 6.2f)]
    [InlineData("honzamimic", 10f, 14f, 6.3f)]
    [InlineData("limo", 12f, 20f, 6.3f)]
    public void ReadsTheBrakesOfARecordedCar(string car, float least, float most, float firstDownshift)
    {
        var file = Directory.GetFiles(Path.Combine(TrafficScenarioJson.Folder()!, "..", "brake-traces"), car + "-*.csv").Single();
        var gauge = new BrakeGauge();
        foreach (var row in File.ReadLines(file).Skip(1).Select(l => l.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray()))
        {
            if (row[0] >= firstDownshift) break;
            gauge.Step(row[1], Dt);
            gauge.Applied(row[2], row[3], row[4]);
        }
        output.WriteLine($"{car}: {gauge.PerInput:0.0} m/s² per unit after {gauge.LearnedSeconds:0.0} s");
        Assert.True(gauge.Learned);
        Assert.InRange(gauge.PerInput, least, most);
    }

    [Theory]
    [InlineData(9f, 4.9f)]
    [InlineData(13.9f, 4f)]
    [InlineData(13.9f, 4.9f)]
    public void AWeakBrakedCarStopsAtTheLineOnItsFirstStop(float speed, float need)
    {
        var before = Over(WeakCar, speed, need, null);
        var after = Over(WeakCar, speed, need, new BrakeGauge());
        output.WriteLine($"{speed} m/s, {need} m/s² needed: past the stop by {before:0.00} m before, {after:0.00} m now");
        Assert.True(before > 0.4f);
        Assert.InRange(after, -0.5f, 0.3f);
    }

    [Theory]
    [InlineData(4f)]
    [InlineData(4.9f)]
    public void TheDashStopsAtTheLine(float need)
    {
        var before = Over(DashCar, 13.9f, need, null);
        var after = Over(DashCar, 13.9f, need, new BrakeGauge());
        output.WriteLine($"{need} m/s² needed: past the stop by {before:0.00} m before, {after:0.00} m now");
        Assert.True(before > 0.2f);
        Assert.InRange(after, -0.3f, 0.15f);
    }

    [Theory]
    [InlineData(6f)]
    [InlineData(9f)]
    [InlineData(13.9f)]
    public void AVeryWeakBrakedCarStopsAtTheLineOnceItsBrakesAreKnown(float speed)
    {
        var known = new BrakeGauge(WeakestCar.PerInput);
        var before = Over(WeakestCar, speed, 3f, null);
        var after = Over(WeakestCar, speed, 3f, known);
        output.WriteLine($"{speed} m/s: past the stop by {before:0.00} m before, {after:0.00} m now");
        Assert.True(before > JunctionRules.ShortOfLine);
        Assert.InRange(after, -0.5f, 0.3f);
    }

    [Theory]
    [InlineData(12f, 0.6f, 0.1f)]
    [InlineData(16f, 0.7f, 0.08f)]
    [InlineData(35f, 1.5f, 0.06f)]
    public void AStrongBrakedCarStopsAsBefore(float perInput, float drag, float lag)
    {
        foreach (var speed in new[] { 6f, 9f, 13.9f })
            foreach (var need in new[] { 2f, 3f, 4.9f })
            {
                var car = new Pedals(perInput, drag, lag);
                var before = Over(car, speed, need, null);
                var after = Over(car, speed, need, new BrakeGauge());
                output.WriteLine($"{perInput}, {speed} m/s, {need} m/s²: {before:0.00} m before, {after:0.00} m now");
                Assert.InRange(after - before, -0.05f, 0.05f);
            }
    }

    [Fact]
    public void AWeakBrakedCarSlowsForABendLikeTheOthers()
    {
        var nominal = SpeedAtSlowStretch(new Pedals(BrakeGauge.Nominal, 0.6f, 0.1f), null);
        var before = SpeedAtSlowStretch(WeakCar, null);
        var after = SpeedAtSlowStretch(WeakCar, new BrakeGauge());
        output.WriteLine($"into a 5 m/s stretch: {before:0.00} m/s before, {after:0.00} now, {nominal:0.00} with ordinary brakes");
        Assert.True(before > after + 0.3f);
        Assert.InRange(after - nominal, -0.4f, 0.4f);
    }

    [Fact]
    public void ThrottleHandbrakeCrawlingAndKnocksTeachNothing()
    {
        var gauge = new BrakeGauge();
        void Feed(float from, float decel, float throttle, float brake, float handbrake)
        {
            gauge.Pause();
            for (var k = 0; k < 30; k++)
            {
                gauge.Step(from - decel * k * Dt, Dt);
                gauge.Applied(throttle, brake, handbrake);
            }
        }
        Feed(12f, 1f, 0.3f, 0.3f, 0f);
        Feed(12f, 1f, 0f, 0.3f, 1f);
        Feed(1.4f, 1f, 0f, 0.3f, 0f);
        Feed(20f, 25f, 0f, 0.3f, 0f);
        Feed(12f, 1f, 0f, 0f, 0f);
        Assert.Equal(0f, gauge.LearnedSeconds);
        Assert.Equal(BrakeGauge.Nominal, gauge.PerInput);
        Feed(12f, 2f, 0f, 0.2f, 0f);
        Assert.True(gauge.PerInput < BrakeGauge.Nominal);
    }

    [Fact]
    public void AStoppedDriveTeachesNothingAcrossTheBreak()
    {
        var gauge = new BrakeGauge();
        gauge.Step(12f, Dt);
        gauge.Applied(0f, 0.5f, 0f);
        gauge.Pause();
        gauge.Step(3f, Dt);
        Assert.Equal(0f, gauge.LearnedSeconds);
        Assert.Equal(BrakeGauge.Nominal, gauge.PerInput);
    }

    [Fact]
    public void TheNextRideInTheSameCarStartsWithItsBrakesKnown()
    {
        var memory = new BrakeMemory();
        var first = memory.For("weak");
        memory.Keep("weak", first);
        Assert.Equal(BrakeGauge.Nominal, memory.For("weak").PerInput);
        Over(WeakCar, 13.9f, 3f, first);
        memory.Keep("weak", first);
        Assert.InRange(memory.For("weak").PerInput, 6f, 9f);
        Assert.False(memory.For("weak").Learned);
        Assert.Equal(BrakeGauge.Nominal, memory.For("other").PerInput);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void ACarWithoutATypeNameIsMeasuredButNotRemembered(string? car)
    {
        var memory = new BrakeMemory();
        var gauge = memory.For(car);
        Over(WeakCar, 13.9f, 3f, gauge);
        Assert.True(gauge.Learned);
        memory.Keep(car, gauge);
        memory.Keep("weak", null);
        Assert.Equal(BrakeGauge.Nominal, memory.For(car).PerInput);
        Assert.Equal(BrakeGauge.Nominal, memory.For("weak").PerInput);
    }

    [Fact]
    public void ACopiedDriverLeavesTheGaugeAlone()
    {
        var gauge = new BrakeGauge();
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, 13.9f) { Brakes = gauge };
        Assert.Null(driver.Copy().Brakes);
    }

    private static DriveLine Straight() =>
        DriveLine.Build(Enumerable.Range(0, 101).Select(k => new Vec3(0, 0, k * 5f)).ToList(), Array.Empty<(int, Polyline)>());

    private static float Over(Pedals car, float start, float need, BrakeGauge? gauge)
    {
        var stop = FrontAhead + start * start / (2 * need);
        var rear = 0f;
        Drive(car, start, gauge, stop, null, (z, v) => { rear = z; return v < 0.05f; });
        return rear + FrontAhead - stop;
    }

    private static float SpeedAtSlowStretch(Pedals car, BrakeGauge? gauge)
    {
        var at = float.NaN;
        Drive(car, 13.9f, gauge, null, 60f, (z, v) => { at = v; return z >= 60f; });
        return at;
    }

    private static void Drive(Pedals car, float speed, BrakeGauge? gauge, float? stop, float? slowFrom, Func<float, float, bool> done)
    {
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, 13.9f) { Brakes = gauge };
        if (slowFrom is float from) driver.Slow(from, from + 20f, 5f);
        float z = 0f, throttle = 0f, brake = 0f;
        for (var step = 0; step < 3000; step++)
        {
            var o = driver.Step(new DriveInput { RearZ = z, SpeedMs = speed, Dt = Dt, StopAlong = stop });
            throttle += (o.Throttle - throttle) * Dt / 0.1f;
            brake += (Math.Max(o.Brake, o.Handbrake) - brake) * Dt / car.Lag;
            speed = Math.Max(0f, speed + (throttle * 3f - Math.Min(9.5f, brake * car.PerInput) - car.Drag) * Dt);
            z += speed * Dt;
            if (done(z, speed)) return;
        }
        Assert.Fail("the drive did not finish");
    }
}

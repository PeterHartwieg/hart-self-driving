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

public sealed class BrakePumpingTests
{
    private const float Dt = 0.02f;
    private const float FrontAhead = 5f;
    private readonly ITestOutputHelper output;
    public BrakePumpingTests(ITestOutputHelper output) => this.output = output;

    private sealed record Geared(float First, float Second, float Upper);
    private sealed record Stop(float Over, int Represses, int Throttled, float Rise, int LateThrottle);

    private static readonly Geared Dash = new(4.8f, 7f, 7.8f);
    private static readonly Geared Desert = new(4.8f, 7.4f, 8.1f);
    private static readonly Geared Vord = new(12f, 17f, 17f);

    private static Geared Named(string car) => car == "dash" ? Dash : car == "desert" ? Desert : Vord;

    [Theory]
    [InlineData("dash", 10.5f, 3f)]
    [InlineData("dash", 13.9f, 2.5f)]
    [InlineData("dash", 13.9f, 3.5f)]
    [InlineData("dash", 6f, 3f)]
    [InlineData("desert", 10.5f, 3f)]
    [InlineData("desert", 13.9f, 3f)]
    public void AWeakBrakedVanStopsWithoutPumping(string car, float speed, float need)
    {
        var memory = new BrakeMemory();
        for (var ride = 1; ride <= 8; ride++)
        {
            var gauge = memory.For(car);
            var stop = Drive(Named(car), speed, need, gauge);
            memory.Keep(car, gauge);
            output.WriteLine($"{car} {speed} m/s, ride {ride}: {stop}, {gauge.PerInput:0.0} per unit");
            Assert.Equal(0, stop.Represses);
            Assert.Equal(0, stop.Throttled);
            Assert.InRange(stop.Rise, 0f, 0.02f);
            Assert.Equal(0, stop.LateThrottle);
            Assert.InRange(stop.Over, -0.4f, 0.1f);
            Assert.InRange(gauge.PerInput, 6.5f, 10f);
        }
    }

    [Theory]
    [InlineData(6.5f)]
    [InlineData(7.5f)]
    [InlineData(9f)]
    [InlineData(10f)]
    public void AReadingThatIsSomewhatOffStillDoesNotPump(float believed)
    {
        foreach (var speed in new[] { 6f, 10.5f, 13.9f })
        {
            var stop = Drive(Dash, speed, 3f, new BrakeGauge(believed, BrakeGauge.SteadiestSeconds));
            output.WriteLine($"believed {believed}, {speed} m/s: {stop}");
            Assert.Equal(0, stop.Represses);
            Assert.InRange(stop.Rise, 0f, 0.02f);
            Assert.Equal(0, stop.LateThrottle);
            Assert.InRange(stop.Over, -0.4f, 0.23f);
        }
    }

    [Theory]
    [InlineData(6f)]
    [InlineData(10.5f)]
    [InlineData(13.9f)]
    public void AStrongBrakedCarKeepsItsPedalsInEveryGear(float speed)
    {
        var before = new List<(float, float, float)>();
        var after = new List<(float, float, float)>();
        var gauge = new BrakeGauge();
        Drive(Vord, speed, 3f, null, before);
        Drive(Vord, speed, 3f, gauge, after);
        Assert.Equal(before, after);
        Assert.True(gauge.PerInput >= BrakeGauge.Nominal);
        Assert.Equal(BrakeGauge.Nominal, gauge.Working(1));
    }

    [Theory]
    [InlineData("mersaididash-20261225-213930-0001", 7.8f, 6.5f, 10f)]
    [InlineData("mersaididash-20261225-225404-0001", 7.8f, 6.5f, 10f)]
    [InlineData("mersaididash-20261225-225746-0001", 7.8f, 6.5f, 10f)]
    [InlineData("umcdesert-20261225-230451-0003", 8f, 6.5f, 10f)]
    [InlineData("vordtiaravic-20261226-013250-0001", 12f, 12f, 20f)]
    [InlineData("limo-20261225-230359-0001", 12f, 12f, 22f)]
    public void ARigRunReadOverAndOverStaysInRange(string file, float start, float least, float most)
    {
        var gauge = new BrakeGauge(start, start < BrakeGauge.Nominal ? 1f : 0f);
        for (var ride = 1; ride <= 12; ride++)
        {
            Read(gauge, file, () => Assert.InRange(gauge.PerInput, least, most));
            output.WriteLine($"ride {ride}: {gauge.PerInput:0.00} after {gauge.LearnedSeconds:0.00} s");
        }
    }

    [Fact]
    public void OneRigRunTeachesTheDashItsBrakes()
    {
        var gauge = new BrakeGauge();
        Read(gauge, "mersaididash-20261225-213930-0001", () => { });
        Assert.True(gauge.Learned);
        Assert.InRange(gauge.PerInput, 7f, 9f);
    }

    [Fact]
    public void FirstGearTeachesNothing()
    {
        var gauge = new BrakeGauge();
        Feed(gauge, 4.8f, 1, 2f);
        Assert.Equal(0f, gauge.LearnedSeconds);
        Assert.Equal(BrakeGauge.Nominal, gauge.PerInput);
        Feed(gauge, 7.8f, 3, 2f);
        Assert.InRange(gauge.PerInput, 7.5f, 8.1f);
        var learned = gauge.PerInput;
        Feed(gauge, 4.8f, 1, 2f);
        Assert.Equal(learned, gauge.PerInput);
    }

    [Fact]
    public void AGearChangeStartsTheMeasurementAfresh()
    {
        var gauge = new BrakeGauge(7.8f, BrakeGauge.SteadiestSeconds);
        for (var k = 0; k < 200; k++)
        {
            gauge.Step(12f - k * 0.04f, Dt, 2 + k / 10 % 2);
            gauge.Applied(0f, 0.2f, 0f);
        }
        Assert.Equal(0f, gauge.LearnedSeconds);
        Assert.Equal(7.8f, gauge.PerInput);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(5f)]
    public void TheReadingMovesUpAsFastAsDown(float evidence)
    {
        var down = new BrakeGauge(9f, evidence);
        var up = new BrakeGauge(7f, evidence);
        Feed(down, 8f, 3, 1f);
        Feed(up, 8f, 3, 1f);
        output.WriteLine($"after 1 s with {evidence} s of evidence: {down.PerInput:0.00} from above, {up.PerInput:0.00} from below");
        Assert.True(down.PerInput < 8.95f);
        Assert.Equal(down.PerInput - 8f, 8f - up.PerInput, 0.05f);
    }

    [Fact]
    public void BriefEngineBrakingHardlyMovesAKnownReading()
    {
        var gauge = new BrakeGauge(7.8f, BrakeGauge.SteadiestSeconds);
        Feed(gauge, 16f, 3, 0.5f);
        Assert.InRange(gauge.PerInput, 7.8f, 8.7f);
        Feed(gauge, 7.8f, 3, 3f);
        Assert.InRange(gauge.PerInput, 7.7f, 8.3f);
    }

    [Fact]
    public void AReleasedStopLetsTheVanDriveOnAtOnce()
    {
        var gauge = new BrakeGauge(7.8f, BrakeGauge.SteadiestSeconds);
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, 13.9f) { Brakes = gauge };
        var braking = driver.Step(new DriveInput { SpeedMs = 10f, Dt = Dt, StopAlong = FrontAhead + 15f, Gear = 3 });
        var eased = driver.Step(new DriveInput { SpeedMs = 8.6f, Dt = Dt, StopAlong = FrontAhead + 15f, Gear = 3 });
        var green = driver.Step(new DriveInput { SpeedMs = 8.6f, Dt = Dt, Gear = 3 });
        Assert.True(braking.Brake > 0f);
        Assert.True(eased.Brake > 0f);
        Assert.Equal(0f, eased.Throttle);
        Assert.Equal(0f, green.Brake);
        Assert.True(green.Throttle > 0f);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("yield")]
    [InlineData("gap")]
    public void AVanThatStandsJustShortWaitsThereAndPullsAwayWithoutAPulse(string kind)
    {
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, 13.9f) { Brakes = new BrakeGauge(7.8f, BrakeGauge.SteadiestSeconds), Integral = 0.5f };
        DriveInput At(float speed, float room) => new()
        {
            SpeedMs = speed, Dt = Dt, Gear = 1,
            StopAlong = kind == "stop" ? FrontAhead + room : null,
            YieldAlong = kind == "yield" ? FrontAhead + room : null,
            GapAhead = kind == "gap" ? PursuitDriver.StopGap + room : null,
        };
        Assert.True(driver.Step(At(3.5f, 1.9f)).Brake > 0f);
        foreach (var speed in new[] { 1f, 0.6f, 0.4f })
        {
            var slow = driver.Step(At(speed, 0.27f));
            Assert.Equal(0f, slow.Throttle);
            Assert.Equal(0f, driver.Integral);
        }
        for (var k = 0; k < 500; k++)
        {
            var standing = driver.Step(At(0f, 0.27f));
            Assert.Equal((0f, 0f, 1f), (standing.Throttle, standing.Brake, standing.Handbrake));
        }
        var go = driver.Step(new DriveInput { SpeedMs = 0f, Dt = Dt, Gear = 1 });
        Assert.Equal((0f, 0f), (go.Brake, go.Handbrake));
        Assert.True(go.Throttle > 0f);
        Assert.InRange(driver.Integral, 0f, 0.03f);
    }

    [Fact]
    public void AStopThatEndsFarFromTheLineReleasesNoStoredThrottle()
    {
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, 13.9f) { Brakes = new BrakeGauge(7.8f, BrakeGauge.SteadiestSeconds), Integral = 0.5f };
        Assert.True(driver.Step(new DriveInput { SpeedMs = 10f, Dt = Dt, StopAlong = FrontAhead + 15f, Gear = 3 }).Brake > 0f);
        for (var k = 0; k < 100; k++) driver.Step(new DriveInput { SpeedMs = 7f, Dt = Dt, StopAlong = FrontAhead + 15f, Gear = 2 });
        var speed = 13.5f;
        var green = driver.Step(new DriveInput { SpeedMs = speed, Dt = Dt, Gear = 3 });
        Assert.InRange(green.Throttle, 0.05f, 0.25f * (13.9f - speed) + 0.06f);
    }

    [Theory]
    [InlineData("dash")]
    [InlineData("desert")]
    public void AWeakBrakedVanFollowsStopAndGoTrafficWithoutPumping(string car)
    {
        var unmeasured = Follow(Named(car), null);
        var measured = Follow(Named(car), new BrakeGauge());
        output.WriteLine($"{car}: {unmeasured.Represses} re-presses in 5 minutes without the measurement, {measured.Represses} with it; closest gap {unmeasured.Closest:0.00} m and {measured.Closest:0.00} m");
        Assert.True(measured.Represses <= unmeasured.Represses);
        Assert.True(measured.Closest > 1.5f);
    }

    private static (int Represses, float Closest) Follow(Geared named, BrakeGauge? gauge)
    {
        var line = DriveLine.Build(Enumerable.Range(0, 1001).Select(k => new Vec3(0, 0, k * 5f)).ToList(), Array.Empty<(int, Polyline)>());
        var driver = new PursuitDriver(line, 2.9f, FrontAhead, 13.9f) { Brakes = gauge };
        var car = new Car(named, 0f);
        var presses = new Presses();
        float leader = FrontAhead + 10f, leaderMs = 0f, closest = 10f;
        for (var step = 0; step < 15000; step++)
        {
            var phase = step * Dt % 30f;
            leaderMs = phase < 12f ? Math.Min(11f, leaderMs + 1.8f * Dt) : phase < 18f ? Math.Max(5f, leaderMs - 2f * Dt) : Math.Max(0f, leaderMs - 3f * Dt);
            leader += leaderMs * Dt;
            var gap = leader - (car.Z + FrontAhead);
            closest = Math.Min(closest, gap);
            var o = driver.Step(new DriveInput { RearZ = car.Z, SpeedMs = car.Speed, Dt = Dt, GapAhead = gap, GapSpeed = leaderMs, Gear = car.Gear });
            presses.Count(o, car.Speed, step * Dt);
            car.Move(o);
        }
        return (presses.Again, closest);
    }

    private static void Feed(BrakeGauge gauge, float perInput, int gear, float seconds)
    {
        const float pedal = 0.2f;
        float speed = 20f, felt = 0f;
        gauge.Pause();
        for (var k = 0; k < seconds / Dt; k++)
        {
            gauge.Step(speed, Dt, gear);
            gauge.Applied(0f, pedal, 0f);
            felt += (pedal - felt) * Dt / BrakeGauge.PedalLag;
            speed -= (BrakeGauge.Drag + perInput * felt) * Dt;
        }
    }

    private static void Read(BrakeGauge gauge, string name, Action afterEach)
    {
        gauge.Pause();
        var file = Path.Combine(TrafficScenarioJson.Folder()!, "..", "brake-traces", "geared", name + ".csv");
        foreach (var row in File.ReadLines(file).Skip(1).Select(l => l.Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray()))
        {
            gauge.Step(row[1], Dt, (int)row[5]);
            gauge.Applied(row[2], row[3], row[4]);
            afterEach();
        }
    }

    private static DriveLine Straight() =>
        DriveLine.Build(Enumerable.Range(0, 101).Select(k => new Vec3(0, 0, k * 5f)).ToList(), Array.Empty<(int, Polyline)>());

    private static Stop Drive(Geared named, float speed, float need, BrakeGauge? gauge, List<(float, float, float)>? pedals = null)
    {
        const float runUp = 25f;
        var driver = new PursuitDriver(Straight(), 2.9f, FrontAhead, speed) { Brakes = gauge, Integral = 0.45f };
        var stop = runUp + FrontAhead + speed * speed / (2 * need);
        var car = new Car(named, speed);
        var presses = new Presses();
        float slowest = speed, rise = 0f;
        var lateThrottle = 0;
        for (var step = 0; step < 3000; step++)
        {
            var o = driver.Step(new DriveInput { RearZ = car.Z, SpeedMs = car.Speed, Dt = Dt, StopAlong = stop, Gear = car.Gear });
            pedals?.Add((o.Throttle, o.Brake, o.Handbrake));
            presses.Count(o, car.Speed, step * Dt);
            car.Move(o);
            if (stop - car.Z - FrontAhead < 4f)
            {
                slowest = Math.Min(slowest, car.Speed);
                rise = Math.Max(rise, car.Speed - slowest);
                if (o.Throttle > 0f) lateThrottle++;
            }
            if (car.Speed < 0.05f) return new Stop(car.Z + FrontAhead - stop, presses.Again, presses.Throttled, rise, lateThrottle);
        }
        throw new Xunit.Sdk.XunitException("the drive did not finish");
    }

    private sealed class Presses
    {
        private float released = float.NaN;
        private bool on, braked;
        public int Again, Throttled;

        public void Count(DriveOutput o, float speed, float time)
        {
            var now = o.Brake > 0.05f;
            if (speed > 1.5f)
            {
                if (now && !on && time - released < 1.5f) Again++;
                if (on && !now) released = time;
                if (braked && o.Throttle > 0.05f) Throttled++;
            }
            braked |= now;
            on = now;
        }
    }

    private sealed class Car
    {
        private readonly Geared brakes;
        private float throttle, brake, jolt;
        public float Z, Speed;
        public int Gear = 3;

        public Car(Geared brakes, float speed) => (this.brakes, Speed) = (brakes, speed);

        private static float Crawl(float speed) => speed < 0.75f ? 1.3f : Math.Max(0f, 0.12f * (4f - speed));

        public void Move(DriveOutput o)
        {
            var was = Gear;
            if (Speed < 4.6f) Gear = 1;
            else if (Speed < 6.8f) Gear = Gear == 1 && Speed < 5.6f ? 1 : 2;
            else if (Speed > 7.6f || Gear == 1) Gear = 3;
            jolt = Gear < was ? 0.16f : jolt - Dt;
            throttle += (o.Throttle - throttle) * Dt / 0.1f;
            brake += (Math.Max(o.Brake, o.Handbrake) - brake) * Dt / 0.12f;
            var perInput = Gear == 1 ? brakes.First : Gear == 2 ? brakes.Second : brakes.Upper;
            var decel = Math.Min(9.5f, brake * perInput) + BrakeGauge.Drag + (jolt > 0f ? 3.5f : 0f) + (throttle < 0.05f ? Crawl(Speed) : 0f) - throttle * 3f;
            Speed = Math.Max(0f, Speed - decel * Dt);
            Z += Speed * Dt;
        }
    }
}

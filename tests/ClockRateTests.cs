using System;
using DrivenRides.Core.Ride;
using Xunit;

namespace DrivenRides.Core.Tests;

public sealed class ClockRateTests
{
    private const double Frame = 1 / 30.0;

    private sealed class Clock
    {
        public readonly ClockRate Rate = new();
        public double CityFactor = 1, Slider = 1, GameSpeed = 1, Minute;
        public bool Coordinated, Stopped;

        public double RideShare => Coordinated && Slider > 0 ? 1 : Slider;
        public double Share => Rate.Share(RideShare);

        public void Run(double seconds)
        {
            for (var k = 0; k < Math.Round(seconds / Frame); k++)
            {
                var native = Frame * GameSpeed;
                var asked = native * CityFactor * RideShare;
                var moved = Stopped ? 0 : asked;
                Minute += moved;
                Rate.Tick(native, RideShare, asked, moved);
            }
        }

        public double Arrival(double driveSeconds) => Minute + ArrivalEstimate.GameMinutes(driveSeconds, 0, GameSpeed, Share);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0.33, 1)]
    [InlineData(0.33, 0.5)]
    [InlineData(0, 1)]
    public void AloneTheClockFollowsTheSlider(double slider, double gameSpeed)
    {
        var clock = new Clock { Slider = slider, GameSpeed = gameSpeed };
        Assert.Equal(slider, clock.Share, 9);
        clock.Run(60);
        Assert.Equal(slider, clock.Share, 9);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0.33)]
    [InlineData(0.5)]
    public void ACoordinatedCityClockSetsTheRateAtAnyMovingSlider(double slider)
    {
        var clock = new Clock { CityFactor = 1 / 3.0, Coordinated = true };
        clock.Run(60);
        clock.Slider = slider;
        Assert.InRange(clock.Share, 0.33, 0.34);
        var arrival = clock.Arrival(168);
        clock.Run(168);
        Assert.InRange(clock.Minute, arrival - 1, arrival + 1);
    }

    [Fact]
    public void AnUncoordinatedSlowClockMultipliesWithTheSlider()
    {
        var clock = new Clock { CityFactor = 1 / 3.0, Slider = 0.33 };
        clock.Run(120);
        Assert.InRange(clock.Share, 0.109, 0.112);
        clock.Slider = 1;
        Assert.InRange(clock.Share, 0.33, 0.34);
    }

    [Theory]
    [InlineData(false, 1.0)]
    [InlineData(true, 1 / 3.0)]
    public void DraggingTheSliderMidRideCountsAtOnce(bool city, double full)
    {
        var clock = new Clock { CityFactor = city ? 1 / 3.0 : 1, Coordinated = city };
        clock.Run(60);
        clock.Slider = 0;
        Assert.Equal(0, clock.Share);
        Assert.Equal(clock.Minute, clock.Arrival(300), 9);
        clock.Run(60);
        Assert.Equal(0, clock.Share);
        clock.Slider = 1;
        Assert.InRange(clock.Share, full - 0.005, full + 0.005);
    }

    [Fact]
    public void AStoppedCityClockKeepsTheRateItAsksFor()
    {
        var clock = new Clock { CityFactor = 1 / 3.0, Coordinated = true, Stopped = true };
        clock.Run(75);
        Assert.InRange(clock.Share, 0.33, 0.34);
        clock.Stopped = false;
        clock.Run(30);
        Assert.InRange(clock.Share, 0.33, 0.34);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 0.33)]
    [InlineData(false, 1)]
    public void ADepartureRightAfterLoadingUsesTheRateTheClockAsksFor(bool stopped, double slider)
    {
        var clock = new Clock { CityFactor = 1 / 3.0, Coordinated = true, Stopped = stopped, Slider = slider };
        for (var k = 0; k < 150; k++)
        {
            clock.Run(Frame);
            Assert.InRange(clock.Share, 0.33, 0.34);
            Assert.InRange(clock.Arrival(170) - clock.Minute, 56, 57.5);
        }
        clock.Stopped = false;
        clock.Run(5);
        Assert.InRange(clock.Share, 0.33, 0.34);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(60, 1)]
    [InlineData(600, 1)]
    [InlineData(60, 0.33)]
    public void AHoldWhileLoadingAtTheFullRateIsForgottenOnceTheCityClockStarts(double loadingSeconds, double slider)
    {
        var clock = new Clock { Stopped = true };
        clock.Run(loadingSeconds);
        clock.CityFactor = 1 / 3.0;
        clock.Coordinated = true;
        clock.Slider = slider;
        clock.Run(2 * Frame);
        Assert.InRange(clock.Share, 0.33, 0.34);
        for (var second = 0; second < 114; second++)
        {
            clock.Run(1);
            Assert.InRange(clock.Share, 0.33, 0.34);
        }
        clock.Stopped = false;
        clock.Run(30);
        Assert.InRange(clock.Share, 0.33, 0.34);
    }

    [Fact]
    public void AClockThatRanFreelyBeforeTheCityClockStartedFollowsItAtOnce()
    {
        var clock = new Clock();
        clock.Run(120);
        Assert.Equal(1, clock.Share, 9);
        clock.CityFactor = 1 / 3.0;
        clock.Coordinated = true;
        clock.Run(2 * Frame);
        Assert.InRange(clock.Share, 0.33, 0.34);
    }

    [Fact]
    public void ALongHoldDoesNotLowerTheRateButShortStopsDo()
    {
        var held = new Clock();
        held.Run(60);
        held.Stopped = true;
        held.Run(30);
        held.Stopped = false;
        held.Run(1);
        Assert.Equal(1, held.Share, 6);

        var halting = new Clock();
        for (var k = 0; k < 60; k++)
        {
            halting.Stopped = k % 4 == 3;
            halting.Run(1);
        }
        Assert.InRange(halting.Share, 0.68, 0.82);
    }

    [Fact]
    public void ASingleOddTickDoesNotMoveTheRate()
    {
        var clock = new Clock { CityFactor = 1 / 3.0, Coordinated = true };
        clock.Run(60);
        clock.Rate.Tick(Frame, 1, Frame * 3, Frame / 3);
        Assert.InRange(clock.Share, 0.32, 0.34);
        clock.Run(Frame);
        Assert.InRange(clock.Share, 0.32, 0.34);
    }

    [Fact]
    public void AClockSlowedAfterTheTickHookIsMeasured()
    {
        var rate = new ClockRate();
        for (var k = 0; k < 3000; k++) rate.Tick(Frame, 1, Frame, Frame / 3);
        Assert.InRange(rate.Factor, 0.33, 0.34);
    }

    [Fact]
    public void AFirstWholeMinuteStepDoesNotSetTheRateAlone()
    {
        var rate = new ClockRate();
        rate.Tick(Frame, 1, Frame, 1);
        Assert.InRange(rate.Factor, 1, 2);
    }

    [Fact]
    public void AClockThatMovesInStepsIsAveraged()
    {
        var rate = new ClockRate();
        for (var k = 0; k < 3000; k++) rate.Tick(Frame, 1, Frame, k % 4 == 3 ? 2 * Frame : 0);
        Assert.InRange(rate.Factor, 0.48, 0.52);
    }

    [Fact]
    public void AChangedRateIsLearnedWithinAMinute()
    {
        var clock = new Clock();
        clock.Run(60);
        clock.CityFactor = 0.5;
        clock.Run(60);
        Assert.InRange(clock.Share, 0.499, 0.501);
    }

    [Fact]
    public void JumpsPausesAndNonsenseTeachNothing()
    {
        var rate = new ClockRate();
        rate.Tick(Frame, 1, Frame, 480);
        rate.Tick(Frame, 1, Frame, -1440);
        rate.Tick(0, 1, 0, 0);
        rate.Tick(Frame, 0, 0, Frame);
        rate.Tick(double.NaN, 1, 1, 1);
        rate.Tick(Frame, 1, Frame, double.NaN);
        Assert.Equal(1, rate.Factor);
    }

    [Fact]
    public void TheBridgeChargeIgnoresTheClockRate()
    {
        Assert.Equal(60, ArrivalEstimate.GameMinutes(100, 1500, 1, 0), 9);
        Assert.Equal(60 + 100 / 3.0, ArrivalEstimate.GameMinutes(100, 1500, 1, 1 / 3.0), 9);
    }
}

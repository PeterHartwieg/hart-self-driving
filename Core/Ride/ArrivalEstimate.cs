using System;

namespace DrivenRides.Core.Ride
{
    public sealed class ArrivalEstimate
    {
        public const double TypicalPace = 1.9;
        public const double MinPace = 0.8, MaxPace = 4;
        public const double TypicalSeconds = 60, TypicalShare = 0.5;

        private object? plan;
        private double typicalWeight, clearDriven, spent, clearLeft;

        public double Pace => Math.Max(MinPace, Math.Min(MaxPace, (TypicalPace * typicalWeight + spent) / (typicalWeight + clearDriven)));
        public double SecondsLeft => plan == null ? 0 : clearLeft * Pace;
        public double SecondsSpent => spent;

        public void Update(object currentPlan, double elapsedSeconds, double clearSecondsLeft)
        {
            if (double.IsNaN(clearSecondsLeft) || clearSecondsLeft < 0) throw new ArgumentOutOfRangeException(nameof(clearSecondsLeft));
            if (double.IsNaN(elapsedSeconds) || elapsedSeconds < 0) throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            if (plan == null) typicalWeight = Math.Max(TypicalSeconds, TypicalShare * clearSecondsLeft);
            else
            {
                spent += elapsedSeconds;
                if (ReferenceEquals(plan, currentPlan)) clearDriven += Math.Max(0, clearLeft - clearSecondsLeft);
            }
            plan = currentPlan;
            clearLeft = clearSecondsLeft;
        }

        public static double GameMinutes(double driveSeconds, double skippedMetres, double minutesPerSecond, double clockShare) =>
            minutesPerSecond * (driveSeconds * clockShare + skippedMetres * SkippedMinutesPerMetre);

        public const double SkippedMinutesPerMetre = 0.04;
    }

    public sealed class SteadyNumber
    {
        private readonly double step, slack;
        private double? shown;

        public SteadyNumber(double step, double slack)
        {
            if (!(step > 0)) throw new ArgumentOutOfRangeException(nameof(step));
            if (!(slack >= step / 2)) throw new ArgumentOutOfRangeException(nameof(slack));
            this.step = step;
            this.slack = slack;
        }

        public double Show(double value)
        {
            if (shown is double now && Math.Abs(value - now) <= slack) return now;
            shown = Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
            return shown.Value;
        }
    }

    public sealed class SteadyArrival
    {
        public const double StepMinutes = 5, SlackMinutes = 5, TurnSeconds = 12;

        private double? shown;
        private double changedAt, share;
        private int direction;

        public double Show(double minute, double clockShare, double seconds)
        {
            var rounded = Math.Round(minute / StepMinutes, MidpointRounding.AwayFromZero) * StepMinutes;
            if (!(shown is double now) || clockShare != share)
            {
                shown = rounded;
                share = clockShare;
                changedAt = seconds;
                direction = 0;
                return rounded;
            }
            if (Math.Abs(minute - now) <= SlackMinutes) return now;
            var turn = Math.Sign(minute - now);
            if (turn == -direction && seconds - changedAt < TurnSeconds) return now;
            shown = rounded;
            changedAt = seconds;
            direction = turn;
            return rounded;
        }
    }
}

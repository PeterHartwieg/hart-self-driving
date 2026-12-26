using System;

namespace DrivenRides.Core.Ride
{
    public sealed class ClockRate
    {
        public const double MemoryMinutes = 10, StartMinutes = 10, HoldMinutes = 1.2;
        public const double JumpFactor = 4, JumpMinutes = 1;
        public const double SameFactor = 0.01;

        private double? asked;
        private double lastAsked;
        private double moved = StartMinutes, expected = StartMinutes;
        private double still;

        public double Factor => (asked ?? 1) * moved / expected;

        public double Share(double rideShare) => Factor * rideShare;

        public void Tick(double nativeMinutes, double rideShare, double askedMinutes, double movedMinutes)
        {
            var due = nativeMinutes * rideShare;
            if (!(due > 0) || double.IsInfinity(due) || !(movedMinutes >= 0) || movedMinutes > nativeMinutes * JumpFactor + JumpMinutes) return;
            if (askedMinutes > 0) Asked(askedMinutes / due);
            var minutes = due * (asked ?? 1);
            if (movedMinutes > 0)
            {
                Learn(still < HoldMinutes ? still + minutes : minutes, movedMinutes);
                still = 0;
            }
            else still += minutes;
        }

        private void Asked(double factor)
        {
            if (asked == null || Math.Abs(factor - lastAsked) <= SameFactor * lastAsked) asked = factor;
            lastAsked = factor;
        }

        private void Learn(double due, double minutes)
        {
            var keep = Math.Exp(-due / MemoryMinutes);
            expected = expected * keep + due;
            moved = moved * keep + minutes;
        }
    }
}

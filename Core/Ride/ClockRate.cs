using System;

namespace DrivenRides.Core.Ride
{
    public sealed class ClockRate
    {
        public const double MemoryMinutes = 10, StartMinutes = 1, HoldMinutes = 2;
        public const double JumpFactor = 4, JumpMinutes = 1;

        private double moved, expected;
        private double stillExpected, stillAsked;
        private bool held;

        public double Factor => expected > 0 ? moved / expected : AskedFactor;

        private double AskedFactor => stillAsked > 0 ? stillAsked / stillExpected : 1;

        public double Share(double rideShare) => Factor * rideShare;

        public void Tick(double nativeMinutes, double rideShare, double askedMinutes, double movedMinutes)
        {
            var due = nativeMinutes * rideShare;
            if (!(due > 0) || double.IsInfinity(due) || !(movedMinutes >= 0) || movedMinutes > nativeMinutes * JumpFactor + JumpMinutes) return;
            stillExpected += due;
            stillAsked += Math.Max(0, askedMinutes);
            if (movedMinutes > 0)
            {
                Learn(stillExpected, movedMinutes);
                held = false;
            }
            else if (held || stillExpected >= HoldMinutes)
            {
                Learn(stillExpected, stillAsked);
                held = true;
            }
            else return;
            stillExpected = stillAsked = 0;
        }

        private void Learn(double due, double minutes)
        {
            if (!(expected > 0))
            {
                moved = StartMinutes * AskedFactor;
                expected = StartMinutes;
            }
            var keep = Math.Exp(-due / MemoryMinutes);
            expected = expected * keep + due;
            moved = moved * keep + minutes;
        }
    }
}

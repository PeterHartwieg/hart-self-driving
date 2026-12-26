#nullable enable
using DrivenRides.Core.Ride;
using UI;
using UnityEngine;

namespace DrivenRides
{
    internal static class GameClock
    {
        private static ClockRate rate = new ClockRate();
        private static GameInstance? save;
        private static double lastMinute = -1, lastNative, lastShare, lastAsked;

        public static double Now
        {
            get
            {
                var game = SaveGameManager.Current;
                return game == null ? 0 : game.Day * 1440.0 + game.Hour * 60.0 + game.Minute;
            }
        }

        public static double Share(double rideShare) => rate.Share(rideShare);

        public static void Ticking(float askedMinutes)
        {
            var game = SaveGameManager.Current;
            if (!ReferenceEquals(game, save))
            {
                save = game;
                rate = new ClockRate();
                lastMinute = -1;
            }
            var uis = InstanceBehavior<UIs>.Instance;
            if (game == null || uis == null || uis.timeMachine == null || uis.timeMachine.isRunning) { lastMinute = -1; return; }
            var now = Now;
            if (lastMinute >= 0) rate.Tick(lastNative, lastShare, lastAsked, now - lastMinute);
            lastMinute = now;
            lastNative = Time.deltaTime * PlayerPrefSettings.GameSpeed;
            lastShare = RideShare();
            lastAsked = askedMinutes;
        }

        public static double RideShare()
        {
            var minute = 1f;
            Ride.CapTick(ref minute);
            return minute;
        }
    }
}

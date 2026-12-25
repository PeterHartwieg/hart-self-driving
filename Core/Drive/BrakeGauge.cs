using System;
using System.Collections.Generic;

namespace DrivenRides.Core.Drive
{
    public sealed class BrakeGauge
    {
        public const float Nominal = 12f;
        public const float Weakest = 4f;
        public const float Strongest = 60f;
        public const float Drag = 0.6f;
        public const float PedalLag = 0.12f;
        public const float SmoothSeconds = 0.1f;
        public const float SettleSeconds = 0.3f;
        public const float WeakerSeconds = 0.3f;
        public const float StrongerSeconds = 5f;
        public const float TrustSeconds = 0.5f;
        public const float MinBrake = 0.05f;
        public const float MinSpeed = 1.5f;
        public const float MaxDecel = 20f;
        public const float Steady = 0.3f;

        private float throttle, brake, handbrake;
        private float felt, meanBrake, meanDecel, settled;
        private float lastSpeed = float.NaN;

        public BrakeGauge(float perInput = Nominal) => PerInput = Clamp(perInput);

        public float PerInput { get; private set; }
        public float LearnedSeconds { get; private set; }
        public bool Learned => LearnedSeconds >= TrustSeconds;

        public float Working => Math.Min(Nominal, PerInput);

        public void Pause()
        {
            lastSpeed = float.NaN;
            throttle = brake = handbrake = 0f;
            felt = meanBrake = meanDecel = settled = 0f;
        }

        public void Applied(float throttleNow, float brakeNow, float handbrakeNow)
        {
            throttle = throttleNow;
            brake = brakeNow;
            handbrake = handbrakeNow;
        }

        public void Step(float speed, float dt)
        {
            var before = lastSpeed;
            lastSpeed = speed;
            if (dt <= 0f || float.IsNaN(before)) return;
            var decel = (before - speed) / dt;
            felt += (brake - felt) * Math.Min(1f, dt / PedalLag);
            if (throttle > 0f || handbrake > 0f || speed < MinSpeed || Math.Abs(decel) > MaxDecel)
            {
                settled = 0f;
                meanBrake = felt;
                meanDecel = Drag + PerInput * felt;
                return;
            }
            var share = Math.Min(1f, dt / SmoothSeconds);
            meanBrake += (felt - meanBrake) * share;
            meanDecel += (decel - meanDecel) * share;
            settled += dt;
            if (settled < SettleSeconds || meanBrake < MinBrake || Math.Abs(brake - meanBrake) > Steady * meanBrake) return;
            var sample = Clamp((meanDecel - Drag) / meanBrake);
            PerInput += (sample - PerInput) * Math.Min(1f, dt / (sample < PerInput ? WeakerSeconds : StrongerSeconds));
            LearnedSeconds += dt;
        }

        private static float Clamp(float perInput) => Math.Max(Weakest, Math.Min(Strongest, perInput));
    }

    public sealed class BrakeMemory
    {
        private readonly Dictionary<string, float> known = new Dictionary<string, float>();

        public BrakeGauge For(string? car) =>
            !string.IsNullOrEmpty(car) && known.TryGetValue(car!, out var perInput) ? new BrakeGauge(perInput) : new BrakeGauge();

        public void Keep(string? car, BrakeGauge? gauge)
        {
            if (!string.IsNullOrEmpty(car) && gauge != null && gauge.Learned) known[car!] = gauge.PerInput;
        }
    }
}

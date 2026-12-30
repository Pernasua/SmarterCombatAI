using System;

namespace SmarterCombatAI.Brain.Observation
{
    public struct CeShotErrors
    {
        public float Distance;
        public float SwaySide;
        public float SwayUp;
        public float SigmaSide;
        public float SigmaUp;
        public float ShootingAccuracy;
        public float Recoil;
        public int Shots;
        public float Width;
        public float AimHeight;
        public float Low;
        public float Top;
    }

    // rwsim's conditional accuracy and burst hit share under Combat Extended.
    public readonly struct CeShotNumbers
    {
        private static readonly double[] Nodes = { 0.381186990207322, 1.157193712446780, 1.981656756695843, 2.930637420257244 };
        private static readonly double[] Weights = { 0.661147012558241, 0.207802325814892, 0.0170779830074134, 0.000199604072211368 };
        private readonly float sway;
        private readonly float spread;
        private readonly float recoil;
        private readonly float shooting;
        private readonly int shots;

        public CeShotNumbers(float sway, float spread, float recoil, float shooting, int shots)
        {
            this.sway = sway;
            this.spread = spread;
            this.recoil = recoil;
            this.shooting = shooting;
            this.shots = Math.Max(1, shots);
        }

        public float WarmupShare(bool suppressing)
        {
            float rise = 0f;
            for (int i = 1; i <= shots; i++)
                rise += RecoilScale(shooting, i) * recoil / 3f;
            return Math.Min(1f, Math.Max(suppressing ? 0.1f : 0.25f, rise / 45f));
        }

        public float Accuracy(float distance)
        {
            float scale = distance * ((float)Math.PI / 180f);
            float lateralSway = sway * scale;
            float sigma = spread * scale / 2f;
            return BurstHitShare(new CeShotErrors
            {
                Distance = distance,
                SwaySide = lateralSway,
                SwayUp = 0.25f * lateralSway,
                SigmaSide = sigma,
                SigmaUp = sigma,
                ShootingAccuracy = shooting,
                Recoil = recoil,
                Shots = shots,
                Width = 0.5f,
                AimHeight = 0.65f,
                Low = 0f,
                Top = 1f,
            });
        }

        public static float BurstHitShare(in CeShotErrors e)
        {
            if (!(e.Width > 0f) || !(e.Top > e.Low))
            {
                return 0f;
            }

            int count = Math.Max(1, e.Shots);
            float sqrt12 = (float)Math.Sqrt(12.0);
            float scale = e.Distance * ((float)Math.PI / 180f);
            float total = 0f;
            for (int k = 0; k < count; k++)
            {
                float magnitude = k == 0 ? 0f : RecoilScale(e.ShootingAccuracy, k);
                float recoilSide = magnitude * e.Recoil / sqrt12 * scale;
                float recoilUp = magnitude * (e.Recoil * (4f / 3f)) / sqrt12 * scale;
                float rise = magnitude * (e.Recoil / 3f) * scale;
                float sigmaSide = (float)Math.Sqrt(e.SigmaSide * e.SigmaSide + recoilSide * recoilSide);
                float sigmaUp = (float)Math.Sqrt(e.SigmaUp * e.SigmaUp + recoilUp * recoilUp);
                float side = 2f * SinePlusNormalCdf(e.SwaySide, sigmaSide, e.Width / 2f) - 1f;
                float up = SinePlusNormalCdf(e.SwayUp, sigmaUp, e.Top - e.AimHeight - rise)
                    - SinePlusNormalCdf(e.SwayUp, sigmaUp, e.Low - e.AimHeight - rise);
                total += Math.Max(0f, side) * Math.Max(0f, up);
            }

            return total / count;
        }

        private static float RecoilScale(float shootingAccuracy, int shot) =>
            (float)Math.Pow(5f - shootingAccuracy, Math.Min(10, shot) / 6.25f);

        public static float SinePlusNormalCdf(float amplitude, float sigma, float at)
        {
            if (sigma <= 1e-6f)
                return amplitude > 0f ? Arcsine(amplitude, at) : at >= 0f ? 1f : 0f;
            if (amplitude <= 1e-6f) return Normal(at / sigma);
            if (at >= amplitude + 4f * sigma) return 1f;
            if (at <= -amplitude - 4f * sigma) return 0f;
            if (Math.Abs(at) < amplitude - 4f * sigma)
            {
                float room = amplitude * amplitude - at * at;
                return Arcsine(amplitude, at) + sigma * sigma / 2f * at / ((float)Math.PI * room * (float)Math.Sqrt(room));
            }

            double total = 0;
            for (int i = 0; i < Nodes.Length; i++)
            {
                float offset = (float)(1.4142135623730951 * Nodes[i]) * sigma;
                total += Weights[i] * ((double)Arcsine(amplitude, at - offset) + Arcsine(amplitude, at + offset));
            }
            return (float)(total / 1.7724538509055159);
        }

        private static float Arcsine(float amplitude, float at) =>
            at <= -amplitude ? 0f : at >= amplitude ? 1f : 0.5f + (float)Math.Asin(at / amplitude) / (float)Math.PI;

        private static float Normal(float at)
        {
            if (at == 0f) return 0.5f;
            double x = Math.Abs(at) / Math.Sqrt(2);
            double t = 1.0 / (1.0 + 0.3275911 * x);
            double tail = 0.5 * (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t
                - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return (float)(at > 0f ? 1.0 - tail : tail);
        }
    }
}

using System;

namespace SmarterCombatAI.Brain.Observation
{
    // rwsim's conditional accuracy of a burst against a standing human, before
    // target movement, concealment and cover. CE supplies the live gun inputs.
    internal readonly struct CeShotNumbers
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
                rise += RecoilScale(i) * recoil / 3f;
            return Math.Min(1f, Math.Max(suppressing ? 0.1f : 0.25f, rise / 45f));
        }

        public float Accuracy(float distance)
        {
            float scale = distance * ((float)Math.PI / 180f);
            float lateralSway = sway * scale;
            float sigma = spread * scale / 2f;
            float total = 0f;
            for (int i = 0; i < shots; i++)
            {
                float shift = i == 0 ? 0f : RecoilScale(i) * recoil * scale;
                float horizontal = shift / (float)Math.Sqrt(12f);
                float vertical = horizontal * (4f / 3f);
                float rise = shift / 3f;
                float side = 2f * Distribution(lateralSway, (float)Math.Sqrt(sigma * sigma + horizontal * horizontal), 0.25f) - 1f;
                float upSigma = (float)Math.Sqrt(sigma * sigma + vertical * vertical);
                float up = Distribution(0.25f * lateralSway, upSigma, 0.35f - rise)
                    - Distribution(0.25f * lateralSway, upSigma, -0.65f - rise);
                total += Math.Max(0f, side) * Math.Max(0f, up);
            }
            return total / shots;
        }

        private float RecoilScale(int shot) => (float)Math.Pow(5f - shooting, Math.Min(10, shot) / 6.25f);

        private static float Distribution(float amplitude, float sigma, float at)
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

using System.Collections.Generic;

namespace SmarterCombatAI.Brain.Observation
{
    public enum CeArmorCategory : byte
    {
        None = 0,
        Sharp = 1,
        Blunt = 2,
        Heat = 3,
    }

    /// <summary>One pawn's CE armor, shared by all matchups in an observation.</summary>
    public sealed class CeArmorProfile
    {
        private readonly List<(float Coverage, float Sharp, float Blunt, float Heat)> parts = new(12);
        private float coverage;
        private float sharpTotal;
        private float bluntTotal;
        private float heatTotal;

        public float Sharp => coverage > 0f ? sharpTotal / coverage : 0f;
        public float Blunt => coverage > 0f ? bluntTotal / coverage : 0f;
        public float Heat => coverage > 0f ? heatTotal / coverage : 0f;

        public void Clear()
        {
            parts.Clear();
            coverage = 0f;
            sharpTotal = 0f;
            bluntTotal = 0f;
            heatTotal = 0f;
        }

        public void Add(float coverage, float sharp, float blunt, float heat)
        {
            parts.Add((coverage, sharp, blunt, heat));
            this.coverage += coverage;
            sharpTotal += coverage * sharp;
            bluntTotal += coverage * blunt;
            heatTotal += coverage * heat;
        }

        public (float Sharp, float Blunt) DamageShares(CePenetration penetration)
        {
            if (coverage <= 0f)
            {
                return (1f, 1f);
            }

            // Apply the threshold to each part. Averaging first would hide gaps in coverage.
            float sharp = 0f;
            float blunt = 0f;
            foreach (var part in parts)
            {
                sharp += part.Coverage * CePenetration.DamageShare(part.Sharp, penetration.Sharp, sharp: true);
                blunt += part.Coverage * CePenetration.DamageShare(part.Blunt, penetration.Blunt, sharp: false);
            }

            return (sharp / coverage, blunt / coverage);
        }

        public float HitDamageShare(CeArmorCategory category, float penetration, bool isAmbientDamage = false)
        {
            if (category == CeArmorCategory.None || coverage <= 0f)
            {
                return 1f;
            }

            bool sharp = category == CeArmorCategory.Sharp;
            float share = 0f;
            foreach (var part in parts)
            {
                float rating = category switch
                {
                    CeArmorCategory.Sharp => part.Sharp,
                    CeArmorCategory.Blunt => part.Blunt,
                    _ => part.Heat,
                };
                share += part.Coverage * CePenetration.DamageShare(rating, penetration, sharp, isAmbientDamage);
            }

            return share / coverage;
        }
    }
}

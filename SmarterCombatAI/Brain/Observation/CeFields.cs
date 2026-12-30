using System;

namespace SmarterCombatAI.Brain.Observation
{
    public struct CePawnValues
    {
        public float Suppression;
        public bool Crouching;
        public bool Hunkered;
        public float Magazine;
        public float Reserve;
        public bool Reloading;
        public int ReloadTicks;
        public float Bulk;
        public float Sway;
        public float Sharp;
        public float Blunt;
    }

    public sealed class CePawnFields
    {
        private readonly FieldSlot suppression;
        private readonly FieldSlot crouching;
        private readonly FieldSlot hunkered;
        private readonly FieldSlot magazine;
        private readonly FieldSlot reserve;
        private readonly FieldSlot reloading;
        private readonly FieldSlot reloadTicks;
        private readonly FieldSlot bulk;
        private readonly FieldSlot sway;
        private readonly FieldSlot sharp;
        private readonly FieldSlot blunt;

        public CePawnFields(FamilyBinding f)
        {
            suppression = f.Linear("suppression_frac");
            crouching = f.Flag("is_crouching");
            hunkered = f.Flag("is_hunkered");
            magazine = f.Linear("mag_frac");
            reserve = f.Log1p("reserve_ammo_frac");
            reloading = f.Flag("is_reloading");
            reloadTicks = f.Log1p("reload_ticks_left");
            bulk = f.Linear("carry_bulk_frac");
            sway = f.Linear("aim_sway");
            sharp = f.Linear("armor_sharp_rha");
            blunt = f.Linear("armor_blunt_mpa");
        }

        public void Write(RowWriter w, in CePawnValues v)
        {
            w.Linear(suppression, v.Suppression);
            w.Flag(crouching, v.Crouching);
            w.Flag(hunkered, v.Hunkered);
            w.Linear(magazine, v.Magazine);
            w.Log1p(reserve, v.Reserve);
            w.Flag(reloading, v.Reloading);
            w.Log1p(reloadTicks, v.ReloadTicks);
            w.Linear(bulk, v.Bulk);
            w.Linear(sway, v.Sway);
            w.Linear(sharp, v.Sharp);
            w.Linear(blunt, v.Blunt);
        }
    }

    public struct CePenetration
    {
        public float Sharp;
        public float Blunt;

        public CePenetration(float sharp, float blunt)
        {
            Sharp = sharp;
            Blunt = blunt;
        }

        public static float DamageShare(float rating, float penetration, bool sharp, bool ambient = false)
        {
            if (ambient) return Math.Clamp(1f + Math.Max(penetration, 0f) - rating, 0f, 1f);
            if (sharp && rating > penetration) return 0f;
            if (penetration == 0f) return 1f;
            return Math.Clamp((penetration - rating) / penetration, 0f, 1f);
        }
    }

    public struct CeVerbValues
    {
        public CePenetration Penetration;
        public float SuppressionPower;
        public int AmmoCost;
        public float Recoil;
        public int Pellets;
        public bool Shrapnel;
        public bool Emp;
        public bool Incendiary;
        public bool HasAmmoForBurst;
    }

    public sealed class CeVerbFields
    {
        private readonly FieldSlot aimMode;
        private readonly FieldSlot sharp;
        private readonly FieldSlot blunt;
        private readonly FieldSlot suppression;
        private readonly FieldSlot ammoCost;
        private readonly FieldSlot recoil;
        private readonly FieldSlot pellets;
        private readonly FieldSlot shrapnel;
        private readonly FieldSlot emp;
        private readonly FieldSlot incendiary;
        private readonly FieldSlot hasAmmo;

        public CeVerbFields(FamilyBinding f)
        {
            aimMode = f.OneHot("aim_mode", CeAimModes.Slots);
            sharp = f.Linear("penetration_rha");
            blunt = f.Linear("penetration_mpa");
            suppression = f.Log1p("suppression_power");
            ammoCost = f.Log1p("ammo_cost_per_burst");
            recoil = f.Linear("recoil_per_shot");
            pellets = f.Log1p("pellet_count_log");
            shrapnel = f.Flag("shrapnel_flag");
            emp = f.Flag("emp_flag");
            incendiary = f.Flag("incendiary_flag");
            hasAmmo = f.Flag("has_ammo_for_burst");
        }

        public void Write(RowWriter w, int row, in CeVerbValues v)
        {
            w.OneHot(aimMode, row);
            w.Linear(sharp, v.Penetration.Sharp);
            w.Linear(blunt, v.Penetration.Blunt);
            w.Log1p(suppression, v.SuppressionPower);
            w.Log1p(ammoCost, v.AmmoCost);
            w.Linear(recoil, v.Recoil);
            w.Log1p(pellets, Math.Max(v.Pellets - 1, 0));
            w.Flag(shrapnel, v.Shrapnel);
            w.Flag(emp, v.Emp);
            w.Flag(incendiary, v.Incendiary);
            w.Flag(hasAmmo, v.HasAmmoForBurst);
        }
    }
}

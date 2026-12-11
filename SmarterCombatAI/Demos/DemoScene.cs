using System;
using System.Collections.Generic;
using RimWorld;
using SmarterCombatAI.Brain;
using UnityEngine;
using Verse;

namespace SmarterCombatAI.Demos
{
    public enum DemoArena { Duel, Crossfire, Crucible, Compound, MechAssault, Mechanitors, Interior, PowerGrid, Blueprint, Prefab, Manhunter }

    public enum DemoCategory { Core, Manhunter, PowerGrid, Blueprint, Odyssey }

    public sealed class DemoScene : Def
    {
        internal static readonly Color AttackerColor = new Color(0.36f, 0.82f, 0.78f);
        internal static readonly Color DefenderColor = new Color(0.98f, 0.72f, 0.42f);

        public DemoArena arena;
        public DemoCategory category = DemoCategory.Core;
        public string blueprint;
        public string prefab;
        public string animalKind;
        public float animalPoints = 1200f;
        public string teams;
        public bool requiresBiotech;
        public bool requiresOdyssey;

        internal string Title => LabelCap.ToString();
        internal bool UsesBlueprint => arena == DemoArena.PowerGrid || arena == DemoArena.Blueprint
                                       || (arena == DemoArena.Manhunter && !string.IsNullOrEmpty(blueprint));
        internal bool UsesPrefab => arena == DemoArena.Prefab;
        internal bool IsManhunter => arena == DemoArena.Manhunter;
        internal bool IsRaid => arena == DemoArena.Compound || arena == DemoArena.MechAssault ||
                                arena == DemoArena.Interior || arena == DemoArena.PowerGrid ||
                                arena == DemoArena.Blueprint || arena == DemoArena.Prefab ||
                                arena == DemoArena.Manhunter;

        internal static IReadOnlyList<DemoScene> Scenes => DefDatabase<DemoScene>.AllDefsListForReading;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
                yield return error;
            if (String.IsNullOrWhiteSpace(teams) || String.IsNullOrWhiteSpace(description))
                yield return "A demo needs its description and team summary.";
            if (UsesBlueprint && !DemoMapBlueprint.HasEmbedded(blueprint))
                yield return "Blueprint demo scene references missing embedded blueprint: " + (blueprint ?? "<null>");
            if (UsesPrefab)
            {
                if (String.IsNullOrWhiteSpace(prefab))
                    yield return "Prefab demo scene requires a PrefabDef name.";
                else if ((!requiresOdyssey || ModsConfig.OdysseyActive) && DefDatabase<PrefabDef>.GetNamedSilentFail(prefab) == null)
                    yield return "Prefab demo scene references missing PrefabDef: " + prefab;
            }
            if (IsManhunter && !String.IsNullOrWhiteSpace(animalKind)
                && DefDatabase<PawnKindDef>.GetNamedSilentFail(animalKind) == null)
            {
                yield return "Manhunter demo scene references missing PawnKindDef: " + animalKind;
            }
        }
    }
}

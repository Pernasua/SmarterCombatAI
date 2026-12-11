using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;

using Verse;

namespace SmarterCombatAI.CombatExtended
{
    // CE is optional. Resolve its members once per type while keeping CE types out
    // of the signatures the CLR loads when RimWorld is running without the mod.
    internal static class CeAccess
    {
        private static readonly Dictionary<(Type, string), MemberInfo> Members =
            new Dictionary<(Type, string), MemberInfo>();
        private static readonly Dictionary<string, StatDef> Stats = new Dictionary<string, StatDef>();

        internal static Type TypeNamed(string name) => AccessTools.TypeByName("CombatExtended." + name);

        internal static ThingComp Comp(ThingWithComps host, Type type)
        {
            if (host == null || type == null)
            {
                return null;
            }

            foreach (ThingComp comp in host.AllComps)
            {
                if (type.IsInstanceOfType(comp))
                {
                    return comp;
                }
            }

            return null;
        }

        internal static T Read<T>(object instance, string name, T fallback = default(T))
        {
            if (instance == null)
            {
                return fallback;
            }

            object value;
            switch (Member(instance.GetType(), name))
            {
                case PropertyInfo property: value = property.GetValue(instance); break;
                case FieldInfo field: value = field.GetValue(instance); break;
                default: return fallback;
            }

            return value is T typed ? typed : fallback;
        }

        internal static bool Set(object instance, string name, object value)
        {
            if (instance != null && Member(instance.GetType(), name) is PropertyInfo property && property.CanWrite)
            {
                property.SetValue(instance, value);
                return true;
            }

            return false;
        }

        internal static MethodInfo Method(Type type, string name, params Type[] arguments) =>
            type == null ? null : AccessTools.Method(type, name, arguments);

        internal static float Stat(Thing thing, string name, float fallback = 0f)
        {
            if (thing == null)
            {
                return fallback;
            }

            if (!Stats.TryGetValue(name, out StatDef stat))
            {
                stat = DefDatabase<StatDef>.GetNamedSilentFail(name);
                Stats.Add(name, stat);
            }

            return stat == null ? fallback : RimWorld.StatExtension.GetStatValue(thing, stat);
        }

        private static MemberInfo Member(Type type, string name)
        {
            var key = (type, name);
            if (!Members.TryGetValue(key, out MemberInfo member))
            {
                member = (MemberInfo)AccessTools.Property(type, name) ?? AccessTools.Field(type, name);
                Members.Add(key, member);
            }

            return member;
        }
    }
}

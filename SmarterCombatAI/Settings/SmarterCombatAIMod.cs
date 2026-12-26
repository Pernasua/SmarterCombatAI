using Verse;

namespace SmarterCombatAI.Settings
{
    /// <summary>The mod's entry point: it owns the settings.</summary>
    public sealed class SmarterCombatAIMod : Mod
    {
        public SmarterCombatAIMod(ModContentPack content) : base(content)
        {
            Instance = this;
            Log.Message($"[SmarterCombatAI] Build {BuildId}");
            Settings = GetSettings<BrainSettings>();
            Demos.DemoScene.PrepareLocalMaps();
        }

        public static SmarterCombatAIMod Instance { get; private set; }

        internal static System.Guid BuildId => typeof(SmarterCombatAIMod).Module.ModuleVersionId;

        public static BrainSettings Settings { get; private set; }

        public override string SettingsCategory() => "Smarter Combat AI";

        public override void DoSettingsWindowContents(UnityEngine.Rect inRect) => SettingsWindow.Draw(inRect, Settings);

        public override void WriteSettings()
        {
            base.WriteSettings();
            Control.BrainDirector.ApplySettingsNow();
        }
    }
}

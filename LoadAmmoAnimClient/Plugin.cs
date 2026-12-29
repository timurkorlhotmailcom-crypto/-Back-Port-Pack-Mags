using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Manimal.LoadAmmoAnim.Patches;

namespace Manimal.LoadAmmoAnim
{
    [BepInPlugin(BuildInfo.ModGuid, "Manimal-LoadAmmoAnim", BuildInfo.Version)]
    [BepInDependency("com.ozen.continuousloadammo", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BasePlugin
    {
        public static ManualLogSource LogSource;
        public static bool Enabled = true;
        public static bool ProbeEnabled = false;
        public static bool GuardComplexLateUpdate = true;

        /// <summary>
        /// Loading clip set: BSG = official Tarkov 1.4.0.0 (UNTAR Control) clips,
        /// ABI = the original ppr50 clips. Unloading always uses the BSG set.
        /// </summary>
        public static ConfigEntry<AnimationStyle> Style;
        public static ConfigEntry<bool> AnimateUnloading;

        /// <summary>Quick access ammo: press a bound ammo's slot key to load rig/pocket magazines.</summary>
        public static ConfigEntry<bool> QuickLoad;
        /// <summary>Quick access ammo: allow binding ammo stacks to quick access slots.</summary>
        public static ConfigEntry<bool> QuickBind;
        /// <summary>Show the game's real magazine and cartridge models instead of the baked bundle meshes.</summary>
        public static ConfigEntry<bool> UseRealModels;

        public override void Load()
        {
            LogSource = Log;

            var enabledEntry = Config.Bind("General", "Enabled", true,
                "Master switch for the magazine loading animations.");
            Enabled = enabledEntry.Value;

            Style = Config.Bind("General", "AnimationStyle", AnimationStyle.BSG,
                "Clip set for loading magazines: BSG = official Tarkov 1.4.0.0 (UNTAR Control) clips, " +
                "ABI = original ppr50 clips. Unloading always uses the BSG clips.");
            AnimateUnloading = Config.Bind("General", "AnimateUnloading", true,
                "Play the BSG unloading animation when rounds are taken out of a magazine.");

            QuickLoad = Config.Bind("General", "QuickLoad", true,
                "Tarkov 1.4.0.0 style ammo hotkeys: bind an ammo stack to a quick access slot, press its key " +
                "to load magazines from your tactical rig and pockets, hold the key + mouse wheel to pick the magazine.");
            QuickBind = Config.Bind("General", "QuickBind", true,
                "Allow ammo stacks to be bound to quick access slots (drag them onto a slot, or hover an ammo stack " +
                "in the inventory and press Alt+4..0).");
            UseRealModels = Config.Bind("General", "UseRealModels", true,
                "Use the game's own magazine and cartridge models for every magazine family. Off: mesh baked into the bundle.");

            var probeEntry = Config.Bind("Debug", "ProbeComplexLateUpdate", false,
                "Diagnostic: log player state before Player.ComplexLateUpdate once per player.");
            ProbeEnabled = probeEntry.Value;

            var lateGuard = Config.Bind("General", "GuardComplexLateUpdate", true,
                "Skip Player.ComplexLateUpdate for AI players that have no ProceduralWeaponAnimation. " +
                "Those calls NRE inside vanilla code every frame; skipping them changes nothing because " +
                "the vanilla body threw on its first access anyway.");
            GuardComplexLateUpdate = lateGuard.Value;

            LogSource.LogInfo($"[LoadAmmoAnim] v{BuildInfo.Version} (SPT 5.0 / IL2CPP) loading");

            // Load the embedded official clip bundle right away so startup logs prove it works.
            try { BakedClips.Warm(); } catch { }

            // The real-model visual is a managed MonoBehaviour attached to the bundle prefab at runtime.
            try
            {
                Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<LiveMagVisual>();
            }
            catch (Exception e)
            {
                LogSource?.LogDebug($"[live] RegisterTypeInIl2Cpp: {e.GetType().Name}: {e.Message}");
            }

            var failed = 0;
            void Group(string name, Action body)
            {
                try
                {
                    body();
                    LogSource.LogInfo($"[LoadAmmoAnim] patch group '{name}' enabled");
                }
                catch (Exception e)
                {
                    failed++;
                    LogSource.LogError($"[LoadAmmoAnim] patch group '{name}' failed: {e.GetType().Name}: {e.Message}");
                }
            }

            Ticker.Install(LogSource, _ => failed++);
            Ticker.Add(new QuickLoadJob());

            Group("warm", () => new RaidStartWarmPatch().Enable());
            Group("loadmag", () => new LoadMagazineStartPatch().Enable());
            Group("loaddelay", () => new LoadMagazineDrawDelayPatch().Enable());
            Group("unloadmag", () => new UnloadMagazineStartPatch().Enable());
            Group("unloaddelay", () => new UnloadMagazineDelayPatch().Enable());
            Group("keepalive", () =>
            {
                new InventoryScreenCloseFlagPatch().Enable();
                new StopProcessesKeepLoadPatch().Enable();
            });
            Group("quickammo", () =>
            {
                new BindableAmmoPatch().Enable();
                new QuickSlotAmmoHotkeyPatch().Enable();
                new QuickSlotAmmoCountPatch().Enable();
                new BoundSlotAmmoDropPatch().Enable();
                new BoundSlotAmmoAcceptPatch().Enable();
            });
            Group("usableinit", () => new UsableItemInitPatch().Enable());
            Group("cla", () => ClaCompat.Enable());
            Group("lateguard", () => new ComplexLateUpdateGuardPatch().Enable());
            Group("probe", () => new ComplexLateUpdateProbePatch().Enable());

            LogSource.LogInfo(
                $"[LoadAmmoAnim] ready. style={Style.Value}, animateUnloading={AnimateUnloading.Value}, " +
                $"quickLoad={QuickLoad.Value}, quickBind={QuickBind.Value}, realModels={UseRealModels.Value}, " +
                $"patch groups failed: {failed}; CLA installed: {ClaCompat.IsInstalled}; " +
                $"ItemFactory: {BundleSpec.FactorySource}");
        }
    }
}

using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Manimal.LoadAmmoAnim.Patches
{
    /// <summary>
    /// Catches UnloadMagazineProcess.Start to grab the mag template id + per-round speed
    /// and kick off the BSG unloading animation.
    /// </summary>
    internal sealed class UnloadMagazineStartPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player.PlayerInventoryController.UnloadMagazineProcess), "Start");

        [PatchPrefix]
        private static void Prefix(Player.PlayerInventoryController.UnloadMagazineProcess __instance)
        {
            if (!Plugin.Enabled) return;
            try
            {
                var world = Singleton<GameWorld>.Instance;
                var player = world != null ? world.MainPlayer : null;
                if (player == null || __instance == null) return;
                Driver.OnUnloadStarted(player, __instance);
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogError($"[unloadmag] {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Start() returns the task that resolves when the unloading session ends.</summary>
        [PatchPostfix]
        private static void Postfix(
            Player.PlayerInventoryController.UnloadMagazineProcess __instance,
            Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult> __result)
        {
            if (!Plugin.Enabled) return;
            try
            {
                var world = Singleton<GameWorld>.Instance;
                var player = world != null ? world.MainPlayer : null;
                if (player == null || __instance == null) return;

                Driver.OnUnloadTask(player, __instance, __result);
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogError($"[unloadmag] postfix {e.GetType().Name}: {e.Message}");
            }
        }
    }
}

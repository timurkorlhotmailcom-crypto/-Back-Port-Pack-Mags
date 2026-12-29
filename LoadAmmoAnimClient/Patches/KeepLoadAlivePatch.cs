using System;
using System.Reflection;
using EFT;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Manimal.LoadAmmoAnim.Patches
{
    /// <summary>
    /// Marks the window in which EFT.UI.InventoryScreen.Close() runs. StopProcesses is called
    /// from inside Close() and from LoadMagazine(); only the Close() call must not abort our
    /// running load/unload process.
    /// </summary>
    internal sealed class InventoryScreenCloseFlagPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(InventoryScreen), "Close");

        [PatchPrefix]
        private static void Prefix()
        {
            if (Plugin.Enabled) Driver.InventoryClosing = true;
        }

        [PatchPostfix]
        private static void Postfix()
        {
            // StopProcesses consumed the flag if it ran; clear it in case it did not.
            Driver.InventoryClosing = false;
        }
    }

    /// <summary>
    /// Keeps the magazine loading/unloading process alive when the inventory is closed while
    /// the animation is playing. The process task still finishes the round loop as usual.
    /// </summary>
    internal sealed class StopProcessesKeepLoadPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player.PlayerInventoryController), "StopProcesses");

        [PatchPrefix]
        private static bool Prefix(Player.PlayerInventoryController __instance)
        {
            if (!Plugin.Enabled) return true;
            try
            {
                if (Driver.ShouldKeepLoadOnInventoryClose(__instance)) return false;
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogDebug($"[driver] StopProcesses guard: {e.GetType().Name}: {e.Message}");
            }
            return true;
        }
    }
}

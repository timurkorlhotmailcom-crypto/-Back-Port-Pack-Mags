using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Manimal.LoadAmmoAnim.Patches
{
    /// <summary>
    /// UnloadMagazineProcess.Method_Private_Task_0 is the wait before each round leaves the
    /// magazine. The first wait is held until the unloading draw reaches its loop state so
    /// the first round leaves exactly when the hands get to it. Later waits are the game's
    /// own and their cooldown is copied into the session to keep the loop paced.
    /// </summary>
    internal sealed class UnloadMagazineDelayPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player.PlayerInventoryController.UnloadMagazineProcess), "Method_Private_Task_0");

        [PatchPrefix]
        private static bool Prefix(
            Player.PlayerInventoryController.UnloadMagazineProcess __instance,
            ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!Plugin.Enabled) return true;
            try
            {
                var world = Singleton<GameWorld>.Instance;
                var player = world != null ? world.MainPlayer : null;
                if (player == null || __instance == null) return true;

                var inv = player.InventoryController;
                var owner = __instance._inventoryController;
                if (inv == null || owner == null || inv.Pointer != owner.Pointer) return true;

                var s = Session.TryGet(player);
                if (s == null || !s.IsOurAnimation || !s.Unloading) return true;

                var mag = __instance._magazine;
                if (mag == null || !Driver.SameMagazine(mag, s.Mag)) return true;

                var cooldown = __instance._cooldown;
                if (cooldown > 0f) s.LoadOneAmmoSpeed = cooldown;

                if (!s.FirstRoundPending) return true;
                s.FirstRoundPending = false;

                s.DrawPhasePending = false;
                __result = s.WaitForHands(false);
                Driver.Info($"[driver] first unload round held until the loop is reached (round={Driver.SessionRoundSeconds(s):0.00}s)");
                return false;
            }
            catch (Exception e)
            {
                Driver.Warn($"[driver] unload delay patch: {e.GetType().Name}: {e.Message}");
                return true;
            }
        }
    }
}

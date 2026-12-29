using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Manimal.LoadAmmoAnim.Patches
{
    /// <summary>
    /// LoadMagazineProcess.Method_Private_Task_0 is the per-round wait. On the first round of
    /// a session the wait is extended by the draw clip so a round only appears once the
    /// animation has settled into its loop. The first round of a chained magazine is held
    /// until the swap's draw has reached the loop and one loop cycle has played.
    /// </summary>
    internal sealed class LoadMagazineDrawDelayPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player.PlayerInventoryController.LoadMagazineProcess), "Method_Private_Task_0");

        [PatchPrefix]
        private static bool Prefix(
            Player.PlayerInventoryController.LoadMagazineProcess __instance,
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
                if (s == null || !s.IsOurAnimation || s.Unloading) return true;

                var mag = __instance._magazine;
                if (mag == null) return true;

                // Mag drills shrinks the cooldown as rounds go in; keep the loop in step.
                var cooldown = __instance._cooldown;
                if (cooldown > 0f) s.LoadOneAmmoSpeed = cooldown;

                if (Driver.SameMagazine(mag, s.Mag))
                {
                    if (!s.DrawPhasePending) return true;
                    s.DrawPhasePending = false;

                    var roundMs = Mathf.CeilToInt(Driver.SessionRoundSeconds(s) * 1000f);
                    var drawMs = Mathf.RoundToInt(Driver.LoadDrawSeconds(s) * 1000f);
                    __result = Il2CppSystem.Threading.Tasks.Task.Delay(drawMs + roundMs);
                    Driver.Info($"[driver] first load round delayed by draw+round ({drawMs}+{roundMs}ms)");
                    return false;
                }

                if (s.PendingSwap && !s.PendingFirstRoundDone && Driver.SameMagazine(mag, s.PendingMag))
                {
                    s.PendingFirstRoundDone = true;
                    __result = s.WaitForHands(true);
                    Driver.Info($"[driver] chained mag first round held until its draw reaches the loop");
                    return false;
                }

                return true;
            }
            catch (Exception e)
            {
                Driver.Warn($"[driver] load delay patch: {e.GetType().Name}: {e.Message}");
                return true;
            }
        }
    }
}

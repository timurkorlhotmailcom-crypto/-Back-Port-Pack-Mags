using System;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Manimal.LoadAmmoAnim.Patches
{
    /// <summary>
    /// Lets ammo stacks pass the "bindable item" check so BindResult.Run / BoundItemView
    /// accepts them (the official 1.4.0.0 quick access slots accept ammo stacks).
    /// </summary>
    internal sealed class BindableAmmoPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(InventoryController), "IsAtBindablePlace", new[] { typeof(Item) });

        [PatchPrefix]
        private static bool Prefix(Item item, ref bool __result)
        {
            if (!Plugin.Enabled || Plugin.QuickBind == null || !Plugin.QuickBind.Value) return true;
            try
            {
                if (item != null && item.TryCast<Ammo>() != null)
                {
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    /// <summary>
    /// Quick slot tiles show the remaining round count for bound ammo stacks (the vanilla
    /// QuickSlotItemView only prints resource/medkit values, not stack counts).
    /// </summary>
    internal sealed class QuickSlotAmmoCountPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(QuickSlotItemView), "TryGetResourceText");

        [PatchPrefix]
        private static bool Prefix(Item item, ref string text, ref bool __result)
        {
            if (!Plugin.Enabled) return true;
            try
            {
                var ammo = item != null ? item.TryCast<Ammo>() : null;
                if (ammo != null)
                {
                    // total rounds of this ammo type in the inventory (all carried stacks)
                    text = QuickAmmo.TotalCarried(QuickLoader.LocalPlayer(), ammo).ToString();
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    /// <summary>
    /// Pressing a quick access key whose slot holds an ammo stack is routed to the quick
    /// loader instead of the vanilla quick-use path.
    /// </summary>
    internal sealed class QuickSlotAmmoHotkeyPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(Player), "SetQuickSlotItem");

        [PatchPrefix]
        private static bool Prefix(Player __instance, EBoundItem quickSlot)
        {
            if (!Plugin.Enabled) return true;
            try
            {
                if (QuickLoader.TryInterceptQuickSlot(__instance, quickSlot)) return false;
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogWarning($"[quick] hotkey patch: {e.GetType().Name}: {e.Message}");
            }
            return true;
        }
    }

    /// <summary>Empty quick access slot tiles accept ammo stacks as drop targets.</summary>
    internal sealed class BoundSlotAmmoDropPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(BoundSlotView), "CanAccept");

        [PatchPrefix]
        private static bool Prefix(DragItemContext itemContext, ref bool __result)
        {
            if (!Plugin.Enabled || Plugin.QuickBind == null || !Plugin.QuickBind.Value) return true;
            try
            {
                var item = itemContext != null ? itemContext.Item : null;
                if (item != null && item.TryCast<Ammo>() != null)
                {
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }
    }

    /// <summary>Performs the actual bind when an ammo stack is dropped onto an empty slot tile.</summary>
    internal sealed class BoundSlotAmmoAcceptPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(QuickSlotView), "AcceptItem");

        [PatchPrefix]
        private static bool Prefix(
            QuickSlotView __instance, DragItemContext itemContext, ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!Plugin.Enabled || Plugin.QuickBind == null || !Plugin.QuickBind.Value) return true;
            try
            {
                if (__instance == null) return true;
                // __instance arrives as the base proxy; re-wrap the same native object as the slot view
                var slot = new BoundSlotView(__instance.Pointer);
                if (slot == null) return true;
                var item = itemContext != null ? itemContext.Item : null;
                var ammo = item != null ? item.TryCast<Ammo>() : null;
                if (ammo == null) return true;

                var controller = slot.InventoryController;
                if (controller == null) return true;

                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                if (QuickAmmo.Bind(controller, ammo, slot.BoundIndex))
                    QuickAmmo.Notify($"{QuickAmmo.AmmoLabel(ammo)} bound to slot {QuickAmmo.SlotLabel(slot.BoundIndex)}");
                return false;
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogWarning($"[quick] slot drop: {e.GetType().Name}: {e.Message}");
                return true;
            }
        }
    }
}

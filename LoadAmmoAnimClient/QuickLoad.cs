using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace Manimal.LoadAmmoAnim
{
    /// <summary>
    /// Helpers for the quick-access ammo feature (backport of the Tarkov 1.4.0.0 behaviour:
    /// bind an ammo stack to a quick access slot, hold the slot key and scroll the wheel to
    /// choose the magazine, release to load it).
    /// </summary>
    internal static class QuickAmmo
    {
        public static readonly EBoundItem[] HotkeySlots =
        {
            EBoundItem.Item4, EBoundItem.Item5, EBoundItem.Item6, EBoundItem.Item7,
            EBoundItem.Item8, EBoundItem.Item9, EBoundItem.Item10,
        };

        public static bool Same(Item a, Item b)
        {
            if (a == null || b == null) return false;
            try { return a.Pointer == b.Pointer; }
            catch { return false; }
        }

        public static KeyCode PrimaryKey(EBoundItem slot)
        {
            switch (slot)
            {
                case EBoundItem.Item4: return KeyCode.Alpha4;
                case EBoundItem.Item5: return KeyCode.Alpha5;
                case EBoundItem.Item6: return KeyCode.Alpha6;
                case EBoundItem.Item7: return KeyCode.Alpha7;
                case EBoundItem.Item8: return KeyCode.Alpha8;
                case EBoundItem.Item9: return KeyCode.Alpha9;
                case EBoundItem.Item10: return KeyCode.Alpha0;
                default: return KeyCode.None;
            }
        }

        public static KeyCode PadKey(EBoundItem slot)
        {
            switch (slot)
            {
                case EBoundItem.Item4: return KeyCode.Keypad4;
                case EBoundItem.Item5: return KeyCode.Keypad5;
                case EBoundItem.Item6: return KeyCode.Keypad6;
                case EBoundItem.Item7: return KeyCode.Keypad7;
                case EBoundItem.Item8: return KeyCode.Keypad8;
                case EBoundItem.Item9: return KeyCode.Keypad9;
                case EBoundItem.Item10: return KeyCode.Keypad0;
                default: return KeyCode.None;
            }
        }

        public static string SlotLabel(EBoundItem slot)
        {
            switch (slot)
            {
                case EBoundItem.Item4: return "4";
                case EBoundItem.Item5: return "5";
                case EBoundItem.Item6: return "6";
                case EBoundItem.Item7: return "7";
                case EBoundItem.Item8: return "8";
                case EBoundItem.Item9: return "9";
                case EBoundItem.Item10: return "0";
                default: return slot.ToString();
            }
        }

        // The hotkey loading is silent on the HUD; only the vanilla magazine selector strip
        // (when the game's quick access panel is available) is shown.
        public static void Notify(string text)
        {
        }

        /// <summary>
        /// Collects magazines and ammo stacks carried by the player: tactical rig, pockets,
        /// backpack and secure container.
        /// </summary>
        public static void CollectRigAndPockets(Player player, List<Magazine> mags, List<Ammo> ammos)
        {
            if (player == null) return;

            InventoryEquipment equipment = null;
            try { equipment = player.Inventory != null ? player.Inventory.Equipment : null; } catch { }
            if (equipment == null) return;

            CollectContainer(equipment, EquipmentSlot.TacticalVest, mags, ammos);
            CollectContainer(equipment, EquipmentSlot.Pockets, mags, ammos);
            CollectContainer(equipment, EquipmentSlot.Backpack, mags, ammos);
            CollectContainer(equipment, EquipmentSlot.SecuredContainer, mags, ammos);
        }

        private static void CollectContainer(
            InventoryEquipment equipment, EquipmentSlot slotName, List<Magazine> mags, List<Ammo> ammos)
        {
            CompoundItem root = null;
            try
            {
                var slot = equipment.GetSlot(slotName);
                var item = slot != null ? slot.ContainedItem : null;
                root = item != null ? item.TryCast<CompoundItem>() : null;
            }
            catch { }
            if (root == null) return;

            try
            {
                var grids = root.Grids;
                if (grids != null)
                {
                    for (var i = 0; i < grids.Length; i++)
                    {
                        var grid = grids[i];
                        if (grid == null) continue;
                        Il2CppSystem.Collections.Generic.IEnumerable<Item> items;
                        try { items = grid.Items; } catch { continue; }
                        if (items == null) continue;
                        foreach (var item in items) Add(item, mags, ammos);
                    }
                }
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] grid scan failed: {e.GetType().Name}: {e.Message}");
            }

            try
            {
                var slots = root.Slots;
                if (slots != null)
                {
                    for (var i = 0; i < slots.Length; i++)
                    {
                        var s = slots[i];
                        if (s != null) Add(s.ContainedItem, mags, ammos);
                    }
                }
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] slot scan failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void Add(Item item, List<Magazine> mags, List<Ammo> ammos)
        {
            if (item == null) return;
            var mag = item.TryCast<Magazine>();
            if (mag != null)
            {
                mags.Add(mag);
                return;
            }
            var ammo = item.TryCast<Ammo>();
            if (ammo != null) ammos.Add(ammo);
        }

        public static bool IsCandidate(Magazine mag, Ammo ammo)
        {
            if (mag == null || ammo == null) return false;
            try
            {
                if (mag.Count >= mag.MaxCount) return false;
                if (mag.IsMagazineWithBelt || mag.IsMagazineForStationaryWeapon) return false;
                if (mag.ReloadMagType != Weapon.EReloadMode.ExternalMagazine) return false;
                return mag.CheckCompatibility(ammo);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>All carried magazines that can take rounds from this ammo stack and are not full.</summary>
        public static List<Magazine> Candidates(Player player, Ammo ammo)
        {
            var result = new List<Magazine>();
            if (player == null || ammo == null) return result;
            var mags = new List<Magazine>();
            var ammos = new List<Ammo>();
            CollectRigAndPockets(player, mags, ammos);
            foreach (var mag in mags)
            {
                if (IsCandidate(mag, ammo)) result.Add(mag);
            }
            return result;
        }

        public static bool IsCarried(Player player, Item item)
        {
            if (player == null || item == null) return false;
            var mags = new List<Magazine>();
            var ammos = new List<Ammo>();
            CollectRigAndPockets(player, mags, ammos);
            foreach (var a in ammos) if (Same(a, item)) return true;
            foreach (var m in mags) if (Same(m, item)) return true;
            return false;
        }

        /// <summary>Total rounds of the given ammo template carried in rig, pockets, backpack and secure container.</summary>
        public static int CarriedAmmoCount(Player player, string templateId)
        {
            if (player == null || string.IsNullOrEmpty(templateId)) return 0;
            var mags = new List<Magazine>();
            var ammos = new List<Ammo>();
            CollectRigAndPockets(player, mags, ammos);
            int total = 0;
            foreach (var a in ammos)
            {
                try
                {
                    if (a.StringTemplateId == templateId) total += a.StackObjectsCount;
                }
                catch { }
            }
            return total;
        }

        /// <summary>
        /// Total rounds of this ammo's template carried by the player (all stacks in rig, pockets,
        /// backpack and secure container). Falls back to the stack's own count when the player or
        /// the template is unavailable.
        /// </summary>
        public static int TotalCarried(Player player, Ammo ammo)
        {
            if (ammo == null) return 0;
            int own = 0;
            try { own = ammo.StackObjectsCount; } catch { }
            if (player == null) return own;
            string templateId = null;
            try { templateId = ammo.StringTemplateId; } catch { }
            if (string.IsNullOrEmpty(templateId)) return own;
            int total = CarriedAmmoCount(player, templateId);
            return total > 0 ? total : own;
        }

        public static string MagLabel(Magazine mag)
        {
            if (mag == null) return "?";
            string name;
            try { name = mag.StringTemplateId; } catch { name = "?"; }
            int count = 0, max = 0;
            try { count = mag.Count; max = mag.MaxCount; } catch { }
            return $"{name} [{count}/{max}]";
        }

        public static string AmmoLabel(Ammo ammo)
        {
            if (ammo == null) return "?";
            string name;
            try { name = ammo.StringTemplateId; } catch { name = "?"; }
            int count = 0;
            try { count = ammo.StackObjectsCount; } catch { }
            return $"{name} x{count}";
        }

        /// <summary>
        /// Binds an item to a quick access slot the same way the inventory UI does:
        /// BindResult.Run + the controller's network transaction.
        /// </summary>
        public static bool Bind(InventoryController controller, Item item, EBoundItem slot)
        {
            if (controller == null || item == null) return false;
            try
            {
                var result = BindResult.Run(controller, item, slot, false);
                if (result == null)
                {
                    Driver.Warn($"[quick] bind failed: BindResult.Run returned null (slot {slot})");
                    return false;
                }

                bool ok;
                try { ok = result.Succeeded; } catch { ok = result.Failed == false; }
                if (!ok)
                {
                    string err = "?";
                    try { err = result.Error != null ? result.Error.ToString() : "?"; } catch { }
                    Driver.Warn($"[quick] bind rejected for {item.StringTemplateId} -> {slot}: {err}");
                    return false;
                }

                try
                {
                    Diz.LanguageExtensions.OperationResult op = result;
                    controller.TryRunNetworkTransaction(op, null);
                    Driver.Info($"[quick] bound {item.StringTemplateId} to quick slot {SlotLabel(slot)}");
                    return true;
                }
                catch (Exception e)
                {
                    Driver.Warn($"[quick] bind transaction: {e.GetType().Name}: {e.Message}");
                    return false;
                }
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] bind threw: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Raid-side quick ammo behaviour, modelled after the official Tarkov 1.4.0.0 flow:
    ///   - press and hold the slot key of a bound ammo stack: the magazine selector opens
    ///     (the game's own AmmoSelector strip under the hotbar when available);
    ///   - scroll the mouse wheel to pick the magazine you want to fill;
    ///   - release the key: the chosen magazine is loaded first, then the remaining carried
    ///     magazines, until the ammo stack is depleted.
    /// Alt+4..0 binds the hovered ammo stack in the inventory.
    /// </summary>
    internal static class QuickLoader
    {
        private const float WheelDebounce = 0.07f;
        private const float UiReactionDelay = 0.03f;

        private static IntPtr _playerPtr;

        // auto-load session
        private static bool _autoActive;
        private static Ammo _ammo;
        private static string _ammoTemplateId;
        private static Magazine _currentMag;
        private static Il2CppSystem.Threading.Tasks.Task _task;
        private static float _taskStartedAt;
        private static readonly HashSet<IntPtr> Tried = new HashSet<IntPtr>();

        // chosen magazine waiting for the running animation to finish
        private static bool _pendingStart;
        private static EBoundItem _pendingSlot;
        private static Ammo _pendingAmmo;
        private static IntPtr _pendingPreferredMag;
        private static float _pendingSince;

        // selection mode (hotkey held, wheel picks the magazine)
        private static bool _selecting;
        private static EBoundItem _selSlot;
        private static Ammo _selAmmo;
        private static float _selSince;
        private static List<Magazine> _selCandidates;
        private static int _selIndex;
        private static IntPtr _selMagPtr;
        private static EFT.UI.AmmoSelector _selUi;
        private static Il2CppSystem.Threading.Tasks.Task<Item> _selUiTask;
        private static int _selUiLastIndex;
        private static int _pendingWheelDir;
        private static float _pendingWheelAt;
        private static float _lastWheelAt;

        // magazine chosen with the wheel (remembered per ammo stack)
        private static IntPtr _selectedAmmoPtr;
        private static IntPtr _selectedMagPtr;

        // hotkey still held after the selection (wheel switches the next magazine while loading)
        private static EBoundItem _heldSlot = (EBoundItem)(-1);
        private static Ammo _heldAmmo;
        private static float _heldSince;
        private static float _lastBindAt;

        public static void Reset()
        {
            CloseSelectorUi(null, false);
            _autoActive = false;
            _ammo = null;
            _ammoTemplateId = null;
            _currentMag = null;
            _task = null;
            _pendingStart = false;
            _pendingAmmo = null;
            _pendingPreferredMag = IntPtr.Zero;
            _selecting = false;
            _selAmmo = null;
            _selCandidates = null;
            _selUi = null;
            _selUiTask = null;
            _pendingWheelDir = 0;
            _heldSlot = (EBoundItem)(-1);
            _heldAmmo = null;
            Tried.Clear();
        }

        /// <summary>Called when the loading animation is cancelled (e.g. the player started sprinting).</summary>
        public static void CancelAutoLoad()
        {
            if (_autoActive || _pendingStart || _selecting) Reset();
        }

        private static void ResetIfPlayerChanged(Player player)
        {
            var ptr = player != null ? player.Pointer : IntPtr.Zero;
            if (ptr == _playerPtr) return;
            _playerPtr = ptr;
            Reset();
            _selectedAmmoPtr = IntPtr.Zero;
            _selectedMagPtr = IntPtr.Zero;
        }

        internal static Player LocalPlayer()
        {
            try
            {
                var world = Singleton<GameWorld>.Instance;
                return world != null ? world.MainPlayer : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// Clears PlayerInventoryController._nextProcessLocked so LoadMagazine / LoadAmmoByType can run
        /// while the inventory screen is closed.
        /// </summary>
        private static void UnlockBackgroundProcess(Player player)
        {
            try
            {
                var inv = player != null ? player.InventoryController : null;
                var pc = inv != null ? inv.TryCast<Player.PlayerInventoryController>() : null;
                if (pc != null && pc._nextProcessLocked) pc._nextProcessLocked = false;
            }
            catch { }
        }

        private static bool IsBoundAmmo(InventoryController controller, EBoundItem slot, out Ammo ammo)
        {
            ammo = null;
            try
            {
                var inv = controller != null ? controller.Inventory : null;
                var fast = inv != null ? inv.FastAccess : null;
                if (fast == null) return false;
                var item = fast.GetBoundItem(slot);
                if (item == null) return false;
                ammo = item.TryCast<Ammo>();
                return ammo != null;
            }
            catch
            {
                ammo = null;
                return false;
            }
        }

        /// <summary>
        /// Called from the Player.SetQuickSlotItem prefix. Returns true when the slot holds an
        /// ammo stack and the press was consumed by the quick-loader.
        /// </summary>
        public static bool TryInterceptQuickSlot(Player player, EBoundItem slot)
        {
            if (player == null || !Plugin.Enabled) return false;
            if (Plugin.QuickLoad == null || !Plugin.QuickLoad.Value) return false;
            if (Array.IndexOf(QuickAmmo.HotkeySlots, slot) < 0) return false;

            Ammo ammo;
            if (!IsBoundAmmo(player.InventoryController, slot, out ammo)) return false;

            OnHotkeyPressed(player, slot, ammo);
            return true;
        }

        public static void OnHotkeyPressed(Player player, EBoundItem slot, Ammo ammo)
        {
            if (player == null || ammo == null) return;
            ResetIfPlayerChanged(player);

            Driver.Info($"[quick] hotkey {QuickAmmo.SlotLabel(slot)} pressed: ammo={QuickAmmo.AmmoLabel(ammo)}");

            if (_autoActive && QuickAmmo.Same(_ammo, ammo))
            {
                // already loading this ammo; the wheel still switches the next magazine
                _heldSlot = slot;
                _heldAmmo = ammo;
                _heldSince = Time.unscaledTime;
                return;
            }

            if (_selecting) return;

            BeginSelection(player, slot, ammo);
        }

        public static void Tick()
        {
            var player = LocalPlayer();
            ResetIfPlayerChanged(player);
            if (player == null || !Plugin.Enabled)
            {
                if (_autoActive || _pendingStart || _selecting) Reset();
                return;
            }

            // The game locks "the next process" while the inventory screen is closed
            // (InventoryScreen.Close sets PlayerInventoryController._nextProcessLocked = true,
            // WaitForProcess then fails with "Next process is locked."). Quick loading is meant
            // to work with the inventory closed, so keep the gate open for our own session.
            if (_autoActive || _pendingStart) UnlockBackgroundProcess(player);

            try { TickSlotCounts(player); } catch (Exception e) { Driver.Warn($"[quick] count tick: {e.Message}"); }
            try { TickBindHotkey(player); } catch (Exception e) { Driver.Warn($"[quick] bind tick: {e.Message}"); }
            try { TickSelection(player); } catch (Exception e) { Driver.Warn($"[quick] selection tick: {e.Message}"); }
            try { TickHeldWhileLoading(player); } catch (Exception e) { Driver.Warn($"[quick] held tick: {e.Message}"); }
            try { TickAutoLoad(player); } catch (Exception e) { Driver.Warn($"[quick] auto tick: {e.Message}"); }
        }

        // ---- Alt + digit binding while hovering an ammo stack in the inventory ----

        private static void TickBindHotkey(Player player)
        {
            if (Plugin.QuickBind == null || !Plugin.QuickBind.Value) return;
            if (!player.IsInventoryOpened) return;
            if (!Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt)) return;
            if (Time.unscaledTime - _lastBindAt < 0.15f) return;

            foreach (var slot in QuickAmmo.HotkeySlots)
            {
                var key = QuickAmmo.PrimaryKey(slot);
                if (!Input.GetKeyDown(key) && !Input.GetKeyDown(QuickAmmo.PadKey(slot))) continue;

                _lastBindAt = Time.unscaledTime;

                Item hovered = null;
                try
                {
                    var ctx = ItemUiContext.Instance != null ? ItemUiContext.Instance.CurrentItemContext : null;
                    hovered = ctx != null ? ctx.Item : null;
                }
                catch { }

                var ammo = hovered != null ? hovered.TryCast<Ammo>() : null;
                if (ammo == null)
                {
                    Driver.Info($"[quick] Alt+{QuickAmmo.SlotLabel(slot)}: no ammo stack under the cursor");
                    return;
                }

                if (QuickAmmo.Bind(player.InventoryController, ammo, slot))
                    Driver.Info($"[quick] bound {QuickAmmo.AmmoLabel(ammo)} to slot {QuickAmmo.SlotLabel(slot)}");
                return;
            }
        }

        // ---- hold hotkey + wheel -> choose the magazine; release -> load it ----

        private static bool IsHeldDown(EBoundItem slot, float since)
        {
            try
            {
                if (Input.GetKey(QuickAmmo.PrimaryKey(slot)) || Input.GetKey(QuickAmmo.PadKey(slot))) return true;
            }
            catch { }
            // key-up may come through the input system a frame late; keep a short grace window
            return Time.unscaledTime - since < 0.25f;
        }

        private static float WheelDelta()
        {
            try { return Input.mouseScrollDelta.y; }
            catch { return 0f; }
        }

        private static int CurrentSelectionIndex()
        {
            if (_selUi != null)
            {
                try { return _selUi.SelectedMagIndex; } catch { }
            }
            return _selIndex;
        }

        private static void BeginSelection(Player player, EBoundItem slot, Ammo ammo)
        {
            List<Magazine> candidates;
            try { candidates = QuickAmmo.Candidates(player, ammo); }
            catch (Exception e)
            {
                Driver.Warn($"[quick] candidate scan: {e.GetType().Name}: {e.Message}");
                return;
            }

            if (candidates.Count == 0)
            {
                Driver.Info($"[quick] hotkey {QuickAmmo.SlotLabel(slot)}: no magazines to load with {QuickAmmo.AmmoLabel(ammo)}");
                return;
            }

            int idx = 0;
            if (_selectedAmmoPtr == ammo.Pointer && _selectedMagPtr != IntPtr.Zero)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].Pointer == _selectedMagPtr) { idx = i; break; }
                }
            }

            _selecting = true;
            _selSlot = slot;
            _selAmmo = ammo;
            _selSince = Time.unscaledTime;
            _selCandidates = candidates;
            _selIndex = idx;
            _selMagPtr = candidates[idx].Pointer;
            _pendingWheelDir = 0;
            _selUi = null;
            _selUiTask = null;

            Driver.Info($"[quick] hold {QuickAmmo.SlotLabel(slot)}: {candidates.Count} magazine(s) available, scroll to choose");
            for (int i = 0; i < candidates.Count; i++)
                Driver.Info($"[quick]   #{i + 1}: {QuickAmmo.MagLabel(candidates[i])}");

            // show the game's own selector strip under the hotbar (the one weapon quick reload uses)
            try
            {
                _selUi = ShowSelectorUi(player, slot, candidates, idx, out _selUiTask);
                if (_selUi != null)
                {
                    _selUiLastIndex = CurrentSelectionIndex();
                    _selIndex = _selUiLastIndex;
                    if (_selIndex >= 0 && _selIndex < candidates.Count) _selMagPtr = candidates[_selIndex].Pointer;
                }
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] selector UI: {e.GetType().Name}: {e.Message}");
                _selUi = null;
                _selUiTask = null;
            }
        }

        private static EFT.UI.AmmoSelector ShowSelectorUi(
            Player player, EBoundItem slot, List<Magazine> candidates, int initialIndex,
            out Il2CppSystem.Threading.Tasks.Task<Item> task)
        {
            task = null;
            try
            {
                var panel = FindActivePanel();
                if (panel == null)
                {
                    Driver.Info("[quick] selector UI: no active quick access panel in the scene (silent selection)");
                    return null;
                }

                var ui = panel.ammoSelector;
                if (ui == null || ui.IsShown) return null;

                Vector2 pos = default;
                try
                {
                    pos = SlotScreenPosition(panel, slot);
                }
                catch (Exception e)
                {
                    Driver.Warn($"[quick] selector position: {e.GetType().Name}: {e.Message}");
                }

                var list = new Il2CppSystem.Collections.Generic.List<Item>(candidates.Count);
                for (int i = 0; i < candidates.Count; i++) list.Add(candidates[i]);

                task = ui.ShowAcceptableMags(list, player.InventoryController, pos, panel._insurance);
                if (task == null) return null;

                if (initialIndex > 0)
                {
                    try
                    {
                        for (int i = 0; i < initialIndex; i++) ui.SelectNext();
                    }
                    catch { }
                }

                Driver.Info($"[quick] selector UI shown (index={ui.SelectedMagIndex}, pos={pos.x:0},{pos.y:0})");
                return ui;
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] ShowAcceptableMags failed: {e.GetType().Name}: {e.Message}");
                task = null;
                return null;
            }
        }

        /// <summary>The quick access hotbar panel that is currently shown in the scene (raid HUD or inventory).</summary>
        private static InventoryScreenQuickAccessPanel FindActivePanel()
        {
            try
            {
                var panels = Resources.FindObjectsOfTypeAll<InventoryScreenQuickAccessPanel>();
                if (panels == null) return null;
                for (int i = 0; i < panels.Length; i++)
                {
                    var p = panels[i];
                    if (p == null) continue;
                    bool active;
                    try { active = p.gameObject.activeInHierarchy; } catch { continue; }
                    if (!active) continue;
                    EFT.UI.AmmoSelector selector;
                    try { selector = p.ammoSelector; } catch { continue; }
                    if (selector == null) continue;
                    return p;
                }
            }
            catch { }
            return null;
        }

        // ---- round count on the quick slot tile of a bound ammo stack ----

        private static InventoryScreenQuickAccessPanel _countPanel;
        private static EFT.UI.DragAndDrop.QuickSlotItemView[] _countViews;
        private static float _countRescanAt;
        private static float _countRefreshAt;
        private static readonly Dictionary<string, int> CountCache = new Dictionary<string, int>();

        private static void TickSlotCounts(Player player)
        {
            var now = Time.unscaledTime;
            if (_countPanel == null || now >= _countRescanAt)
            {
                _countRescanAt = now + 0.5f;
                _countPanel = FindActivePanel();
                try
                {
                    _countViews = _countPanel != null
                        ? _countPanel.GetComponentsInChildren<EFT.UI.DragAndDrop.QuickSlotItemView>(true)
                        : null;
                }
                catch { _countViews = null; }
                _countRefreshAt = 0f;
            }
            if (_countViews == null || _countViews.Length == 0) return;
            if (now < _countRefreshAt) return;
            _countRefreshAt = now + 0.15f;
            CountCache.Clear();

            for (int i = 0; i < _countViews.Length; i++)
            {
                var v = _countViews[i];
                if (v == null) continue;
                Item item = null;
                try { item = v.Item; } catch { }
                var ammo = item != null ? item.TryCast<Ammo>() : null;
                if (ammo == null) continue;
                try
                {
                    var label = v._resourceValue;
                    if (label == null) continue;
                    // total rounds of this ammo type carried in the inventory (all stacks),
                    // like the official quick access ammo tile
                    var templateId = ammo.StringTemplateId;
                    if (!CountCache.TryGetValue(templateId, out var total))
                    {
                        total = QuickAmmo.TotalCarried(player, ammo);
                        CountCache[templateId] = total;
                    }
                    var text = total.ToString();
                    if (label.text != text) label.text = text;
                    // the round count is drawn white, like the vanilla stack count on item tiles
                    var c = label.color;
                    if (c.r < 0.99f || c.g < 0.99f || c.b < 0.99f || c.a < 0.99f) label.color = Color.white;
                }
                catch { }
            }
        }

        /// <summary>Screen position of the hotbar tile for the slot (the selector strip opens below it).</summary>
        private static Vector2 SlotScreenPosition(InventoryScreenQuickAccessPanel panel, EBoundItem slot)
        {
            try
            {
                var views = panel.GetComponentsInChildren<EFT.UI.DragAndDrop.QuickSlotView>(true);
                if (views != null)
                {
                    for (int i = 0; i < views.Length; i++)
                    {
                        var v = views[i];
                        if (v == null) continue;
                        bool match;
                        try { match = v.BoundIndex == slot; } catch { continue; }
                        if (!match) continue;
                        return RectTransformUtility.WorldToScreenPoint(null, v.transform.position);
                    }
                }
            }
            catch { }
            try
            {
                return RectTransformUtility.WorldToScreenPoint(null, panel.transform.position);
            }
            catch { return default; }
        }

        private static void CloseSelectorUi(Item result, bool setResult)
        {
            var ui = _selUi;
            var task = _selUiTask;
            _selUi = null;
            _selUiTask = null;
            if (ui == null) return;
            try
            {
                if (setResult)
                {
                    ui.SetResult(result);
                }
                else
                {
                    try { if (task == null || !task.IsCompleted) ui.SetResult(null); } catch { }
                }
            }
            catch { }
            try { ui.Close(); } catch { }
        }

        private static void TickSelection(Player player)
        {
            if (!_selecting) return;

            bool cancel = false;
            try
            {
                if (player.IsInventoryOpened) cancel = true;
                if (IsSprinting(player)) cancel = true;
            }
            catch { }

            // the vanilla selector can also be confirmed/cancelled by a mouse click or R/X
            if (_selUi != null)
            {
                bool uiClosed = false;
                try { uiClosed = !_selUi.IsShown; } catch { uiClosed = true; }
                bool taskDone = false;
                try { taskDone = _selUiTask != null && _selUiTask.IsCompleted; } catch { taskDone = true; }

                if (uiClosed || taskDone)
                {
                    Item picked = null;
                    try
                    {
                        if (_selUiTask != null && _selUiTask.IsCompleted) picked = _selUiTask.Result;
                    }
                    catch { }
                    var pickedMag = picked != null ? picked.TryCast<Magazine>() : null;
                    if (pickedMag == null)
                    {
                        // closed with X / Esc: cancel the selection
                        CloseSelectorUi(null, false);
                        _selecting = false;
                        Driver.Info($"[quick] selection cancelled ({QuickAmmo.SlotLabel(_selSlot)})");
                        return;
                    }
                    CloseSelectorUi(pickedMag, true);
                    FinishSelection(player, pickedMag);
                    return;
                }
            }

            if (cancel)
            {
                CloseSelectorUi(null, false);
                _selecting = false;
                Driver.Info($"[quick] selection cancelled ({QuickAmmo.SlotLabel(_selSlot)})");
                return;
            }

            // mouse wheel
            float scroll = WheelDelta();
            if (Mathf.Abs(scroll) > 0.01f && Time.unscaledTime - _lastWheelAt >= WheelDebounce)
            {
                _lastWheelAt = Time.unscaledTime;
                _pendingWheelDir = scroll > 0f ? -1 : 1;
                _pendingWheelAt = Time.unscaledTime;
            }

            if (_selUi != null)
            {
                // let the game's selector handle the wheel itself if it is wired to input;
                // otherwise advance it ourselves after a short delay
                int nowIdx = CurrentSelectionIndex();
                if (_pendingWheelDir != 0 && Time.unscaledTime - _pendingWheelAt >= UiReactionDelay)
                {
                    int dir = _pendingWheelDir;
                    _pendingWheelDir = 0;
                    if (nowIdx == _selUiLastIndex)
                    {
                        try
                        {
                            if (dir > 0) _selUi.SelectNext(); else _selUi.SelectPrev();
                        }
                        catch { }
                        nowIdx = CurrentSelectionIndex();
                    }
                }
                _selUiLastIndex = nowIdx;
                _selIndex = nowIdx;
            }
            else if (_pendingWheelDir != 0)
            {
                int dir = _pendingWheelDir;
                _pendingWheelDir = 0;
                int count = _selCandidates.Count;
                _selIndex = ((_selIndex + dir) % count + count) % count;
            }

            if (_selIndex < 0) _selIndex = 0;
            if (_selIndex >= _selCandidates.Count) _selIndex = _selCandidates.Count - 1;
            _selMagPtr = _selCandidates[_selIndex].Pointer;

            if (!IsHeldDown(_selSlot, _selSince))
            {
                var chosen = _selCandidates[_selIndex];
                if (_selUi != null)
                {
                    var uiChosen = chosen;
                    try
                    {
                        var sel = _selUi.GetSelectedMagazine();
                        var m = sel != null ? sel.TryCast<Magazine>() : null;
                        if (m != null) uiChosen = m;
                    }
                    catch { }
                    chosen = uiChosen;
                    CloseSelectorUi(chosen, true);
                }
                FinishSelection(player, chosen);
            }
        }

        private static void FinishSelection(Player player, Magazine chosen)
        {
            var slot = _selSlot;
            var ammo = _selAmmo;
            _selecting = false;
            _selCandidates = null;
            _selAmmo = null;

            if (chosen == null)
            {
                Driver.Info($"[quick] selection finished without a magazine ({QuickAmmo.SlotLabel(slot)})");
                return;
            }

            _selectedAmmoPtr = ammo.Pointer;
            _selectedMagPtr = chosen.Pointer;

            Driver.Info($"[quick] chosen magazine for slot {QuickAmmo.SlotLabel(slot)}: {QuickAmmo.MagLabel(chosen)} ({chosen.StringTemplateId})");

            // keep the "held" state so the wheel can still pick the next magazine while loading
            _heldSlot = slot;
            _heldAmmo = ammo;
            _heldSince = Time.unscaledTime;

            _pendingStart = true;
            _pendingSlot = slot;
            _pendingAmmo = ammo;
            _pendingPreferredMag = chosen.Pointer;
            _pendingSince = Time.unscaledTime;
        }

        private static bool IsSprinting(Player player)
        {
            try
            {
                if (player == null) return false;
                if (player.CurrentStateName == EPlayerState.Sprint) return true;
                return player.IsSprintEnabled;
            }
            catch { return false; }
        }

        // ---- wheel while the hotkey is still held during loading: choose the next magazine ----

        private static void TickHeldWhileLoading(Player player)
        {
            if (_selecting || !_autoActive) return;
            if ((int)_heldSlot < 0 || _heldAmmo == null) return;

            if (!IsHeldDown(_heldSlot, _heldSince))
            {
                _heldSlot = (EBoundItem)(-1);
                _heldAmmo = null;
                return;
            }

            float scroll = WheelDelta();
            if (Mathf.Abs(scroll) < 0.01f) return;
            if (Time.unscaledTime - _lastWheelAt < WheelDebounce) return;
            _lastWheelAt = Time.unscaledTime;

            var candidates = QuickAmmo.Candidates(player, _heldAmmo);
            if (_currentMag != null) candidates.RemoveAll(m => QuickAmmo.Same(m, _currentMag));
            candidates.RemoveAll(m => Tried.Contains(m.Pointer));
            if (candidates.Count == 0) return;

            int idx = candidates.FindIndex(m => m.Pointer == _selectedMagPtr);
            int dir = scroll > 0f ? -1 : 1;
            if (_selectedAmmoPtr != _heldAmmo.Pointer || idx < 0) idx = 0;
            else idx = ((idx + dir) % candidates.Count + candidates.Count) % candidates.Count;

            _selectedAmmoPtr = _heldAmmo.Pointer;
            _selectedMagPtr = candidates[idx].Pointer;
            Driver.Info($"[quick] wheel: next magazine #{idx + 1}/{candidates.Count} = {QuickAmmo.MagLabel(candidates[idx])}");
        }

        // ---- auto-load state machine ----

        private static string DescribeTask(Il2CppSystem.Threading.Tasks.Task task)
        {
            if (task == null) return "null";
            try
            {
                if (!task.IsCompleted) return "running";
                if (task.IsFaulted) return "faulted: " + (task.Exception != null ? task.Exception.Message : "?");
                if (task.IsCanceled) return "canceled";
                var typed = task.TryCast<Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult>>();
                if (typed != null)
                {
                    var r = typed.Result;
                    if (r == null) return "completed(null result)";
                    return $"completed succeed={r.Succeed} error='{r.Error}' code={r.ErrorCode}";
                }
                return "completed";
            }
            catch (Exception e)
            {
                return $"completed, reading result threw {e.GetType().Name}: {e.Message}";
            }
        }

        private static void TickAutoLoad(Player player)
        {
            if (_selecting) return;

            if (_pendingStart)
            {
                if (_pendingAmmo == null || Time.unscaledTime - _pendingSince > 10f)
                {
                    _pendingStart = false;
                    return;
                }

                // let a running animation finish before starting our own session
                if (Driver.IsAnimating(player)) return;

                _pendingStart = false;
                StartAutoLoad(player, _pendingSlot, _pendingAmmo, _pendingPreferredMag);
                return;
            }

            if (!_autoActive) return;

            if (_ammo == null || _currentMag == null)
            {
                Driver.Info("[quick] auto-load has no magazine - stopping");
                Reset();
                return;
            }

            bool completed;
            try { completed = _task == null || _task.IsCompleted; }
            catch { completed = true; }
            if (!completed)
            {
                // failsafe: a task that never resolves ends the session after a generous timeout
                if (Time.unscaledTime - _taskStartedAt > 900f)
                {
                    Driver.Warn("[quick] auto-load task timed out - stopping");
                    Reset();
                }
                return;
            }

            int count = 0, max = 0;
            try { count = _currentMag.Count; max = _currentMag.MaxCount; } catch { }
            int ammoLeft = QuickAmmo.CarriedAmmoCount(player, _ammoTemplateId);

            bool filled = max > 0 && count >= max;
            Driver.Info($"[quick] mag finished: {QuickAmmo.MagLabel(_currentMag)} filled={filled} ammoLeft={ammoLeft} task={DescribeTask(_task)}");

            if (filled && ammoLeft > 0)
            {
                var next = PickNextMag(player);
                if (next != null)
                {
                    StartMag(player, next);
                    return;
                }
                Driver.Info("[quick] no more magazines to load - stopping");
            }

            Reset();
        }

        private static void StartAutoLoad(Player player, EBoundItem slot, Ammo ammo, IntPtr selectedMagPtr)
        {
            var mags = new List<Magazine>();
            var ammos = new List<Ammo>();
            QuickAmmo.CollectRigAndPockets(player, mags, ammos);

            string ammoTemplate = null;
            try { ammoTemplate = ammo.StringTemplateId; } catch { }
            bool carried = false;
            foreach (var a in ammos) if (QuickAmmo.Same(a, ammo)) { carried = true; break; }
            if (!carried)
            {
                Driver.Info($"[quick] hotkey {QuickAmmo.SlotLabel(slot)}: ammo stack is not carried - ignored (scanned {ammos.Count} ammo stack(s))");
                return;
            }

            _autoActive = true;
            _ammo = ammo;
            _ammoTemplateId = ammoTemplate;
            _currentMag = null;
            _task = null;
            Tried.Clear();

            if (!StartNext(player, selectedMagPtr))
            {
                int incomp = 0, full = 0, wrongType = 0, compat = 0;
                foreach (var m in mags)
                {
                    try
                    {
                        if (m.Count >= m.MaxCount) { full++; continue; }
                        if (m.IsMagazineWithBelt || m.IsMagazineForStationaryWeapon ||
                            m.ReloadMagType != Weapon.EReloadMode.ExternalMagazine) { wrongType++; continue; }
                        if (m.CheckCompatibility(ammo)) compat++; else incomp++;
                    }
                    catch { incomp++; }
                }
                Driver.Info($"[quick] hotkey {QuickAmmo.SlotLabel(slot)}: no candidates for {QuickAmmo.AmmoLabel(ammo)} " +
                            $"(mags={mags.Count}, compatible-not-full={compat}, full={full}, other-type={wrongType}, incompatible={incomp}, ammo-stacks={ammos.Count})");
                Reset();
            }
        }

        private static Magazine PickNextMag(Player player)
        {
            var candidates = QuickAmmo.Candidates(player, _ammo);
            // a magazine picked with the mouse wheel while the current one was loading goes first
            if (_selectedAmmoPtr == (_ammo != null ? _ammo.Pointer : IntPtr.Zero) && _selectedMagPtr != IntPtr.Zero)
            {
                foreach (var mag in candidates)
                {
                    if (mag.Pointer != _selectedMagPtr) continue;
                    if (Tried.Contains(mag.Pointer)) continue;
                    if (_currentMag != null && QuickAmmo.Same(mag, _currentMag)) continue;
                    return mag;
                }
            }
            foreach (var mag in candidates)
            {
                if (Tried.Contains(mag.Pointer)) continue;
                if (_currentMag != null && QuickAmmo.Same(mag, _currentMag)) continue;
                return mag;
            }
            return null;
        }

        private static bool StartNext(Player player, IntPtr preferredMagPtr)
        {
            var candidates = QuickAmmo.Candidates(player, _ammo);
            if (candidates.Count == 0) return false;

            Magazine pick = null;
            if (preferredMagPtr != IntPtr.Zero)
            {
                foreach (var mag in candidates)
                {
                    if (mag.Pointer == preferredMagPtr) { pick = mag; break; }
                }
            }
            if (pick == null)
            {
                foreach (var mag in candidates)
                {
                    if (!Tried.Contains(mag.Pointer)) { pick = mag; break; }
                }
            }
            if (pick == null) return false;

            Tried.Add(pick.Pointer);
            _currentMag = pick;
            if (!StartMag(player, pick))
            {
                _currentMag = null;
                return false;
            }
            return true;
        }

        private static bool StartMag(Player player, Magazine mag)
        {
            var controller = player != null ? player.InventoryController : null;
            var pc = controller != null ? controller.TryCast<Player.PlayerInventoryController>() : null;
            if (pc == null)
            {
                Driver.Warn("[quick] player inventory controller is not a PlayerInventoryController");
                return false;
            }

            int want;
            try
            {
                want = Mathf.Min(mag.MaxCount - mag.Count, _ammo.StackObjectsCount);
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] load size: {e.Message}");
                return false;
            }
            if (want <= 0) return false;

            string label = QuickAmmo.MagLabel(mag);
            UnlockBackgroundProcess(player);

            // Primary path (as in 2.7.0): the vanilla inventory context-menu flow
            // (ItemUiContext.LoadAmmoByType) - it finds the carried ammo stacks of this type and
            // runs the per-round PlayerInventoryController.LoadMagazineProcess, which drives the
            // loading animation (one round per loop) through our patches.
            try
            {
                var ui = ItemUiContext.Instance;
                if (ui != null && !string.IsNullOrEmpty(_ammoTemplateId))
                {
                    var task = ui.LoadAmmoByType(mag, _ammoTemplateId, null);
                    if (task != null)
                    {
                        _task = task;
                        _taskStartedAt = Time.unscaledTime;
                        string state = task.IsCompleted ? DescribeTask(task) : "running";
                        Driver.Info($"[quick] LoadAmmoByType({mag.StringTemplateId}, ammo={_ammoTemplateId}, want=+{want}) -> {label} task={state}");
                        if (!task.IsCompleted) return true;
                        Driver.Warn($"[quick] LoadAmmoByType finished immediately: {state}");
                    }
                    else
                    {
                        Driver.Warn("[quick] LoadAmmoByType returned null task");
                    }
                }
                else
                {
                    Driver.Info("[quick] ItemUiContext unavailable - using LoadMagazine directly");
                }
            }
            catch (Exception e)
            {
                Driver.Warn($"[quick] LoadAmmoByType threw: {e.GetType().Name}: {e.Message}");
            }

            // Fallback: call the player's process-based LoadMagazine directly.
            foreach (var ignoreRestrictions in new[] { false, true })
            {
                try
                {
                    var task = pc.LoadMagazine(_ammo, mag, want, ignoreRestrictions);
                    if (task == null)
                    {
                        Driver.Warn($"[quick] LoadMagazine(ignore={ignoreRestrictions}) returned null");
                        continue;
                    }
                    _task = task;
                    _taskStartedAt = Time.unscaledTime;
                    string state = task.IsCompleted ? DescribeTask(task) : "running";
                    Driver.Info($"[quick] LoadMagazine({mag.StringTemplateId}, +{want}, ignore={ignoreRestrictions}) from {_ammo.StringTemplateId} -> {label} task={state}");
                    if (!task.IsCompleted) return true;
                    Driver.Warn($"[quick] LoadMagazine finished immediately: {state} " +
                                $"[nextLocked={pc._nextProcessLocked}, loadProcess={(pc._loadProcess != null ? "set" : "null")}]");
                }
                catch (Exception e)
                {
                    Driver.Warn($"[quick] LoadMagazine(ignore={ignoreRestrictions}) threw: {e.GetType().Name}: {e.Message}");
                }
            }

            return false;
        }
    }

    /// <summary>Permanent ticker job that drives QuickLoader.</summary>
    internal sealed class QuickLoadJob : IJob
    {
        public bool Tick()
        {
            QuickLoader.Tick();
            return false;
        }
    }
}

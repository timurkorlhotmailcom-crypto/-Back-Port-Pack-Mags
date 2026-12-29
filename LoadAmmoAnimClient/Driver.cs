using System;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Manimal.LoadAmmoAnim.Patches;
using UnityEngine;

namespace Manimal.LoadAmmoAnim
{
    /// <summary>
    /// Drives the mag-load / mag-unload animation: builds a throwaway bundle item,
    /// swaps the hands controller for a usable-item controller that spawns the bundle
    /// prefab, plays the bundle's draw/loop/put-away clips (optionally overridden with
    /// the official Tarkov 1.4.0.0 BSG clips) and swaps the visible mag mesh.
    ///
    /// Mono-era coroutines are replaced by jobs stepped from Ticker (IL2CPP cannot
    /// start managed coroutines).
    /// </summary>
    internal static class Driver
    {
        // Layer 1 is the firearms-anim convention; the bundle borrows the IFAK animator graph.
        public const int HandsLayer = 1;
        public const string PutAwayState = "USE TO OUT S";
        public const string DrawState = "OUT TO USE S";
        public const string LoopStateA = "USE S 1"; // plays reload_loop1
        public const string LoopStateB = "USE S 0"; // plays reload_loop2

        // Timing model of the BSG clip set (draw/fill clips are 0.6667s, loop 0.8333s).
        public const float DrawClipSeconds = 0.667f;
        private const float DrawExitFraction = 0.7115384f;
        private const float LoopAExitFraction = 0.8157332f;
        private const float LoopBExitFraction = 0.8449885f;

        private const float BsgDrawClipSeconds = 0.6666667f;
        private const float BsgLoopClipSeconds = 0.8333333f;
        private const float BsgEndClipSeconds = 0.6666667f;

        // Lengths of the original ppr50 clips, used when the ABI style is selected.
        private const float NativeDrawClipSeconds = 0.8666667f;
        private const float NativeLoopClipSeconds = 1.2666667f;
        private const float NativeEndClipSeconds = 0.3333333f;

        // Desired wall-clock durations at one second per round (scaled by the current round time).
        private const float LoadSwapSeconds = 0.867f;
        private const float UnloadDrawSeconds = 1.0f;
        private const float UnloadPutAwaySeconds = 1.7f;
        private const float UnloadSwapSeconds = 2.4f;

        private const float PutAwayMaxWait = 1.5f;
        private const float RoundGraceLoading = 0.35f;
        private const float HandsGateTimeout = 5.0f;

        private static int _nextRunId;

        internal static void Info(string s) => Plugin.LogSource?.LogInfo(s);
        internal static void Warn(string s) => Plugin.LogSource?.LogWarning(s);
        internal static void Error(string s) => Plugin.LogSource?.LogError(s);

        private static int NewRunId() => ++_nextRunId;

        public static bool IsAnimating(Player player)
        {
            var s = Session.TryGet(player);
            return s != null && s.IsOurAnimation;
        }

        /// <summary>
        /// Set while EFT.UI.InventoryScreen.Close() is on the stack. Closing the inventory
        /// normally aborts the magazine load/unload process through StopProcesses; while our
        /// animation owns the process we keep it alive so the player can close the inventory
        /// and walk around (like the official 1.4.0.0 loading animations).
        /// </summary>
        public static bool InventoryClosing;

        /// <summary>
        /// Called from the PlayerInventoryController.StopProcesses prefix. Returns true when
        /// the process must be kept alive.
        /// </summary>
        public static bool ShouldKeepLoadOnInventoryClose(Player.PlayerInventoryController controller)
        {
            try
            {
                if (!InventoryClosing) return false;
                InventoryClosing = false;

                var world = Singleton<GameWorld>.Instance;
                var player = world != null ? world.MainPlayer : null;
                if (player == null || controller == null) return false;

                var inv = player.InventoryController;
                if (inv == null || inv.Pointer != controller.Pointer) return false;

                var s = Session.TryGet(player);
                if (s == null || !s.IsOurAnimation) return false;

                // Keep the process alive even when it was closed right after starting,
                // before the bundle controller finished spawning (StartJob still in flight).
                var task = s.LoadTask;
                bool running;
                try { running = task != null && !task.IsCompleted; }
                catch { running = task != null; }
                if (!running) return false;

                Info($"[driver] inventory closed while {(s.Unloading ? "unloading" : "loading")} - keeping the process alive");
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal static bool SameMagazine(Magazine a, Magazine b)
        {
            if (a == null || b == null) return a == null && b == null;
            try { return a.Pointer == b.Pointer; }
            catch { return ReferenceEquals(a, b); }
        }

        internal static float SessionRoundSeconds(PlayerSession s) => RoundSeconds(s);

        /// <summary>Wall-clock duration of the load draw phase at the current round time.</summary>
        internal static float LoadDrawSeconds(PlayerSession s) => DrawClipSeconds * RoundSeconds(s);

        /// <summary>Wall-clock duration of the unload draw phase at the current round time.</summary>
        internal static float UnloadDrawSecondsFor(PlayerSession s) => UnloadDrawSeconds * RoundSeconds(s);

        private static bool ControllerOwned(Player player, PlayerSession s)
        {
            try
            {
                var hands = player != null ? player.HandsController : null;
                return hands != null && s != null && s.Controller != null && hands.Pointer == s.Controller.Pointer;
            }
            catch { return false; }
        }

        private static float RoundSeconds(PlayerSession s)
        {
            var v = s != null ? s.LoadOneAmmoSpeed : 1f;
            if (!(v > 0.001f) || float.IsNaN(v) || float.IsInfinity(v)) v = 1f;
            return Mathf.Clamp(v, 0.05f, 10f);
        }

        private static float ClampSpeed(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v <= 0f) return 1f;
            return Mathf.Clamp(v, 0.05f, 20f);
        }

        // Speed A of the draw state. The ppr50 controller leaves the draw state at
        // 71.15% of its clip, so the speed is scaled to put that exit at the desired
        // wall-clock point (draw duration, scaled by the per-round time).
        private static float DrawSpeed(PlayerSession s)
        {
            var len = s.UsingBsgClips ? BsgDrawClipSeconds : NativeDrawClipSeconds;
            var desired = (s.Unloading ? UnloadDrawSeconds : DrawClipSeconds) * RoundSeconds(s);
            return ClampSpeed(DrawExitFraction * len / Mathf.Max(0.05f, desired));
        }

        // Each loop state lasts one round: exitFraction * clipLength / speed == roundSeconds.
        private static float LoopSpeed(PlayerSession s, bool stateA)
        {
            var len = s.UsingBsgClips ? BsgLoopClipSeconds : NativeLoopClipSeconds;
            var exit = stateA ? LoopAExitFraction : LoopBExitFraction;
            return ClampSpeed(exit * len / RoundSeconds(s));
        }

        private static float PutAwaySpeed(PlayerSession s, bool unloading)
        {
            var len = s.UsingBsgClips ? BsgEndClipSeconds : NativeEndClipSeconds;
            var desired = (unloading ? UnloadPutAwaySeconds : DrawClipSeconds) * RoundSeconds(s);
            return ClampSpeed(len / Mathf.Max(0.05f, desired));
        }

        private static bool IsLoopState(AnimatorStateInfo info) =>
            info.IsName(LoopStateA) || info.IsName(LoopStateB);

        private static void UpdateLoopGate(PlayerSession s, bool inLoop)
        {
            if (s == null || s.LoopGate == null) return;

            var now = Time.unscaledTime;
            var timeout = Mathf.Max(HandsGateTimeout, RoundSeconds(s) * 6f);
            if (now - s.LoopGateCreatedAt > timeout)
            {
                Info("[driver] first-round wait timed out - releasing the game's round");
                s.ReleaseHands();
                return;
            }

            // While a chained magazine is queued the loop on screen belongs to the
            // previous magazine, so it must not count as reaching the loop.
            if (!inLoop || s.PendingSwap) return;

            if (!s.LoopGateWaitRound)
            {
                s.ReleaseHands();
                return;
            }

            if (s.LoopGateSeenAt < 0f) s.LoopGateSeenAt = now;
            if (now - s.LoopGateSeenAt >= RoundSeconds(s))
            {
                Info("[driver] chained first-round loop cycle finished - releasing");
                s.ReleaseHands();
            }
        }

        private static void Pace(PlayerSession s)
        {
            if (s == null || s.Animator == null) return;
            try
            {
                var info = s.Animator.GetCurrentAnimatorStateInfo(HandsLayer);
                float speed;
                if (info.IsName(LoopStateA)) speed = LoopSpeed(s, true);
                else if (info.IsName(LoopStateB)) speed = LoopSpeed(s, false);
                else if (info.IsName(DrawState)) speed = DrawSpeed(s);
                else return; // put-away / break / external states are driven explicitly
                s.Animator.speed = speed;
            }
            catch { }
        }

        private static void PlayDrawVisual(PlayerSession s)
        {
            if (s == null || s.Animator == null) return;
            s.Animator.speed = DrawSpeed(s);
            s.Animator.Play(DrawState, HandsLayer, 0f);
            s.Animator.Update(0f);
            s.Animator.SetBool("Active", true);
        }

        /// <summary>Called from the LoadMagazineProcess.Start prefix.</summary>
        public static void OnLoadStarted(Player player, Player.PlayerInventoryController.LoadMagazineProcess process)
        {
            if (player == null) return;
            var s = Session.Get(player);

            Magazine mag = null;
            string tpl = null;
            float speed = 0f;
            Ammo sourceAmmo = null;
            try
            {
                mag = process._magazine;
                tpl = mag != null ? mag.StringTemplateId : null;
                speed = process._loadOneAmmoSpeed;
                sourceAmmo = process._sourceAmmo;
            }
            catch (Exception e)
            {
                Error($"[driver] load capture failed: {e.GetType().Name}: {e.Message}");
                return;
            }

            try
            {
                // A running animation: either the same magazine restarted, or the next
                // chained magazine. Do not overwrite the magazine currently on screen.
                if (s.IsOurAnimation)
                {
                    if (s.Unloading)
                    {
                        Info("[driver] load started while unload animation is active - animation skipped");
                        return;
                    }
                    if (speed > 0f) s.LoadOneAmmoSpeed = speed;
                    s.LastActivity = Time.realtimeSinceStartup;
                    if (SameMagazine(mag, s.Mag))
                    {
                        Info($"[driver] load session restarted on same mag: {tpl ?? "?"}");
                        return;
                    }
                    s.PendingSwap = true;
                    s.PendingFirstRoundDone = false;
                    s.PendingMag = mag;
                    s.PendingMagTemplateId = tpl;
                    s.PendingSourceAmmo = sourceAmmo;
                    Info($"[driver] next mag queued: {tpl ?? "?"}");
                    return;
                }

                if (speed > 0f) s.LoadOneAmmoSpeed = speed;
                BeginRun(player, s, mag, tpl, sourceAmmo, false);
            }
            catch (Exception e)
            {
                Error($"[driver] load start failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Called from the UnloadMagazineProcess.Start prefix.</summary>
        public static void OnUnloadStarted(Player player, Player.PlayerInventoryController.UnloadMagazineProcess process)
        {
            if (player == null || !Plugin.Enabled) return;

            var animate = Plugin.AnimateUnloading == null || Plugin.AnimateUnloading.Value;
            if (!animate) return;
            if (!BakedClips.CanUnload)
            {
                Info("[driver] unloading animation requested but BSG clips are unavailable - skipped");
                return;
            }

            var s = Session.Get(player);
            Magazine mag = null;
            string tpl = null;
            float speed = 0f;
            try
            {
                mag = process._magazine;
                tpl = mag != null ? mag.StringTemplateId : null;
                speed = process._loadOneAmmoSpeed;
            }
            catch (Exception e)
            {
                Error($"[driver] unload capture failed: {e.GetType().Name}: {e.Message}");
                return;
            }

            try
            {
                if (s.IsOurAnimation)
                {
                    Info(s.Unloading
                        ? "[driver] unload requested while unload animation is already active - animation skipped"
                        : "[driver] unload requested while load animation is active - animation skipped");
                    return;
                }

                if (speed > 0f) s.LoadOneAmmoSpeed = speed;
                BeginRun(player, s, mag, tpl, null, true);
            }
            catch (Exception e)
            {
                Error($"[driver] unload start failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>
        /// Called from the LoadMagazineProcess.Start postfix. Only the task that belongs
        /// to the magazine our animation is showing (or has queued for the chained swap)
        /// becomes the session's completion signal.
        /// </summary>
        public static void OnLoadTask(
            Player player,
            Player.PlayerInventoryController.LoadMagazineProcess process,
            Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult> task)
        {
            var s = Session.TryGet(player);
            if (s == null || task == null || process == null) return;

            Magazine mag;
            try { mag = process._magazine; } catch { return; }

            if (!s.IsOurAnimation || s.Unloading) return;

            var current = SameMagazine(mag, s.Mag);
            var pending = s.PendingSwap && SameMagazine(mag, s.PendingMag);
            if (!current && !pending) return;

            s.LoadTask = task;
            Info($"[driver] load task tracked ({(pending ? "pending" : "current")}, mag={s.MagTemplateId ?? "?"})");
        }

        /// <summary>Called from the UnloadMagazineProcess.Start postfix.</summary>
        public static void OnUnloadTask(
            Player player,
            Player.PlayerInventoryController.UnloadMagazineProcess process,
            Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult> task)
        {
            var s = Session.TryGet(player);
            if (s == null || task == null || process == null) return;
            if (!s.IsOurAnimation || !s.Unloading) return;

            Magazine mag;
            try { mag = process._magazine; } catch { return; }
            if (!SameMagazine(mag, s.Mag)) return;

            s.LoadTask = task;
            Info($"[driver] unload task tracked (mag={s.MagTemplateId ?? "?"})");
        }

        private static void BeginRun(Player player, PlayerSession s, Magazine mag, string templateId, Ammo sourceAmmo, bool unloading)
        {
            if (s == null) return;

            var reuse = s.Controller != null && s.Animator != null && ControllerOwned(player, s);
            if (!reuse && s.Controller != null)
            {
                // A controller was left behind (aborted put-away, or hands were hijacked).
                // Safe teardown only destroys it if it is still the active hands controller.
                var oldCtrl = s.Controller;
                var oldRun = s.RunId;
                InstantTeardown(player, oldRun, SafePointer(oldCtrl), equip: false);
                s = Session.Get(player);
                if (s == null) return;
            }

            if (!reuse)
            {
                s.Controller = null;
                s.Animator = null;
                s.Renderer = null;
                s.Live = null;
                s.Rounds = null;
                s.UsingBsgClips = false;
            }

            s.Mag = mag;
            s.MagTemplateId = templateId;
            s.PendingMag = null;
            s.PendingMagTemplateId = null;
            s.PendingSwap = false;
            s.PendingFirstRoundDone = false;
            s.SourceAmmo = sourceAmmo;
            s.PendingSourceAmmo = null;
            s.Rounds = null;
            s.Live = null;
            s.Unloading = unloading;
            s.IsOurAnimation = true;
            s.LoadTask = null;
            s.DrawPhasePending = !unloading;
            s.FirstRoundPending = unloading;
            s.ReleaseHands();
            s.RunId = NewRunId();
            s.RunStartedAt = Time.unscaledTime;
            s.LastActivity = Time.realtimeSinceStartup;
            s.LastCount = mag != null ? mag.Count : 0;

            if (reuse)
            {
                ClearMagVisual(s);
                if (mag != null) s.Rounds = new MagazineRoundStack(mag, sourceAmmo) { Unloading = unloading };
                s.UsingBsgClips = BakedClips.Select(s.Animator, templateId, unloading);
                ApplyMeshSelection(player, s.Controller);
                try { PlayDrawVisual(s); } catch (Exception e) { Warn($"[driver] reuse draw: {e.Message}"); }
                Ticker.Add(new AnimLoopJob(player, s.RunId));
                Info($"[driver] {(unloading ? "unload" : "load")} started on reused controller: mag={templateId ?? "?"} speed={RoundSeconds(s):0.00} bsg={s.UsingBsgClips}");
            }
            else
            {
                Ticker.Add(new StartJob(player, s.RunId));
                Info($"[driver] {(unloading ? "unload" : "load")} started: mag={templateId ?? "?"} speed={RoundSeconds(s):0.00}");
            }
        }

        private static IntPtr SafePointer(UnityEngine.Object obj)
        {
            if (obj == null) return IntPtr.Zero;
            try { return obj.Pointer; } catch { return IntPtr.Zero; }
        }

        public static void StopAnimationInstantly(Player player) => End(player, false);

        /// <summary>True while the local player is sprinting (Shift + movement) or holding sprint while moving.</summary>
        private static bool WantsToSprint(Player player)
        {
            try
            {
                if (player == null) return false;
                if (player.CurrentStateName == EPlayerState.Sprint) return true;

                var mc = player.MovementContext;
                if (mc == null || !mc.IsSprintButtonPressed) return false;
                // only when actually moving: holding Shift while standing still does nothing
                var dir = player.InputDirection;
                return dir.sqrMagnitude > 0.3f;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Sprint cancels the magazine loading/unloading: aborts the game's process and tears the
        /// animation down immediately (the weapon comes back, the rounds loaded so far stay).
        /// </summary>
        private static void CancelBySprint(Player player)
        {
            var s = Session.TryGet(player);
            if (s == null) return;
            Info($"[driver] sprint while {(s.Unloading ? "unloading" : "loading")} - cancelling and resetting");

            try
            {
                var inv = player.InventoryController != null
                    ? player.InventoryController.TryCast<Player.PlayerInventoryController>()
                    : null;
                if (inv != null) inv.StopProcesses();
            }
            catch (Exception e)
            {
                Warn($"[driver] sprint cancel StopProcesses: {e.GetType().Name}: {e.Message}");
            }

            try { QuickLoader.CancelAutoLoad(); } catch { }
            End(player, false);
        }

        public static void BindAnimator(Player player, Player.UsableItemController controller, WeaponPrefab prefab)
        {
            var s = Session.TryGet(player);
            if (s == null || !s.IsOurAnimation) return;

            Animator anim = null;
            try
            {
                if (prefab != null) anim = prefab.GetComponentInChildren<Animator>(true);
            }
            catch (Exception e)
            {
                Warn($"[driver] animator lookup on prefab: {e.GetType().Name}: {e.Message}");
            }

            if (anim == null)
            {
                try
                {
                    var go = controller != null ? controller.ControllerGameObject : null;
                    if (go != null) anim = go.GetComponentInChildren<Animator>(true);
                }
                catch (Exception e)
                {
                    Warn($"[driver] animator lookup on controller: {e.GetType().Name}: {e.Message}");
                }
            }

            s.Animator = anim;
            if (anim == null)
            {
                Warn("[driver] bundle prefab has no Animator - nothing to play");
                return;
            }

            try
            {
                // Strip baked events before the controller starts; the BSG clips are
                // cleared when loaded, the native ppr50 ones here.
                try { anim.fireEvents = false; } catch { }
                s.UsingBsgClips = BakedClips.Select(anim, s.MagTemplateId, s.Unloading);
                StripClipEvents(anim);

                if (s.Mag != null && s.Rounds == null)
                    s.Rounds = new MagazineRoundStack(s.Mag, s.SourceAmmo) { Unloading = s.Unloading };

                PlayDrawVisual(s);
                Info($"[driver] animator bound, draw clip started (unloading={s.Unloading}, bsg={s.UsingBsgClips})");
            }
            catch (Exception e)
            {
                Warn($"[driver] animator init: {e.GetType().Name}: {e.Message}");
            }
        }

        private static void StripClipEvents(Animator animator)
        {
            try
            {
                var controller = animator.runtimeAnimatorController;
                if (controller == null) return;

                var clips = controller.animationClips;
                if (clips == null) return;

                var cleared = 0;
                for (var i = 0; i < clips.Length; i++)
                {
                    var clip = clips[i];
                    if (clip == null) continue;

                    var events = clip.events;
                    if (events == null || events.Length == 0) continue;

                    clip.events = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AnimationEvent>(0);
                    cleared += events.Length;
                }

                if (cleared > 0)
                    Info($"[driver] stripped {cleared} baked animation events from the bundle clips");
            }
            catch (Exception e)
            {
                Warn($"[driver] clip event strip failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public static void ApplyMeshSelection(Player player, Player.UsableItemController controller)
        {
            var s = Session.TryGet(player);
            if (s == null) return;

            var target = MagAnimLookup.GetMeshName(s.MagTemplateId);

            GameObject root = null;
            try { root = controller != null ? controller.ControllerGameObject : null; } catch { }
            if (root == null)
            {
                Warn("[driver] mesh selection skipped: no controller object");
                return;
            }

            // Newer clients lose the bundle's shaders (magenta materials); repair them once.
            MaterialFixer.FixAll(root);

            // Prefer the real magazine model from the game's own pools (works for every
            // magazine family, not just the baked STANAG/PMAG meshes).
            if (s.Live == null && s.Mag != null && s.Rounds != null && s.UsingBsgClips && s.Animator != null &&
                (Plugin.UseRealModels == null || Plugin.UseRealModels.Value))
            {
                try
                {
                    var live = LiveMagVisual.TryAttach(root, player, s.Mag, s.Rounds, s.Animator,
                        BsgClipData.Get(s.MagTemplateId), s.Unloading);
                    if (live != null)
                    {
                        s.Live = live;
                        s.Renderer = null;
                        return;
                    }
                }
                catch (Exception e)
                {
                    Warn($"[driver] real model attach: {e.GetType().Name}: {e.Message}");
                }
            }

            try
            {
                var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                for (var i = 0; i < renderers.Length; i++)
                {
                    var mr = renderers[i];
                    if (mr == null) continue;
                    string name;
                    try { name = mr.gameObject.name; } catch { continue; }
                    if (name != target) continue;
                    mr.enabled = true;
                    s.Renderer = mr;
                    return;
                }
            }
            catch (Exception e)
            {
                Warn($"[driver] mesh scan: {e.GetType().Name}: {e.Message}");
            }

            Warn($"[driver] mesh '{target}' not found under bundle root");
        }

        /// <summary>Drops whichever magazine visual (real model or baked mesh) the session put up.</summary>
        private static void ClearMagVisual(PlayerSession s)
        {
            if (s == null) return;
            var live = s.Live;
            s.Live = null;
            try { if (s.Renderer != null) s.Renderer.enabled = false; } catch { }
            s.Renderer = null;
            if (live != null)
            {
                try { live.Detach(); } catch (Exception e) { Warn($"[driver] live detach: {e.GetType().Name}: {e.Message}"); }
            }
        }

        public static void End(Player player, bool playPutAway)
        {
            var s = Session.TryGet(player);
            if (s == null) return;
            if (!s.IsOurAnimation && s.Controller == null) return;

            s.IsOurAnimation = false;
            s.PendingSwap = false;
            s.PendingFirstRoundDone = false;
            s.PendingMag = null;
            s.PendingMagTemplateId = null;
            s.DrawPhasePending = false;
            s.FirstRoundPending = false;
            s.ReleaseHands();
            Info($"[driver] ending animation (putAway={playPutAway}, unloading={s.Unloading})");

            if (playPutAway && s.Controller != null && s.Animator != null)
            {
                Ticker.Add(new PutAwayJob(player, s.RunId, SafePointer(s.Controller), s.Unloading));
            }
            else
            {
                InstantTeardown(player, s.RunId, SafePointer(s.Controller), equip: true);
            }
        }

        internal static bool IsStateNearlyDone(Animator animator, string stateName)
        {
            try
            {
                var info = animator.GetCurrentAnimatorStateInfo(HandsLayer);
                return info.IsName(stateName) && info.normalizedTime >= 0.95f;
            }
            catch
            {
                return true;
            }
        }

        private static void TryStart(Player player, Item item, int runId)
        {
            try { player.StopBlindFire(); } catch { }
            try { player.RemoveLeftHandItem(0f); } catch { }

            try
            {
                player.DropCurrentController(() => Spawn(player, item, runId), false, item);
            }
            catch (Exception e)
            {
                Error($"[driver] DropCurrentController: {e.GetType().Name}: {e.Message}");
                InstantTeardown(player, runId, IntPtr.Zero, equip: true);
            }
        }

        private static void Spawn(Player player, Item item, int runId)
        {
            var s = Session.TryGet(player);
            if (s == null || s.RunId != runId || !s.IsOurAnimation)
            {
                // The run was cancelled while the game was dropping the previous hands
                // controller. Do not leave the player empty-handed.
                if (s == null || !s.IsOurAnimation)
                {
                    try
                    {
                        if (player.HandsController == null)
                            player.TrySetLastEquippedWeapon(true, new Action<Comfort.Common.IResult>(_ => { }));
                    }
                    catch { }
                }
                return;
            }

            try
            {
                if (player.HandsController != null)
                {
                    try { player.DestroyHandsController(); }
                    catch (Exception e) { Warn($"[driver] DestroyHandsController: {e.Message}"); }
                }

                if (Singleton<ObjectsFactory>.Instance == null)
                {
                    Error("[driver] ObjectsFactory missing");
                    InstantTeardown(player, runId, IntPtr.Zero, equip: true);
                    return;
                }

                Player.ItemHandsController.ItemObjectFactoryDelegate factoryDelegate =
                    new Func<Item, Player, GameObject>(CreateUsablePrefab);
                var controller = Player.ItemHandsController.CreateItemHandsController<EFT.ClientUsableItemController>(
                    player, item, factoryDelegate);

                if (controller == null)
                {
                    Error("[driver] CreateItemHandsController returned null");
                    InstantTeardown(player, runId, IntPtr.Zero, equip: true);
                    return;
                }

                Player.UsableItemController.Setup<EFT.ClientUsableItemController>(controller, player);
                player.SpawnController(controller, (System.Action)(() => { }));

                // Re-check: the run may have been cancelled inside Setup/SpawnController.
                s = Session.TryGet(player);
                if (s == null || s.RunId != runId || !s.IsOurAnimation)
                {
                    try
                    {
                        if (controller != null && player.HandsController != null &&
                            player.HandsController.Pointer == controller.Pointer)
                            player.DestroyHandsController();
                    }
                    catch { }
                    return;
                }

                s.Controller = controller;
                if (s.Animator == null) BindAnimator(player, controller, null);
                ApplyMeshSelection(player, controller);

                Ticker.Add(new AnimLoopJob(player, runId));
                Info("[driver] bundle controller spawned");
            }
            catch (Exception e)
            {
                Error($"[driver] spawn failed: {e.GetType().Name}: {e.Message}");
                InstantTeardown(player, runId, IntPtr.Zero, equip: true);
            }
        }

        private static GameObject CreateUsablePrefab(Item item, Player player)
        {
            var objectsFactory = Singleton<ObjectsFactory>.Instance;
            var asPlayer = player != null ? player.TryCast<EFT.IPlayer>() : null;
            return objectsFactory.CreateItemUsablePrefab(item, asPlayer);
        }

        private static void InstantTeardown(Player player, int expectRunId, IntPtr expectController, bool equip)
        {
            if (player == null) return;
            var s = Session.TryGet(player);
            if (s == null) return;
            if (expectRunId > 0 && s.RunId != expectRunId) return;
            if (expectController != IntPtr.Zero && s.Controller != null)
            {
                try { if (s.Controller.Pointer != expectController) return; }
                catch { }
            }

            s.IsOurAnimation = false;
            s.PendingSwap = false;
            s.PendingFirstRoundDone = false;
            s.PendingMag = null;
            s.PendingMagTemplateId = null;
            s.DrawPhasePending = false;
            s.FirstRoundPending = false;
            s.ReleaseHands();

            ClearMagVisual(s);
            s.Rounds = null;
            s.SourceAmmo = null;
            s.PendingSourceAmmo = null;

            try { if (s.Animator != null) BakedClips.Restore(s.Animator); } catch { }

            var ctrl = s.Controller;
            try
            {
                var hands = player.HandsController;
                if (hands != null && ctrl != null && hands.Pointer == ctrl.Pointer)
                    player.DestroyHandsController();
            }
            catch (Exception e)
            {
                Warn($"[driver] teardown destroy: {e.GetType().Name}: {e.Message}");
            }

            s.Controller = null;
            s.Animator = null;
            s.UsingBsgClips = false;
            s.LastCount = 0;

            if (equip)
            {
                try
                {
                    player.TrySetLastEquippedWeapon(true, new Action<Comfort.Common.IResult>(_ => { }));
                }
                catch (Exception e)
                {
                    Warn($"[driver] TrySetLastEquippedWeapon: {e.GetType().Name}: {e.Message}");
                }
            }

            Session.Clear(player);
        }

        private sealed class StartJob : IJob
        {
            private readonly Player _player;
            private readonly int _runId;
            private int _frames;
            private float _deadline = -1f;
            private bool _retainedNow;
            private bool _waitForLoad;

            public StartJob(Player player, int runId)
            {
                _player = player;
                _runId = runId;
            }

            public bool Tick()
            {
                if (_player == null) return true;

                var s = Session.TryGet(_player);
                if (s == null || s.RunId != _runId || !s.IsOurAnimation) return true;

                // One frame so LoadMagazineProcess.Start / UnloadMagazineProcess.Start
                // finish their synchronous setup and the postfix stores the task.
                if (_frames++ < 1) return false;

                // The bundle must be resident before CreateItemUsablePrefab. Retain() only
                // kicks the load off, so the first spawn in a raid has to wait for it.
                if (!_retainedNow)
                {
                    _retainedNow = true;
                    var alreadyRetained = BundleRetainer.AlreadyRetained;
                    BundleRetainer.Ensure();
                    if (!alreadyRetained)
                    {
                        _waitForLoad = true;
                        _deadline = Time.unscaledTime + 3f;
                    }
                }

                if (_waitForLoad)
                {
                    if (!BundleRetainer.IsLoaded())
                    {
                        // Swapping the controller mid-load aborts the game's own load process
                        // (the first attempt used to die exactly like that), so if the bundle
                        // is still not resident we skip this load instead of swapping late.
                        if (Time.unscaledTime < _deadline) return false;
                        Warn("[driver] bundle not ready - skipping this animation (no controller swap)");
                        End(_player, false);
                        return true;
                    }
                    _waitForLoad = false;
                }

                Item item = null;
                try
                {
                    item = BundleSpec.CreateBundleItem();
                }
                catch (Exception e)
                {
                    Error($"[driver] CreateItem threw: {e.GetType().Name}: {e.Message}");
                }

                if (item == null)
                {
                    Warn("[driver] could not create bundle item - animation skipped");
                    End(_player, false);
                    return true;
                }

                Info($"[driver] bundle item created ({item.StringTemplateId})");
                TryStart(_player, item, _runId);
                return true;
            }
        }

        private sealed class AnimLoopJob : IJob
        {
            private readonly Player _player;
            private readonly int _runId;
            private readonly float _startedAt;
            private bool _swapping;
            private float _swapDeadline;
            private IntPtr _completedTaskPtr;
            private float _completedAt;
            private float _unloadCompletedAt;
            private int _completedStateHash;
            private bool _completedInLoop;
            private float _swapWaitSince = -1f;

            public AnimLoopJob(Player player, int runId)
            {
                _player = player;
                _runId = runId;
                _startedAt = Time.unscaledTime;
            }

            public bool Tick()
            {
                if (_player == null) return true;

                var s = Session.TryGet(_player);
                if (s == null || s.RunId != _runId || !s.IsOurAnimation) return true;

                if (s.Controller != null && !ControllerOwned(_player, s))
                {
                    Info("[driver] hands controller changed externally - stopping animation");
                    InstantTeardown(_player, _runId, SafePointer(s.Controller), equip: false);
                    return true;
                }

                // Sprinting uses the hands: cancel the load/unload and snap back to the weapon.
                if (WantsToSprint(_player))
                {
                    CancelBySprint(_player);
                    return true;
                }

                // Finish an in-progress chained-mag swap before anything else.
                if (_swapping)
                {
                    if (s.Animator != null &&
                        !IsStateNearlyDone(s.Animator, PutAwayState) &&
                        Time.unscaledTime < _swapDeadline)
                        return false;

                    ClearMagVisual(s);

                    if (s.PendingMag != null)
                    {
                        s.Mag = s.PendingMag;
                        s.MagTemplateId = s.PendingMagTemplateId;
                        s.SourceAmmo = s.PendingSourceAmmo;
                    }
                    s.PendingMag = null;
                    s.PendingMagTemplateId = null;
                    s.PendingSourceAmmo = null;
                    s.PendingSwap = false;
                    if (s.Mag != null)
                    {
                        s.LastCount = s.Mag.Count;
                        s.Rounds = new MagazineRoundStack(s.Mag, s.SourceAmmo) { Unloading = false };
                    }
                    s.LastActivity = Time.realtimeSinceStartup;

                    s.UsingBsgClips = BakedClips.Select(s.Animator, s.MagTemplateId, false);
                    ApplyMeshSelection(_player, s.Controller);
                    try { PlayDrawVisual(s); } catch (Exception e) { Warn($"[driver] swap draw: {e.Message}"); }

                    _swapping = false;
                    _completedTaskPtr = IntPtr.Zero;
                    _swapWaitSince = -1f;
                    Info($"[driver] mag swap -> {s.MagTemplateId ?? "?"}, live={s.Live != null}, mesh {MagAnimLookup.GetMeshName(s.MagTemplateId)}, bsg={s.UsingBsgClips}");
                    return false;
                }

                var stateHash = 0;
                var inLoop = false;
                try
                {
                    if (s.Animator != null)
                    {
                        var info = s.Animator.GetCurrentAnimatorStateInfo(HandsLayer);
                        stateHash = info.shortNameHash;
                        inLoop = IsLoopState(info);
                    }
                }
                catch { }

                Pace(s);

                // First unload round waits for the hands to reach the loop; the first
                // round of a chained magazine also waits one loop cycle from there.
                UpdateLoopGate(s, inLoop);

                var mag = s.Mag;
                var full = false;
                var count = 0;
                try
                {
                    if (mag != null)
                    {
                        count = mag.Count;
                        full = mag.MaxCount > 0 && count >= mag.MaxCount;
                    }
                }
                catch { }

                if (count != s.LastCount)
                {
                    s.LastCount = count;
                    s.LastActivity = Time.realtimeSinceStartup;
                }

                // Chained load: the current mag is full and another load is already queued.
                if (!s.Unloading && full && s.PendingSwap)
                {
                    // let the live magazine finish showing its last round before lowering it
                    if (s.Live != null && !(s.Live.CaughtUp && s.Live.AtLoopStart))
                    {
                        if (_swapWaitSince < 0f) _swapWaitSince = Time.unscaledTime;
                        if (Time.unscaledTime - _swapWaitSince < Mathf.Max(1.5f, RoundSeconds(s) * 2f)) return false;
                    }
                    _swapping = true;
                    _swapDeadline = Time.unscaledTime + Mathf.Max(PutAwayMaxWait, DrawClipSeconds * RoundSeconds(s) + 0.5f);
                    try
                    {
                        if (s.Animator != null)
                        {
                            s.Animator.speed = PutAwaySpeed(s, false);
                            s.Animator.SetBool("Active", false);
                            s.Animator.Play(PutAwayState, HandsLayer, 0f);
                        }
                    }
                    catch (Exception e) { Warn($"[driver] swap put-away: {e.Message}"); }
                    return false;
                }

                if (!s.Unloading && full)
                {
                    Info($"[driver] mag full ({count}) - stopping");
                    End(_player, true);
                    return true;
                }

                // The process task resolves when the loading/unloading session ends.
                if (s.LoadTask != null)
                {
                    var done = false;
                    var taskPtr = IntPtr.Zero;
                    try
                    {
                        taskPtr = s.LoadTask.Pointer;
                        done = s.LoadTask.IsCompleted;
                    }
                    catch { }

                    if (done)
                    {
                        if (_completedTaskPtr != taskPtr)
                        {
                            _completedTaskPtr = taskPtr;
                            _completedAt = Time.unscaledTime;
                            _unloadCompletedAt = Time.unscaledTime;
                            _completedStateHash = stateHash;
                            _completedInLoop = inLoop;
                        }

                        if (s.Unloading)
                        {
                            if (s.Live != null) s.Live.Closing = true;
                            // Let the loop cycle that contained the last removed round finish
                            // (state change or wrap) instead of cutting straight to put-away.
                            var wait = Mathf.Clamp(RoundSeconds(s) + 0.25f, 0.4f, 3.0f);
                            var stillSameLoop = inLoop && _completedInLoop &&
                                                stateHash == _completedStateHash &&
                                                Time.unscaledTime - _completedAt < wait;
                            if (stillSameLoop) return false;

                            // the live magazine still has to show its last round leaving: play another loop
                            if (s.Live != null && s.Live.Behind && inLoop &&
                                Time.unscaledTime - _unloadCompletedAt < Mathf.Max(2.5f, RoundSeconds(s) * 3.5f))
                            {
                                _completedStateHash = stateHash;
                                _completedInLoop = inLoop;
                                _completedAt = Time.unscaledTime;
                                return false;
                            }

                            Info($"[driver] unloading finished (count={count})");
                            End(_player, true);
                            return true;
                        }

                        // Let the real magazine finish showing its last round going in.
                        var liveWait = Mathf.Max(1.5f, RoundSeconds(s) * 1.5f);
                        if (s.Live != null && !(s.Live.CaughtUp && s.Live.AtLoopStart) &&
                            Time.unscaledTime - _completedAt < liveWait)
                            return false;

                        // Grace window so a chained magazine can start its own process first.
                        if (Time.unscaledTime - _completedAt >= RoundGraceLoading)
                        {
                            Info($"[driver] loading finished (count={count}, full={full})");
                            End(_player, true);
                            return true;
                        }
                        return false;
                    }

                    _completedTaskPtr = IntPtr.Zero;
                }

                // Backstop only: the task never resolved, so give up eventually.
                var idleLimit = Mathf.Max(10f, RoundSeconds(s) * 12f);
                var idleFor = Time.realtimeSinceStartup - s.LastActivity;
                if (idleFor > idleLimit)
                {
                    Info($"[driver] idle backstop ({idleFor:0.00}s > {idleLimit:0.00}s, count={count}, unloading={s.Unloading})");
                    End(_player, true);
                    return true;
                }

                return false;
            }
        }

        private sealed class PutAwayJob : IJob
        {
            private readonly Player _player;
            private readonly int _runId;
            private readonly IntPtr _controllerPtr;
            private readonly bool _unloading;
            private bool _started;
            private float _deadline;

            public PutAwayJob(Player player, int runId, IntPtr controllerPtr, bool unloading)
            {
                _player = player;
                _runId = runId;
                _controllerPtr = controllerPtr;
                _unloading = unloading;
            }

            public bool Tick()
            {
                if (_player == null) return true;

                var s = Session.TryGet(_player);
                if (s == null || s.RunId != _runId) return true; // a newer run took over
                if (s.IsOurAnimation) return true;
                if (s.Controller == null || SafePointer(s.Controller) != _controllerPtr) return true;

                if (!_started)
                {
                    _started = true;
                    var sec = RoundSeconds(s);
                    var target = (_unloading ? UnloadPutAwaySeconds : DrawClipSeconds) * sec;
                    _deadline = Time.unscaledTime + Mathf.Max(PutAwayMaxWait, target + 0.5f);
                    try
                    {
                        if (s.Animator != null)
                        {
                            s.Animator.speed = PutAwaySpeed(s, _unloading);
                            s.Animator.SetBool("Active", false);
                            s.Animator.Play(PutAwayState, HandsLayer, 0f);
                        }
                    }
                    catch (Exception e) { Warn($"[driver] put-away play: {e.Message}"); }
                }

                if (s.Animator != null &&
                    !IsStateNearlyDone(s.Animator, PutAwayState) &&
                    Time.unscaledTime < _deadline)
                    return false;

                InstantTeardown(_player, _runId, _controllerPtr, equip: true);
                return true;
            }
        }
    }
}

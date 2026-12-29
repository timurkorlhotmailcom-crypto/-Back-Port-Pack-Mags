using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Manimal.LoadAmmoAnim
{
    /// <summary>Per-player mag-load/unload animation state.</summary>
    internal sealed class PlayerSession
    {
        // The magazine the animation currently shows. For a chained load this stays
        // on the full magazine until the swap completes, then moves to PendingMag.
        public Magazine Mag;
        public string MagTemplateId;
        public Magazine PendingMag;
        public string PendingMagTemplateId;
        public Ammo SourceAmmo;
        public Ammo PendingSourceAmmo;
        // live round stack + real-model visual for the magazine currently on screen
        public MagazineRoundStack Rounds;
        public LiveMagVisual Live;

        public Il2CppSystem.Threading.Tasks.Task<Comfort.Common.IResult> LoadTask;
        public float LoadOneAmmoSpeed = 1f;

        public bool IsOurAnimation;
        public bool Unloading;
        public bool PendingSwap;
        public bool PendingFirstRoundDone;
        public bool UsingBsgClips;

        public Player.UsableItemController Controller;
        public Animator Animator;
        public MeshRenderer Renderer;

        public int RunId;
        public float RunStartedAt;
        public float LastActivity;
        public int LastCount;

        // First-round delay books. Load arms DrawPhasePending for the first round of a
        // session; unload arms FirstRoundPending for every magazine it starts.
        public bool DrawPhasePending;
        public bool FirstRoundPending;

        // The game's first-bullet wait can be held on this gate until our animation
        // reaches its loop state (unload), optionally plus one loop cycle (chained mag).
        public Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool> LoopGate;
        public bool LoopGateWaitRound;
        public float LoopGateSeenAt = -1f;
        public float LoopGateCreatedAt;

        /// <summary>
        /// Creates a fresh gate and returns its task for the game's per-round wait.
        /// Any previous gate is released first so no coroutine is left hanging.
        /// </summary>
        public Il2CppSystem.Threading.Tasks.Task WaitForHands(bool waitRound)
        {
            ReleaseHands();
            LoopGateWaitRound = waitRound;
            LoopGateSeenAt = -1f;
            LoopGateCreatedAt = Time.unscaledTime;

            var gate = new Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>(
                Il2CppSystem.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            LoopGate = gate;
            return gate.Task;
        }

        public void ReleaseHands()
        {
            var gate = LoopGate;
            LoopGate = null;
            LoopGateWaitRound = false;
            LoopGateSeenAt = -1f;
            if (gate == null) return;
            try { gate.TrySetResult(true); } catch { }
        }
    }

    /// <summary>
    /// Registry keyed by the native player pointer (proxy equality is unsafe under IL2CPP).
    /// </summary>
    internal static class Session
    {
        private static readonly Dictionary<IntPtr, PlayerSession> Map = new Dictionary<IntPtr, PlayerSession>();

        public static PlayerSession Get(Player player)
        {
            if (player == null) return null;
            var key = player.Pointer;
            if (!Map.TryGetValue(key, out var s))
                Map[key] = s = new PlayerSession();
            return s;
        }

        public static PlayerSession TryGet(Player player)
        {
            if (player == null) return null;
            Map.TryGetValue(player.Pointer, out var s);
            return s;
        }

        public static void Clear(Player player)
        {
            if (player == null) return;
            if (Map.TryGetValue(player.Pointer, out var s))
            {
                s.ReleaseHands();
                Map.Remove(player.Pointer);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Manimal.LoadAmmoAnim
{
    public enum AnimationStyle
    {
        ABI,
        BSG,
    }

    /// <summary>
    /// Loads the official Tarkov 1.4.0.0 (UNTAR Control) magazine clips that ship as an
    /// embedded resource and swaps the four clips of the ppr50 controller
    /// (reload_start / reload_loop1 / reload_loop2 / reload_end) through an
    /// AnimatorOverrideController. The skeleton paths of the BSG clips were verified
    /// to match the ppr50 prefab bone for bone, so no extra rigs or states are needed.
    /// </summary>
    internal static class BakedClips
    {
        // Logical name given to Motion\BsgClips.bundle in the csproj / manual build.
        private const string ResourceName = "Manimal.LoadAmmoAnim.BsgClips";

        // Source clip names in the ppr50 controller (item_mag_anim).
        private const string SourceStart = "reload_start";
        private const string SourceLoop1 = "reload_loop1";
        private const string SourceLoop2 = "reload_loop2";
        private const string SourceEnd = "reload_end";

        private sealed class Binding
        {
            public Animator Animator;
            public RuntimeAnimatorController Original;
            public AnimatorOverrideController Override;
            public string FamilyKey;
            public bool Unloading;
        }

        private static Dictionary<string, AnimationClip> _bsg;
        // Kept alive for the whole process: assets loaded from a loaded AssetBundle are
        // protected from Resources.UnloadUnusedAssets during raid transitions.
        private static AssetBundle _bundle;
        private static bool _failed;
        private static readonly Dictionary<IntPtr, Binding> Bindings = new Dictionary<IntPtr, Binding>();

        internal static bool CanUnload
        {
            get
            {
                Warm();
                return _bsg != null;
            }
        }

        internal static bool IsWarm => _bsg != null;

        /// <summary>Loads the embedded BSG clip bundle once. Safe to call from any patch.</summary>
        internal static void Warm()
        {
            if (_bsg != null || _failed) return;

            AssetBundle bundle = null;
            try
            {
                using (var stream = typeof(BakedClips).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (stream == null)
                        throw new InvalidDataException("Missing embedded resource " + ResourceName);

                    byte[] data;
                    using (var memory = new MemoryStream())
                    {
                        stream.CopyTo(memory);
                        data = memory.ToArray();
                    }

                    bundle = AssetBundle.LoadFromMemory(data);
                }

                if (bundle == null)
                    throw new InvalidDataException("Unity rejected the BSG clip bundle");

                var clips = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
                var assets = bundle.LoadAllAssets();
                if (assets != null)
                {
                    for (var i = 0; i < assets.Length; i++)
                    {
                        var obj = assets[i];
                        if (obj == null) continue;
                        var clip = obj.TryCast<AnimationClip>();
                        if (clip == null) continue;

                        try
                        {
                            // The official clips carry no usable events for this client build;
                            // clearing them mirrors the ppr50 port and avoids "no handler" spam.
                            clip.events = new Il2CppReferenceArray<AnimationEvent>(0);
                        }
                        catch { }

                        var name = clip.name;
                        if (!string.IsNullOrEmpty(name) && !clips.ContainsKey(name))
                            clips[name] = clip;
                    }
                }

                if (!HasRequiredSet(clips, "fill") || !HasRequiredSet(clips, "unload"))
                    throw new InvalidDataException("BSG clip bundle is missing one or more clip sets");

                _bundle = bundle;
                _bsg = clips;
                Plugin.LogSource?.LogInfo($"[clips] loaded {clips.Count} BSG clips from embedded bundle");
            }
            catch (Exception e)
            {
                _failed = true;
                _bsg = null;
                if (bundle != null)
                {
                    try { bundle.Unload(false); } catch { }
                }
                Plugin.LogSource?.LogWarning(
                    $"[clips] BSG clips unavailable, native ppr50 clips will be used: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool HasRequiredSet(Dictionary<string, AnimationClip> clips, string set)
        {
            var found = 0;
            foreach (var family in BsgClipData.ByTemplate.Values)
            {
                var key = family.Key;
                if (clips.ContainsKey($"bsg_{set}_start_{key}") &&
                    clips.ContainsKey($"bsg_{set}_loop_{key}") &&
                    clips.ContainsKey($"bsg_{set}_end_{key}"))
                {
                    found++;
                }
            }
            return found > 0;
        }

        /// <summary>
        /// Selects the clip set for the current animator and magazine template.
        /// Returns true when a BSG override was installed; false means the native
        /// ppr50 clips stay in charge.
        /// </summary>
        internal static bool Select(Animator animator, string templateId, bool unloading)
        {
            if (animator == null) return false;

            var style = Plugin.Style != null ? Plugin.Style.Value : AnimationStyle.BSG;
            var useBsg = unloading || style == AnimationStyle.BSG;
            if (!useBsg)
            {
                Restore(animator);
                return false;
            }

            Warm();
            if (_bsg == null)
            {
                Restore(animator);
                return false;
            }

            var family = BsgClipData.Get(templateId);
            var set = unloading ? "unload" : "fill";
            if (!TryGetClip($"bsg_{set}_start_{family.Key}", out var start) ||
                !TryGetClip($"bsg_{set}_loop_{family.Key}", out var loop) ||
                !TryGetClip($"bsg_{set}_end_{family.Key}", out var end))
            {
                Restore(animator);
                return false;
            }

            var ptr = animator.Pointer;
            if (Bindings.TryGetValue(ptr, out var current))
            {
                try
                {
                    if (current.FamilyKey == family.Key && current.Unloading == unloading &&
                        current.Override != null && animator.runtimeAnimatorController == current.Override)
                        return true;
                }
                catch { }

                Restore(animator);
            }

            try
            {
                var original = animator.runtimeAnimatorController;
                if (original == null)
                {
                    Plugin.LogSource?.LogWarning("[clips] animator has no controller to override");
                    return false;
                }

                var ovr = new AnimatorOverrideController(original);
                ovr[SourceStart] = start;
                ovr[SourceLoop1] = loop;
                ovr[SourceLoop2] = loop;
                ovr[SourceEnd] = end;

                // The string indexer is the cheapest way to swap the four clips, but if the
                // runtime did not apply it, fall back to the explicit pair list API.
                var applied = false;
                try
                {
                    var got = ovr[SourceStart];
                    applied = got != null && got.Pointer == start.Pointer;
                }
                catch { }

                if (!applied)
                {
                    applied = ApplyOverridesByPairs(ovr, start, loop, end);
                }

                if (!applied)
                {
                    UnityEngine.Object.Destroy(ovr);
                    Plugin.LogSource?.LogWarning("[clips] could not replace controller clips; keeping native clips");
                    return false;
                }

                animator.runtimeAnimatorController = ovr;

                Bindings[ptr] = new Binding
                {
                    Animator = animator,
                    Original = original,
                    Override = ovr,
                    FamilyKey = family.Key,
                    Unloading = unloading,
                };

                Plugin.LogSource?.LogInfo(
                    $"[clips] selected BSG {set} clips for family '{family.Key}' (mag={templateId ?? "?"})");
                return true;
            }
            catch (Exception e)
            {
                Restore(animator);
                Plugin.LogSource?.LogWarning(
                    $"[clips] override failed for family '{family.Key}': {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static bool ApplyOverridesByPairs(
            AnimatorOverrideController ovr, AnimationClip start, AnimationClip loop, AnimationClip end)
        {
            try
            {
                var pairs = new Il2CppSystem.Collections.Generic.List<
                    Il2CppSystem.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>>(ovr.overridesCount);
                ovr.GetOverrides(pairs);

                var replaced = 0;
                for (var i = 0; i < pairs.Count; i++)
                {
                    var pair = pairs[i];
                    var key = pair.Key;
                    if (key == null) continue;

                    string name;
                    try { name = key.name; } catch { continue; }

                    AnimationClip replacement = null;
                    if (name == SourceStart) replacement = start;
                    else if (name == SourceLoop1 || name == SourceLoop2) replacement = loop;
                    else if (name == SourceEnd) replacement = end;
                    if (replacement == null) continue;

                    pairs[i] = new Il2CppSystem.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>(
                        key, replacement);
                    replaced++;
                }

                if (replaced == 0)
                {
                    Plugin.LogSource?.LogWarning("[clips] override pair list has no reload_start/reload_end clips");
                    return false;
                }

                ovr.ApplyOverrides(pairs);
                Plugin.LogSource?.LogInfo($"[clips] applied {replaced} clip overrides via GetOverrides/ApplyOverrides");
                return true;
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogWarning(
                    $"[clips] pair override failed: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        private static bool TryGetClip(string name, out AnimationClip clip)
        {
            if (_bsg != null && _bsg.TryGetValue(name, out clip) && clip != null)
                return true;
            clip = null;
            Plugin.LogSource?.LogWarning($"[clips] missing BSG clip '{name}'");
            return false;
        }

        /// <summary>Restores the original animator controller and frees the override.</summary>
        internal static void Restore(Animator animator)
        {
            if (animator == null) return;

            IntPtr ptr;
            try { ptr = animator.Pointer; }
            catch { return; }

            if (!Bindings.TryGetValue(ptr, out var binding)) return;
            Bindings.Remove(ptr);

            try
            {
                if (binding.Animator != null && binding.Override != null && binding.Original != null &&
                    binding.Animator.runtimeAnimatorController == binding.Override)
                {
                    binding.Animator.runtimeAnimatorController = binding.Original;
                }
            }
            catch (Exception e)
            {
                Plugin.LogSource?.LogDebug($"[clips] restore controller: {e.GetType().Name}: {e.Message}");
            }

            try
            {
                if (binding.Override != null)
                    UnityEngine.Object.Destroy(binding.Override);
            }
            catch { }
        }
    }
}

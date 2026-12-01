using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // "Test it": plays the new clips on the avatar without saving anything. Objects, shapes, sizes and swaps go through
    // AnimationMode (reverted when it stops); material values go through MaterialPropertyBlocks so material assets are
    // never touched. Always stopped on play mode change, assembly reload and quit. TogglePreview.Feature.cs plays an
    // existing switch the same way.
    internal static partial class TogglePreview
    {
        static ToggleBuild s_build;
        static ToggleSpec s_spec;
        static Transform s_root;
        static bool s_ownsMode, s_ndmfPaused;
        static readonly List<AnimationClip> s_clips = new List<AnimationClip>();
        static readonly Dictionary<(Renderer, int), MaterialPropertyBlock> s_blocks = new Dictionary<(Renderer, int), MaterialPropertyBlock>();

        internal static bool Active => s_build != null || s_feature != null;

        [InitializeOnLoadMethod]
        static void Hook()
        {
            EditorApplication.playModeStateChanged += _ => Stop();
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.quitting += Stop;
        }

        // Returns null when the test started, otherwise a plain sentence.
        internal static string Begin(Transform root, ToggleSpec spec)
        {
            Stop();
            if (Application.isPlaying) return Loc.T("Stop Play mode to test a switch.");
            if (AnimationMode.InAnimationMode()) return Loc.T("Unity's Animation window is recording or previewing. Close it first.");
            var build = ToggleBuilder.Build(spec, root, null);
            if (!build.Ok) { ToggleCreator.Discard(build); return build.errors[0]; }
            s_build = build;
            s_spec = spec;
            s_root = root;
            foreach (var def in build.clips) s_clips.Add(WithoutMaterialCurves(def.clip));
            AnimationMode.StartAnimationMode();
            s_ownsMode = true;
            PauseNdmf(true);
            return null;
        }

        // amount: 0 = off, 1 = on (a slider uses the fraction). option: the pick-one choice.
        internal static void Set(float amount, int option)
        {
            if (s_build == null || s_root == null) return;
            int index = s_spec.kind == ToggleKind.Switch ? (amount > 0.5f ? 1 : 0) : s_spec.kind == ToggleKind.PickOne ? Mathf.Clamp(option, 0, s_clips.Count - 1) : 0;
            float time = s_spec.kind == ToggleKind.Slider ? Mathf.Clamp01(amount) : 0f;
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(s_root.gameObject, s_clips[index], time);
            AnimationMode.EndSampling();
            ApplyMaterialValues(amount, option);
            SceneView.RepaintAll();
        }

        static void ApplyMaterialValues(float amount, int option)
        {
            if (s_spec.kind == ToggleKind.PickOne)
            {
                for (int pass = 0; pass < 2; pass++) // others first so the chosen option wins
                    for (int i = 0; i < s_spec.options.Count; i++)
                        if ((i == option) == (pass == 1)) foreach (var v in s_spec.options[i].targets.values) Apply(v, i == option ? 1f : 0f);
                return;
            }
            float a = s_spec.kind == ToggleKind.Switch ? (amount > 0.5f ? 1f : 0f) : Mathf.Clamp01(amount);
            foreach (var v in s_spec.targets.values) Apply(v, a);
        }

        static void Apply(MaterialValueTarget v, float a)
        {
            if (v.renderer == null) return;
            var key = (v.renderer, v.slot);
            Remember(key);
            var mpb = new MaterialPropertyBlock();
            v.renderer.GetPropertyBlock(mpb, v.slot);
            if (v.isColor) mpb.SetColor(v.property, Color.Lerp(v.offColor, v.onColor, a));
            else if (v.component.Length > 0)
            {
                var mat = TogglePresets.Mat(v.renderer, v.slot);
                var vec = mpb.HasVector(v.property) ? mpb.GetVector(v.property) : mat != null && mat.HasProperty(v.property) ? mat.GetVector(v.property) : Vector4.zero;
                vec["xyzw".IndexOf(v.component[0])] = Mathf.Lerp(v.offValue, v.onValue, a);
                mpb.SetVector(v.property, vec);
            }
            else mpb.SetFloat(v.property, Mathf.Lerp(v.offValue, v.onValue, a));
            v.renderer.SetPropertyBlock(mpb, v.slot);
        }

        // The block a slot had before the test, so Stop can put it back.
        static void Remember((Renderer, int) key)
        {
            if (s_blocks.ContainsKey(key)) return;
            var original = new MaterialPropertyBlock();
            key.Item1.GetPropertyBlock(original, key.Item2);
            s_blocks[key] = original;
        }

        internal static void Stop()
        {
            if (s_ownsMode && AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            s_ownsMode = false;
            foreach (var kv in s_blocks)
                if (kv.Key.Item1 != null) kv.Key.Item1.SetPropertyBlock(kv.Value.isEmpty ? null : kv.Value, kv.Key.Item2);
            s_blocks.Clear();
            foreach (var c in s_clips) if (c != null) UnityEngine.Object.DestroyImmediate(c);
            s_clips.Clear();
            ToggleCreator.Discard(s_build);
            s_build = null;
            s_spec = null;
            s_root = null;
            StopFeature();
            PauseNdmf(false);
            SceneView.RepaintAll();
        }

        static AnimationClip WithoutMaterialCurves(AnimationClip src)
        {
            var copy = new AnimationClip();
            foreach (var b in AnimationUtility.GetCurveBindings(src))
                if (!b.propertyName.StartsWith("material.", StringComparison.Ordinal))
                    AnimationUtility.SetEditorCurve(copy, b, AnimationUtility.GetEditorCurve(src, b));
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(src))
                AnimationUtility.SetObjectReferenceCurve(copy, b, AnimationUtility.GetObjectReferenceCurve(src, b));
            return copy;
        }

        static PropertyInfo s_ndmfDepth;
        static bool s_ndmfLooked;

        // NDMF's own preview would fight the sampled values, so it is paused the way AvatarPreview does.
        static void PauseNdmf(bool pause)
        {
            if (pause == s_ndmfPaused) return;
            if (!s_ndmfLooked)
            {
                s_ndmfLooked = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("nadena.dev.ndmf.preview.NDMFPreview", false);
                    if (t == null) continue;
                    s_ndmfDepth = t.GetProperty("DisablePreviewDepth", BindingFlags.Public | BindingFlags.Static);
                    break;
                }
            }
            if (s_ndmfDepth == null) return;
            try
            {
                int depth = (int)s_ndmfDepth.GetValue(null);
                s_ndmfDepth.SetValue(null, Math.Max(0, depth + (pause ? 1 : -1)));
                s_ndmfPaused = pause;
            }
            catch (Exception e) { Debug.LogWarning("[Avistry] Could not toggle NDMF preview: " + e.Message); }
        }
    }
}

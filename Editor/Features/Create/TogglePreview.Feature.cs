using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // "Try" on a switch that already exists. It samples the clips of the state or blend-tree child that the chosen value
    // would enter, so Play mode and Gesture Manager are not needed. Nothing is saved; Stop puts everything back.
    internal static partial class TogglePreview
    {
        internal struct ClipAt
        {
            internal AnimationClip clip;
            internal float time;
        }

        static Feature s_feature;
        static readonly Dictionary<AnimationClip, AnimationClip> s_featureClips = new Dictionary<AnimationClip, AnimationClip>();

        internal static bool Trying => s_feature != null;
        internal static string TryingId => s_feature?.id;
        internal static Transform Root => s_root;

        // The reason a switch cannot be tried, or null.
        internal static string CannotTry(Feature f)
        {
            if (f == null || f.IsSystem || f.hidden) return Loc.T("This one cannot be tried here.");
            if (f.kind != FeatureKind.Switch && f.kind != FeatureKind.Slider && f.kind != FeatureKind.PickOne) return Loc.T("This one cannot be tried here.");
            if (f.builtAtUpload || f.owner == OwnerKind.Component) return Loc.T("It is built at upload. Try it in that tool.");
            if (f.layers.Count == 0 && f.treeChildren.Count == 0) return Loc.T("It has no animation to play.");
            return null;
        }

        // Returns null when the test started, otherwise a plain sentence.
        internal static string BeginFeature(Transform root, Feature f)
        {
            Stop();
            if (Application.isPlaying) return Loc.T("Stop Play mode to test a switch.");
            string why = CannotTry(f);
            if (why != null) return why;
            if (AnimationMode.InAnimationMode()) return Loc.T("Unity's Animation window is recording or previewing. Close it first.");
            s_feature = f;
            s_root = root;
            AnimationMode.StartAnimationMode();
            s_ownsMode = true;
            PauseNdmf(true);
            return null;
        }

        // The value a switch has when it is on: the menu item's value (1 for a plain toggle).
        internal static float OnValue(Feature f)
        {
            foreach (var c in f.controls) if (c.type == Vrc.Toggle || c.type == Vrc.Button) return c.value;
            return 1f;
        }

        // value: 0 or above 0.5 for a switch, 0..1 for a slider. option: the pick-one choice.
        internal static void SetFeature(float value, int option)
        {
            if (s_feature == null || s_root == null) return;
            var f = s_feature;
            float v = f.kind == FeatureKind.PickOne ? (f.options.Count == 0 ? 0f : f.options[Mathf.Clamp(option, 0, f.options.Count - 1)].optionValue)
                : f.kind == FeatureKind.Switch ? (value > 0.5f ? OnValue(f) : 0f) : Mathf.Clamp01(value);
            var picks = PickClips(f, v);
            // Blocks written by an earlier value must not outlive it when this value has no curve for them.
            foreach (var kv in s_blocks) if (kv.Key.Item1 != null) kv.Key.Item1.SetPropertyBlock(kv.Value.isEmpty ? null : kv.Value, kv.Key.Item2);
            AnimationMode.BeginSampling();
            foreach (var p in picks) AnimationMode.SampleAnimationClip(s_root.gameObject, WithoutMaterials(p.clip), p.time);
            AnimationMode.EndSampling();
            foreach (var p in picks) ApplyMaterialCurves(p.clip, p.time);
            SceneView.RepaintAll();
        }

        static void StopFeature()
        {
            foreach (var c in s_featureClips.Values) if (c != null) UnityEngine.Object.DestroyImmediate(c);
            s_featureClips.Clear();
            s_feature = null;
        }

        static AnimationClip WithoutMaterials(AnimationClip src)
        {
            if (!s_featureClips.TryGetValue(src, out var copy) || copy == null) s_featureClips[src] = copy = WithoutMaterialCurves(src);
            return copy;
        }

        internal static List<ClipAt> PickClips(Feature f, float v)
        {
            var picks = new List<ClipAt>();
            void Add(ClipNode n, float time)
            {
                if (n == null || n.clip == null || picks.Any(p => p.clip == n.clip)) return;
                picks.Add(new ClipAt { clip = n.clip, time = time });
            }
            foreach (var ln in f.layers)
            {
                var trees = ln.treeChildren.Where(tc => tc.kind == "1D" && f.paramNames.Contains(tc.param)).GroupBy(tc => tc.tree).ToList();
                if (trees.Count > 0)
                {
                    foreach (var g in trees)
                    {
                        TreeChildRef near = null;
                        foreach (var tc in g) if (near == null || Mathf.Abs(tc.threshold - v) < Mathf.Abs(near.threshold - v)) near = tc;
                        if (near != null && near.clips.Count > 0) Add(near.clips[0], 0f);
                    }
                    continue;
                }
                var timed = ln.timeParams.Overlaps(f.paramNames);
                StateInfo best = null;
                bool bestStrict = false;
                foreach (var st in ln.states)
                {
                    if (st.clips.Count == 0 || st.clips[0].clip == null) continue;
                    if (timed) { best = st; break; }
                    int on = 0, ok = 0;
                    foreach (var c in st.enter) if (f.paramNames.Contains(c.param)) { on++; if (Holds(c, v)) ok++; }
                    if (on == 0 || ok == 0) continue;
                    bool strict = ok == on;
                    if (best == null || strict && !bestStrict) { best = st; bestStrict = strict; }
                }
                // No state asks for this value: the layer's resting state (one that waits for nothing) is what plays.
                if (best == null && !timed)
                    best = ln.states.FirstOrDefault(st => st.clips.Count > 0 && st.clips[0].clip != null && !st.enter.Any(c => f.paramNames.Contains(c.param)));
                if (best == null) continue;
                var node = best.clips[0];
                Add(node, timed && node.clip != null ? Mathf.Clamp01(v) * node.clip.length : 0f);
            }
            // A Direct tree child plays while its value is on.
            foreach (var tc in f.treeChildren)
                if (tc.kind == "Direct" && f.paramNames.Contains(tc.param) && v > 0.5f && tc.clips.Count > 0) Add(tc.clips[0], 0f);
            return picks;
        }

        static bool Holds(Cond c, float v)
        {
            switch (c.mode)
            {
                case AnimatorConditionMode.If: return v > 0.5f;
                case AnimatorConditionMode.IfNot: return v < 0.5f;
                case AnimatorConditionMode.Equals: return Mathf.Abs(v - c.threshold) < 0.001f;
                case AnimatorConditionMode.NotEqual: return Mathf.Abs(v - c.threshold) >= 0.001f;
                case AnimatorConditionMode.Greater: return v > c.threshold;
                case AnimatorConditionMode.Less: return v < c.threshold;
                default: return false;
            }
        }

        // The clip's material.* curves go to MaterialPropertyBlocks, like the Create test, so assets stay untouched.
        static void ApplyMaterialCurves(AnimationClip clip, float time)
        {
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (!b.propertyName.StartsWith("material.", StringComparison.Ordinal)) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                var t = curve == null ? null : b.path.Length == 0 ? s_root : s_root.Find(b.path);
                var r = t == null ? null : t.GetComponent(b.type) as Renderer;
                if (r == null) continue;
                string[] parts = b.propertyName.Substring("material.".Length).Split('.');
                float value = curve.Evaluate(time);
                var mats = r.sharedMaterials;
                for (int slot = 0; slot < mats.Length; slot++)
                {
                    var mat = mats[slot];
                    if (mat == null || !mat.HasProperty(parts[0])) continue;
                    Remember((r, slot));
                    var mpb = new MaterialPropertyBlock();
                    r.GetPropertyBlock(mpb, slot);
                    if (parts.Length == 1) mpb.SetFloat(parts[0], value);
                    else
                    {
                        int at = "rgbaxyzw".IndexOf(parts[1][0]) % 4;
                        if (at < 0) continue;
                        var vec = mpb.HasVector(parts[0]) ? mpb.GetVector(parts[0]) : mat.GetVector(parts[0]);
                        vec[at] = value;
                        mpb.SetVector(parts[0], vec);
                    }
                    r.SetPropertyBlock(mpb, slot);
                }
            }
        }
    }
}

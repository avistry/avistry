using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class PerfAnimatorReport
    {
        internal bool found;
        internal string source;               // which controller was measured
        internal int layers, states, emptyStates, anyStateTransitions, behaviours;
        internal int wdOn, wdOff;             // states with a motion, by Write Defaults
        internal int parameters;              // in the FX controller
        internal int exprParameters, syncedBits;
        internal bool hasExpressionParameters, behavioursAnywhere;
        internal int toggleLayers;
        internal readonly List<string> toggleLayerNames = new List<string>();
        internal int swapClips;

        internal bool WdMixed => wdOn > 0 && wdOff > 0;
    }

    // Reads the avatar's FX controller offline and counts what the community benchmarks say costs time.
    internal static class PerfAnimator
    {
        const int FxLayerType = 5;

        sealed class Probe
        {
            internal int states, transitions, behaviours;
            internal bool bad, sub;
            internal readonly HashSet<string> parameters = new HashSet<string>();
        }

        internal static PerfAnimatorReport Analyze(Transform root, Component descriptor, HashSet<Material> swaps)
        {
            var r = new PerfAnimatorReport();
            AnimatorController fx = null;
            var others = new List<AnimatorController>();
            if (descriptor != null)
            {
                using var so = new SerializedObject(descriptor);
                foreach (var arrayName in new[] { "baseAnimationLayers", "specialAnimationLayers" })
                {
                    var arr = so.FindProperty(arrayName);
                    if (arr == null || !arr.isArray) continue;
                    for (int i = 0; i < arr.arraySize; i++)
                    {
                        var el = arr.GetArrayElementAtIndex(i);
                        var type = el.FindPropertyRelative("type");
                        var ctrl = Resolve(el.FindPropertyRelative("animatorController")?.objectReferenceValue as RuntimeAnimatorController);
                        if (ctrl == null) continue;
                        if (type != null && type.intValue == FxLayerType) fx = ctrl; else others.Add(ctrl);
                    }
                }
                var expr = so.FindProperty("expressionParameters")?.objectReferenceValue;
                if (expr != null) ReadExpressionParameters(expr, r);
                r.source = Loc.T("FX layer of the avatar descriptor");
            }
            else
            {
                var anim = root.GetComponent<Animator>();
                fx = anim != null ? Resolve(anim.runtimeAnimatorController) : null;
                r.source = Loc.T("Animator on the avatar root");
            }

            foreach (var c in others)
            {
                var tmp = new PerfAnimatorReport();
                Walk(c, tmp, null);
                if (tmp.behaviours > 0) r.behavioursAnywhere = true;
            }
            if (fx == null) return r;

            r.found = true;
            Walk(fx, r, swaps);
            r.behavioursAnywhere |= r.behaviours > 0;
            r.parameters = fx.parameters.Length;
            return r;
        }

        static AnimatorController Resolve(RuntimeAnimatorController rc) =>
            rc is AnimatorOverrideController o ? o.runtimeAnimatorController as AnimatorController : rc as AnimatorController;

        static void ReadExpressionParameters(UnityEngine.Object asset, PerfAnimatorReport r)
        {
            using var so = new SerializedObject(asset);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray) return;
            r.hasExpressionParameters = true;
            r.exprParameters = list.arraySize;
            for (int i = 0; i < list.arraySize; i++)
            {
                var p = list.GetArrayElementAtIndex(i);
                var synced = p.FindPropertyRelative("networkSynced");
                if (synced != null && !synced.boolValue) continue;
                var vt = p.FindPropertyRelative("valueType");
                r.syncedBits += vt != null && vt.intValue == 2 ? 1 : 8; // Bool 1 bit, Int and Float 8
            }
        }

        static void Walk(AnimatorController c, PerfAnimatorReport r, HashSet<Material> swaps)
        {
            var types = new Dictionary<string, AnimatorControllerParameterType>();
            foreach (var p in c.parameters) types[p.name] = p.type;
            var clips = new HashSet<Motion>();
            foreach (var layer in c.layers)
            {
                r.layers++;
                var sm = layer.stateMachine;
                if (sm == null) continue;
                var probe = new Probe();
                Visit(sm, r, probe, clips, swaps);
                bool toggle = !probe.bad && !probe.sub && probe.behaviours == 0 && probe.states >= 1 && probe.states <= 2
                    && probe.transitions >= 1 && probe.parameters.Count == 1;
                if (toggle)
                {
                    foreach (var p in probe.parameters)
                        toggle = types.TryGetValue(p, out var pt) && pt == AnimatorControllerParameterType.Bool;
                }
                if (!toggle) continue;
                r.toggleLayers++;
                if (r.toggleLayerNames.Count < 30) r.toggleLayerNames.Add(layer.name);
            }
        }

        static void Visit(AnimatorStateMachine sm, PerfAnimatorReport r, Probe probe, HashSet<Motion> clips, HashSet<Material> swaps)
        {
            r.behaviours += sm.behaviours.Length;
            probe.behaviours += sm.behaviours.Length;
            r.anyStateTransitions += sm.anyStateTransitions.Length;
            foreach (var t in sm.anyStateTransitions) Check(t, probe);
            foreach (var cs in sm.states)
            {
                var s = cs.state;
                if (s == null) continue;
                r.states++; probe.states++;
                r.behaviours += s.behaviours.Length; probe.behaviours += s.behaviours.Length;
                if (s.motion == null) r.emptyStates++;
                else if (s.writeDefaultValues) r.wdOn++; else r.wdOff++;
                if (s.motion is BlendTree) probe.bad = true;
                Collect(s.motion, r, clips, swaps);
                foreach (var t in s.transitions) Check(t, probe);
            }
            foreach (var child in sm.stateMachines)
            {
                probe.sub = true;
                if (child.stateMachine != null) Visit(child.stateMachine, r, probe, clips, swaps);
            }
        }

        // A plain toggle has exactly one condition on one Bool, and nothing else on its transitions.
        static void Check(AnimatorTransitionBase t, Probe probe)
        {
            probe.transitions++;
            var conds = t.conditions;
            if (conds.Length != 1 || (conds[0].mode != AnimatorConditionMode.If && conds[0].mode != AnimatorConditionMode.IfNot)) { probe.bad = true; return; }
            probe.parameters.Add(conds[0].parameter);
        }

        static void Collect(Motion m, PerfAnimatorReport r, HashSet<Motion> seen, HashSet<Material> swaps)
        {
            if (m == null || swaps == null || !seen.Add(m)) return;
            if (m is BlendTree bt)
            {
                foreach (var child in bt.children) Collect(child.motion, r, seen, swaps);
                return;
            }
            if (!(m is AnimationClip clip)) return;
            bool any = false;
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                if (!b.propertyName.StartsWith("m_Materials", StringComparison.Ordinal) || !typeof(Renderer).IsAssignableFrom(b.type)) continue;
                foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, b))
                    if (key.value is Material mat) { swaps.Add(mat); any = true; }
            }
            if (any) r.swapClips++;
        }
    }
}

using System.Collections.Generic;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class FeatureBuilder
    {
        readonly Dictionary<int, ClipNode> _clipNodes = new Dictionary<int, ClipNode>();

        void ReadControllers()
        {
            foreach (var slot in Vrc.ReadPlayables(_descriptor))
            {
                if (slot.isDefault) continue;
                if (slot.controller == null) continue;
                var node = new ControllerNode { playable = slot, label = slot.Label };
                var overrides = new Dictionary<AnimationClip, AnimationClip>();
                var rac = slot.controller;
                for (int depth = 0; rac is AnimatorOverrideController oc && depth < 8; depth++)
                {
                    node.overrideController = node.overrideController ?? oc;
                    var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    oc.GetOverrides(pairs);
                    foreach (var kv in pairs) if (kv.Key != null && kv.Value != null && !overrides.ContainsKey(kv.Key)) overrides[kv.Key] = kv.Value;
                    rac = oc.runtimeAnimatorController;
                }
                node.controller = rac as AnimatorController;
                if (node.controller == null) { _g.coverage.Add(Loc.F("The {0} controller could not be read.", slot.Label)); continue; }
                foreach (var p in node.controller.parameters) node.paramTypes[p.name] = p.type;
                var layers = node.controller.layers;
                for (int i = 0; i < layers.Length; i++) node.layers.Add(ScanLayer(node, i, layers[i], overrides));
                foreach (var ln in node.layers) { node.wdOn += ln.wdOn; node.wdOff += ln.wdOff; }
                _g.controllers.Add(node);
            }
            foreach (var c in _g.controllers)
                foreach (var ln in c.layers)
                {
                    foreach (var p in ln.consumes) Param(p).consumers.Add(ln);
                    foreach (var d in ln.drivers) if (d.Writes) Param(d.name).writers.Add(ln);
                }
        }

        LayerNode ScanLayer(ControllerNode c, int index, AnimatorControllerLayer layer, Dictionary<AnimationClip, AnimationClip> overrides)
        {
            var ln = new LayerNode
            {
                controller = c,
                index = index,
                name = layer.name ?? "",
                weight = layer.defaultWeight,
                hasMask = layer.avatarMask != null,
                synced = layer.syncedLayerIndex >= 0
            };
            var states = new Dictionary<AnimatorState, StateInfo>();
            WalkMachine(ln, layer, layer.stateMachine, overrides, states, new HashSet<AnimatorStateMachine>());
            foreach (var s in ln.states) { if (s.writeDefaults) ln.wdOn++; else ln.wdOff++; }
            return ln;
        }

        static StateInfo StateOf(LayerNode ln, Dictionary<AnimatorState, StateInfo> map, AnimatorState state)
        {
            if (!map.TryGetValue(state, out var info))
            {
                info = new StateInfo { name = state.name, writeDefaults = state.writeDefaultValues };
                map[state] = info;
                ln.states.Add(info);
            }
            return info;
        }

        void WalkMachine(LayerNode ln, AnimatorControllerLayer layer, AnimatorStateMachine sm, Dictionary<AnimationClip, AnimationClip> ov,
                         Dictionary<AnimatorState, StateInfo> map, HashSet<AnimatorStateMachine> seen)
        {
            if (sm == null || !seen.Add(sm)) return;
            foreach (var b in sm.behaviours) AddBehaviour(ln, null, b);
            foreach (var cs in sm.states)
            {
                var st = cs.state;
                if (st == null) continue;
                var info = StateOf(ln, map, st);
                foreach (var b in st.behaviours) AddBehaviour(ln, info, b);
                if (st.timeParameterActive) { Consume(ln, st.timeParameter); ln.timeParams.Add(st.timeParameter); }
                if (st.speedParameterActive) Consume(ln, st.speedParameter);
                if (st.mirrorParameterActive) Consume(ln, st.mirrorParameter);
                if (st.cycleOffsetParameterActive) Consume(ln, st.cycleOffsetParameter);
                foreach (var t in st.transitions) AddTransition(ln, map, t);
                var motion = ln.synced ? layer.GetOverrideMotion(st) ?? st.motion : st.motion;
                AddMotion(ln, info, motion, ov, null, new HashSet<BlendTree>());
            }
            foreach (var t in sm.anyStateTransitions) AddTransition(ln, map, t);
            foreach (var t in sm.entryTransitions) AddTransition(ln, map, t);
            foreach (var child in sm.stateMachines)
            {
                if (child.stateMachine == null) continue;
                foreach (var t in sm.GetStateMachineTransitions(child.stateMachine)) AddTransition(ln, map, t);
                WalkMachine(ln, layer, child.stateMachine, ov, map, seen);
            }
        }

        static void Consume(LayerNode ln, string param)
        {
            if (!string.IsNullOrEmpty(param)) ln.consumes.Add(param);
        }

        static void AddTransition(LayerNode ln, Dictionary<AnimatorState, StateInfo> map, AnimatorTransitionBase t)
        {
            if (t == null) return;
            var conds = t.conditions;
            foreach (var c in conds)
            {
                var cond = new Cond { param = c.parameter, mode = c.mode, threshold = c.threshold };
                ln.conds.Add(cond);
                Consume(ln, c.parameter);
            }
            if (t.destinationState == null) return;
            var dest = StateOf(ln, map, t.destinationState);
            foreach (var c in conds) dest.enter.Add(new Cond { param = c.parameter, mode = c.mode, threshold = c.threshold });
        }

        void AddBehaviour(LayerNode ln, StateInfo si, StateMachineBehaviour b)
        {
            var kind = Vrc.KindOf(b);
            if (kind == Vrc.BehaviourKind.Other) return;
            ln.behaviours.Add(kind);
            if (kind == Vrc.BehaviourKind.LayerControl) NoteLayerControl(b);
            if (kind != Vrc.BehaviourKind.ParameterDriver) return;
            var entries = Vrc.ReadDriver(b);
            ln.drivers.AddRange(entries);
            si?.drivers.AddRange(entries);
            foreach (var e in entries) if (e.type == Vrc.DriverCopy && !string.IsNullOrEmpty(e.source)) ln.reads.Add(e.source);
        }

        void AddMotion(LayerNode ln, StateInfo si, Motion m, Dictionary<AnimationClip, AnimationClip> ov, TreeChildRef direct, HashSet<BlendTree> path)
        {
            if (m is AnimationClip clip)
            {
                if (ov.TryGetValue(clip, out var over) && over != null) clip = over;
                var node = ClipFor(clip);
                if (direct != null) { if (!direct.clips.Contains(node)) direct.clips.Add(node); return; }
                if (!ln.clips.Contains(node)) ln.clips.Add(node);
                if (si != null && !si.clips.Contains(node)) si.clips.Add(node);
            }
            else if (m is BlendTree bt) WalkTree(ln, si, bt, ov, direct, path);
        }

        void WalkTree(LayerNode ln, StateInfo si, BlendTree bt, Dictionary<AnimationClip, AnimationClip> ov, TreeChildRef direct, HashSet<BlendTree> path)
        {
            if (bt == null || !path.Add(bt)) return;
            bool isDirect = bt.blendType == BlendTreeType.Direct;
            string kind = isDirect ? "Direct" : bt.blendType == BlendTreeType.Simple1D ? "1D" : "2D";
            if (!isDirect)
            {
                Consume(ln, bt.blendParameter);
                ln.treeParams.Add(bt.blendParameter);
                if (bt.blendType != BlendTreeType.Simple1D) { Consume(ln, bt.blendParameterY); ln.treeParams.Add(bt.blendParameterY); }
            }
            var children = bt.children;
            for (int i = 0; i < children.Length; i++)
            {
                var ch = children[i];
                var tc = new TreeChildRef
                {
                    layer = ln, tree = bt, index = i, kind = kind, motion = ch.motion, threshold = ch.threshold,
                    param = isDirect ? ch.directBlendParameter : bt.blendParameter
                };
                if (isDirect) Consume(ln, ch.directBlendParameter);
                // A child weighted by a constant is a container: a 1D tree inside is switched by its own parameter.
                if (isDirect && FeatureRules.IsPlumbing(Canon(tc.param)) && ch.motion is BlendTree inner && inner.blendType != BlendTreeType.Direct
                    && !FeatureRules.IsPlumbing(Canon(inner.blendParameter)))
                    tc.param = inner.blendParameter;
                ln.treeChildren.Add(tc);
                // Merged layers nest Direct trees under constant-weight children; their children are the real switches.
                bool topLevel = direct == null || FeatureRules.IsPlumbing(Canon(direct.param));
                if (isDirect && topLevel)
                {
                    ln.hasDirect = true;
                    ln.directChildren.Add(tc);
                    AddMotion(ln, si, ch.motion, ov, tc, path);
                }
                else AddMotion(ln, si, ch.motion, ov, direct, path);
            }
            path.Remove(bt);
        }

        ClipNode ClipFor(AnimationClip clip)
        {
            int id = clip.GetInstanceID();
            if (_clipNodes.TryGetValue(id, out var node)) return node;
            string assetPath = UnityEditor.AssetDatabase.GetAssetPath(clip);
            node = new ClipNode { clip = clip, name = clip.name, assetPath = assetPath, isSubAsset = assetPath.Length > 0 && UnityEditor.AssetDatabase.IsSubAsset(clip) };
            _clipNodes[id] = node;
            _g.clips.Add(node);
            foreach (var rb in FeatureScanner.GetRaw(clip).bindings) node.bindings.Add(MakeBinding(node, rb));
            return node;
        }
    }
}

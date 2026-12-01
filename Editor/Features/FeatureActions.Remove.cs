using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // Remove completely (plan 7.4): dry-run plan dialog, then the same edits on the Avistry copies. Clips, objects and
    // original files are never deleted or edited.
    internal static partial class FeatureActions
    {
        sealed class Plan
        {
            internal HashSet<string> names = new HashSet<string>();
            internal List<LayerNode> layers = new List<LayerNode>();     // owned layers that go
            internal List<string> keptLayers = new List<string>();       // owned layers kept because another layer syncs to them
            internal HashSet<int> types = new HashSet<int>();             // playable types to copy and edit
            internal int treeKids, driverEntries;
            internal List<string> care = new List<string>();
            internal List<MatJob> mats = new List<MatJob>();
            internal bool hasParam;
            internal int bitsFreed;
        }

        internal static Result Remove(FeatureGraph g, Feature f)
        {
            string why = "";
            if (g == null || !CanRemove(f, out why)) return Fail(why);
            if (f.builtAtUpload) return RemoveComponent(g, f);
            var d = g.descriptor;
            var plan = BuildPlan(g, f);
            int answer = StudioDialog.AskComplex(Loc.F("Remove '{0}' completely?", f.label), PlanText(g, f, plan),
                Loc.T("Remove completely"), Loc.T("Cancel"), Loc.T("Hide from menu instead"));
            if (answer == 2) return Hide(g, f);
            if (answer != 0) return Cancelled();

            string undo = Loc.F("Remove {0}", f.label);
            int group = BeginGroup(undo);
            var pages = f.controls.Select(c => c.page.asset).Distinct().ToList();
            var r = FeatureCopies.EnsureCopies(d, plan.types, pages, plan.hasParam, "Remove from avatar");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }

            var notes = new List<string>();
            RemoveMenuControls(r, f.controls);
            var edited = new Dictionary<int, AnimatorController>();
            foreach (int type in plan.types)
                if (r.controllers.TryGetValue(type, out var ctrl) && ctrl != null) edited[type] = ctrl;
                else notes.Add(Loc.F("The {0} controller could not be edited, so it was left as it was.", Vrc.LayerName(type)));

            foreach (var kv in edited) EditController(kv.Key, kv.Value, plan, edited, undo, notes);
            int deleted = RemoveParameters(g, f, plan, r, edited, notes);
            ApplyMaterials(g, plan.mats, undo, notes);

            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            string summary = Loc.F("'{0}' is removed: {1} menu items, {2} layers, {3} value entries deleted.",
                f.label, f.controls.Count, plan.layers.Count, deleted);
            var res = Finish(g, summary);
            res.notes.AddRange(notes);
            if (g.hasComponents) res.notes.Add(Loc.T("Layer numbers may still change at upload because of Modular Avatar or VRCFury. Test in Play mode."));
            return res;
        }

        // ---- plan ---------------------------------------------------------------------------------------------

        static Plan BuildPlan(FeatureGraph g, Feature f)
        {
            var p = new Plan();
            foreach (var n in f.paramNames) if (!string.IsNullOrEmpty(n) && !FeatureRules.IsBuiltin(n)) p.names.Add(n);
            if (!string.IsNullOrEmpty(f.primaryParam) && !FeatureRules.IsBuiltin(f.primaryParam)) p.names.Add(f.primaryParam);
            // Smoothed copies and second axes stand for these names in trees and drivers, so they go with them.
            foreach (var kv in g.aliases) if (p.names.Contains(kv.Value)) p.names.Add(kv.Key);

            foreach (var ln in f.layers)
            {
                if (ln.feature != f) { p.care.Add(Loc.F("The layer '{0}' is shared with another switch, so it stays.", ln.name)); continue; }
                var ctrl = ln.controller.controller;
                bool synced = ctrl != null && ctrl.layers.Where((l, i) => i != ln.index && l.syncedLayerIndex == ln.index).Any();
                if (synced) { p.keptLayers.Add(ln.Label); p.care.Add(Loc.F("The layer '{0}' has another layer that follows it, so it stays.", ln.name)); continue; }
                p.layers.Add(ln);
            }

            var ownedSet = new HashSet<LayerNode>(p.layers);
            foreach (var cn in g.controllers)
            {
                bool touches = cn.paramTypes.Keys.Any(p.names.Contains);
                foreach (var ln in cn.layers)
                {
                    if (ownedSet.Contains(ln)) { touches = true; continue; }
                    foreach (var tc in ln.directChildren) if (p.names.Contains(tc.param)) { p.treeKids++; touches = true; }
                    foreach (var tc in ln.treeChildren) if (p.names.Contains(tc.param)) p.care.Add(Loc.F("The blend tree in layer '{0}' also uses it and stays.", ln.name));
                    foreach (var dr in ln.drivers)
                    {
                        bool writes = p.names.Contains(dr.name), reads = !string.IsNullOrEmpty(dr.source) && p.names.Contains(dr.source);
                        if (!writes && !reads) continue;
                        p.driverEntries++;
                        touches = true;
                        if (reads && !writes && dr.type == Vrc.DriverCopy) p.care.Add(Loc.F("'{0}' copies from it. That link is removed.", dr.name));
                    }
                }
                if (touches) p.types.Add(cn.playable.type);
            }
            if (p.layers.Count > 0)
                foreach (var cn in g.controllers)
                    if (cn.layers.Any(l => l.behaviours.Contains(Vrc.BehaviourKind.LayerControl))) p.types.Add(cn.playable.type);

            foreach (var other in f.linkedFrom) if (other.to != null) p.care.Add(Loc.F("'{0}' sets or presets this switch. Its link is removed.", other.to.label));

            foreach (var n in p.names)
            {
                var entry = g.Param(n)?.entry;
                if (entry == null) continue;
                p.hasParam = true;
                p.bitsFreed += entry.Bits;
            }
            if (FeatureCopies.SharedParameterUsers(g.descriptor).Count > 0)
            {
                p.bitsFreed = 0;
                p.care.Add(Loc.T("Another avatar uses the same value list, so the entry stays (not remembered). Remove it there in the same way."));
            }
            else if (p.hasParam) p.care.Add(Loc.T("If you also have a Quest version in another project, make the same change there before you upload."));
            if (f.layers.Any(l => l.wdOn > 0 && l.wdOff > 0 || l.controller.WdMixed)) p.care.Add(Loc.T("Write Defaults is mixed in this controller. A part it changed may keep its last animated look."));
            p.mats = PlanMaterials(g, f);
            p.care = p.care.Distinct().Take(8).ToList();
            return p;
        }

        static string PlanText(FeatureGraph g, Feature f, Plan p)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Loc.T("Goes:"));
            if (f.controls.Count > 0) sb.AppendLine("  " + Loc.F("Menu: {0}", string.Join(", ", f.controls.Select(c => c.path).Distinct().Take(4))));
            if (p.layers.Count > 0) sb.AppendLine("  " + Loc.F("Animation layers: {0}", string.Join(", ", p.layers.Select(l => l.Label).Take(4))));
            if (p.treeKids > 0) sb.AppendLine("  " + Loc.F("Blend tree entries: {0}", p.treeKids));
            if (p.driverEntries > 0) sb.AppendLine("  " + Loc.F("Parameter driver entries: {0}", p.driverEntries));
            if (p.hasParam) sb.AppendLine("  " + Loc.F("Its value, unless something else uses it ({0} menu memory slots)", p.bitsFreed));
            int mats = p.mats.Count(m => m.skipAll == null && m.clear.Count > 0);
            if (mats > 0) sb.AppendLine("  " + Loc.F("Animated marks and resting look on {0} materials", mats));
            sb.AppendLine(Loc.T("Stays:"));
            sb.AppendLine("  " + Loc.F("{0} animation clips and every part of your avatar. Nothing is deleted from disk.", f.clips.Count));
            if (p.care.Count > 0)
            {
                sb.AppendLine(Loc.T("Take care:"));
                foreach (var c in p.care) sb.AppendLine("  " + c);
            }
            foreach (var m in p.mats)
            {
                if (m.skipAll != null) sb.AppendLine("  " + m.material.name + ": " + m.skipAll);
                else if (m.locked) sb.AppendLine("  " + Loc.F("{0} is locked. Unlocking and locking again makes shader files that Undo cannot remove.", m.material.name));
            }
            sb.AppendLine(Loc.F("Menu memory: {0} slots now, up to {1} after", g.syncedBits, g.syncedBits - p.bitsFreed));
            sb.AppendLine();
            sb.AppendLine(CopyNotice(g));
            sb.Append(Loc.T("Hide from menu is the safer choice and can be undone with Bring back."));
            return sb.ToString();
        }

        // ---- animator edits -----------------------------------------------------------------------------------

        static void EditController(int type, AnimatorController ctrl, Plan plan, Dictionary<int, AnimatorController> edited, string undo, List<string> notes)
        {
            Undo.RegisterCompleteObjectUndo(ctrl, undo);
            string cpath = AssetDatabase.GetAssetPath(ctrl);

            int driverEdits = 0;
            FilterBehaviours(ctrl, b =>
            {
                if (Vrc.KindOf(b) != Vrc.BehaviourKind.ParameterDriver) return true;
                using (var so = new SerializedObject(b))
                {
                    var arr = so.FindProperty("parameters");
                    if (arr == null || !arr.isArray) return true;
                    bool changed = false;
                    for (int i = arr.arraySize - 1; i >= 0; i--)
                    {
                        var el = arr.GetArrayElementAtIndex(i);
                        if (!plan.names.Contains(Vrc.Str(el, "name")) && !plan.names.Contains(Vrc.Str(el, "source"))) continue;
                        arr.DeleteArrayElementAtIndex(i);
                        changed = true;
                    }
                    if (changed) { so.ApplyModifiedProperties(); driverEdits++; }
                    return !changed || arr.arraySize > 0;
                }
            });

            foreach (var st in AllStates(ctrl))
            {
                bool stateChanges = (st.speedParameterActive && plan.names.Contains(st.speedParameter))
                    || (st.cycleOffsetParameterActive && plan.names.Contains(st.cycleOffsetParameter))
                    || (st.mirrorParameterActive && plan.names.Contains(st.mirrorParameter))
                    || (st.timeParameterActive && plan.names.Contains(st.timeParameter));
                if (stateChanges) Undo.RegisterCompleteObjectUndo(st, Loc.T("Remove switch"));
                if (st.speedParameterActive && plan.names.Contains(st.speedParameter)) st.speedParameterActive = false;
                if (st.cycleOffsetParameterActive && plan.names.Contains(st.cycleOffsetParameter)) st.cycleOffsetParameterActive = false;
                if (st.mirrorParameterActive && plan.names.Contains(st.mirrorParameter)) st.mirrorParameterActive = false;
                if (st.timeParameterActive && plan.names.Contains(st.timeParameter)) st.timeParameterActive = false;
                var trees = new List<BlendTree>();
                CollectTrees(st.motion, trees);
                foreach (var t in trees)
                {
                    if (t.blendType != BlendTreeType.Direct) continue;
                    var kids = t.children;
                    var keep = kids.Where(k => !plan.names.Contains(k.directBlendParameter)).ToArray();
                    if (keep.Length == kids.Length) continue;
                    if (AssetDatabase.GetAssetPath(t) != cpath) { notes.Add(Loc.F("A blend tree in the {0} controller is its own file, so it was not edited.", Vrc.LayerName(type))); continue; }
                    Undo.RegisterCompleteObjectUndo(t, undo);
                    t.children = keep;
                    EditorUtility.SetDirty(t);
                }
            }

            var mine = plan.layers.Where(l => l.controller.playable.type == type).OrderByDescending(l => l.index).ToList();
            foreach (var ln in mine)
            {
                var layers = ctrl.layers;
                int at = ln.index < layers.Length && layers[ln.index].name == ln.name ? ln.index : Array.FindIndex(layers, l => l.name == ln.name);
                if (at < 0) { notes.Add(Loc.F("The layer '{0}' was not found in the copy.", ln.name)); continue; }
                ctrl.RemoveLayer(at);
                var after = ctrl.layers;
                bool shifted = false;
                for (int i = 0; i < after.Length; i++)
                    if (after[i].syncedLayerIndex > at) { after[i].syncedLayerIndex--; shifted = true; }
                if (shifted) ctrl.layers = after;
                Reindex(edited.Values.Distinct(), type, at);
            }

            var refs = ReferencedParams(ctrl);
            var have = ctrl.parameters;
            for (int i = have.Length - 1; i >= 0; i--)
                if (plan.names.Contains(have[i].name) && !refs.Contains(have[i].name) && !FeatureRules.IsBuiltin(have[i].name)) ctrl.RemoveParameter(i);
            EditorUtility.SetDirty(ctrl);
        }

        // After layer `removed` is gone from the controller of playable `type`, every Layer Control that points at
        // that controller moves down one; one that points at the removed layer is dropped.
        static void Reindex(IEnumerable<AnimatorController> controllers, int type, int removed)
        {
            foreach (var c in controllers)
                FilterBehaviours(c, b =>
                {
                    if (Vrc.KindOf(b) != Vrc.BehaviourKind.LayerControl || !Vrc.ReadLayerControl(b, out _, out int layer) || !PlayableIs(b, type)) return true;
                    if (layer == removed) return false;
                    if (layer > removed)
                        using (var so = new SerializedObject(b))
                        {
                            var p = so.FindProperty("layer");
                            if (p != null) { p.intValue = layer - 1; so.ApplyModifiedProperties(); }
                        }
                    return true;
                });
        }

        static bool PlayableIs(StateMachineBehaviour b, int type)
        {
            var fi = b.GetType().GetField("playable");
            if (fi == null) return false;
            var v = fi.GetValue(b);
            string n = fi.FieldType.IsEnum ? Enum.GetName(fi.FieldType, v) : null;
            return n != null && string.Equals(n, Vrc.LayerName(type), StringComparison.OrdinalIgnoreCase);
        }

        internal static IEnumerable<string> CheckLayerControls(FeatureGraph g)
        {
            var found = new HashSet<string>();
            foreach (var cn in g.controllers)
            {
                if (cn.controller == null) continue;
                var layers = cn.controller.layers;
                if (layers.Any(l => l.syncedLayerIndex >= layers.Length)) found.Add(Loc.F("Check: a synced layer in the {0} controller points past the end.", cn.label));
                FilterBehaviours(cn.controller, b =>
                {
                    if (Vrc.KindOf(b) != Vrc.BehaviourKind.LayerControl || !Vrc.ReadLayerControl(b, out _, out int layer)) return true;
                    foreach (var target in g.controllers)
                        if (target.controller != null && PlayableIs(b, target.playable.type) && layer >= target.controller.layers.Length)
                            found.Add(Loc.F("Check: a Layer Control in the {0} controller points at layer {1}, which the {2} controller does not have.", cn.label, layer, target.label));
                    return true;
                });
            }
            return found;
        }

        // ---- animator walking ---------------------------------------------------------------------------------

        static IEnumerable<AnimatorStateMachine> Machines(AnimatorStateMachine root)
        {
            var stack = new Stack<AnimatorStateMachine>();
            var seen = new HashSet<AnimatorStateMachine>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var sm = stack.Pop();
                if (sm == null || !seen.Add(sm)) continue;
                yield return sm;
                foreach (var c in sm.stateMachines) stack.Push(c.stateMachine);
            }
        }

        static IEnumerable<AnimatorState> AllStates(AnimatorController c)
        {
            foreach (var layer in c.layers)
                foreach (var sm in Machines(layer.stateMachine))
                    foreach (var cs in sm.states)
                        if (cs.state != null) yield return cs.state;
        }

        static void CollectTrees(Motion m, List<BlendTree> into)
        {
            if (!(m is BlendTree t) || into.Contains(t)) return;
            into.Add(t);
            foreach (var ch in t.children) CollectTrees(ch.motion, into);
        }

        // Runs `keep` on every state behaviour of the controller; the ones it rejects are removed and destroyed.
        // Read-only checks pass a function that always returns true.
        static int FilterBehaviours(AnimatorController c, Func<StateMachineBehaviour, bool> keep)
        {
            int removed = 0;
            foreach (var layer in c.layers)
                foreach (var sm in Machines(layer.stateMachine))
                {
                    var machine = sm;
                    removed += FilterHolder(machine, machine.behaviours, kept => machine.behaviours = kept, keep);
                    foreach (var cs in machine.states)
                    {
                        var st = cs.state;
                        if (st != null) removed += FilterHolder(st, st.behaviours, kept => st.behaviours = kept, keep);
                    }
                }
            return removed;
        }

        static int FilterHolder(UnityEngine.Object holder, StateMachineBehaviour[] all, Action<StateMachineBehaviour[]> set, Func<StateMachineBehaviour, bool> keep)
        {
            if (all == null || all.Length == 0) return 0;
            var kept = new List<StateMachineBehaviour>();
            var gone = new List<StateMachineBehaviour>();
            foreach (var b in all) { if (b == null || keep(b)) kept.Add(b); else gone.Add(b); }
            if (gone.Count == 0) return 0;
            if (holder != null) Undo.RegisterCompleteObjectUndo(holder, Loc.T("Remove switch"));
            set(kept.ToArray());
            foreach (var b in gone) if (b != null) Undo.DestroyObjectImmediate(b);
            return gone.Count;
        }

        static HashSet<string> ReferencedParams(AnimatorController c)
        {
            var set = new HashSet<string>();
            void AddAll(AnimatorTransitionBase[] ts) { if (ts != null) foreach (var t in ts) if (t != null) foreach (var cond in t.conditions) set.Add(cond.parameter); }
            foreach (var layer in c.layers)
                foreach (var sm in Machines(layer.stateMachine))
                {
                    AddAll(sm.anyStateTransitions);
                    AddAll(sm.entryTransitions);
                    foreach (var child in sm.stateMachines) AddAll(sm.GetStateMachineTransitions(child.stateMachine));
                    foreach (var cs in sm.states) if (cs.state != null) AddAll(cs.state.transitions);
                }
            foreach (var st in AllStates(c))
            {
                if (st.speedParameterActive) set.Add(st.speedParameter);
                if (st.cycleOffsetParameterActive) set.Add(st.cycleOffsetParameter);
                if (st.mirrorParameterActive) set.Add(st.mirrorParameter);
                if (st.timeParameterActive) set.Add(st.timeParameter);
                var trees = new List<BlendTree>();
                CollectTrees(st.motion, trees);
                foreach (var t in trees)
                {
                    set.Add(t.blendParameter);
                    if (t.blendType == BlendTreeType.Direct) foreach (var k in t.children) set.Add(k.directBlendParameter);
                    else if (t.blendType != BlendTreeType.Simple1D) set.Add(t.blendParameterY);
                }
            }
            FilterBehaviours(c, b =>
            {
                if (Vrc.KindOf(b) != Vrc.BehaviourKind.ParameterDriver) return true;
                foreach (var e in Vrc.ReadDriver(b)) { if (e.Writes) set.Add(e.name); if (!string.IsNullOrEmpty(e.source)) set.Add(e.source); }
                return true;
            });
            return set;
        }

        // ---- value list ---------------------------------------------------------------------------------------

        // An entry is deleted only when nothing in the avatar still names it; otherwise it stays and is no longer
        // remembered, as with Hide. Entries are never reordered (plan 7.5).
        // Returns how many entries were deleted from the list.
        static int RemoveParameters(FeatureGraph g, Feature f, Plan plan, FeatureCopies.CopyResult r, Dictionary<int, AnimatorController> edited, List<string> notes)
        {
            if (!plan.hasParam || r.parameters == null) return 0;
            int deleted = 0;
            bool twins = r.twins.Count > 0;
            var remaining = Vrc.WalkMenu(Vrc.GetMenu(g.descriptor)).Where(p => !p.repeat).SelectMany(p => p.controls).SelectMany(c => c.AllParams).ToHashSet();
            var controllers = new List<AnimatorController>();
            foreach (var cn in g.controllers)
                controllers.Add(edited.TryGetValue(cn.playable.type, out var c) ? c : cn.controller);
            var refs = new HashSet<string>();
            foreach (var c in controllers.Where(c => c != null).Distinct()) refs.UnionWith(ReferencedParams(c));
            foreach (var n in plan.names)
            {
                if (g.Param(n)?.entry == null) continue;
                bool used = remaining.Contains(n) || refs.Contains(n) || g.Param(n).usedByComponent || UsedByDynamics(g.root, n);
                if (!used && !twins && DeleteParam(r.parameters, n)) { deleted++; continue; }
                EditParam(r.parameters, n, p => SetBool(p, "saved", false));
                notes.Add(used ? Loc.F("Kept '{0}' because something else still uses it.", n) : Loc.F("Kept '{0}' as an unused entry so the list order, and PC and Quest syncing, stay the same.", n));
            }
            return deleted;
        }

        static bool UsedByDynamics(Transform root, string name)
        {
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || !c.GetType().FullName.StartsWith("VRC.SDK3.Dynamics", StringComparison.Ordinal)) continue;
                using (var so = new SerializedObject(c))
                {
                    var p = so.FindProperty("parameter");
                    if (p != null && p.propertyType == SerializedPropertyType.String && p.stringValue.Length > 0 && name.StartsWith(p.stringValue, StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        static Result RemoveComponent(FeatureGraph g, Feature f)
        {
            if (!StudioDialog.Ask(Loc.F("Remove '{0}' completely?", f.label),
                    Loc.F("Avistry removes {0} Modular Avatar component(s) from the scene. The parts it switched stay on your avatar. Ctrl+Z puts them back.", f.components.Count),
                    Loc.T("Remove completely"), Loc.T("Cancel"))) return Cancelled();
            string undo = Loc.F("Remove {0}", f.label);
            int group = BeginGroup(undo);
            try { foreach (var c in f.components.ToList()) if (c != null) Undo.DestroyObjectImmediate(c); }
            catch (Exception e) { Undo.RevertAllDownToGroup(group); return Fail(Loc.F("Could not remove it: {0}", e.Message)); }
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("'{0}' is removed.", f.label));
        }
    }
}

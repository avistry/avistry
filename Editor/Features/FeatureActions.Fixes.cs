using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // One-click repairs offered next to a finding in Checks. Like Hide, each one asks first, works on Avistry copies
    // only, runs in one Undo group and ends by re-reading the avatar.
    internal static partial class FeatureActions
    {
        static Result NoAvatar(FeatureGraph g) => g == null || g.descriptor == null ? Fail(Loc.T("No avatar is selected.")) : null;

        static string TypeWord(int valueType) => valueType == Vrc.ParamBool ? "Bool" : valueType == Vrc.ParamFloat ? "Float" : "Int";


        internal static Result FixAddParameter(FeatureGraph g, string name, int valueType)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (g.Param(name)?.entry != null) return Fail(Loc.F("'{0}' is already in the value list.", name));
            int cost = valueType == Vrc.ParamBool ? 1 : 8;
            int free = Math.Max(0, Vrc.MaxSyncedBits - g.syncedBits);
            if (cost > free) return Fail(Loc.F("'{0}' needs {1} slots, but only {2} of {3} are free.", name, cost, free, Vrc.MaxSyncedBits));
            var twins = FeatureCopies.SharedParameterUsers(g.descriptor);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Loc.F("It is added as a {0} and uses {1} slots of menu memory. You use {2} of {3} now.", TypeWord(valueType), cost, g.syncedBits, Vrc.MaxSyncedBits));
            sb.AppendLine();
            sb.Append(CopyNotice(g));
            if (twins.Count > 0) { sb.AppendLine(); sb.Append(Loc.T("Another avatar uses the same value list. Add it there too before you upload both.")); }
            if (!StudioDialog.Ask(Loc.F("Add '{0}' to the value list?", name), sb.ToString(), Loc.T("Add it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Add {0} to the value list", name);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, null, true, "Add value");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            if (!AppendEntry(r.parameters, name, valueType)) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The value list could not be changed.")); }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            var done = Finish(g, Loc.F("'{0}' is in the value list now.", name));
            if (twins.Count > 0) done.notes.Add(Loc.T("Another avatar uses the same value list. Add it there too."));
            return done;
        }

        static bool AppendEntry(UnityEngine.Object list, string name, int valueType)
        {
            if (list == null) return false;
            using (var so = new SerializedObject(list))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) return false;
                for (int i = 0; i < arr.arraySize; i++) if (Vrc.Str(arr.GetArrayElementAtIndex(i), "name") == name) return false;
                int at = arr.arraySize;
                arr.InsertArrayElementAtIndex(at);
                var e = arr.GetArrayElementAtIndex(at);
                SetString(e, "name", name);
                SetInt(e, "valueType", valueType);
                SetBool(e, "saved", false);
                SetFloat(e, "defaultValue", 0f);
                SetBool(e, "networkSynced", true);
                SetInt(e, "bitWidth", 0); // a newer SDK field the copied neighbour would otherwise hand on
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(list);
            return true;
        }

        // Only the repeat goes. The list is matched by position on PC and Quest, so a repeat in the middle is refused
        // while another avatar lines up with this list.
        internal static Result FixDuplicateParameter(FeatureGraph g, string name)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            var entries = Vrc.ReadParams(Vrc.GetParameters(g.descriptor));
            int second = -1;
            for (int i = 0, seen = 0; i < entries.Count; i++)
                if (entries[i].name == name && ++seen == 2) { second = i; break; }
            if (second < 0) return Fail(Loc.F("'{0}' is not in the list twice any more.", name));
            if (second != entries.Count - 1 && FeatureScanner.FindTwins(g.descriptor).Count > 0)
                return Fail(Loc.T("Removing it would move the values after it, and your other avatar matches this list by position. Remove it by hand on both."));
            if (!StudioDialog.Ask(Loc.F("Remove the repeat of '{0}'?", name),
                    Loc.F("The second '{0}' goes from the value list. The first one stays.", name) + "\n\n" + CopyNotice(g), Loc.T("Remove it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Remove the repeat of {0}", name);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, null, true, "Remove repeat");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            bool done = false;
            using (var so = new SerializedObject(r.parameters))
            {
                var arr = so.FindProperty("parameters");
                for (int i = 0, seen = 0; arr != null && arr.isArray && i < arr.arraySize; i++)
                {
                    if (Vrc.Str(arr.GetArrayElementAtIndex(i), "name") != name || ++seen != 2) continue;
                    arr.DeleteArrayElementAtIndex(i);
                    so.ApplyModifiedProperties();
                    done = true;
                    break;
                }
            }
            if (!done) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The value list could not be changed.")); }
            EditorUtility.SetDirty(r.parameters);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("The repeat of '{0}' is gone.", name));
        }


        internal static Result FixAddControllerParameter(FeatureGraph g, int playableType, string name, int valueType)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            var cn = g.controllers.FirstOrDefault(c => c.playable.type == playableType);
            if (cn == null) return Fail(Loc.F("The avatar has no {0} controller to copy.", Vrc.LayerName(playableType)));
            if (cn.paramTypes.ContainsKey(name)) return Fail(Loc.F("'{0}' is already in the {1} controller.", name, cn.label));
            if (!StudioDialog.Ask(Loc.F("Add '{0}' to the {1} controller?", name, cn.label),
                    Loc.F("It is added as a {0}, the same type as in the value list.", TypeWord(valueType)) + "\n\n" + CopyNotice(g), Loc.T("Add it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Add {0} to the controller", name);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, new[] { playableType }, null, false, "Add value to controller");
            r.controllers.TryGetValue(playableType, out var ctrl);
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            if (ctrl == null) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Could not use the controller copy.")); }
            Undo.RegisterCompleteObjectUndo(ctrl, undo);
            ctrl.AddParameter(name, valueType == Vrc.ParamFloat ? AnimatorControllerParameterType.Float : valueType == Vrc.ParamInt ? AnimatorControllerParameterType.Int : AnimatorControllerParameterType.Bool);
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("'{0}' is in the {1} controller now.", name, cn.label));
        }

        internal static Result FixLayerWeight(FeatureGraph g, int playableType, int layerIndex, string layerName)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!StudioDialog.Ask(Loc.F("Set the weight of '{0}' to 1?", layerName),
                    Loc.T("A layer that starts at weight 0 never runs, so its switch does nothing. At 1 it works like any other layer.") + "\n\n" + CopyNotice(g), Loc.T("Set it to 1"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Set the weight of {0} to 1", layerName);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, new[] { playableType }, null, false, "Set layer weight");
            r.controllers.TryGetValue(playableType, out var ctrl);
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            if (ctrl == null) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Could not use the controller copy.")); }
            var layers = ctrl.layers;
            int at = layerIndex < layers.Length && layers[layerIndex].name == layerName ? layerIndex : Array.FindIndex(layers, l => l.name == layerName);
            if (at < 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.F("The layer '{0}' was not found in the copy.", layerName)); }
            Undo.RegisterCompleteObjectUndo(ctrl, undo);
            layers[at].defaultWeight = 1f;
            ctrl.layers = layers;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("The layer '{0}' now starts at weight 1.", layerName));
        }


        internal static Result FixEmptyFolder(FeatureGraph g, UnityEngine.Object page, string name, string param, int index, string path)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!StudioDialog.Ask(Loc.F("Remove the folder '{0}'?", path),
                    Loc.T("It has no page, so it opens nothing in VRChat. Only the folder item goes from the menu.") + "\n\n" + CopyNotice(g), Loc.T("Remove it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Remove the folder {0}", path);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, new[] { page }, false, "Remove empty folder");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            var copy = r.PageFor(page);
            int at = FindControl(copy, name, Vrc.SubMenu, param, index);
            if (at < 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The folder is not on that menu page any more.")); }
            SnapshotAndDelete(copy, at, "");
            if (r.record != null)
            {
                Undo.RecordObject(r.record, undo);
                r.record.ShiftIndexes(FeatureCopies.GuidOf(copy), at, -1);
                r.record.MarkDirty();
            }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("The folder '{0}' is gone from the menu.", path));
        }


        // Points the affected clips at the parts that exist now. The clips are copied first (a clip inside a controller
        // is copied with it), so the originals stay as they are.
        internal static Result FixMissingParts(FeatureGraph g, string label, List<KeyValuePair<string, string>> pairs, List<AnimationClip> clips)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            var map = new Dictionary<string, string>();
            foreach (var kv in pairs)
                if (g.root.Find(kv.Key) == null && g.root.Find(kv.Value) != null) map[kv.Key] = kv.Value;
            if (map.Count == 0) return Fail(Loc.T("Nothing to repair any more: the missing parts are found, or the new ones are gone."));

            var sb = new System.Text.StringBuilder();
            foreach (var kv in map.Take(6)) sb.AppendLine("'" + kv.Key + "'  →  '" + kv.Value + "'");
            if (map.Count > 6) sb.AppendLine(Loc.F("... and {0} more.", map.Count - 6));
            sb.AppendLine();
            sb.AppendLine(Loc.T("Check that these are the same parts, only renamed or moved. Avistry copies the animations it changes, so your originals stay as they are."));
            sb.AppendLine();
            sb.Append(CopyNotice(g));
            if (!StudioDialog.Ask(Loc.F("Point '{0}' at these parts?", label), sb.ToString(), Loc.T("Point it there"), Loc.T("Cancel"))) return Cancelled();

            var holders = g.controllers.Where(cn => cn.controller != null && cn.layers.Any(l => clips.Any(c => UsesClip(l, c)))).ToList();
            string undo = Loc.F("Repair the parts {0} points at", label);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, holders.Select(h => h.playable.type).Distinct().ToList(), null, false, "Repair animation paths");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }

            var notes = new List<string>();
            int changed = 0;
            foreach (var clip in clips)
            {
                if (!AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)).Any(b => map.ContainsKey(b.path))) continue;
                var users = holders.Where(cn => cn.layers.Any(l => UsesClip(l, clip))).ToList();
                string clipPath = AssetDatabase.GetAssetPath(clip);
                bool sub = clipPath.Length > 0 && AssetDatabase.IsSubAsset(clip);
                var owner = users.FirstOrDefault(cn => AssetDatabase.GetAssetPath(cn.controller) == clipPath);
                AnimationClip target;
                if (sub && owner != null)
                {
                    // It lives in the controller the avatar used; the controller copy holds its own version.
                    r.controllers.TryGetValue(owner.playable.type, out var ctrl);
                    string ctrlPath = ctrl == null ? "" : AssetDatabase.GetAssetPath(ctrl);
                    target = ctrlPath == clipPath ? clip : AssetDatabase.LoadAllAssetsAtPath(ctrlPath).OfType<AnimationClip>().FirstOrDefault(c => c.name == clip.name);
                    if (target == null) { notes.Add(Loc.F("The animation '{0}' was not found in the controller copy.", clip.name)); continue; }
                }
                else target = FeatureCopies.CopyClip(g.descriptor, clip, undo);
                bool rewrote = RewritePaths(target, map, undo);
                if (target == clip) { if (rewrote) changed++; continue; }
                bool repointed = false;
                foreach (var cn in users)
                {
                    if (r.controllers.TryGetValue(cn.playable.type, out var ctrl) && ctrl != null) repointed |= ReplaceMotion(ctrl, clip, target, undo);
                    repointed |= ReplaceOverride(g.descriptor, cn.playable.type, clip, target, undo);
                }
                if (!rewrote) continue;
                if (repointed) changed++;
                else notes.Add(Loc.F("The animation '{0}' is used in a way Avistry cannot repoint, so it was left as it was.", clip.name));
            }
            if (changed == 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("No animation had a path to change.")); }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            var res = Finish(g, Loc.F("'{0}' points at the parts that exist now.", label));
            res.notes.AddRange(notes);
            return res;
        }

        static bool UsesClip(LayerNode ln, AnimationClip clip) =>
            ln.clips.Any(c => c.clip == clip) || ln.treeChildren.Any(tc => tc.clips.Any(c => c.clip == clip));

        static bool RewritePaths(AnimationClip clip, Dictionary<string, string> map, string undo)
        {
            bool any = false;
            Undo.RegisterCompleteObjectUndo(clip, undo);
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (!map.TryGetValue(b.path, out string to)) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                AnimationUtility.SetEditorCurve(clip, b, null);
                var moved = b;
                moved.path = to;
                AnimationUtility.SetEditorCurve(clip, moved, curve);
                any = true;
            }
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                if (!map.TryGetValue(b.path, out string to)) continue;
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, b);
                AnimationUtility.SetObjectReferenceCurve(clip, b, null);
                var moved = b;
                moved.path = to;
                AnimationUtility.SetObjectReferenceCurve(clip, moved, keys);
                any = true;
            }
            if (any) EditorUtility.SetDirty(clip);
            return any;
        }

        // States and blend trees inside the controller copy that play `from` now play `to`.
        static bool ReplaceMotion(AnimatorController ctrl, Motion from, Motion to, string undo)
        {
            bool repointed = false;
            foreach (var st in AllStates(ctrl))
            {
                if (st.motion == from)
                {
                    Undo.RecordObject(st, undo);
                    st.motion = to;
                    EditorUtility.SetDirty(st);
                    repointed = true;
                    continue;
                }
                var trees = new List<BlendTree>();
                CollectTrees(st.motion, trees);
                foreach (var t in trees)
                {
                    var kids = t.children;
                    bool any = false;
                    for (int i = 0; i < kids.Length; i++) if (kids[i].motion == from) { kids[i].motion = to; any = true; }
                    if (!any || AssetDatabase.GetAssetPath(t) != AssetDatabase.GetAssetPath(ctrl)) continue;
                    Undo.RegisterCompleteObjectUndo(t, undo);
                    t.children = kids;
                    EditorUtility.SetDirty(t);
                    repointed = true;
                }
            }
            return repointed;
        }

        static bool ReplaceOverride(Component descriptor, int playableType, AnimationClip from, AnimationClip to, string undo)
        {
            bool repointed = false;
            foreach (var slot in Vrc.ReadPlayables(descriptor))
            {
                if (slot.type != playableType || !(slot.controller is AnimatorOverrideController oc)) continue;
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                oc.GetOverrides(pairs);
                bool any = false;
                for (int i = 0; i < pairs.Count; i++)
                    if (pairs[i].Value == from) { pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, to); any = true; }
                if (!any) continue;
                Undo.RegisterCompleteObjectUndo(oc, undo);
                oc.ApplyOverrides(pairs);
                EditorUtility.SetDirty(oc);
                repointed = true;
            }
            return repointed;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Snapshot = Avistry.Textures.AvistryFeatureRecord.ControlSnapshot;

namespace Avistry.Textures
{
    // Hide from menu and Bring back (plan 7.2, 7.3, 7.6). Every action edits Avistry copies only, in one Undo group,
    // then re-reads the avatar and reports what is wrong (7.7). The window calls these on a click, never in OnGUI.
    internal static partial class FeatureActions
    {
        internal sealed class Result
        {
            internal bool ok, cancelled, undoable;
            internal string undoName = ""; // the undo list's mark (see UndoMark) when the action ended; the window's Undo button checks it is still the newest
            internal string message = "";
            internal List<string> notes = new List<string>();
            internal List<string> problems = new List<string>();
            internal string Text => notes.Count == 0 && problems.Count == 0 ? message : message + "\n" + string.Join("\n", notes.Concat(problems));
        }

        static Result Fail(string why) => new Result { message = why };
        static Result Cancelled() => new Result { cancelled = true, message = "" };

        // ---- what can be done ---------------------------------------------------------------------------------

        internal static bool CanHide(Feature f, out string why)
        {
            why = "";
            if (f.hidden) { why = Loc.T("Already hidden."); return false; }
            if (f.IsSystem) { why = Loc.T("Other tools depend on this, so it is locked."); return false; }
            if (f.readOnly) { why = Loc.T("This one is built at upload. Edit it in the tool that made it."); return false; }
            if (f.builtAtUpload)
            {
                if (!MaMenuItems(f).Any()) { why = Loc.T("Built at upload, edit it in VRCFury or Modular Avatar."); return false; }
                foreach (var c in MaMenuItems(f)) if (!CanEditComponent(c, out why)) return false;
                return true;
            }
            if (f.controls.Count == 0) { why = Loc.T("It has no menu item to hide."); return false; }
            return true;
        }

        internal static bool CanRemove(Feature f, out string why)
        {
            why = "";
            if (f.IsSystem) { why = Loc.T("Other tools depend on this, so it is locked."); return false; }
            if (f.owner == OwnerKind.Generated) { why = Loc.T("Made by a tool. You can hide it, but removing it would break that tool."); return false; }
            if (f.readOnly) { why = Loc.T("This one is built at upload. Edit it in the tool that made it."); return false; }
            if (f.hidden) { why = Loc.T("Bring it back first, or remove it from the menu list below."); return false; }
            if (f.builtAtUpload)
            {
                if (f.components.Count == 0 || f.components.Any(c => !IsMa(c))) { why = Loc.T("Built at upload, edit it in VRCFury."); return false; }
                foreach (var c in f.components) if (!CanEditComponent(c, out why)) return false;
                return true;
            }
            if (f.kind == FeatureKind.Internal) { why = Loc.T("This is internal logic, not a switch."); return false; }
            return true;
        }

        // ---- Hide ---------------------------------------------------------------------------------------------

        // ask:false and finish:false are for the bulk actions, which ask once and read the avatar again once at the end.
        internal static Result Hide(FeatureGraph g, Feature f, bool ask = true, bool finish = true)
        {
            string why = "";
            if (g == null || !CanHide(f, out why)) return Fail(why);
            if (f.builtAtUpload) return HideComponent(g, f, ask, finish);
            var d = g.descriptor;
            var entry = g.Param(f.primaryParam)?.entry;
            bool needParams = entry != null && entry.saved;
            var pages = f.controls.Select(c => c.page.asset).Distinct().ToList();
            var twins = FeatureCopies.SharedParameterUsers(d);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Loc.F("It goes from the menu: {0}", string.Join(", ", f.controls.Select(c => c.path).Distinct())));
            sb.AppendLine(Loc.T("It stays: its animation, its value and its menu memory."));
            if (entry != null)
                sb.AppendLine(needParams ? Loc.T("It keeps how it is set now and is no longer remembered between worlds.") : Loc.T("It keeps how it is set now."));
            sb.AppendLine(Loc.F("Menu memory: {0} slots now, {0} after. Hiding frees none, so your PC and Quest versions stay in step.", g.syncedBits));
            sb.AppendLine();
            sb.AppendLine(CopyNotice(g));
            sb.Append(Loc.T("Bring back puts it exactly where it was."));
            if (twins.Count > 0) { sb.AppendLine(); sb.Append(Loc.T("Another avatar uses the same value list. Hide it there too before you upload both.")); }
            if (ask && !StudioDialog.Ask(Loc.F("Hide '{0}'?", f.label), sb.ToString(), Loc.T("Hide it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Hide {0}", f.label);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(d, null, pages, needParams, "Hide from menu");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }

            var hidden = new AvistryFeatureRecord.HiddenFeature { featureId = f.id, label = f.label };
            hidden.controls = RemoveMenuControls(r, f.controls);
            if (entry != null)
            {
                hidden.hasParameter = true;
                hidden.parameter = new AvistryFeatureRecord.ParamSnapshot
                {
                    name = entry.name, valueType = entry.valueType, defaultValue = entry.defaultValue,
                    saved = entry.saved, synced = entry.synced, listIndex = entry.index
                };
                if (needParams) EditParam(r.parameters, entry.name, p => SetBool(p, "saved", false));
            }
            // Hiding again after going back to the originals reuses a copy that already lacks the control; the first
            // snapshot is the only one that can bring it back.
            var earlier = r.record.FindHidden(f.id);
            if (hidden.controls.Count == 0 && earlier != null) hidden = earlier;
            Undo.RecordObject(r.record, undo);
            r.record.hiddenFeatures.RemoveAll(h => h.featureId == f.id);
            r.record.hiddenFeatures.Add(hidden);
            r.record.MarkDirty();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);

            Learn.Did("features.hidden");
            var res = finish ? Finish(g, Loc.F("'{0}' is hidden. Bring back puts it back.", f.label)) : Done(Loc.F("'{0}' is hidden. Bring back puts it back.", f.label));
            if (twins.Count > 0) res.notes.Add(Loc.T("Another avatar uses the same value list. Hide it there too."));
            return res;
        }

        // ---- Bring back ---------------------------------------------------------------------------------------

        internal static Result BringBack(FeatureGraph g, Feature f, bool ask = true, bool finish = true)
        {
            if (g == null || !f.hidden) return Fail(Loc.T("This one is not hidden."));
            if (f.builtAtUpload) return RestoreComponent(g, f, finish);
            var h = g.record?.FindHidden(f.id) ?? f.hiddenEntry;
            if (h == null) return Fail(Loc.T("Avistry has no saved place for this one."));
            var d = g.descriptor;

            // A page emptied by Hide is no longer in the menu. It is already an Avistry copy, so there is nothing to copy.
            var reachable = new HashSet<UnityEngine.Object>(Vrc.WalkMenu(Vrc.GetMenu(d)).Select(p => p.asset));
            var pages = new List<UnityEngine.Object>();
            foreach (var s in h.controls)
            {
                var page = FeatureCopies.LoadGuid(s.pageGuid);
                if (page == null) return Fail(Loc.T("The menu page it came from is gone. Bring it back by adding a menu item by hand."));
                if (!reachable.Contains(page))
                {
                    if (g.record != null && g.record.IsCopy(s.pageGuid)) continue;
                    return Fail(Loc.T("The menu page it came from is gone. Bring it back by adding a menu item by hand."));
                }
                if (!pages.Contains(page)) pages.Add(page);
            }
            bool needParams = h.hasParameter && Vrc.ReadParams(Vrc.GetParameters(d)).Any(p => p.name == h.parameter.name && p.saved != h.parameter.saved);
            if (ask && !StudioDialog.Ask(Loc.F("Bring back '{0}'?", f.label),
                    Loc.F("It goes back to the menu at: {0}.", string.Join(", ", h.controls.Select(c => c.pagePath.Length == 0 ? Loc.T("Main menu") : c.pagePath).Distinct())) + "\n\n" + CopyNotice(g),
                    Loc.T("Bring back"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Bring back {0}", f.label);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(d, null, pages, needParams, "Bring back");
            if (!r.ok) { Undo.RevertAllDownToGroup(group); return Fail(Loc.F("Could not bring it back: {0} The menu may have changed since it was hidden.", r.error)); }

            var notes = new List<string>();
            for (int i = h.controls.Count - 1; i >= 0; i--)
            {
                var s = h.controls[i];
                var page = r.PageFor(FeatureCopies.LoadGuid(s.pageGuid));
                if (page == null) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The menu page it came from is gone. Bring it back by adding a menu item by hand.")); }
                if (ControlExists(page, s)) continue;
                int insertAt = s.pageIndex;
                if (Vrc.ReadControls(page).Count >= Vrc.MaxControlsPerPage)
                {
                    var other = PageWithRoom(d, r);
                    if (other == null) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Every menu page is full. Make room in the menu, then try again.")); }
                    notes.Add(Loc.F("'{0}' was full, so it went on the page '{1}'.", string.IsNullOrEmpty(s.pagePath) ? Loc.T("Main menu") : s.pagePath, other.name));
                    page = other;
                    insertAt = int.MaxValue;
                }
                InsertControl(page, s, insertAt);
            }
            if (h.hasParameter && needParams) EditParam(r.parameters, h.parameter.name, p => SetBool(p, "saved", h.parameter.saved));
            Undo.RecordObject(r.record, undo);
            r.record.hiddenFeatures.Remove(h);
            r.record.MarkDirty();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);

            var res = finish ? Finish(g, Loc.F("'{0}' is back in the menu.", f.label)) : Done(Loc.F("'{0}' is back in the menu.", f.label));
            res.notes.AddRange(notes);
            return res;
        }

        // A page with room, as a copy of the avatar's current menu, or null.
        static UnityEngine.Object PageWithRoom(Component d, FeatureCopies.CopyResult first)
        {
            foreach (var p in Vrc.WalkMenu(Vrc.GetMenu(d)))
            {
                if (p.repeat || p.controls.Count >= Vrc.MaxControlsPerPage) continue;
                var r = FeatureCopies.EnsureCopies(d, null, new[] { p.asset }, false, "Bring back");
                return r.ok ? r.PageFor(p.asset) : null;
            }
            return null;
        }

        // ---- menu edits ---------------------------------------------------------------------------------------

        // Takes the controls out of the page copies and any page that becomes empty out of its single parent.
        // Returns what was removed, in removal order; Bring back restores it in reverse.
        static List<Snapshot> RemoveMenuControls(FeatureCopies.CopyResult r, List<Vrc.MenuControl> controls)
        {
            var removed = new List<Snapshot>();
            var touched = new List<Vrc.MenuPage>();
            foreach (var grp in controls.GroupBy(c => c.page))
            {
                var pageCopy = r.PageFor(grp.Key.asset);
                foreach (var c in grp.OrderByDescending(c => c.index))
                {
                    int at = FindControl(pageCopy, c.name, c.type, c.parameter, c.index);
                    if (at < 0) continue;
                    removed.Add(SnapshotAndDelete(pageCopy, at, grp.Key.path));
                }
                touched.Add(grp.Key);
            }
            foreach (var page in touched)
            {
                var cur = page;
                while (cur.parent != null && Vrc.ReadControls(r.PageFor(cur.asset)).Count == 0 && ParentCount(r, cur) == 1)
                {
                    var parentCopy = r.PageFor(cur.parent.asset);
                    var childCopy = r.PageFor(cur.asset);
                    int at = -1;
                    var list = Vrc.ReadControls(parentCopy);
                    for (int i = 0; i < list.Count; i++) if (list[i].type == Vrc.SubMenu && list[i].subMenu == childCopy) { at = i; break; }
                    if (at < 0) break;
                    removed.Add(SnapshotAndDelete(parentCopy, at, cur.parent.path));
                    cur = cur.parent;
                }
            }
            return removed;
        }

        // How many sub-menu controls lead to this page; an empty page with two parents stays. Counted in the copied
        // menu, where a reused copy may already point at the page's new copy instead of the page itself.
        static int ParentCount(FeatureCopies.CopyResult r, Vrc.MenuPage page)
        {
            int n = 0;
            var root = page;
            while (root.parent != null) root = root.parent;
            var copy = r.PageFor(page.asset);
            foreach (var p in Vrc.WalkMenu(r.PageFor(root.asset) ?? root.asset))
                foreach (var c in p.controls) if (c.type == Vrc.SubMenu && c.subMenu != null && (c.subMenu == page.asset || c.subMenu == copy)) n++;
            return n;
        }

        static int FindControl(UnityEngine.Object page, string name, int type, string param, int hint)
        {
            var list = Vrc.ReadControls(page);
            bool Same(Vrc.MenuControl c) => c.name == name && c.type == type && c.parameter == param;
            if (hint >= 0 && hint < list.Count && Same(list[hint])) return hint;
            for (int i = 0; i < list.Count; i++) if (Same(list[i])) return i;
            return -1;
        }

        static bool ControlExists(UnityEngine.Object page, Snapshot s)
        {
            foreach (var c in Vrc.ReadControls(page))
                if (c.name == s.name && c.type == s.type && c.parameter == s.parameter && Mathf.Approximately(c.value, s.value) && c.subMenu == FeatureCopies.LoadGuid(s.subMenuGuid)) return true;
            return false;
        }

        static Snapshot SnapshotAndDelete(UnityEngine.Object page, int index, string pagePath)
        {
            Snapshot snap;
            using (var so = new SerializedObject(page))
            {
                var arr = so.FindProperty("controls");
                var e = arr.GetArrayElementAtIndex(index);
                snap = new Snapshot
                {
                    name = Vrc.Str(e, "name"), type = Vrc.Int(e, "type", Vrc.Toggle), value = Vrc.Float(e, "value"), style = Vrc.Int(e, "style"),
                    pageGuid = FeatureCopies.GuidOf(page), pagePath = pagePath, pageIndex = index,
                    iconGuid = FeatureCopies.GuidOf(Vrc.Obj(e, "icon")), subMenuGuid = FeatureCopies.GuidOf(Vrc.Obj(e, "subMenu"))
                };
                var par = e.FindPropertyRelative("parameter");
                if (par != null) snap.parameter = Vrc.Str(par, "name");
                var subs = e.FindPropertyRelative("subParameters");
                if (subs != null && subs.isArray) for (int j = 0; j < subs.arraySize; j++) snap.subParameters.Add(Vrc.Str(subs.GetArrayElementAtIndex(j), "name"));
                var labels = e.FindPropertyRelative("labels");
                if (labels != null && labels.isArray)
                    for (int j = 0; j < labels.arraySize; j++)
                    {
                        var l = labels.GetArrayElementAtIndex(j);
                        snap.labelNames.Add(Vrc.Str(l, "name"));
                        snap.labelIconGuids.Add(FeatureCopies.GuidOf(Vrc.Obj(l, "icon")));
                    }
                arr.DeleteArrayElementAtIndex(index);
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
            return snap;
        }

        static void InsertControl(UnityEngine.Object page, Snapshot s, int index)
        {
            using (var so = new SerializedObject(page))
            {
                var arr = so.FindProperty("controls");
                int at = Mathf.Clamp(index, 0, arr.arraySize);
                arr.InsertArrayElementAtIndex(at);
                var e = arr.GetArrayElementAtIndex(at);
                SetString(e, "name", s.name);
                SetInt(e, "type", s.type);
                SetFloat(e, "value", s.value);
                SetInt(e, "style", s.style);
                var par = e.FindPropertyRelative("parameter");
                if (par != null) SetString(par, "name", s.parameter ?? "");
                var subs = e.FindPropertyRelative("subParameters");
                if (subs != null)
                {
                    subs.arraySize = s.subParameters.Count;
                    for (int j = 0; j < s.subParameters.Count; j++) SetString(subs.GetArrayElementAtIndex(j), "name", s.subParameters[j]);
                }
                var labels = e.FindPropertyRelative("labels");
                if (labels != null)
                {
                    labels.arraySize = s.labelNames.Count;
                    for (int j = 0; j < s.labelNames.Count; j++)
                    {
                        var l = labels.GetArrayElementAtIndex(j);
                        SetString(l, "name", s.labelNames[j]);
                        var li = l.FindPropertyRelative("icon");
                        if (li != null) li.objectReferenceValue = FeatureCopies.LoadGuid(j < s.labelIconGuids.Count ? s.labelIconGuids[j] : "");
                    }
                }
                var icon = e.FindPropertyRelative("icon");
                if (icon != null) icon.objectReferenceValue = FeatureCopies.LoadGuid(s.iconGuid);
                var sub = e.FindPropertyRelative("subMenu");
                if (sub != null) sub.objectReferenceValue = FeatureCopies.LoadGuid(s.subMenuGuid);
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
        }

        // ---- parameter list edits -----------------------------------------------------------------------------

        static bool EditParam(UnityEngine.Object list, string name, Action<SerializedProperty> edit)
        {
            if (list == null) return false;
            using (var so = new SerializedObject(list))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) return false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    var e = arr.GetArrayElementAtIndex(i);
                    if (Vrc.Str(e, "name") != name) continue;
                    edit(e);
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(list);
                    return true;
                }
            }
            return false;
        }

        // Only the last entry may go: removing a middle one would shift every later entry, and PC and Quest lists
        // match by position.
        static bool DeleteParam(UnityEngine.Object list, string name)
        {
            if (list == null) return false;
            using (var so = new SerializedObject(list))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) return false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    if (Vrc.Str(arr.GetArrayElementAtIndex(i), "name") != name) continue;
                    if (i != arr.arraySize - 1) return false;
                    arr.DeleteArrayElementAtIndex(i);
                    so.ApplyModifiedProperties();
                    EditorUtility.SetDirty(list);
                    return true;
                }
            }
            return false;
        }

        static void SetBool(SerializedProperty e, string rel, bool v) { var p = e.FindPropertyRelative(rel); if (p != null) p.boolValue = v; }
        static void SetInt(SerializedProperty e, string rel, int v) { var p = e.FindPropertyRelative(rel); if (p != null) p.intValue = v; }
        static void SetFloat(SerializedProperty e, string rel, float v) { var p = e.FindPropertyRelative(rel); if (p != null) p.floatValue = v; }
        static void SetString(SerializedProperty e, string rel, string v) { var p = e.FindPropertyRelative(rel); if (p != null) p.stringValue = v; }

        // ---- Modular Avatar components (built at upload) ------------------------------------------------------

        static bool IsMa(Component c) => c != null && c.GetType().FullName.StartsWith("nadena.dev.modular_avatar.", StringComparison.Ordinal);

        static IEnumerable<Component> MaMenuItems(Feature f) => f.components.Where(c => IsMa(c) && c.GetType().Name == "ModularAvatarMenuItem");

        // Never edits a prefab asset, a package file or a component that is part of a prefab instance.
        static bool CanEditComponent(Component c, out string why)
        {
            why = "";
            if (c == null) { why = Loc.T("The component is gone."); return false; }
            if (EditorUtility.IsPersistent(c) || PrefabUtility.IsPartOfPrefabInstance(c) || PrefabUtility.IsPartOfPrefabAsset(c))
            {
                why = Loc.T("It comes from a prefab. Open the prefab to change it.");
                return false;
            }
            return true;
        }

        static Result HideComponent(FeatureGraph g, Feature f, bool ask = true, bool finish = true)
        {
            var items = MaMenuItems(f).ToList();
            if (ask && !StudioDialog.Ask(Loc.F("Hide '{0}'?", f.label),
                    Loc.T("Avistry takes out the Modular Avatar menu item. It saves the settings first, so Bring back puts it back as it was. Nothing in your project files changes."),
                    Loc.T("Hide it"), Loc.T("Cancel"))) return Cancelled();
            string undo = Loc.F("Hide {0}", f.label);
            int group = BeginGroup(undo);
            var record = FeatureCopies.GetOrCreateRecord(g.descriptor);
            Undo.RecordObject(record, undo);
            record.hiddenComponents.RemoveAll(h => h.featureId == f.id);
            try
            {
                foreach (var c in items)
                {
                    record.hiddenComponents.Add(new AvistryFeatureRecord.HiddenComponent
                    {
                        featureId = f.id, label = f.label, typeName = c.GetType().FullName,
                        objectPath = AnimationUtility.CalculateTransformPath(c.transform, g.root), json = EditorJsonUtility.ToJson(c)
                    });
                    Undo.DestroyObjectImmediate(c);
                }
            }
            catch (Exception e) { Undo.RevertAllDownToGroup(group); return Fail(Loc.F("Could not take out the menu item: {0}", e.Message)); }
            record.MarkDirty();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            Learn.Did("features.hidden");
            return finish ? Finish(g, Loc.F("'{0}' is hidden. Bring back puts it back.", f.label)) : Done(Loc.F("'{0}' is hidden. Bring back puts it back.", f.label));
        }

        static Result RestoreComponent(FeatureGraph g, Feature f, bool finish = true)
        {
            var record = g.record;
            var list = record == null ? new List<AvistryFeatureRecord.HiddenComponent>() : record.hiddenComponents.Where(h => h.featureId == f.id).ToList();
            if (list.Count == 0) return Fail(Loc.T("Avistry has no saved place for this one."));
            string undo = Loc.F("Bring back {0}", f.label);
            int group = BeginGroup(undo);
            Undo.RecordObject(record, undo);
            // Resolve everything first so a missing object cannot leave the feature half restored.
            var targets = new List<(AvistryFeatureRecord.HiddenComponent h, GameObject go, Type type)>();
            foreach (var h in list)
            {
                var t = g.root.Find(h.objectPath);
                var go = h.objectPath.Length == 0 ? g.root.gameObject : t != null ? t.gameObject : null;
                var type = Vrc.FindType(h.typeName);
                if (go == null || type == null) { Undo.CollapseUndoOperations(group); return Fail(Loc.T("The object it was on is gone, or Modular Avatar is not installed.")); }
                targets.Add((h, go, type));
            }
            foreach (var (h, go, type) in targets)
            {
                var comp = Undo.AddComponent(go, type);
                if (comp == null) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Could not add the menu item back.")); }
                EditorJsonUtility.FromJsonOverwrite(h.json, comp);
                record.hiddenComponents.Remove(h);
            }
            record.MarkDirty();
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return finish ? Finish(g, Loc.F("'{0}' is back in the menu.", f.label)) : Done(Loc.F("'{0}' is back in the menu.", f.label));
        }

        // ---- shared pieces ------------------------------------------------------------------------------------

        static int BeginGroup(string name)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            return group;
        }

        static string CopyNotice(FeatureGraph g)
        {
            bool has = g.record != null && g.record.copies.Count > 0;
            return has ? Loc.T("Your avatar already uses Avistry copies of its files. Your original files stay as they are.")
                       : Loc.T("Avistry will make copies of your avatar's menu and value files and point your avatar at them. Your original files stay as they are.");
        }

        static Result Done(string message) => new Result { ok = true, undoable = true, message = message };

        static Result Finish(FeatureGraph before, string message)
        {
            var res = new Result { ok = true, undoable = true, message = message };
            res.problems = Validate(before.descriptor, before.syncedBits);
            return res;
        }

        // ---- validation (plan 7.7) ----------------------------------------------------------------------------

        // Re-reads the avatar and returns plain sentences for anything that looks wrong. Slots over 256 are only
        // reported when this action made it worse.
        internal static List<string> Validate(Component d, int bitsBefore)
        {
            var issues = new List<string>();
            FeatureScanner.Invalidate();
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) { issues.Add(Loc.T("Check: the avatar could not be read again.")); return issues; }
            foreach (var page in g.menus)
            {
                if (page.repeat) continue;
                string where = page.path.Length == 0 ? Loc.T("the main menu") : "'" + page.path + "'";
                if (page.controls.Count > Vrc.MaxControlsPerPage) issues.Add(Loc.F("Check: {0} has more than 8 items.", where));
                if (page.parent != null && page.controls.Count == 0) issues.Add(Loc.F("Check: {0} is empty.", where));
                foreach (var c in page.controls)
                    foreach (var p in c.AllParams)
                        if (g.Param(p)?.entry == null && !FeatureRules.IsBuiltin(p) && FeatureRules.SystemOfParam(p) == null)
                            issues.Add(Loc.F("Check: the menu item '{0}' uses '{1}', which is not in the value list.", c.path, p));
            }
            if (g.syncedBits > Vrc.MaxSyncedBits && g.syncedBits > bitsBefore)
                issues.Add(Loc.F("Check: the avatar now uses {0} of {1} menu memory slots.", g.syncedBits, Vrc.MaxSyncedBits));
            if (!g.hasComponents)
            {
                var names = new HashSet<string>();
                foreach (var cn in g.controllers)
                    foreach (var ln in cn.layers)
                    {
                        var used = new HashSet<string>(ln.consumes);
                        used.UnionWith(ln.reads);
                        used.UnionWith(ln.treeParams);
                        foreach (var dr in ln.drivers) { if (dr.Writes) used.Add(dr.name); if (!string.IsNullOrEmpty(dr.source)) used.Add(dr.source); }
                        foreach (var p in used)
                            if (!string.IsNullOrEmpty(p) && !cn.paramTypes.ContainsKey(p) && !FeatureRules.IsBuiltin(p) && names.Add(cn.label + "|" + p))
                                issues.Add(Loc.F("Check: the {0} animations use '{1}', which the controller does not have.", cn.label, p));
                    }
            }
            issues.AddRange(CheckLayerControls(g));
            if (issues.Count > 12) { int more = issues.Count - 12; issues.RemoveRange(12, more); issues.Add(Loc.F("... and {0} more.", more)); }
            return issues;
        }
    }
}

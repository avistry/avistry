using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // Copy-on-edit for the files an avatar's switches live in (plan 4.6, 4.7). Originals are never changed:
    // the descriptor is pointed at "<name>_avistry" copies under one Undo group, and the copies stay on disk.
    internal static class FeatureCopies
    {
        internal const string Label = "Avistry";

        internal sealed class CopyResult
        {
            internal bool ok;
            internal string error = "";
            internal AvistryFeatureRecord record;
            internal UnityEngine.Object parameters;  // the list in use after the call (a copy when needParams)
            internal UnityEngine.Object menuRoot;
            internal Dictionary<UnityEngine.Object, UnityEngine.Object> pages = new Dictionary<UnityEngine.Object, UnityEngine.Object>(); // original page -> copy
            internal Dictionary<int, AnimatorController> controllers = new Dictionary<int, AnimatorController>(); // playable type -> controller to edit
            internal List<string> created = new List<string>(); // paths of copies made by this call
            internal List<Component> twins = new List<Component>(); // other descriptors that use the same parameter list

            internal UnityEngine.Object PageFor(UnityEngine.Object page) => page != null && pages.TryGetValue(page, out var c) ? c : page;
        }

        internal sealed class CopyInfo
        {
            internal string kind = "";
            internal UnityEngine.Object copy;
            internal string copyPath = "", originalPath = "";
            internal bool inUse; // the descriptor points at it now
        }

        // ---- records ------------------------------------------------------------------------------------------

        static List<AvistryFeatureRecord> s_records;
        static bool s_recordsStale = true;

        // Records only appear or vanish with project changes; GetOrCreateRecord adds the ones this class makes, so a
        // hierarchy change must not trigger another search of the whole project.
        static FeatureCopies() { EditorApplication.projectChanged += () => s_recordsStale = true; }

        static List<AvistryFeatureRecord> AllRecords()
        {
            if (s_records != null && !s_recordsStale) { s_records.RemoveAll(r => r == null); return s_records; }
            s_records = new List<AvistryFeatureRecord>();
            foreach (var guid in AssetDatabase.FindAssets("t:AvistryFeatureRecord"))
            {
                var r = AssetDatabase.LoadAssetAtPath<AvistryFeatureRecord>(AssetDatabase.GUIDToAssetPath(guid));
                if (r != null) s_records.Add(r);
            }
            s_recordsStale = false;
            return s_records;
        }

        internal static string AvatarKey(Component d)
        {
            var t = d.transform;
            string path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return d.gameObject.scene.path + "|" + path;
        }

        static IEnumerable<(string kind, string guid)> ReferencedGuids(Component d)
        {
            var menu = Vrc.GetMenu(d);
            if (menu != null) yield return (AvistryFeatureRecord.Kind_Menu, GuidOf(menu));
            var list = Vrc.GetParameters(d);
            if (list != null) yield return (AvistryFeatureRecord.Kind_Parameters, GuidOf(list));
            foreach (var slot in Vrc.ReadPlayables(d))
            {
                if (slot.controller == null) continue;
                yield return (AvistryFeatureRecord.Kind_Controller, GuidOf(slot.controller));
                if (slot.controller is AnimatorOverrideController oc && oc.runtimeAnimatorController != null) yield return (AvistryFeatureRecord.Kind_Controller, GuidOf(oc.runtimeAnimatorController));
            }
        }

        internal static string GuidOf(UnityEngine.Object o)
        {
            string path = o == null ? "" : AssetDatabase.GetAssetPath(o);
            return path.Length == 0 ? "" : AssetDatabase.AssetPathToGUID(path);
        }

        internal static UnityEngine.Object LoadGuid(string guid)
        {
            string path = string.IsNullOrEmpty(guid) ? "" : AssetDatabase.GUIDToAssetPath(guid);
            return path.Length == 0 ? null : AssetDatabase.LoadMainAssetAtPath(path);
        }

        // The record for this avatar, or null. Matched first by the menu and controller copies the descriptor uses now,
        // then by the avatar's place in the scene, and only last by the parameter list, which a PC and Quest pair share.
        internal static AvistryFeatureRecord FindRecord(Component descriptor)
        {
            if (descriptor == null) return null;
            var records = AllRecords();
            if (records.Count == 0) return null;
            foreach (var (kind, guid) in ReferencedGuids(descriptor))
            {
                if (kind == AvistryFeatureRecord.Kind_Parameters) continue;
                foreach (var r in records)
                    if (r.IsCopy(guid)) return r;
            }
            string key = AvatarKey(descriptor);
            foreach (var r in records) if (r.avatarKey == key) return r;
            foreach (var (kind, guid) in ReferencedGuids(descriptor))
            {
                if (kind != AvistryFeatureRecord.Kind_Parameters) continue;
                foreach (var r in records)
                    if (r.IsCopy(guid)) return r;
            }
            return null;
        }

        internal static AvistryFeatureRecord GetOrCreateRecord(Component descriptor)
        {
            var existing = FindRecord(descriptor);
            if (existing != null) return existing;
            string avatar = Sanitize(descriptor.gameObject.name);
            string folder = FolderFor(descriptor, AssetDatabase.GetAssetPath(Vrc.GetParameters(descriptor)));
            string path = FreePath(folder, avatar, "_avistry_features", ".asset");
            var record = ScriptableObject.CreateInstance<AvistryFeatureRecord>();
            record.avatarKey = AvatarKey(descriptor);
            record.avatarName = descriptor.gameObject.name;
            AssetDatabase.CreateAsset(record, path);
            AssetDatabase.SetLabels(record, new[] { Label });
            AllRecords().Add(record);
            return record;
        }

        // ---- copying ------------------------------------------------------------------------------------------

        // Makes (or reuses) the copies an edit needs and points the descriptor at them in one Undo group.
        //   controllerTypes: playable layer types to edit (Vrc.LayerFx), or null
        //   menuPages: menu pages that will change; each page and every parent page above it is copied, no others
        //   needParams: the parameter list will change
        // newGeneration forces fresh "_avistry_2" files, the fallback when Undo cannot restore a copy exactly.
        internal static CopyResult EnsureCopies(Component descriptor, IEnumerable<int> controllerTypes, IEnumerable<UnityEngine.Object> menuPages,
                                                bool needParams, string undoName = "Use Avistry copies", bool newGeneration = false)
        {
            var r = new CopyResult();
            if (descriptor == null) { r.error = Loc.T("No avatar is selected."); return r; }
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Loc.T(undoName));
            try
            {
                r.record = GetOrCreateRecord(descriptor);
                var ctx = new Ctx { d = descriptor, r = r, fresh = newGeneration };
                if (needParams) CopyParameters(ctx);
                else r.parameters = Vrc.GetParameters(descriptor);
                if (controllerTypes != null) foreach (int type in controllerTypes.Distinct()) CopyController(ctx, type);
                if (menuPages != null) foreach (var page in menuPages) if (page != null) CopyMenuPath(ctx, page);
                r.menuRoot = Vrc.GetMenu(descriptor);
                r.twins = SharedParameterUsers(descriptor);
                EditorUtility.SetDirty(r.record);
                AssetDatabase.SaveAssets();
                r.ok = true;
            }
            catch (Exception e)
            {
                r.ok = false;
                r.error = e.Message;
            }
            finally { Undo.CollapseUndoOperations(group); }
            FeatureScanner.Invalidate();
            return r;
        }

        sealed class Ctx
        {
            internal Component d;
            internal CopyResult r;
            internal bool fresh;
        }

        static void CopyParameters(Ctx c)
        {
            var list = Vrc.GetParameters(c.d);
            if (list == null) throw new InvalidOperationException(Loc.T("The avatar has no parameter list."));
            var copy = CopyOne(c, list, AvistryFeatureRecord.Kind_Parameters, -1, shareAcrossAvatars: true);
            if (copy != list && !Vrc.SetParameters(c.d, copy)) throw new InvalidOperationException(Loc.T("Could not use the parameter list copy."));
            c.r.parameters = copy;
        }

        static void CopyController(Ctx c, int type)
        {
            Vrc.Playable? found = null;
            foreach (var slot in Vrc.ReadPlayables(c.d)) if (slot.type == type && !slot.isDefault && slot.controller != null) { found = slot; break; }
            if (found == null) throw new InvalidOperationException(Loc.F("The avatar has no {0} controller to copy.", Vrc.LayerName(type)));
            var slotRef = found.Value;
            var top = slotRef.controller;
            RuntimeAnimatorController newTop;
            if (top is AnimatorOverrideController oc)
            {
                // The override and its base are copied together, then the override's base is repointed to the copy.
                var baseCopy = oc.runtimeAnimatorController == null ? null : (RuntimeAnimatorController)CopyOne(c, oc.runtimeAnimatorController, AvistryFeatureRecord.Kind_Controller, type);
                var ocCopy = (AnimatorOverrideController)CopyOne(c, oc, AvistryFeatureRecord.Kind_Controller, type);
                if (baseCopy != null && ocCopy.runtimeAnimatorController != baseCopy) RepointOverride(ocCopy, baseCopy);
                newTop = ocCopy;
                c.r.controllers[type] = baseCopy as AnimatorController;
            }
            else
            {
                newTop = (RuntimeAnimatorController)CopyOne(c, top, AvistryFeatureRecord.Kind_Controller, type);
                c.r.controllers[type] = newTop as AnimatorController;
            }
            if (newTop != top && !Vrc.SetPlayableController(c.d, slotRef, newTop)) throw new InvalidOperationException(Loc.T("Could not use the controller copy."));
        }

        // Changing an override's base drops overrides whose original clip is no longer in the base, so they are
        // put back by position (the copy has the same clips in the same order).
        static void RepointOverride(AnimatorOverrideController oc, RuntimeAnimatorController newBase)
        {
            var before = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            oc.GetOverrides(before);
            oc.runtimeAnimatorController = newBase;
            var after = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            oc.GetOverrides(after);
            if (before.Count == after.Count)
            {
                for (int i = 0; i < after.Count; i++) after[i] = new KeyValuePair<AnimationClip, AnimationClip>(after[i].Key, before[i].Value);
                oc.ApplyOverrides(after);
            }
            EditorUtility.SetDirty(oc);
        }

        // Copies the requested page and every page above it, then links each copy to the copy above it. Only the
        // control on this path is repointed, so another menu entry that shares the page keeps the original.
        static void CopyMenuPath(Ctx c, UnityEngine.Object requested)
        {
            var root = Vrc.GetMenu(c.d);
            if (root == null) throw new InvalidOperationException(Loc.T("The avatar has no menu."));
            var wanted = c.r.PageFor(requested);
            Vrc.MenuPage target = null;
            foreach (var p in Vrc.WalkMenu(root)) if (p.asset == wanted && !p.repeat) { target = p; break; }
            if (target == null) throw new InvalidOperationException(Loc.T("That menu page is not part of the avatar's menu."));

            var chain = new List<Vrc.MenuPage>();
            for (var p = target; p != null; p = p.parent) chain.Insert(0, p);
            UnityEngine.Object parentCopy = null;
            int parentControl = -1;
            foreach (var page in chain)
            {
                var original = page.asset;
                var copy = CopyOne(c, original, AvistryFeatureRecord.Kind_Menu, -1);
                if (copy != original) c.r.pages[original] = copy; else c.r.pages[original] = original;
                if (parentCopy == null) { if (copy != root && !Vrc.SetMenu(c.d, copy)) throw new InvalidOperationException(Loc.T("Could not use the menu copy.")); }
                else SetSubMenu(parentCopy, parentControl, copy);
                parentCopy = copy;
                parentControl = -1;
                // The next page down is the one reached through this page's control with that index.
                foreach (var next in chain) if (next.parent == page) { parentControl = next.parentControl; break; }
            }
        }

        static void SetSubMenu(UnityEngine.Object page, int controlIndex, UnityEngine.Object child)
        {
            using (var so = new SerializedObject(page))
            {
                var arr = so.FindProperty("controls");
                if (arr == null || controlIndex < 0 || controlIndex >= arr.arraySize) throw new InvalidOperationException(Loc.T("Could not link the menu copy."));
                var sub = arr.GetArrayElementAtIndex(controlIndex).FindPropertyRelative("subMenu");
                if (sub == null || sub.objectReferenceValue == child) return;
                sub.objectReferenceValue = child;
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
        }

        static UnityEngine.Object CopyOne(Ctx c, UnityEngine.Object original, string kind, int playableType, bool shareAcrossAvatars = false)
        {
            string origPath = AssetDatabase.GetAssetPath(original);
            if (origPath.Length == 0) throw new InvalidOperationException(Loc.F("'{0}' is not a file in the project, so it cannot be copied.", original.name));
            string guid = AssetDatabase.AssetPathToGUID(origPath);
            var record = c.r.record;
            if (record.IsCopy(guid) || IsLabelled(original)) return original;

            if (!c.fresh)
            {
                var entry = record.FindByOriginal(guid, kind);
                var reused = entry == null ? null : LoadGuid(entry.copyGuid);
                if (reused != null) return reused;
                if (shareAcrossAvatars)
                {
                    foreach (var other in AllRecords())
                    {
                        var e = other == record ? null : other.FindByOriginal(guid, kind);
                        var shared = e == null ? null : LoadGuid(e.copyGuid);
                        if (shared == null) continue;
                        record.AddCopy(kind, guid, e.copyGuid, playableType);
                        return shared;
                    }
                }
            }

            string folder = FolderFor(c.d, origPath);
            string dest = FreePath(folder, Path.GetFileNameWithoutExtension(origPath), "_avistry", Path.GetExtension(origPath));
            if (!AssetDatabase.CopyAsset(origPath, dest)) throw new InvalidOperationException(Loc.F("Could not copy '{0}'.", Path.GetFileName(origPath)));
            var copy = AssetDatabase.LoadMainAssetAtPath(dest);
            if (copy == null) throw new InvalidOperationException(Loc.F("Could not open the copy of '{0}'.", Path.GetFileName(origPath)));
            AssetDatabase.SetLabels(copy, AssetDatabase.GetLabels(copy).Concat(new[] { Label }).Distinct().ToArray());
            record.AddCopy(kind, guid, AssetDatabase.AssetPathToGUID(dest), playableType);
            c.r.created.Add(dest);
            return copy;
        }

        // A copy of a clip in its own file next to the original, so a repair never edits the original. A clip that is
        // already one of Avistry's own files is returned as it is.
        internal static AnimationClip CopyClip(Component d, AnimationClip clip, string undoName)
        {
            string origPath = AssetDatabase.GetAssetPath(clip);
            if (origPath.Length > 0 && !AssetDatabase.IsSubAsset(clip) && IsLabelled(clip)) return clip;
            string dest = FreePath(FolderFor(d, origPath), Sanitize(clip.name), "_avistry", ".anim");
            var copy = new AnimationClip();
            EditorUtility.CopySerialized(clip, copy);
            copy.name = Path.GetFileNameWithoutExtension(dest);
            AssetDatabase.CreateAsset(copy, dest);
            AssetDatabase.SetLabels(copy, new[] { Label });
            Undo.RegisterCreatedObjectUndo(copy, undoName);
            var rec = GetOrCreateRecord(d);
            if (rec != null && origPath.Length > 0)
            {
                Undo.RecordObject(rec, undoName);
                rec.AddCopy(AvistryFeatureRecord.Kind_Other, AssetDatabase.AssetPathToGUID(origPath), AssetDatabase.AssetPathToGUID(dest));
                rec.MarkDirty();
            }
            return copy;
        }

        static bool IsLabelled(UnityEngine.Object o) => AssetDatabase.GetLabels(o).Contains(Label);

        // ---- paths --------------------------------------------------------------------------------------------

        static string Sanitize(string name)
        {
            foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
            name = name.Trim();
            return name.Length == 0 ? "Avatar" : name;
        }

        // Next to the original when it is under Assets/, otherwise Assets/Avistry/<avatar>/.
        static string FolderFor(Component d, string originalPath)
        {
            string folder = null;
            if (!string.IsNullOrEmpty(originalPath) && originalPath.StartsWith("Assets/", StringComparison.Ordinal))
                folder = Path.GetDirectoryName(originalPath).Replace('\\', '/');
            if (string.IsNullOrEmpty(folder)) folder = "Assets/Avistry/" + Sanitize(d.gameObject.name);
            EnsureFolder(folder);
            return folder;
        }

        static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            if (string.IsNullOrEmpty(parent) || parent == folder) return;
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // name_avistry, name_avistry_2, name_avistry_3, ...
        static string FreePath(string folder, string name, string suffix, string ext)
        {
            for (int n = 1; n < 10000; n++)
            {
                string candidate = n == 1 ? name + suffix : name + suffix + "_" + n;
                string path = folder + "/" + candidate + ext;
                if (AssetDatabase.AssetPathToGUID(path).Length == 0 && !File.Exists(path)) return path;
            }
            throw new IOException(Loc.T("Too many copies with the same name."));
        }

        // ---- queries ------------------------------------------------------------------------------------------

        // Other descriptors in the scene that use the same parameter list asset (a PC and Quest pair). Both get the
        // same copy, so the lists stay identical. FeatureScanner.FindTwins is looser on purpose: it also finds a Quest
        // list that merely lines up, which is enough to warn about but not to edit together.
        internal static List<Component> SharedParameterUsers(Component descriptor)
        {
            var result = new List<Component>();
            var mine = Vrc.GetParameters(descriptor);
            if (mine == null) return result;
            var record = FindRecord(descriptor);
            string myGuid = GuidOf(mine);
            var myOriginal = record?.FindByCopy(myGuid);
            foreach (var other in Vrc.FindDescriptors())
            {
                if (other == descriptor) continue;
                var theirs = Vrc.GetParameters(other);
                if (theirs == null) continue;
                string g = GuidOf(theirs);
                if (theirs == mine || (myOriginal != null && g == myOriginal.originalGuid)) result.Add(other);
            }
            return result;
        }

        // For Clean up: lists what Avistry made for this avatar. It never deletes anything.
        internal static List<CopyInfo> ListCopies(Component descriptor)
        {
            var list = new List<CopyInfo>();
            var record = FindRecord(descriptor);
            var inUse = new HashSet<string>(ReferencedGuids(descriptor).Select(x => x.guid).Where(g => g.Length > 0));
            foreach (var p in Vrc.WalkMenu(Vrc.GetMenu(descriptor))) inUse.Add(GuidOf(p.asset));
            var seen = new HashSet<string>();
            if (record != null)
            {
                foreach (var e in record.copies)
                {
                    if (!seen.Add(e.copyGuid)) continue;
                    var obj = LoadGuid(e.copyGuid);
                    list.Add(new CopyInfo
                    {
                        kind = e.kind, copy = obj, copyPath = AssetDatabase.GUIDToAssetPath(e.copyGuid),
                        originalPath = AssetDatabase.GUIDToAssetPath(e.originalGuid), inUse = inUse.Contains(e.copyGuid)
                    });
                }
            }
            foreach (var guid in inUse)
            {
                if (guid.Length == 0 || seen.Contains(guid)) continue;
                var obj = LoadGuid(guid);
                if (obj == null || !IsLabelled(obj)) continue;
                list.Add(new CopyInfo { kind = AvistryFeatureRecord.Kind_Other, copy = obj, copyPath = AssetDatabase.GUIDToAssetPath(guid), inUse = true });
            }
            return list;
        }

        // Points the descriptor back at the original files the record knows about, under one Undo group. The copies
        // stay on disk. Returns how many references were changed.
        internal static int UseOriginals(Component descriptor)
        {
            var record = FindRecord(descriptor);
            if (record == null) return 0;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Loc.T("Use the original files"));
            int changed = 0;
            var menu = Vrc.GetMenu(descriptor);
            var menuOrig = menu == null ? null : record.FindByCopy(GuidOf(menu));
            if (menuOrig != null && LoadGuid(menuOrig.originalGuid) is UnityEngine.Object m && Vrc.SetMenu(descriptor, m)) changed++;
            var list = Vrc.GetParameters(descriptor);
            var listOrig = list == null ? null : record.FindByCopy(GuidOf(list));
            if (listOrig != null && LoadGuid(listOrig.originalGuid) is UnityEngine.Object l && Vrc.SetParameters(descriptor, l)) changed++;
            foreach (var slot in Vrc.ReadPlayables(descriptor))
            {
                if (slot.controller == null) continue;
                var orig = record.FindByCopy(GuidOf(slot.controller));
                if (orig != null && LoadGuid(orig.originalGuid) is RuntimeAnimatorController c && Vrc.SetPlayableController(descriptor, slot, c)) changed++;
            }
            Undo.CollapseUndoOperations(group);
            FeatureScanner.Invalidate();
            return changed;
        }
    }
}

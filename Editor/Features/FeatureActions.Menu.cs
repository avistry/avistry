using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Tidying the menu: rename an item, move it up or down, move it to another folder. Every edit is made on the
    // Avistry copy of the page, in one Undo group; the item keeps its icon, value and sub-menu.
    internal static partial class FeatureActions
    {
        internal static bool CanEditItem(FeatureGraph g, Vrc.MenuControl c, out string why)
        {
            why = "";
            if (g == null || c == null || c.page == null) { why = Loc.T("This item is gone."); return false; }
            var f = c.type == Vrc.SubMenu ? null : g.FindByParam(c.PrimaryParam);
            if (f != null && (f.builtAtUpload || f.readOnly)) { why = Loc.T("This one is built at upload. Edit it in the tool that made it."); return false; }
            if (c.page.asset == null || AssetDatabase.GetAssetPath(c.page.asset).Length == 0) { why = Loc.T("The menu page is not a file in the project."); return false; }
            return true;
        }

        // The words to put in an unnamed item: the switch's own name, or the folder's page name.
        internal static string SuggestName(FeatureGraph g, Vrc.MenuControl c)
        {
            if (g == null || c == null || !string.IsNullOrWhiteSpace(Vrc.Plain(c.name))) return null;
            string word = null;
            if (c.type == Vrc.SubMenu) { if (c.subMenu != null) word = ObjectNames.NicifyVariableName(c.subMenu.name); }
            else
            {
                var f = g.FindByParam(c.PrimaryParam);
                word = f != null && !string.IsNullOrWhiteSpace(f.label) ? f.label : c.PrimaryParam;
                if (word != null && word.StartsWith("Unnamed", StringComparison.Ordinal)) word = c.PrimaryParam;
            }
            return string.IsNullOrWhiteSpace(word) ? null : word.Trim();
        }

        // The first edit makes copies, and a page that several folders share changes everywhere: say so before doing it.
        static bool ConfirmMenuEdit(FeatureGraph g, string title, Vrc.MenuPage page, string ok)
        {
            bool first = g.record == null || g.record.copies.Count == 0;
            bool shared = g.menus.Count(p => p.asset == page.asset) > 1;
            if (!first && !shared) return true;
            var sb = new System.Text.StringBuilder();
            if (shared) sb.AppendLine(Loc.T("This menu page is used in more than one place. Only this place changes; the others keep the original."));
            if (first) { if (shared) sb.AppendLine(); sb.Append(CopyNotice(g)); }
            return StudioDialog.Ask(title, sb.ToString().TrimEnd(), ok, Loc.T("Cancel"));
        }

        internal static Result RenameMenuItem(FeatureGraph g, Vrc.MenuControl c, string newName)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!CanEditItem(g, c, out string why)) return Fail(why);
            string name = (newName ?? "").Trim();
            if (name.Length == 0) return Fail(Loc.T("The name cannot be empty."));
            if (name == c.name || name == Vrc.Plain(c.name)) return Fail(Loc.T("The name is the same."));
            if (!ConfirmMenuEdit(g, Loc.F("Rename '{0}'?", Vrc.Plain(c.name)), c.page, Loc.T("Rename it"))) return Cancelled();

            string undo = Loc.F("Rename {0}", string.IsNullOrWhiteSpace(Vrc.Plain(c.name)) ? name : Vrc.Plain(c.name));
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, new[] { c.page.asset }, false, "Rename menu item");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            var page = r.PageFor(c.page.asset);
            int at = FindControl(page, c.name, c.type, c.parameter, c.index);
            if (at < 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The item is not on that menu page any more.")); }
            using (var so = new SerializedObject(page))
            {
                SetString(so.FindProperty("controls").GetArrayElementAtIndex(at), "name", name);
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
            if (c.type == Vrc.SubMenu && r.record != null)
            {
                Undo.RecordObject(r.record, undo);
                r.record.RenamePath(c.path, (c.page.path.Length == 0 ? "" : c.page.path + "/") + Vrc.Plain(name));
                r.record.MarkDirty();
            }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("It is called '{0}' now.", name));
        }

        // Sets (or clears, with null) the picture of a menu item on the Avistry copy of its page.
        internal static Result SetMenuItemIcon(FeatureGraph g, Vrc.MenuControl c, Texture2D icon)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!CanEditItem(g, c, out string why)) return Fail(why);
            if (icon == c.icon) return Fail(Loc.T("This picture is already the icon."));
            if (!ConfirmMenuEdit(g, Loc.F("Change the icon of '{0}'?", Vrc.Plain(c.name)), c.page, Loc.T("Change icon"))) return Cancelled();

            string undo = Loc.F("Change icon of {0}", Vrc.Plain(c.name));
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, new[] { c.page.asset }, false, "Change menu icon");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            var page = r.PageFor(c.page.asset);
            int at = FindControl(page, c.name, c.type, c.parameter, c.index);
            if (at < 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The item is not on that menu page any more.")); }
            using (var so = new SerializedObject(page))
            {
                var p = so.FindProperty("controls").GetArrayElementAtIndex(at).FindPropertyRelative("icon");
                if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("This version of the VRChat SDK has no icon on menu items.")); }
                p.objectReferenceValue = icon;
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, icon == null ? Loc.T("The icon is gone.") : Loc.F("'{0}' has a new icon.", Vrc.Plain(c.name)));
        }

        internal static Result MoveMenuItem(FeatureGraph g, Vrc.MenuControl c, int delta)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!CanEditItem(g, c, out string why)) return Fail(why);
            int to = c.index + delta;
            if (delta == 0 || to < 0 || to >= c.page.controls.Count) return Fail(Loc.T("It cannot go further that way."));
            if (!ConfirmMenuEdit(g, Loc.F("Move '{0}'?", Vrc.Plain(c.name)), c.page, Loc.T("Move it"))) return Cancelled();

            string undo = Loc.F("Move {0}", Vrc.Plain(c.name));
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, new[] { c.page.asset }, false, "Move menu item");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            var page = r.PageFor(c.page.asset);
            int at = FindControl(page, c.name, c.type, c.parameter, c.index);
            if (at < 0 || at + delta < 0 || at + delta >= Vrc.ReadControls(page).Count) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The item is not on that menu page any more.")); }
            using (var so = new SerializedObject(page))
            {
                so.FindProperty("controls").MoveArrayElement(at, at + delta);
                so.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(page);
            if (r.record != null)
            {
                Undo.RecordObject(r.record, undo);
                r.record.ShiftIndexes(FeatureCopies.GuidOf(page), at, at + delta);
                r.record.MarkDirty();
            }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, delta < 0 ? Loc.T("It moved up.") : Loc.T("It moved down."));
        }

        // Pages an item can go to: not full, and (for a folder) not inside the folder itself.
        internal static bool CanMoveTo(Vrc.MenuControl c, Vrc.MenuPage target, out string why)
        {
            why = "";
            if (target == null || target.repeat) { why = Loc.T("That page is not part of the menu."); return false; }
            if (target == c.page) { why = Loc.T("It is on that page already."); return false; }
            if (c.type == Vrc.SubMenu)
                for (var p = target; p != null; p = p.parent)
                    if (c.subMenu != null && p.asset == c.subMenu) { why = Loc.T("A folder cannot go inside itself."); return false; }
            if (target.controls.Count >= Vrc.MaxControlsPerPage) { why = Loc.T("That page is full."); return false; }
            return true;
        }

        // at: the place on the target page; a large number means the end.
        internal static Result MoveMenuItemToPage(FeatureGraph g, Vrc.MenuControl c, Vrc.MenuPage target, int at)
        {
            var bad = NoAvatar(g);
            if (bad != null) return bad;
            if (!CanEditItem(g, c, out string why) || !CanMoveTo(c, target, out why)) return Fail(why);
            string where = target.path.Length == 0 ? Loc.T("the main menu") : "'" + target.path + "'";
            if (!ConfirmMenuEdit(g, Loc.F("Move '{0}' to {1}?", Vrc.Plain(c.name), where), c.page, Loc.T("Move it"))) return Cancelled();

            string undo = Loc.F("Move {0}", Vrc.Plain(c.name));
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(g.descriptor, null, new[] { c.page.asset, target.asset }, false, "Move menu item");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            var from = r.PageFor(c.page.asset);
            var into = r.PageFor(target.asset);
            int index = FindControl(from, c.name, c.type, c.parameter, c.index);
            if (index < 0 || Vrc.ReadControls(into).Count >= Vrc.MaxControlsPerPage) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("The item is not on that menu page any more.")); }
            var snap = SnapshotAndDelete(from, index, c.page.path);
            int place = Math.Max(0, Math.Min(at, Vrc.ReadControls(into).Count));
            InsertControl(into, snap, place);
            if (r.record != null)
            {
                Undo.RecordObject(r.record, undo);
                r.record.ShiftIndexes(FeatureCopies.GuidOf(from), index, -1);
                r.record.ShiftIndexes(FeatureCopies.GuidOf(into), -1, place);
                if (c.type == Vrc.SubMenu) r.record.RenamePath(c.path, (target.path.Length == 0 ? "" : target.path + "/") + Vrc.Plain(c.name));
                r.record.MarkDirty();
            }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return Finish(g, Loc.F("It moved to {0}.", where));
        }
    }
}

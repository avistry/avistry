using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Change what an existing switch starts as, whether it is remembered, and its menu name. Like Hide, this edits
    // Avistry copies of the value list and the menu page only, in one Undo group. "Shared with other players" stays read-only.
    internal static partial class FeatureActions
    {
        internal struct SettingsEdit
        {
            internal bool setDefault, setSaved, setName;
            internal float defaultValue;
            internal bool saved;
            internal string menuName;
        }

        internal static Vrc.ParamEntry SettingsEntry(Feature f) =>
            (f.parameters.FirstOrDefault(p => p.name == f.primaryParam) ?? f.parameters.FirstOrDefault())?.entry;

        internal static bool CanEditSettings(Feature f, out string why)
        {
            why = "";
            if (f.IsSystem) { why = Loc.T("Other tools depend on this, so it is locked."); return false; }
            if (f.builtAtUpload || f.readOnly || f.owner == OwnerKind.Component) { why = Loc.T("It is built at upload. Change it in that tool."); return false; }
            if (f.hidden) { why = Loc.T("Bring it back first."); return false; }
            if (f.kind != FeatureKind.Switch && f.kind != FeatureKind.Slider && f.kind != FeatureKind.PickOne) { why = Loc.T("This one has no settings to change here."); return false; }
            if (SettingsEntry(f) == null) { why = Loc.T("Its value is not in the value list."); return false; }
            return true;
        }

        // Only a switch or slider with one menu item can be renamed here; a hidden one has no item and is refused above.
        internal static bool CanRename(Feature f) => f.kind != FeatureKind.PickOne && f.controls.Count == 1;

        static string StartsText(Feature f, Vrc.ParamEntry entry, float v)
        {
            if (f.kind == FeatureKind.PickOne)
            {
                var o = f.options.Find(x => Mathf.Approximately(x.optionValue, v));
                if (o != null) return Loc.F("It starts as {0}.", o.label);
            }
            if (entry.valueType == Vrc.ParamBool) return v > 0.5f ? Loc.T("It starts on.") : Loc.T("It starts off.");
            return Loc.F("It starts at {0:0.##}.", v);
        }

        internal static Result EditSettings(FeatureGraph g, Feature f, SettingsEdit e)
        {
            if (g == null) return Fail(Loc.T("No avatar is selected."));
            if (!CanEditSettings(f, out string why)) return Fail(why);
            var entry = SettingsEntry(f);
            string newName = e.setName ? (e.menuName ?? "").Trim() : null;
            if (e.setName && newName.Length == 0) return Fail(Loc.T("Give the menu item a name."));
            if (e.setName && !CanRename(f)) return Fail(Loc.T("This one has more than one menu item, so rename them in the Menu tab."));
            bool changeDefault = e.setDefault && !Mathf.Approximately(e.defaultValue, entry.defaultValue);
            bool changeSaved = e.setSaved && e.saved != entry.saved;
            bool changeName = newName != null && newName != Vrc.Plain(f.controls[0].name);
            if (!changeDefault && !changeSaved && !changeName) return new Result { ok = true, message = Loc.T("Nothing to change.") };

            var d = g.descriptor;
            bool needParams = changeDefault || changeSaved;
            var pages = changeName ? new[] { f.controls[0].page.asset } : new UnityEngine.Object[0];
            var twins = FeatureCopies.SharedParameterUsers(d);

            var sb = new System.Text.StringBuilder();
            if (changeDefault) sb.AppendLine(StartsText(f, entry, e.defaultValue));
            if (changeSaved) sb.AppendLine(e.saved ? Loc.T("It is remembered between worlds.") : Loc.T("It is not remembered between worlds."));
            if (changeName) sb.AppendLine(Loc.F("Its menu name becomes '{0}'.", newName));
            sb.AppendLine();
            sb.Append(CopyNotice(g));
            if (!StudioDialog.Ask(Loc.F("Change '{0}'?", f.label), sb.ToString(), Loc.T("Change it"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Change settings of {0}", f.label);
            int group = BeginGroup(undo);
            var r = FeatureCopies.EnsureCopies(d, null, pages, needParams, "Change switch settings");
            if (!r.ok) { Undo.CollapseUndoOperations(group); return Fail(r.error); }
            if (needParams)
            {
                bool done = EditParam(r.parameters, entry.name, p =>
                {
                    if (changeDefault) SetFloat(p, "defaultValue", e.defaultValue);
                    if (changeSaved) SetBool(p, "saved", e.saved);
                });
                if (!done) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Its value is not in the value list.")); }
            }
            if (changeName)
            {
                var c = f.controls[0];
                var page = r.PageFor(c.page.asset);
                int at = FindControl(page, c.name, c.type, c.parameter, c.index);
                if (at < 0) { Undo.RevertAllDownToGroup(group); return Fail(Loc.T("Its menu item was not found. Try again after the window has re-read the avatar.")); }
                using (var so = new SerializedObject(page))
                {
                    SetString(so.FindProperty("controls").GetArrayElementAtIndex(at), "name", newName);
                    so.ApplyModifiedProperties();
                }
                EditorUtility.SetDirty(page);
            }
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);

            var res = Finish(g, Loc.F("'{0}' is changed.", newName ?? f.label));
            if (twins.Count > 0 && needParams) res.notes.Add(Loc.T("Another avatar uses the same value list. Change it there too."));
            return res;
        }
    }
}

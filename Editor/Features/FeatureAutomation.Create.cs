using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for Create, Try, switch settings, bulk hide and the Hierarchy menu. Each reaches the code the window uses.
    // Hooks that change something return null when it worked, or the reason it did not.
    internal static class FeatureAutomationCreate
    {
        internal static void AutoCreateStart(Component d) => ToggleCreatorGUI.AutoStart(d);

        internal static string AutoAddPart(Component d, GameObject go) => ToggleCreatorGUI.AutoAddPart(d, go);

        // name|startsOn|shownWhenOn per part|hint|a page item already has this name
        internal static string AutoCreateState(Component d) => ToggleCreatorGUI.AutoState(d);

        internal static void AutoTypeName(Component d, string name) => ToggleCreatorGUI.AutoTypeName(d, name);

        internal static void AutoSetStartsOn(Component d, bool on) => ToggleCreatorGUI.AutoSetStartsOn(d, on);

        internal static void AutoRefreshCreate(Component d) => ToggleCreatorGUI.AutoRefresh(d);

        // The result of the menu's validation: the avatar name and part count, or "no".
        internal static string AutoSwitchParts(GameObject[] selected) =>
            AvistryMenus.SwitchParts(selected, out var d, out var parts) ? d.gameObject.name + "|" + parts.Length : "no";

        // What "Make a switch for this" then Create does: the parts are added to the Create tab and one switch is made
        // for all of them, or one each.
        internal static string AutoCreateParts(Component d, GameObject[] parts, bool oneEach)
        {
            ToggleCreatorGUI.AutoStart(d);
            ToggleCreatorGUI.StartWithParts(d, parts);
            return ToggleCreatorGUI.AutoCreate(d, oneEach);
        }

        internal static string AutoCreateUndoName() => ToggleCreatorGUI.AutoUndoName;

        internal static string AutoTryFeature(Component d, string featureId, float value, int option)
        {
            FeatureScanner.Invalidate();
            var f = FeatureScanner.Get(d)?.FindById(featureId);
            if (f == null) return "No such feature.";
            string error = TogglePreview.BeginFeature(d.transform, f);
            if (error != null) return error;
            TogglePreview.SetFeature(value, option);
            return null;
        }

        internal static void AutoSetTry(float value, int option) => TogglePreview.SetFeature(value, option);

        internal static void AutoStopTry() => ToggleCreatorGUI.StopAll();

        internal static bool AutoIsTrying() => TogglePreview.Trying;

        // The clips a value plays, as "clip@time" (the preview's own choice).
        internal static string[] AutoTryClips(Component d, string featureId, float value)
        {
            FeatureScanner.Invalidate();
            var f = FeatureScanner.Get(d)?.FindById(featureId);
            return f == null ? new string[0] : TogglePreview.PickClips(f, value).Select(p => p.clip.name + "@" + p.time.ToString("0.##")).ToArray();
        }

        internal static string AutoCannotTry(Component d, string featureId)
        {
            FeatureScanner.Invalidate();
            var f = FeatureScanner.Get(d)?.FindById(featureId);
            return f == null ? "No such feature." : TogglePreview.CannotTry(f);
        }

        internal static string AutoSetFeatureSettings(Component d, string featureId, float defaultValue, bool saved, string menuName)
        {
            FeatureScanner.Invalidate();
            var g = FeatureScanner.Get(d);
            var f = g?.FindById(featureId);
            if (f == null) return "No such feature.";
            var edit = new FeatureActions.SettingsEdit { setDefault = true, defaultValue = defaultValue, setSaved = true, saved = saved, setName = menuName != null, menuName = menuName };
            var r = FeatureActions.EditSettings(g, f, edit);
            FeatureAutomation.Detail = r.Text;
            return r.ok ? null : r.cancelled ? "Cancelled." : r.message;
        }

        internal static string AutoHideFeatures(Component d, string[] ids)
        {
            FeatureScanner.Invalidate();
            var g = FeatureScanner.Get(d);
            var items = ids.Select(i => g?.FindById(i)).Where(f => f != null).ToList();
            var r = FeatureActions.HideMany(g, items);
            FeatureAutomation.Detail = r.Text;
            return r.ok ? null : r.cancelled ? "Cancelled." : r.message;
        }

        internal static string AutoBringBackFeatures(Component d, string[] ids)
        {
            FeatureScanner.Invalidate();
            var g = FeatureScanner.Get(d);
            var items = ids.Select(i => g?.FindById(i)).Where(f => f != null).ToList();
            var r = FeatureActions.BringBackMany(g, items);
            FeatureAutomation.Detail = r.Text;
            return r.ok ? null : r.cancelled ? "Cancelled." : r.message;
        }

        // The name the window stores with a result, and the check its Undo button makes.
        internal static string AutoResultUndoName() => UndoMark.Now();

        internal static bool AutoUndoStillNewest(string undoName) => UndoMark.IsNewest(undoName);

        // The same through an open Animations & Toggles view, so the banner state is the window's own.
        // Returns "no view" when no view is open on this avatar.
        internal static string AutoViewHide(Component d, string featureId)
        {
            var v = FeaturesView.AutoViewOf(d);
            if (v == null) return "no view";
            FeatureScanner.Invalidate();
            var f = FeatureScanner.Get(d)?.FindById(featureId);
            if (f == null) return "No such feature.";
            v.AutoRun(g => FeatureActions.Hide(FeatureScanner.Get(d), f));
            return null;
        }

        // The same Hide through a view from AutoNewView, then the toast's Undo. Returns null when the switch came back.
        internal static string AutoViewHideToastUndo(object view, Component d, string featureId)
        {
            var v = (FeaturesView)view;
            FeatureScanner.Invalidate();
            var f = FeatureScanner.Get(d)?.FindById(featureId);
            if (f == null) return "No such feature.";
            v.AutoRun(g => FeatureActions.Hide(FeatureScanner.Get(d), f));
            return v.AutoToastUndo() ? null : "The toast's Undo did not run.";
        }

        internal static bool AutoViewUndoOffered(Component d) => FeaturesView.AutoViewOf(d)?.AutoResultUndoOffered() ?? false;

        internal static void AutoViewUndo(Component d) => FeaturesView.AutoViewOf(d)?.AutoUndoResult();

        internal static bool AutoEachOffered(Component d) => ToggleCreatorGUI.AutoEachOffered();

        // What the Undo button does.
        internal static void AutoUndoFromResult()
        {
            Undo.PerformUndo();
            FeatureScanner.Invalidate();
        }

        // Selects an object, tells the open Animations & Toggles views, and returns the shared avatar's name.
        internal static string AutoSelectInFeatures(GameObject go)
        {
            Selection.activeGameObject = go;
            FeaturesView.AutoSelectionChanged();
            return AvistryContext.CurrentAvatar == null ? "" : AvistryContext.CurrentAvatar.name;
        }
    }
}

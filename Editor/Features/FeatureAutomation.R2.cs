using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Round 2 test hooks: colour-switch hand-off, deep links into Checks, Try on a new switch, menu icons.
    // Each reaches the code the window uses. Hooks that change something return null when it worked, or the reason it did not.
    internal static class FeatureAutomationR2
    {
        // preset|swap count|name|startsOn|first swap off name|first swap on name, after applying the pending request
        internal static string AutoColourSwitchState(Component d) => ToggleCreatorGUI.AutoColourSwitchState(d);

        internal static string AutoCreate(Component d) => ToggleCreatorGUI.AutoCreate(d, false);

        // A view that is not in a window: enough for Apply and Page, with no Unity events subscribed.
        internal static object AutoNewView(Component d)
        {
            var v = new FeaturesView();
            v.Show(d, null);
            return v;
        }

        internal static void AutoApply(object view, string page, string focus) => ((FeaturesView)view).Apply(page, focus);

        internal static string AutoPage(object view) => ((FeaturesView)view).Page;

        internal static string AutoFocus(object view) => ((FeaturesView)view).Focus;

        internal static bool AutoSlotsOpen(object view) => ((FeaturesView)view).AutoSlotsOpen;

        // Starts Try on the switch the last Create made, the way the Try it button does. Returns the feature id, or a sentence starting with "ERROR".
        internal static string AutoTryCreated(Component d)
        {
            string name = ToggleCreatorGUI.AutoCreatedName;
            if (name.Length == 0) return "ERROR no switch was just created";
            FeatureScanner.Invalidate();
            var f = FeaturesView.CreatedFeature(FeatureScanner.Get(d), name);
            if (f == null) return "ERROR no switch called " + name;
            var view = new FeaturesView();
            view.Show(d, null);
            string error = view.StartTry(f);
            if (error != null) return "ERROR " + error;
            return f.id;
        }

        internal static string AutoTryingId() => TogglePreview.TryingId ?? "";

        internal static void AutoSetCreateIcon(Component d, Texture2D icon) => ToggleCreatorGUI.AutoSetIcon(d, icon);

        internal static string AutoSetMenuIcon(Component d, string pagePath, int index, Texture2D icon)
        {
            FeatureScanner.Invalidate();
            var g = FeatureScanner.Get(d);
            var page = g?.menus.FirstOrDefault(p => !p.repeat && p.path == pagePath);
            if (page == null || index < 0 || index >= page.controls.Count) return "No such item.";
            var r = FeatureActions.SetMenuItemIcon(g, page.controls[index], icon);
            FeatureAutomation.Detail = r.Text;
            FeatureScanner.Invalidate();
            return r.ok ? null : r.cancelled ? "Cancelled." : r.message;
        }

        // The icon asset path of a menu item as the scan reads it now, "" when it has none.
        internal static string AutoMenuIconPath(Component d, string pagePath, int index)
        {
            FeatureScanner.Invalidate();
            var page = FeatureScanner.Get(d)?.menus.FirstOrDefault(p => !p.repeat && p.path == pagePath);
            if (page == null || index < 0 || index >= page.controls.Count) return "?";
            var icon = page.controls[index].icon;
            return icon == null ? "" : AssetDatabase.GetAssetPath(icon);
        }
    }

    internal sealed partial class FeaturesView
    {
        internal bool AutoSlotsOpen => _slotsOpen;
    }
}

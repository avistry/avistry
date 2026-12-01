using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The settings menu behind the one gear on every page, Textures included. A host adds its own items through
    // IShellMenuExtras.
    internal static class ShellMenu
    {
        // What the last Build offered, so a test can read the menu without opening it.
        internal static readonly List<string> LastItems = new List<string>();

        static List<string> s_rec;

        static void Rec(string item) => s_rec?.Add(item);

        internal static GenericMenu Build(ModuleShell shell)
        {
            LastItems.Clear();
            s_rec = LastItems;
            var menu = new GenericMenu();
            var extras = shell?.Host as IShellMenuExtras;
            menu.AddDisabledItem(new GUIContent(UpdateCheck.VersionLine));
            Rec(UpdateCheck.VersionLine);
            AddLanguage(menu);
            string more = Loc.T("More options");
            menu.AddItem(new GUIContent(more, StudioGUI.MoreOptionsTip), StudioMode.Advanced, ToggleMoreOptions);
            Rec(more);
            menu.AddSeparator("");

            string help = Loc.T("Help") + "/";
            string tips = help + Loc.T("Show tips again");
            menu.AddItem(new GUIContent(tips, Loc.T("Bring back the first-run tips you closed.")), false, StudioGUI.ResetIntros);
            Rec(tips);
            if (extras != null && extras.HasShortcuts && shell.ShowingTextures)
            {
                string keys = help + Loc.T("Keyboard shortcuts…") + "  F1";
                menu.AddItem(new GUIContent(keys), false, () => EditorApplication.delayCall += AvatarTextureWindow.ShowShortcuts);
                Rec(keys);
            }
            int counted = Glossary.CountedCount;
            string learning = help + (counted > 0 ? Loc.F("Glossary and skill tree…  {0}/{1}", Learn.DoneCount(), counted).Replace('/', '⁄') : Loc.T("Glossary…"));
            menu.AddItem(new GUIContent(learning), false, () => GlossaryWindow.Open());
            Rec(learning);
            OnlineGuide.AddMenu(menu, shell != null && shell.ShowingTextures && extras != null ? extras.GuidePage : shell?.Module, help);
            Rec(help + Loc.T("Online guide"));
            string toastRoot = help + Loc.T("Learning toasts") + "/";
            int mode = AvatarTextureWindow.LearnToastPrefs.Mode;
            AddToast(menu, toastRoot + Loc.T("Automatic (off when More options is on)"), mode < 0, -1);
            AddToast(menu, toastRoot + Loc.T("Always"), mode == 1, 1);
            AddToast(menu, toastRoot + Loc.T("Never"), mode == 0, 0);
            Rec(help + Loc.T("Learning toasts"));
            string report = help + Loc.T("Report a problem…");
            var reportAction = extras?.ReportProblem;
            menu.AddItem(new GUIContent(report), false, () => { if (reportAction != null) reportAction(); else ReportProblem(); });
            Rec(report);
            menu.AddSeparator("");

            string ai = Loc.T("Connect an AI helper…"), news = Loc.T("What's new");
            menu.AddItem(new GUIContent(ai), false, AgentWindow.Open);
            menu.AddItem(new GUIContent(news), false, UpdatesWindow.OpenWhatsNew);
            Rec(ai);
            Rec(news);
            if (extras != null)
            {
                menu.AddSeparator("");
                extras.AddShellItems(menu);
                Rec("host");
            }
            s_rec = null;
            return menu;
        }

        static void AddToast(GenericMenu menu, string path, bool on, int value) =>
            menu.AddItem(new GUIContent(path), on, () => AvatarTextureWindow.LearnToastPrefs.Mode = value);

        // Shared with the Textures Settings menu. Setting the language raises Loc.Changed, which refreshes open windows.
        internal static void AddLanguage(GenericMenu menu)
        {
            string root = Loc.T("Language") + (Loc.English ? "" : " (Language)") + "/";
            string setting = Loc.Setting;
            string follow = root + Loc.T("Follow Unity") + " (" + Loc.NameOf(Loc.UnityLanguage) + ")";
            menu.AddItem(new GUIContent(follow), setting == "", () => Loc.Setting = "");
            Rec(follow);
            menu.AddSeparator(root);
            for (int i = 0; i < Loc.Codes.Length; i++)
            {
                string code = Loc.Codes[i];
                string label = root + Loc.Names[i] + (Glossary.IsMachineTranslated(code) ? "  " + Loc.T("(machine translation)") : "");
                menu.AddItem(new GUIContent(label), setting == code, () => Loc.Setting = code);
                Rec(label);
            }
        }

        static void ToggleMoreOptions()
        {
            bool on = !StudioMode.Advanced;
            StudioMode.Advanced = on;
            Learn.Did(LearnEvents.ModeChanged);
        }

        static void ReportProblem() =>
            EditorApplication.delayCall += () => DiagnosticsWindow.Show(DiagnosticsReport.Build(null, null, null));
    }
}

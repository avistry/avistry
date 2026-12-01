using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for the module shell. Each does what the matching UI does through the same code; the UI never
    // calls them. They return plain text so a test can compare it.
    internal static class ShellAutomation
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        static ModuleShell ShellOf(Type windowType, bool open)
        {
            foreach (var o in Resources.FindObjectsOfTypeAll(windowType))
                if (o is AvistryShellWindow w && w != null) return w.Shell;
            if (!open) return null;
            return ((AvistryShellWindow)EditorWindow.GetWindow(windowType)).Shell;
        }

        // Queued navigation is normally applied on a window's next Layout; this does it now for every open shell.
        internal static void AutoApplyNav()
        {
            var layout = new Event { type = EventType.Layout };
            foreach (var w in Resources.FindObjectsOfTypeAll<AvistryShellWindow>())
                if (w != null) w.Shell.HandleNavInput(layout);
            foreach (var s in Resources.FindObjectsOfTypeAll<ModuleShellState>())
                if (s != null) s.Shell.HandleNavInput(layout);
        }

        // "chip=…|textures=…|features=…|performance=…": the avatar chip text and the switcher menu labels.
        internal static string AutoShellBarState()
        {
            return "chip=" + ModuleBar.AvatarChipText()
                + "|textures=" + ModuleBar.MenuLabel(AvistryContext.Textures)
                + "|features=" + ModuleBar.MenuLabel(AvistryContext.Features)
                + "|performance=" + ModuleBar.MenuLabel(AvistryContext.Performance);
        }

        // The avatar choices the chip menu offers, one per line.
        internal static string AutoAvatarChoices() => string.Join("\n", ModuleBar.AvatarChoices().Select(c => c.label));

        // Whether the chip shows at this window width, and the bar's reserved width, so a test can check the layout.
        internal static string AutoBarWidth(Type windowType, float windowWidth)
        {
            var shell = ShellOf(windowType, true);
            return "chip=" + ModuleBar.ShowAvatarChip(shell, windowWidth) + "|gear=" + ModuleBar.ShowGear(shell) + "|width=" + shell.BarWidth(windowWidth).ToString("0");
        }

        // The settings menu of a window, one item per line. "no gear" when that window draws its own Settings button.
        internal static string AutoShellMenuItems(Type windowType)
        {
            var shell = ShellOf(windowType, true);
            if (!ModuleBar.ShowGear(shell)) return "no gear";
            ShellMenu.Build(shell);
            return string.Join("\n", ShellMenu.LastItems);
        }

        // The problems the upload check finds for this avatar, as codes.
        internal static string AutoUploadCheck(Transform root) =>
            root == null ? "no avatar" : string.Join(",", UploadCheckView.Check(root).Select(i => i.code));

        // The checklist rows as "code|group|focus|button", one per line.
        internal static string AutoUploadRows(Transform root) =>
            root == null ? "no avatar" : string.Join("\n", UploadCheckView.Check(root).Select(i => i.code + "|" + i.group + "|" + (i.focus ?? "") + "|" + (i.goLabel ?? "")));

        // The text of one checklist row, or "none".
        internal static string AutoUploadText(Transform root, string code) =>
            root == null ? "no avatar" : UploadCheckView.Check(root).FirstOrDefault(i => i.code == code)?.text ?? "none";

        // Runs the check the way the page does, then returns the switcher icon name it leads to. With no avatar it only reads.
        internal static string AutoUploadIcon(Transform root)
        {
            int before = UploadCheckView.ResultState;
            try
            {
                if (root != null) new UploadCheckView().Run(root);
                return ModuleBar.IconOf(AvistryContext.UploadCheck);
            }
            finally { UploadCheckView.ResultState = before; }
        }

        // "show=…|compact=…" for the avatar chip of a Textures or other shell at this window width.
        internal static string AutoChipRule(bool textures, float windowWidth)
        {
            var shell = new ModuleShell();
            typeof(ModuleShell).GetField("_module", Hidden).SetValue(shell, textures ? AvistryContext.Textures : AvistryContext.Features);
            return "show=" + ModuleBar.ShowAvatarChip(shell, windowWidth) + "|compact=" + ModuleBar.IsCompactChip(shell, windowWidth);
        }

        // Presses Alt+key in the window's shell, applies what that queued and returns the module it shows.
        internal static string AutoPressAlt(Type windowType, KeyCode key)
        {
            var shell = ShellOf(windowType, true);
            var e = new Event { type = EventType.KeyDown, keyCode = key, modifiers = EventModifiers.Alt };
            shell.HandleNavInput(e);
            AutoApplyNav();
            return shell.Module + (e.type == EventType.Used ? "|used" : "");
        }

        // The module and page the window's shell shows now.
        internal static string AutoShellModule(Type windowType)
        {
            AutoApplyNav();
            var shell = ShellOf(windowType, false);
            return shell == null ? "no window" : shell.Module + "/" + (shell.History.Current.page ?? "");
        }

        // A module any open window shows now, or "none". Used to see where a Show me button landed.
        internal static string AutoShowing(string module)
        {
            AutoApplyNav();
            var shell = AvistryShellWindow.FindShowing(module);
            if (shell == null) return "none";
            var view = module == AvistryContext.Features ? (IModuleView)shell.Features : module == AvistryContext.Performance ? shell.Performance : shell.UploadCheck;
            return module + "/" + (view.Page ?? "");
        }

        // Forgets the avatar in memory and in this session, as a restart would. The project setting stays.
        internal static void AutoForgetAvatarInMemory()
        {
            var t = typeof(AvistryContext);
            t.GetField("_avatar", Hidden).SetValue(null, null);
            t.GetField("_restored", Hidden).SetValue(null, false);
            SessionState.EraseString("Avistry.CurrentAvatar");
        }

        // What the project setting holds, so a test can see that it was written.
        internal static string AutoPersistedAvatar() => EditorUserSettings.GetConfigValue("Avistry.CurrentAvatar") ?? "";

        // Restores the project setting after a test. Pass what AutoPersistedAvatar returned before.
        internal static void AutoSetPersistedAvatar(string value) => EditorUserSettings.SetConfigValue("Avistry.CurrentAvatar", value ?? "");

        internal static string AutoCurrentAvatarName() => AvistryContext.CurrentAvatar == null ? "none" : AvistryContext.CurrentAvatar.name;

        // The avatar a Performance page shows now, by name.
        internal static string AutoPerformanceRoot()
        {
            var shell = ShellOf(typeof(PerformanceWindow), false);
            if (shell == null) return "no window";
            var go = typeof(PerformanceView).GetField("_root", Hidden)?.GetValue(shell.Performance) as GameObject;
            return go == null ? "none" : go.name;
        }
    }
}

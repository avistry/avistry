using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [InitializeOnLoadMethod]
        static void HookLanguage() => Loc.Changed += RefreshAllSlotNames;

        void SetLanguage(string code) => Loc.Setting = code;

        // The language can now be changed from any module's menu, so open Textures windows follow the event.
        static void RefreshAllSlotNames()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>())
                if (w != null) w.RefreshSlotNames();
        }

        void RefreshSlotNames()
        {
            if (_material != null && _slots != null)
            {
                var fresh = TargetResolver.GetTextureSlots(_material);
                if (fresh.Count == _slots.Count)
                    for (int i = 0; i < fresh.Count; i++)
                    {
                        _slots[i].displayName = fresh[i].displayName;
                        _slots[i].channelInfo = fresh[i].channelInfo;
                        _slots[i].uvProblems = fresh[i].uvProblems;
                    }
            }
            Repaint();
        }

        // Opens the Textures window on the page another window asked for, which its own Navigate would otherwise drop.
        internal static void OpenOn(NavEntry e)
        {
            Open(false);
            var w = Shown();
            if (w == null) return;
            if (!string.IsNullOrEmpty(e.page)) w.Shell.Navigate(e.module, e.page, e.focus);
            w.ApplyNavNow();
        }

        // Only edits on this avatar count, so another avatar's unsaved work is not reported as its problem.
        internal static bool UnsavedEditsOn(Transform root)
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>())
                if (w != null && !w._automationSandbox && w.UnsavedForUpdate && w._renderer != null && AvistryContext.AvatarRootOf(w._renderer) == root) return true;
            return false;
        }

        // While the Textures view is showing, the card hangs off its Settings button. Opened from the gear of another
        // module it gets a small window of its own, so the person stays on their page.
        internal static void ShowShortcuts()
        {
            var w = Shown();
            bool anyWindow = w != null || Resources.FindObjectsOfTypeAll<AvistryShellWindow>().Length > 0;
            bool ownCard = w != null && w.ShowingTextures && EditorWindow.focusedWindow == w;
            if (anyWindow && !ownCard)
            {
                ShortcutsWindow.OpenNear();
                return;
            }
            Open(false);
            w = Shown();
            if (w == null) return;
            w._showShortcutsNext = true;
            w.Repaint();
        }

        internal static bool AutoShortcutsWindowOpen => Resources.FindObjectsOfTypeAll<ShortcutsWindow>().Length > 0;

        internal static void AutoCloseShortcutsWindow()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<ShortcutsWindow>()) if (window != null) window.Close();
        }

        sealed class ShortcutsWindow : EditorWindow
        {
            ShortcutsPopup _content;

            internal static void OpenNear()
            {
                var window = GetWindow<ShortcutsWindow>(true, Loc.T("Keyboard shortcuts"), true);
                var size = new Vector2(320f, new ShortcutsPopup().GetWindowSize().y);
                window.minSize = window.maxSize = size;
                var near = focusedWindow != null && focusedWindow != window ? focusedWindow : mouseOverWindow;
                if (near != null)
                {
                    var p = near.position;
                    window.position = new Rect(p.x + Mathf.Max(0f, (p.width - size.x) / 2f), p.y + 40f, size.x, size.y);
                }
                window.Focus();
            }

            void OnGUI()
            {
                _content ??= new ShortcutsPopup();
                if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape) { Close(); GUIUtility.ExitGUI(); return; }
                using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
                    _content.OnGUI(new Rect(0f, 0f, position.width, position.height));
            }
        }
    }
}

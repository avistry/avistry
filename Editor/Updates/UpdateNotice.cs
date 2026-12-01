using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The update line every Avistry module shows: a new version to install, or the message after an update.
    // One Banner with one action and a × cell. The × is Later (or Hide after an update); What's new, Update and
    // Skip this version are on the Updates page the action opens.
    internal static class UpdateNotice
    {
        const float Row = 30f, Gutter = 8f;

        static string JustUpdated => SessionState.GetString(Avistry.Updater.UpdaterBoot.JustUpdatedKey, "");

        static bool HasUpdate(out string version, out string url) =>
            UpdateCheck.TryGetNotice(out version, out url) && !UpdateCheck.LaterThisSession(version);

        internal static float Height(float width)
        {
            if (JustUpdated.Length > 0) return Row;
            return HasUpdate(out _, out _) ? Row : 0f;
        }

        internal static void Draw(Rect r)
        {
            if (r.height <= 0f) return;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.HeaderBg);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), StudioGUI.HeaderLine);
            }
            string updated = JustUpdated;
            if (updated.Length > 0)
            {
                bool news = DrawLine(r, StudioGUI.BannerKind.Success, Loc.F("Avistry updated to {0}", updated), Loc.T("What's new"), true, Loc.T("Hide this message"), out bool hide);
                if (hide)
                {
                    SessionState.EraseString(Avistry.Updater.UpdaterBoot.JustUpdatedKey);
                    UpdateCheck.NotifyChanged();
                    GUIUtility.ExitGUI();
                }
                if (news) UpdatesWindow.OpenWhatsNew();
                return;
            }
            if (!HasUpdate(out string v, out string url)) return;
            bool go = DrawLine(r, StudioGUI.BannerKind.Info, Loc.F("A new Avistry is ready ({0}).", v), Loc.T("Show"), !UpdateInstaller.Busy,
                Loc.T("Later: ask again next session"), out bool later);
            if (later)
            {
                UpdateCheck.Later(v);
                GUIUtility.ExitGUI();
            }
            if (!go) return;
            UpdatesWindow.Open();
            GUIUtility.ExitGUI();
        }

        // The banner with its × cell. Returns true when the banner's action was pressed.
        static bool DrawLine(Rect r, StudioGUI.BannerKind kind, string text, string action, bool actionEnabled, string dismissTip, out bool dismissed)
        {
            bool clicked;
            var area = new Rect(r.x + Gutter, r.y + 3f, Mathf.Max(0f, r.width - Gutter * 2f), r.height - 4f);
            GUILayout.BeginArea(area);
            bool prev = GUI.enabled;
            GUI.enabled = prev && actionEnabled;
            try { clicked = StudioGUI.Banner(kind, text, action, dismissTip, out dismissed); }
            finally { GUI.enabled = prev; }
            GUILayout.EndArea();
            return clicked;
        }
    }
}

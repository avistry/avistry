using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        enum UpdateNoticeKind { None, Ask, JustUpdated, Available }

        static string UpdateAskText => Loc.T("Let Avistry check for new versions? It only downloads the public version list; nothing about you or your project is sent.");

        [System.NonSerialized] string _updateVersion, _updateUrl;

        void HookUpdateCheck()
        {
            UpdateCheck.Changed -= Repaint;
            UpdateCheck.Changed += Repaint;
            EditorApplication.delayCall += UpdateCheck.MaybeCheckAutomatically;
        }

        // Read on Layout only; the banner then draws what was decided there.
        UpdateNoticeKind RefreshUpdateNotice()
        {
            if (UpdateCheck.NotAsked) return UpdateNoticeKind.Ask;
            if (SessionState.GetString(Avistry.Updater.UpdaterBoot.JustUpdatedKey, "").Length > 0) return UpdateNoticeKind.JustUpdated;
            if (UpdateCheck.TryGetNotice(out _updateVersion, out _updateUrl) && !UpdateCheck.LaterThisSession(_updateVersion)) return UpdateNoticeKind.Available;
            return UpdateNoticeKind.None;
        }

        // One Banner line with the main action; Later, What's new and Skip are in its ⋯ menu.
        void DrawUpdateBanner(UpdateNoticeKind kind)
        {
            switch (kind)
            {
                case UpdateNoticeKind.Ask:
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Check for new versions?"), Loc.T("Turn on"), null, UpdateAskText))
                        {
                            UpdateCheck.SetEnabled(true);
                            UpdateCheck.MaybeCheckAutomatically();
                            Repaint();
                        }
                        if (GUILayout.Button(Loc.T("No thanks"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            UpdateCheck.SetEnabled(false);
                            Repaint();
                        }
                    }
                    GUILayout.Space(2f);
                    break;
                case UpdateNoticeKind.JustUpdated:
                {
                    string updated = SessionState.GetString(Avistry.Updater.UpdaterBoot.JustUpdatedKey, "");
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (StudioGUI.Banner(StudioGUI.BannerKind.Success, Loc.F("Avistry updated to {0}", updated), Loc.T("OK")))
                        {
                            SessionState.EraseString(Avistry.Updater.UpdaterBoot.JustUpdatedKey);
                            UpdateCheck.NotifyChanged();
                        }
                        StudioGUI.OverflowButton(menu => menu.AddItem(new GUIContent(Loc.T("What's new")), false, UpdatesWindow.OpenWhatsNew));
                    }
                    GUILayout.Space(2f);
                    break;
                }
                case UpdateNoticeKind.Available:
                    DrawAvailableUpdate();
                    break;
            }
        }

        void DrawAvailableUpdate()
        {
            string v = _updateVersion, url = _updateUrl;
            bool canInstall = UpdateInstaller.Route(out _) == UpdateRoute.Install && (ReleaseFeed.Find(v)?.Installable ?? false);
            bool main;
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(UpdateInstaller.Busy))
                    main = StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.F("A new Avistry is ready ({0}).", v),
                        canInstall ? Loc.T("Update") : Loc.T("How to update"), null, UpdateCheck.VersionLine);
                StudioGUI.OverflowButton(menu =>
                {
                    menu.AddItem(new GUIContent(Loc.T("Later")), false, () => { UpdateCheck.Later(v); Repaint(); });
                    // The new version's notes are not on this computer yet, so this opens its release page.
                    menu.AddItem(new GUIContent(Loc.T("What's new")), false, () => UpdateCheck.OpenUrl(url));
                    if (StudioMode.Advanced) menu.AddItem(new GUIContent(Loc.T("Skip this version")), false, () => { UpdateCheck.Skip(v); Repaint(); });
                });
            }
            GUILayout.Space(2f);
            if (!main) return;
            if (canInstall)
            {
                UpdateInstaller.Install(ReleaseFeed.Find(v), true);
                GUIUtility.ExitGUI();
            }
            else UpdatesWindow.Open();
        }
    }
}

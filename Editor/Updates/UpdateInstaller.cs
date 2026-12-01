using System;
using System.Collections.Generic;
using System.IO;
using Avistry.Updater;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

namespace Avistry.Textures
{
    internal enum UpdateRoute { Install, AssetsFolder, Refused }

    internal static class UpdateInstaller
    {
        const string AutoNextKey = "Avistry.Update.AutoNext";
        const string ToastedKey = "Avistry.Update.Toasted";
        const string AutoFailedKey = "Avistry.Update.AutoFailed";

        static bool s_busy;
        static bool s_routeKnown;
        static UpdateRoute s_route;
        static string s_routeWhy;
        static double s_nextToastCheck;

        static string UpdatesDir => UpdaterBoot.UpdatesDir(UpdaterBoot.LibraryDir);
        internal static string BackupsDir => UpdaterBoot.BackupsDir(UpdaterBoot.LibraryDir);
        static string ZipPath(string version) => Path.Combine(UpdatesDir, version, "pkg.zip");

        internal static bool Busy => s_busy || ReleaseFeed.Downloading;

        // Why the last update did not go ahead, shown in the Updates window status line instead of a popup.
        internal static string LastProblem { get; private set; } = "";

        // Only an update the user started brings up the Updates page; the automatic one waits there unseen. Open
        // focuses whichever window shows that page (or opens one) and leaves What's new, so the status line is in view.
        static void Report(string text, bool open)
        {
            LastProblem = text ?? "";
            UpdateCheck.NotifyChanged();
            if (open) UpdatesWindow.Open();
        }

        internal static void ClearProblem()
        {
            if (LastProblem.Length == 0) return;
            LastProblem = "";
            UpdateCheck.NotifyChanged();
        }

        internal static string HowToText => Loc.T("To update: in VCC open Manage Project, then update Avistry. Or download the .unitypackage from the release page.");

        internal static UpdateRoute Route(out string why)
        {
            if (!s_routeKnown)
            {
                s_route = FindRoute(out s_routeWhy);
                s_routeKnown = true;
            }
            why = s_routeWhy;
            return s_route;
        }

        static UpdateRoute FindRoute(out string why)
        {
            var pi = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UpdateInstaller).Assembly);
            if (pi == null)
            {
                why = Loc.T("Avistry was imported into the Assets folder with a .unitypackage, so it updates the same way.");
                return UpdateRoute.AssetsFolder;
            }
            switch (pi.source)
            {
                case PackageSource.Embedded: break;
                case PackageSource.Git:
                    why = Loc.T("Avistry comes from a Git link here, so Unity's Package Manager updates it.");
                    return UpdateRoute.Refused;
                case PackageSource.Registry:
                case PackageSource.LocalTarball:
                    why = Loc.T("Avistry comes from a package registry or file here, so Unity's Package Manager updates it.");
                    return UpdateRoute.Refused;
                default:
                    why = Loc.T("Avistry comes from a folder outside this project here, so Avistry does not replace it.");
                    return UpdateRoute.Refused;
            }
            string expected = Path.GetFullPath(UpdaterBoot.PackageDir).TrimEnd(Path.DirectorySeparatorChar);
            string actual = Path.GetFullPath(pi.resolvedPath ?? "").TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                why = Loc.T("Avistry is not in this project's Packages folder under its own name, so Avistry does not replace it.");
                return UpdateRoute.Refused;
            }
            switch (UpdateFiles.CheckReplaceable(expected))
            {
                case PackageProblem.Link:
                    why = Loc.T("Avistry's folder here is a link to another folder, so Avistry does not replace it.");
                    return UpdateRoute.Refused;
                case PackageProblem.Git:
                    why = Loc.T("Avistry's folder here is a Git checkout, so Avistry does not replace it.");
                    return UpdateRoute.Refused;
                case PackageProblem.Missing:
                    why = Loc.T("Avistry's folder could not be read.");
                    return UpdateRoute.Refused;
            }
            why = "";
            return UpdateRoute.Install;
        }

        internal static bool Blocked(out string why)
        {
            why = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) why = Loc.T("Leave Play mode first.");
            else if (EditorApplication.isCompiling || EditorApplication.isUpdating) why = Loc.T("Wait until Unity finishes compiling and importing.");
            else if (BuildPipeline.isBuildingPlayer) why = Loc.T("Wait until the build finishes.");
            else if (TogglePreview.Active || ToggleRecorder.Active) why = Loc.T("Finish the toggle preview or recording first.");
            else if (AvatarTextureWindow.AnyUnsavedEdits()) why = Loc.T("An Avistry Textures window has unsaved layers.");
            return why != null;
        }

        static bool PassGate(bool ask)
        {
            if (!Blocked(out string why)) return true;
            if (!ask) return false;
            if (AvatarTextureWindow.AnyUnsavedEdits() && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!StudioDialog.Ask(Loc.T("Update Avistry"), why + " " + Loc.T("Unity reloads during the update."),
                        Loc.T("Save a draft first"), Loc.T("Cancel"))) return false;
                AvatarTextureWindow.SaveDraftsForUpdate();
                if (!Blocked(out why)) return true;
            }
            Report(why, true);
            return false;
        }

        // The Updates window shows the release page and VCC buttons for a route Avistry does not install itself.
        static void ShowHowTo()
        {
            Route(out string why);
            Report((why.Length > 0 ? why + " " : "") + HowToText, true);
        }

        internal static void Install(ReleaseInfo r, bool ask) => Begin(r, ask, false);

        // True while the last update's files are on disk but Unity has not loaded them yet (a compile error keeps the
        // old code running), so installing again would back up the new version over the real old one.
        static bool UpdatePending() =>
            UpdateFiles.ReadMarker(UpdaterBoot.MarkerPath(UpdaterBoot.LibraryDir)) != null
            || UpdateFiles.ReadPackageVersion(UpdaterBoot.PackageDir) != UpdateCheck.InstalledVersion();

        static void Begin(ReleaseInfo r, bool ask, bool downgrade)
        {
            if (r == null || Busy) return;
            if (ask) ClearProblem();
            if (UpdatePending())
            {
                if (ask) Report(Loc.T("Unity has not loaded the last update yet. Fix the errors in the Console or restart Unity, then try again."), true);
                return;
            }
            if (!r.Installable)
            {
                if (ask) UpdateCheck.OpenUrl(r.url);
                return;
            }
            if (Route(out _) != UpdateRoute.Install)
            {
                if (ask) ShowHowTo();
                return;
            }
            if (ask && !PassGate(true)) return;
            string zip = ZipPath(r.version);
            if (File.Exists(zip) && UpdateFiles.VerifyZip(zip, r.ZipSha, r.version, out _))
            {
                Continue(r, zip, ask, downgrade);
                return;
            }
            s_busy = true;
            bool started = ReleaseFeed.Download(r, zip, (ok, error) =>
            {
                s_busy = false;
                if (!ok)
                {
                    if (ask) Report(error, true);
                    return;
                }
                if (ask)
                {
                    Continue(r, zip, true, downgrade);
                    return;
                }
                // An automatic update installs on a later tick, when the editor is idle; a download that fails its
                // check is not fetched again this session.
                if (!UpdateFiles.VerifyZip(zip, r.ZipSha, r.version, out string bad))
                {
                    SessionState.SetString(AutoFailedKey, r.version);
                    Debug.LogWarning("Avistry: the automatic update stopped: " + bad);
                    Report(Loc.F("The update stopped: {0}.", bad), false);
                }
            });
            if (!started) s_busy = false;
        }

        static void Continue(ReleaseInfo r, string zip, bool ask, bool downgrade)
        {
            if (!UpdateFiles.VerifyZip(zip, r.ZipSha, r.version, out string error))
            {
                try { File.Delete(zip); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                if (ask) Report(Loc.F("The update stopped: {0}.", error), true);
                return;
            }
            if (!PassGate(ask)) return;
            if (ask)
            {
                string news = UpdatesView.NotesBetween(UpdateFiles.ReadZipText(zip, "CHANGELOG.md"), UpdateCheck.InstalledVersion(), r.version);
                string msg = Loc.F("Update Avistry to {0}? Unity will reload. Your saved files are not touched. A backup is kept so you can go back.", r.version)
                    + " " + Loc.T("Ctrl+Z cannot undo this.");
                if (downgrade) msg += "\n\n" + Loc.F("Edits saved with newer layer types may not open in {0}. Your PNGs and materials are fine.", r.version);
                if (!string.IsNullOrEmpty(news)) msg += "\n\n" + Loc.T("What's new") + ":\n" + Trim(news, 1500);
                if (!StudioDialog.Ask(Loc.T("Update Avistry"), msg, downgrade ? Loc.F("Go back to {0}", r.version) : Loc.T("Update"), Loc.T("Cancel"))) return;
                if (!PassGate(true)) return;
            }
            Apply(() =>
            {
                bool ok = AutoInstallFromZip(zip, r.ZipSha, r.version, UpdaterBoot.PackageDir, UpdaterBoot.LibraryDir, UpdaterBoot.ManifestPath, out string e);
                return ok ? null : e;
            }, ask, r.version);
        }

        static string Trim(string s, int max) => s.Length <= max ? s : s.Substring(0, max).TrimEnd() + " …";

        static void Apply(Func<string> swap, bool ask, string version)
        {
            string error;
            EditorApplication.LockReloadAssemblies();
            try { error = swap(); }
            finally { EditorApplication.UnlockReloadAssemblies(); }
            if (error != null)
            {
                Report(Loc.F("The update stopped: {0}.", error), ask);
                if (!ask)
                {
                    // Tried once per session, so a locked file does not bring the same warning every minute.
                    SessionState.SetString(AutoFailedKey, version);
                    Debug.LogWarning("Avistry: the automatic update stopped: " + error);
                }
                return;
            }
            Client.Resolve();
            AssetDatabase.Refresh();
        }

        // The same steps as Install after the download, with every path passed in, so tests can run it in temp folders.
        internal static bool AutoInstallFromZip(string zip, string sha, string version, string packageDir, string libraryDir, string manifestPath, out string error)
        {
            if (!UpdateFiles.VerifyZip(zip, sha, version, out error)) return false;
            string from = UpdateFiles.ReadPackageVersion(packageDir);
            if (from == null) { error = "the installed package.json could not be read"; return false; }
            string staged = Path.Combine(UpdaterBoot.UpdatesDir(libraryDir), version, "pkg");
            if (!UpdateFiles.Stage(zip, staged, out error)) return false;
            string backup = UpdateFiles.UniqueDir(Path.Combine(UpdaterBoot.BackupsDir(libraryDir), from));
            if (!UpdateFiles.Swap(packageDir, staged, backup, out error)) return false;
            // The package is already swapped here, so a failed write is a warning, not a stop.
            try
            {
                UpdateFiles.WriteMarker(UpdaterBoot.MarkerPath(libraryDir), new UpdateMarker
                {
                    from = from, to = version, backup = backup, utc = DateTime.UtcNow.ToString("o"), attempts = 0,
                });
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("Avistry: the update was installed, but its after-reload check could not be saved (" + e.Message + ").");
            }
            UpdateFiles.TrySyncVpmManifest(manifestPath, UpdateFiles.PackageId, version);
            return true;
        }

        internal static List<UpdateFiles.Backup> Backups() => UpdateFiles.ListBackups(BackupsDir);

        internal static void GoBack(string version)
        {
            if (Busy || string.IsNullOrEmpty(version)) return;
            ClearProblem();
            if (Route(out _) != UpdateRoute.Install)
            {
                ShowHowTo();
                return;
            }
            foreach (var b in Backups())
            {
                if (b.version != version) continue;
                if (!PassGate(true)) return;
                string msg = Loc.F("Go back to Avistry {0}? Unity will reload. Your saved files are not touched. A backup of this version is kept.", version)
                    + " " + Loc.T("Ctrl+Z cannot undo this.") + "\n\n"
                    + Loc.F("Edits saved with newer layer types may not open in {0}. Your PNGs and materials are fine.", version);
                if (!StudioDialog.Ask(Loc.T("Go back"), msg, Loc.F("Go back to {0}", version), Loc.T("Cancel"))) return;
                if (!PassGate(true)) return;
                string dir = b.dir;
                Apply(() => RestoreBackup(dir, version, UpdaterBoot.PackageDir, UpdaterBoot.LibraryDir, UpdaterBoot.ManifestPath), true, version);
                return;
            }
            var r = ReleaseFeed.Find(version);
            if (r == null) return;
            Begin(r, true, true);
        }

        static string RestoreBackup(string backupDir, string version, string packageDir, string libraryDir, string manifestPath)
        {
            string from = UpdateFiles.ReadPackageVersion(packageDir);
            if (from == null) return "the installed package.json could not be read";
            string aside = UpdateFiles.UniqueDir(Path.Combine(UpdaterBoot.BackupsDir(libraryDir), from));
            if (!UpdateFiles.Rollback(packageDir, backupDir, aside, manifestPath, out string error)) return error;
            UpdateFiles.WriteMarker(UpdaterBoot.MarkerPath(libraryDir), new UpdateMarker
            {
                from = from, to = version, backup = aside, utc = DateTime.UtcNow.ToString("o"), attempts = 0,
            });
            return null;
        }

        // Which newer version may install without asking: Stable takes fixes within the same minor version, Dev takes
        // any newer build within the same major version. Everything else asks.
        internal static bool AutoAllowed(string installed, string target, UpdateChannel channel)
        {
            if (UpdateCheck.CompareVersions(target, installed) <= 0) return false;
            if (!UpdateCheck.TryParseVersion(installed, out var a, out var preA) || !UpdateCheck.TryParseVersion(target, out var b, out var preB)) return false;
            if (channel == UpdateChannel.Stable)
                return preA.Length == 0 && preB.Length == 0 && a[0] == b[0] && a[1] == b[1];
            return a[0] == b[0];
        }

        [InitializeOnLoadMethod]
        static void HookAuto() => EditorApplication.update += Tick;

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now >= s_nextToastCheck)
            {
                s_nextToastCheck = now + 2.0;
                ShowUpdatedToast();
            }
            // Runs at the first domain load of a session, then at most once a minute.
            if (now < SessionState.GetFloat(AutoNextKey, 0f)) return;
            SessionState.SetFloat(AutoNextKey, (float)(now + 60.0));
            TryAutoInstall();
        }

        static void ShowUpdatedToast()
        {
            string v = SessionState.GetString(UpdaterBoot.JustUpdatedKey, "");
            if (v.Length == 0 || SessionState.GetString(ToastedKey, "") == v) return;
            SessionState.SetString(ToastedKey, v);
            var view = SceneView.lastActiveSceneView;
            if (view != null) view.ShowNotification(new GUIContent(Loc.F("Avistry updated to {0}", v)), 4.0);
            UpdateCheck.NotifyChanged();
        }

        static void TryAutoInstall()
        {
            if (!UpdateCheck.Enabled || !UpdateCheck.AutoInstall || Busy || UpdateCheck.Pinned.Length > 0) return;
            var r = ReleaseFeed.Newest(UpdateCheck.Channel);
            if (r == null || !r.Installable || UpdateCheck.IsSkipped(r.version) || UpdateCheck.IsBad(r.version)) return;
            if (SessionState.GetString(AutoFailedKey, "") == r.version) return;
            if (!AutoAllowed(UpdateCheck.InstalledVersion(), r.version, UpdateCheck.Channel)) return;
            if (Route(out _) != UpdateRoute.Install || UpdatePending()) return;
            string zip = ZipPath(r.version);
            if (!File.Exists(zip))
            {
                Begin(r, false, false);
                return;
            }
            if (Blocked(out _) || AvistryFocused()) return;
            Begin(r, false, false);
        }

        static bool AvistryFocused()
        {
            var w = EditorWindow.focusedWindow;
            return w != null && (w.GetType().Namespace ?? "").StartsWith("Avistry", StringComparison.Ordinal);
        }
    }
}

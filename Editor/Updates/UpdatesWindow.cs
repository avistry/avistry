using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Avistry.Updater;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The menu item, update problems and "Open in its own window" need a window whose home is Updates.
    internal class UpdatesWindow : AvistryShellWindow
    {
        protected override string HomeModule => AvistryContext.Updates;
        protected override Vector2 MinSize => new Vector2(340f, 260f);

        // Leaves What's new, so the status line is in view.
        internal static void Open() => OpenModule(AvistryContext.Updates, typeof(UpdatesWindow))?.Navigate(AvistryContext.Updates);

        internal static void OpenWhatsNew() =>
            OpenModule(AvistryContext.Updates, typeof(UpdatesWindow))?.Navigate(AvistryContext.Updates, UpdatesView.NotesPage);
    }

    // Status, channel, automatic installs, versions and What's new. Not a module that can be switched off.
    [Serializable]
    internal sealed class UpdatesView : IModuleView
    {
        internal const string NotesPage = "notes";

        [SerializeField] Vector2 _scroll;
        [SerializeField] bool _showNotes, _settingsOpen, _otherOpen, _historyOpen, _versionsAll;
        [NonSerialized] List<(string title, List<(string text, bool heading)> lines)> _notes;
        [NonSerialized] List<UpdateFiles.Backup> _backups;
        [NonSerialized] double _backupRefreshAt;
        [NonSerialized] bool _statusIsProblem;
        [NonSerialized] double _nextTick;
        [NonSerialized] IModuleHost _host;
        static GUIStyle s_chip;

        public void Activate(IModuleHost host)
        {
            _host = host;
            _backupRefreshAt = 0;
            UpdateCheck.Changed += OnChanged;
            _wasBusy = UpdateCheck.Busy || ReleaseFeed.Downloading;
            EditorApplication.update += Tick;
        }

        public void Deactivate()
        {
            UpdateCheck.Changed -= OnChanged;
            EditorApplication.update -= Tick;
        }

        void Repaint() => _host?.Repaint();

        // The download progress has no event; about ten repaints a second, as OnInspectorUpdate gave the old window.
        void Tick()
        {
            if (!ReleaseFeed.Downloading || EditorApplication.timeSinceStartup < _nextTick) return;
            _nextTick = EditorApplication.timeSinceStartup + 0.1;
            Repaint();
        }

        public string Page => _showNotes ? NotesPage : null;
        public string Focus => null;

        public void Apply(string page, string focus)
        {
            bool notes = page == NotesPage;
            if (notes == _showNotes && (!notes || _notes != null)) return;
            _showNotes = notes;
            _notes = notes ? InstalledNotes() : null;
            _scroll = Vector2.zero;
        }

        static GUIStyle Chip => s_chip ??= new GUIStyle(EditorStyles.miniBoldLabel)
        {
            normal = { textColor = StudioGUI.Accent }, alignment = TextAnchor.MiddleLeft,
        };

        static List<(string title, string body)> Sections(string changelog)
        {
            var list = new List<(string, string)>();
            if (string.IsNullOrEmpty(changelog)) return list;
            string title = null;
            var body = new StringBuilder();
            foreach (var raw in changelog.Replace("\r", "").Split('\n'))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal))
                {
                    if (title != null) list.Add((title, body.ToString().Trim()));
                    title = raw.Substring(3).Trim();
                    body.Clear();
                }
                else if (title != null) body.AppendLine(raw);
            }
            if (title != null) list.Add((title, body.ToString().Trim()));
            return list;
        }

        // "## [0.3.0] - 2026-10-01" -> "0.3.0"; "## [Unreleased]" -> "Unreleased".
        static string SectionVersion(string title)
        {
            int a = title.IndexOf('['), b = title.IndexOf(']');
            return a >= 0 && b > a ? title.Substring(a + 1, b - a - 1).Trim() : title.Split(' ')[0];
        }

        // The sections newer than the installed version, up to the target; a Dev target also shows Unreleased.
        internal static string NotesBetween(string changelog, string installed, string target)
        {
            var sb = new StringBuilder();
            bool dev = target.IndexOf('-') >= 0;
            foreach (var (title, body) in Sections(changelog))
            {
                string v = SectionVersion(title);
                bool take = v.Equals("Unreleased", StringComparison.OrdinalIgnoreCase)
                    ? dev
                    : UpdateCheck.TryParseVersion(v, out _, out _) && UpdateCheck.CompareVersions(v, installed) > 0 && UpdateCheck.CompareVersions(v, target) <= 0;
                if (!take || body.Length == 0) continue;
                sb.Append(v).Append('\n').Append(body).Append("\n\n");
            }
            return sb.ToString().Trim();
        }

        static List<(string title, List<(string text, bool heading)> lines)> InstalledNotes()
        {
            string pj = AssetDatabase.GUIDToAssetPath("1edb04b6be5e7464bacfc5093dc8a3ed");
            string path = string.IsNullOrEmpty(pj) ? "" : Path.GetDirectoryName(pj).Replace('\\', '/') + "/CHANGELOG.md";
            var asset = path.Length > 0 ? AssetDatabase.LoadAssetAtPath<TextAsset>(path) : null;
            var all = Sections(asset != null ? asset.text : "");
            string installed = UpdateCheck.InstalledVersion();
            // A named pre-release has its own section; only a -dev.N build lives in Unreleased.
            int i = all.FindIndex(s => string.Equals(SectionVersion(s.title), installed, StringComparison.OrdinalIgnoreCase));
            if (i < 0 && UpdateCheck.IsDevBuild)
                i = all.FindIndex(s => string.Equals(SectionVersion(s.title), "Unreleased", StringComparison.OrdinalIgnoreCase));
            if (i > 0)
            {
                var first = all[i];
                all.RemoveAt(i);
                all.Insert(0, first);
            }
            var notes = new List<(string, List<(string, bool)>)>(all.Count);
            foreach (var (title, body) in all)
            {
                var lines = new List<(string, bool)>();
                foreach (var line in body.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("### ", StringComparison.Ordinal)) lines.Add((line.Substring(4), true));
                    else
                    {
                        string trimmed = line.TrimStart();
                        lines.Add((trimmed.StartsWith("- ", StringComparison.Ordinal) ? "• " + trimmed.Substring(2) : line, false));
                    }
                }
                notes.Add((title, lines));
            }
            return notes;
        }

        public void OnGUI(Rect area)
        {
            // After a reload the page is kept but the notes are not.
            if (_showNotes && _notes == null && Event.current.type == EventType.Layout) _notes = InstalledNotes();
            if (_showNotes && _notes != null) DrawNotes();
            else DrawMain();
        }

        // Steps back when the list is the page before, so history does not gain a second list entry.
        void BackToList()
        {
            var shell = _host?.NavShell;
            var h = shell?.History;
            if (h != null && h.index > 0 && h.entries[h.index - 1].module == AvistryContext.Updates && string.IsNullOrEmpty(h.entries[h.index - 1].page)) shell.Back();
            else _host?.Navigate(AvistryContext.Updates);
        }

        void DrawNotes()
        {
            StudioGUI.BeginPage(ref _scroll, Loc.T("What's new"), null, () =>
            {
                if (GUILayout.Button(Loc.T("Back to updates"), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) BackToList();
            });
            if (_notes.Count == 0) StudioGUI.HintLine(Loc.T("No notes were found."));
            foreach (var (title, lines) in _notes)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                foreach (var (text, heading) in lines)
                    EditorGUILayout.LabelField(text, heading ? EditorStyles.miniBoldLabel : EditorStyles.wordWrappedLabel);
            }
            StudioGUI.EndPage();
        }

        // One line that each check or update replaces, so results never pile up.
        static string Status(ReleaseInfo newest, bool hasNewer, out bool problem)
        {
            problem = !ReleaseFeed.Downloading && (UpdateInstaller.LastProblem.Length > 0 || (!UpdateCheck.Busy && UpdateCheck.LastProblem.Length > 0));
            if (ReleaseFeed.Downloading) return Loc.F("Downloading {0}… {1:0}%", ReleaseFeed.DownloadingVersion, ReleaseFeed.DownloadProgress * 100f);
            if (UpdateInstaller.LastProblem.Length > 0) return UpdateInstaller.LastProblem;
            if (UpdateCheck.Busy) return Loc.T("Checking for new versions…");
            if (UpdateCheck.LastProblem.Length > 0) return UpdateCheck.LastProblem;
            if (UpdateCheck.NoReleaseYet && newest == null) return Loc.T("No release has been published yet.");
            if (newest == null) return UpdateCheck.Enabled ? Loc.T("No version list yet. Use Check now.") : Loc.T("Update checks are off. Use Check now to look once.");
            if (UpdateCheck.Pinned.Length > 0) return Loc.F("Staying on {0}. Avistry does not offer other versions.", UpdateCheck.Pinned);
            if (hasNewer) return Loc.F("Avistry {0} is ready.", newest.version);
            return Loc.F("Avistry {0} is up to date", UpdateCheck.InstalledVersion());
        }

        // What the page shows, read on Layout and reused by every other event so they all draw the same controls.
        [NonSerialized] string _statusText, _installed, _routeWhy;
        [NonSerialized] StudioGUI.BannerKind _statusKind;
        [NonSerialized] ReleaseInfo _newest;
        [NonSerialized] bool _hasNewer;
        [NonSerialized] UpdateRoute _route;
        [NonSerialized] bool _wasBusy;

        void ReadState()
        {
            _installed = UpdateCheck.InstalledVersion();
            _newest = ReleaseFeed.Newest(UpdateCheck.Channel);
            _hasNewer = _newest != null && UpdateCheck.CompareVersions(_newest.version, _installed) > 0;
            _route = UpdateInstaller.Route(out _routeWhy);
            _statusText = Status(_newest, _hasNewer, out bool problem);
            bool offered = _hasNewer && UpdateCheck.Pinned.Length == 0;
            bool busy = ReleaseFeed.Downloading || UpdateCheck.Busy;
            _statusKind = problem ? StudioGUI.BannerKind.Problem
                : offered || busy || _newest == null || UpdateCheck.Pinned.Length > 0 ? StudioGUI.BannerKind.Info
                : StudioGUI.BannerKind.Success;
        }

        // A finished check or install is reported once, as a toast, so the result is seen even when the page is scrolled.
        void OnChanged()
        {
            _backupRefreshAt = 0;
            bool busy = UpdateCheck.Busy || ReleaseFeed.Downloading;
            if (_wasBusy && !busy)
            {
                ReadState();
                _host?.NavShell?.Toast(_statusText, _statusKind == StudioGUI.BannerKind.Problem ? MessageType.Error : MessageType.Info);
            }
            _wasBusy = busy;
            Repaint();
        }

        void DrawMain()
        {
            if (Event.current.type == EventType.Layout || _statusText == null) ReadState();
            bool more = StudioMode.Advanced;
            var newest = _newest;
            var route = _route;

            StudioGUI.BeginPage(ref _scroll, null, null, null, 640f);
            bool offered = _hasNewer && UpdateCheck.Pinned.Length == 0;
            string bannerTip = offered && route != UpdateRoute.Install ? (_routeWhy.Length > 0 ? _routeWhy + " " : "") + UpdateInstaller.HowToText : null;
            StudioGUI.Banner(_statusKind, _statusText, null, null, bannerTip);
            GUILayout.Space(6);

            // One primary slot: it is Update when a version is ready and Check now the rest of the time.
            GUILayout.BeginHorizontal();
            if (offered && route != UpdateRoute.Install)
            {
                if (GUILayout.Button(Loc.T("Open release page"), GUILayout.Height(24), GUILayout.MinWidth(150))) UpdateCheck.OpenUrl(newest.url);
            }
            else if (offered && !newest.Installable)
            {
                if (GUILayout.Button(Loc.F("Open the {0} release page", newest.version), GUILayout.Height(24), GUILayout.MinWidth(150))) UpdateCheck.OpenUrl(newest.url);
            }
            else if (offered)
            {
                using (new EditorGUI.DisabledScope(UpdateInstaller.Busy))
                {
                    if (StudioGUI.PrimaryButton(new GUIContent(Loc.F("Update to {0}", newest.version)), StudioGUI.Good, 24f))
                    {
                        UpdateInstaller.Install(newest, true);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            else
            {
                using (new EditorGUI.DisabledScope(UpdateCheck.Busy))
                {
                    if (GUILayout.Button(Loc.T("Check now"), GUILayout.Height(24), GUILayout.Width(120)))
                    {
                        UpdateCheck.CheckNow();
                        GUIUtility.ExitGUI();
                    }
                }
            }
            GUILayout.Space(8);
            StudioGUI.Link(Loc.T("What's new"), () => _host?.Navigate(AvistryContext.Updates, NotesPage), null, LinkButtonStyle, GUILayout.ExpandWidth(false), GUILayout.Height(24));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            DrawSettings();
            if (more || route != UpdateRoute.Install) DrawVcc(route, _routeWhy);
            if (more) DrawHistory(_installed, newest, route);
            StudioGUI.EndPage();
        }

        static GUIStyle s_linkButton;

        // Vertically centred so it sits level with the button beside it.
        static GUIStyle LinkButtonStyle => s_linkButton ??= new GUIStyle(EditorStyles.label)
        {
            alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, normal = { textColor = StudioGUI.InfoBlue },
        };

        void DrawSettings()
        {
            var channel = UpdateCheck.Channel;
            string summary = (channel == UpdateChannel.Dev ? Loc.T("Dev channel") : Loc.T("Stable channel")) + (UpdateCheck.AutoInstall ? ", " + Loc.T("automatic") : "");
            StudioGUI.Card(ref _settingsOpen, Loc.T("Settings"), summary);
            if (_settingsOpen)
            {
                var channelNames = new[]
                {
                    new GUIContent(Loc.T("Stable"), Loc.T("Tested versions. Best for most people.")),
                    new GUIContent(Loc.T("Dev"), Loc.T("New tools first, and they may have bugs. Saving still makes new files.")),
                };
                int pick = StudioGUI.Segmented((int)channel, channelNames);
                if (pick != (int)channel)
                {
                    SwitchChannel((UpdateChannel)pick);
                    GUIUtility.ExitGUI();
                }
                bool auto = UpdateCheck.AutoInstall;
                bool wantAuto = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Install updates automatically"),
                    Loc.T("Downloads new versions in the background and installs them when Unity is idle and nothing is unsaved.")), auto);
                if (wantAuto != auto)
                {
                    SetAuto(wantAuto);
                    GUIUtility.ExitGUI();
                }
                // What the card's ⋯ menu used to hold: Check now (when the main slot is taken by an update) and Unpin.
                bool offered = _hasNewer && UpdateCheck.Pinned.Length == 0;
                bool pinned = UpdateCheck.Pinned.Length > 0;
                if (offered || pinned)
                {
                    GUILayout.Space(2);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (offered)
                            using (new EditorGUI.DisabledScope(UpdateCheck.Busy))
                                if (GUILayout.Button(Loc.T("Check now"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                                {
                                    UpdateCheck.CheckNow();
                                    GUIUtility.ExitGUI();
                                }
                        if (pinned && GUILayout.Button(Loc.T("Unpin"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            UpdateCheck.Pinned = "";
                            GUIUtility.ExitGUI();
                        }
                        GUILayout.FlexibleSpace();
                    }
                }
            }
            StudioGUI.EndCard();
        }

        void DrawVcc(UpdateRoute route, string why)
        {
            StudioGUI.Card(ref _otherOpen, Loc.T("Other ways to install"), Loc.T("VCC or manual"));
            if (_otherOpen)
            {
                StudioGUI.HintLine(UpdateInstaller.HowToText,
                    (why != null && why.Length > 0 ? why + "\n" : "") + Loc.T("Dev builds show in VCC only with “Show pre-release packages” turned on in VCC settings."));
                if (GUILayout.Button(Loc.T("Add Avistry to VCC"), GUILayout.ExpandWidth(false)))
                {
                    UpdateCheck.AddToVcc();
                    GUIUtility.ExitGUI();
                }
            }
            StudioGUI.EndCard();
        }

        const int VersionRows = 3;

        List<UpdateFiles.Backup> HistoryBackups(bool layout)
        {
            double now = EditorApplication.timeSinceStartup;
            if (_backups == null || layout && now >= _backupRefreshAt)
            {
                _backups = UpdateInstaller.Backups();
                _backupRefreshAt = now + 1;
            }
            return _backups;
        }

        // Versions, backups and details in one closed card. Skip and Stay on sit in the ⋯ of the row they are about.
        void DrawHistory(string installed, ReleaseInfo newest, UpdateRoute route)
        {
            var all = ReleaseFeed.Releases;
            StudioGUI.Card(ref _historyOpen, Loc.T("History and details"), all.Count > 0 ? (all.Count == 1 ? Loc.T("1 version found") : Loc.F("{0} versions found", all.Count)) : null);
            if (_historyOpen)
            {
                StudioGUI.SubHead(Loc.T("Versions"));
                if (all.Count == 0) StudioGUI.HintLine(Loc.T("No version list yet. Use Check now."));
                int shown = _versionsAll ? all.Count : Mathf.Min(VersionRows, all.Count);
                using (new EditorGUI.DisabledScope(UpdateInstaller.Busy))
                    for (int i = 0; i < shown; i++) DrawVersionRow(all[i], installed, newest, route);
                StudioGUI.ShowMore(ref _versionsAll, all.Count - VersionRows, Loc.T("versions"));

                var backups = HistoryBackups(Event.current.type == EventType.Layout);
                StudioGUI.SubHead(Loc.T("Backups"));
                if (backups.Count == 0) StudioGUI.HintLine(Loc.T("No backups yet. Each update keeps one so you can go back."));
                using (new EditorGUI.DisabledScope(UpdateInstaller.Busy || route != UpdateRoute.Install))
                {
                    foreach (var b in backups)
                    {
                        EditorGUILayout.BeginHorizontal();
                        GUILayout.Label(b.version, GUILayout.Width(110));
                        GUILayout.Label(b.utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(Loc.T("Go back"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            UpdateInstaller.GoBack(b.version);
                            GUIUtility.ExitGUI();
                        }
                        EditorGUILayout.EndHorizontal();
                    }
                }
                DrawDetails(newest, route);
            }
            else _backups = null;
            StudioGUI.EndCard();
        }

        void DrawVersionRow(ReleaseInfo r, string installed, ReleaseInfo newest, UpdateRoute route)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(r.version, GUILayout.Width(110));
            GUILayout.Label(r.date ?? "", EditorStyles.miniLabel, GUILayout.Width(72));
            GUILayout.Label(r.IsDev ? Loc.T("DEV") : "", Chip, GUILayout.Width(30));
            if (UpdateCheck.IsBad(r.version)) GUILayout.Label(new GUIContent(Loc.T("did not load"), Loc.T("This version did not load in this project last time.")), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            int c = UpdateCheck.CompareVersions(r.version, installed);
            if (c == 0) GUILayout.Label(Loc.T("Installed"), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
            else if (!r.Installable || route != UpdateRoute.Install)
            {
                if (GUILayout.Button(Loc.T("Release page"), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) UpdateCheck.OpenUrl(r.url);
            }
            else if (c > 0)
            {
                if (GUILayout.Button(Loc.T("Install"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    UpdateInstaller.Install(r, true);
                    GUIUtility.ExitGUI();
                }
            }
            else if (GUILayout.Button(Loc.T("Go back"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
            {
                UpdateInstaller.GoBack(r.version);
                GUIUtility.ExitGUI();
            }
            bool isNewest = newest != null && r.version == newest.version;
            bool canSkip = isNewest && c > 0 && !UpdateCheck.IsSkipped(r.version);
            bool pinned = UpdateCheck.Pinned.Length > 0;
            string version = r.version;
            // Every row keeps the ⋯ column so the buttons line up, even when its menu would be empty.
            StudioGUI.OverflowButton(!isNewest && c != 0 ? (System.Action<GenericMenu>)null : menu =>
            {
                if (isNewest)
                    StudioGUI.AddItem(menu, Loc.T("Skip this version"), canSkip, Loc.T("Only a newer version than yours can be skipped."), () => UpdateCheck.Skip(version));
                if (c == 0)
                    menu.AddItem(new GUIContent(pinned ? Loc.T("Unpin") : Loc.F("Stay on {0}", installed)), false, () => UpdateCheck.Pinned = pinned ? "" : installed);
            });
            EditorGUILayout.EndHorizontal();
        }

        static void DrawDetails(ReleaseInfo newest, UpdateRoute route)
        {
            StudioGUI.SubHead(Loc.T("Details"));
            EditorGUILayout.LabelField(Loc.T("Installed"), UpdateCheck.VersionLine + (UpdateCheck.IsDevBuild ? "  ·  " + Loc.T("DEV") : ""));
            long last = UpdateCheck.LastCheckedUtc;
            EditorGUILayout.LabelField(Loc.T("Last checked"), last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : Loc.T("Never"));
            string source = route == UpdateRoute.Install ? Loc.T("Packages folder (VCC or ALCOM)") : route == UpdateRoute.AssetsFolder ? Loc.T("Assets folder (.unitypackage)") : Loc.T("Updated by another tool, not by Avistry");
            EditorGUILayout.LabelField(Loc.T("Install source"), source);
            if (newest?.Zip != null)
            {
                EditorGUILayout.LabelField(Loc.T("Download size"), Loc.F("{0:0.0} MB", newest.Zip.size / (1024f * 1024f)));
                if (newest.ZipSha.Length >= 12) EditorGUILayout.LabelField(new GUIContent(Loc.T("SHA-256")), new GUIContent(newest.ZipSha.Substring(0, 12) + "…", newest.ZipSha));
            }
        }

        static void SwitchChannel(UpdateChannel to)
        {
            if (to == UpdateCheck.Channel) return;
            if (to == UpdateChannel.Dev)
            {
                if (!StudioDialog.Ask(Loc.T("Join Dev builds"),
                        Loc.T("Dev builds get new tools first and can break. Your saved PNGs, materials and edits are not touched. Try Dev in a copy of your project. You can go back to Stable any time."),
                        Loc.T("Join Dev"), Loc.T("Cancel"))) return;
                UpdateCheck.Channel = UpdateChannel.Dev;
                UpdateCheck.CheckQuietly();
                return;
            }
            if (!UpdateCheck.IsDevBuild)
            {
                UpdateCheck.Channel = UpdateChannel.Stable;
                return;
            }
            string dev = UpdateCheck.InstalledVersion();
            string baseVersion = dev.Split('-')[0];
            var stable = ReleaseFeed.Newest(UpdateChannel.Stable);
            string stay = Loc.F("Stay on {0} until Stable {1} is out", dev, baseVersion);
            string msg = Loc.F("You have Dev build {0}. Stay on it until Stable {1} is out, or go back to the newest Stable version now.", dev, baseVersion);
            if (stable == null)
            {
                if (StudioDialog.Ask(Loc.T("Leave Dev builds"), msg, stay, Loc.T("Cancel"))) UpdateCheck.Channel = UpdateChannel.Stable;
                return;
            }
            int a = StudioDialog.AskComplex(Loc.T("Leave Dev builds"), msg, stay, Loc.T("Cancel"), Loc.F("Go back to {0} now", stable.version));
            if (a == 1) return;
            UpdateCheck.Channel = UpdateChannel.Stable;
            if (a == 2) UpdateInstaller.GoBack(stable.version);
        }

        static void SetAuto(bool on)
        {
            if (on && !StudioDialog.Ask(Loc.T("Install updates automatically"),
                    Loc.T("Avistry downloads new versions in the background and installs them when Unity is idle and nothing is unsaved. On Stable it installs only small fixes; bigger updates, going back and channel changes still ask first."),
                    Loc.T("Turn on"), Loc.T("Cancel"))) return;
            if (on && !UpdateCheck.Enabled) UpdateCheck.SetEnabled(true);
            UpdateCheck.AutoInstall = on;
        }
    }
}

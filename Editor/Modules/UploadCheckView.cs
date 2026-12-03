using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // One row of the checklist. A row can open the module that fixes it and, for missing scripts, select the objects.
    internal sealed class UploadItem
    {
        internal string code = "";
        internal StudioGUI.Priority group;
        internal string text = "";
        internal string goLabel;
        internal string module, page, focus;
        internal Action act;
        internal string actLabel;
        // The repair Checks offers for this finding. The row only shows where it is; the repair asks first in Checks.
        internal string fixLabel;
        // An extra item in the row's menu, such as opening another tool's setup.
        internal string menuLabel;
        internal Action<IModuleHost> menuAct;
    }

    [InitializeOnLoad]
    internal sealed class UploadCheckModule : IAvistryModule
    {
        static UploadCheckModule() => ModuleRegistry.Register(new UploadCheckModule());

        public string Id => AvistryContext.UploadCheck;
        public string Name => Loc.T("Before you upload");
        public string Summary => Loc.T("One checklist before you upload: unsaved texture edits, broken switches, a Very Poor rank and missing scripts.");
        public string FootprintNote => Loc.T("Only reads your avatar. Changes nothing and adds nothing to your upload.");
        public ModuleFootprint Footprint => ModuleFootprint.ReadOnly;
        public bool AlwaysOn => true;
        public bool Available => true;

        public void Open() => AvistryShellWindow.OpenModule(AvistryContext.UploadCheck, null);
    }

    // "Is my avatar ready?" in one page. It reads the Textures window, the Animations & Toggles checks, the
    // Performance rank and the scene's scripts, and writes nothing. It scans only when the page opens, the avatar
    // changes or the user presses Check again, never while drawing.
    [Serializable]
    internal sealed class UploadCheckView : IModuleView, IModuleHeaderSlot
    {
        const int MaxFindingRows = 6;

        [SerializeField] Vector2 _scroll;

        [NonSerialized] IModuleHost _host;
        [NonSerialized] List<UploadItem> _items;
        [NonSerialized] bool _queued, _noAvatar;
        [NonSerialized] string _checkedName;
        [NonSerialized] Transform _selected;
        // What the community tools do at upload, built with the check, never while drawing; null when no tool acts.
        [NonSerialized] List<string> _atUpload;
        [NonSerialized] bool _atUploadNdmf;
        [NonSerialized] GameObject _atUploadAvatar;
        [SerializeField] bool _atUploadOpen;

        public string Page => null;
        public string Focus => null;
        public void Apply(string page, string focus) { }

        internal IReadOnlyList<UploadItem> Items => _items;

        // For the switcher icon: 0 not checked yet, 1 something to fix first, 2 nothing to fix first.
        internal static int ResultState { get; set; }

        public void Activate(IModuleHost host)
        {
            _host = host;
            // Read before subscribing: the getter can restore and fire AvatarChanged, which would queue a second scan.
            var root = AvistryContext.CurrentAvatar;
            AvistryContext.AvatarChanged += Queue;
            // Now, not on the next tick: an unfocused window gets no tick and would sit on "Checking…".
            try { Run(root); }
            catch (Exception e) { Debug.LogException(e); _items = new List<UploadItem>(); }
        }

        public void Deactivate() => AvistryContext.AvatarChanged -= Queue;

        // Runs on the next editor tick, so it never changes what a window draws in the middle of an event.
        internal void Queue()
        {
            if (_queued) return;
            _queued = true;
            EditorApplication.delayCall += () =>
            {
                _queued = false;
                if (_host != null && _host.Alive) Run(AvistryContext.CurrentAvatar);
            };
        }

        internal void Run(Transform root)
        {
            // A lone avatar in the scene is the obvious one, as in the other modules.
            if (root == null)
            {
                var all = AvistryContext.SceneAvatars();
                if (all.Count == 1)
                {
                    root = all[0];
                    // Queue ignores the change event while _queued is set, so the check does not run twice.
                    _queued = true;
                    AvistryContext.SetCurrentAvatar(root);
                    _queued = false;
                }
            }
            _noAvatar = root == null;
            _checkedName = root == null ? null : root.name;
            _items = root == null ? new List<UploadItem>() : Check(root);
            _atUploadNdmf = false;
            _atUpload = root == null ? null : UploadCheckTools.AtUpload(root, out _atUploadNdmf);
            _atUploadAvatar = root == null ? null : root.gameObject;
            _fix = null;
            _fixAll = false;
            ResultState = root == null ? 0 : _items.Exists(i => i.group == StudioGUI.Priority.FixFirst) ? 1 : 2;
            if (root != null) Learn.Did(LearnEvents.UploadChecked);
            _host?.Repaint();
        }

        // The whole checklist for one avatar. Reads only.
        internal static List<UploadItem> Check(Transform root) => CheckWithCapture(root, null);

        // A supplied capture has its own counts, so applying upload settings cannot change another read's report.
        internal static List<UploadItem> CheckWithCapture(Transform root, Func<PerfReport> capture)
        {
            var items = new List<UploadItem>();

            if (AvatarTextureWindow.UnsavedEditsOn(root))
                items.Add(new UploadItem
                {
                    code = "textures.unsaved", group = StudioGUI.Priority.FixFirst,
                    text = Loc.T("Some texture edits are not saved yet. Your avatar does not use them until you save a new texture."),
                    goLabel = Loc.T("Show"), module = AvistryContext.Textures, page = "Save",
                });

            var descriptor = Vrc.DescriptorOn(root);
            FeatureGraph graph = null;
            if (!Vrc.Available)
            {
                items.Add(new UploadItem
                {
                    code = "sdk.none", group = StudioGUI.Priority.GoodToKnow,
                    text = Loc.T("The VRChat SDK is not in this project, so menus and switches were not checked."),
                });
            }
            else if (descriptor == null)
            {
                items.Add(new UploadItem
                {
                    code = "descriptor.none", group = StudioGUI.Priority.GoodToKnow,
                    text = Loc.T("This avatar has no VRChat avatar descriptor, so its menu and switches were not checked."),
                });
            }
            else if (ModuleRegistry.IsEnabled(AvistryContext.Features))
            {
                graph = FeatureScanner.Get(descriptor);
                int problems = 0, warnings = 0;
                foreach (var f in graph.findings)
                {
                    bool problem = f.severity == FindingSeverity.Problem;
                    if (!problem && f.severity != FindingSeverity.Warning) continue;
                    if ((problem ? ++problems : ++warnings) > MaxFindingRows) continue;
                    items.Add(new UploadItem
                    {
                        code = "features." + f.code, group = problem ? StudioGUI.Priority.FixFirst : StudioGUI.Priority.WorthFixing,
                        text = f.text, module = AvistryContext.Features, page = "Checks", focus = "check:" + f.Address,
                        // The button only goes there; the repair itself runs in Checks, after its own confirmation.
                        goLabel = Loc.T("Show"), fixLabel = f.fix != null ? f.fixLabel : null,
                    });
                }
                if (warnings > MaxFindingRows)
                    items.Add(new UploadItem
                    {
                        code = "features.more.warnings", group = StudioGUI.Priority.WorthFixing,
                        text = Loc.F("{0} more things to check in your switches and menu.", warnings - MaxFindingRows),
                        goLabel = Loc.T("Show"), module = AvistryContext.Features, page = "Checks",
                    });
                if (problems > MaxFindingRows)
                    items.Add(new UploadItem
                    {
                        code = "features.more", group = StudioGUI.Priority.FixFirst,
                        text = Loc.F("{0} more problems with your switches and menu.", problems - MaxFindingRows),
                        goLabel = Loc.T("Show"), module = AvistryContext.Features, page = "Checks",
                    });
            }
            else items.Add(Off("features.off", Loc.T("Animations & Toggles is switched off, so your switches were not checked.")));

            if (ModuleRegistry.IsEnabled(AvistryContext.Performance)) try
            {
                // Include swapped-in textures regardless of the Performance window's switches.
                var rep = capture?.Invoke() ?? PerfScan.Run(root);
                PerfScan.ApplyCounts(rep, true);
                // A PC-only avatar is not stopped by its Android rank, so that row only blocks an Android project.
                bool androidProject = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
                if (rep.pcWorst == PerfRank.VeryPoor)
                    items.Add(Rank("perf.pc", Loc.T("On PC your avatar is rated Very Poor. Many people will see a fallback instead of it."),
                        PerfLimits.RankReasons(rep, false), StudioGUI.Priority.FixFirst));
                if (rep.mobileWorst == PerfRank.VeryPoor)
                    items.Add(Rank("perf.android", Loc.T("On Android your avatar is rated Very Poor, which VRChat usually blocks."),
                        PerfLimits.RankReasons(rep, true), androidProject ? StudioGUI.Priority.FixFirst : StudioGUI.Priority.GoodToKnow));
                int quest = rep.android.materialsNeedingQuestShader;
                if (androidProject && quest > 0)
                    items.Add(UploadCheckTools.Quest(Rank("perf.quest", quest == 1 ? Loc.T("1 material needs a Quest shader") : Loc.F("{0} materials need a Quest shader", quest),
                        null, StudioGUI.Priority.FixFirst), root, quest));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Avistry] The upload check could not measure performance: " + e.Message);
                items.Add(new UploadItem
                {
                    code = "perf.failed", group = StudioGUI.Priority.GoodToKnow,
                    text = Loc.T("Performance could not be measured. Open Performance to see why."),
                    goLabel = Loc.T("Show"), module = AvistryContext.Performance,
                });
            }
            else items.Add(Off("perf.off", Loc.T("Performance is switched off, so the rank was not checked.")));

            UploadCheckTools.Add(items, root, graph, EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android);

            var missing = ObjectsWithMissingScripts(root);
            var broken = UploadCheckTools.NotLoading();
            if (missing.Count > 0)
            {
                string text = missing.Count == 1
                    ? Loc.F("{0} object on the avatar has a script that is missing. The VRChat SDK refuses to upload an avatar like this. Reinstall the package the script came from, or remove the empty script.", missing.Count)
                    : Loc.F("{0} objects on the avatar have a script that is missing. The VRChat SDK refuses to upload an avatar like this. Reinstall the package the script came from, or remove the empty script.", missing.Count);
                string cause = UploadCheckTools.MissingScriptsCause(broken);
                items.Add(new UploadItem
                {
                    code = "scripts.missing", group = StudioGUI.Priority.FixFirst,
                    text = cause == null ? text : text + " " + cause,
                    actLabel = Loc.T("Select"),
                    act = () => Selection.objects = missing.ToArray(),
                });
            }
            else UploadCheckTools.AddNotLoading(items, broken);

            return items;
        }

        static UploadItem Rank(string code, string text, string reasons, StudioGUI.Priority group) => new UploadItem
        {
            code = code, group = group, text = string.IsNullOrEmpty(reasons) ? text : text + " " + reasons,
            goLabel = Loc.T("Show"), module = AvistryContext.Performance,
        };

        // A module that is switched off adds no checks; saying so keeps the silence from reading as a pass.
        static UploadItem Off(string code, string text) => new UploadItem
        {
            code = code, group = StudioGUI.Priority.GoodToKnow, text = text,
            goLabel = Loc.T("Show"), module = AvistryContext.Modules,
        };

        internal static List<UnityEngine.Object> ObjectsWithMissingScripts(Transform root)
        {
            var list = new List<UnityEngine.Object>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) list.Add(t.gameObject);
            return list;
        }

        // Findings that share a cause (the same check code, several places) become one row with a count.
        internal sealed class UploadRow
        {
            internal UploadItem first;
            internal readonly List<UploadItem> all = new List<UploadItem>();
            internal string key => first.code;
        }

        // The first sentence, so a row stays one line; the rest is in the tooltip and in Show details.
        internal static string Short(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            for (int i = 0; i < text.Length - 1; i++)
            {
                char c = text[i];
                if ((c == '.' && text[i + 1] == ' ' && i > 12) || c == '。' || c == '\n') return text.Substring(0, i + (c == '.' || c == '。' ? 1 : 0));
            }
            return text;
        }

        static List<UploadRow> BuildRows(IReadOnlyList<UploadItem> items, StudioGUI.Priority group)
        {
            var rows = new List<UploadRow>();
            foreach (var i in items)
            {
                if (i.group != group) continue;
                // Only the per-switch findings repeat a code; everything else is already one row.
                UploadRow row = i.code.StartsWith("features.", StringComparison.Ordinal) ? rows.Find(r => r.key == i.code) : null;
                if (row == null) rows.Add(row = new UploadRow { first = i });
                row.all.Add(i);
            }
            return rows;
        }

        [SerializeField] bool _fixOpen = true, _worthOpen, _knowOpen;
        [NonSerialized] bool _fixAll;
        [NonSerialized] List<UploadRow> _fix, _worth, _know;
        [NonSerialized] HashSet<string> _detailOpen;

        // Rebuilt after each check, never while drawing.
        void RebuildRows()
        {
            _fix = BuildRows(_items, StudioGUI.Priority.FixFirst);
            _worth = BuildRows(_items, StudioGUI.Priority.WorthFixing);
            // Nice to have and Good to know read the same to someone about to upload.
            var know = BuildRows(_items, StudioGUI.Priority.NiceToHave);
            know.AddRange(BuildRows(_items, StudioGUI.Priority.GoodToKnow));
            _know = know;
            _detailOpen = new HashSet<string>();
        }

        public void OnGUI(Rect area)
        {
            // Read on Layout only, so Layout and Repaint draw the same controls.
            if (Event.current.type == EventType.Layout) _selected = ModuleBar.SelectedAvatar();
            if (_items != null && _fix == null) RebuildRows();

            StudioGUI.BeginPage(ref _scroll, null, null, null, 640f);

            if (_items == null) StudioGUI.LoadingState(Loc.T("Checking…"), () => _host?.Repaint());
            else if (_noAvatar)
            {
                if (StudioGUI.NoAvatarState()) GUIUtility.ExitGUI();
            }
            else DrawResults();
            StudioGUI.EndPage();
        }

        // Check again sits in the shell bar, like Refresh in Performance.
        public float HeaderSlotWidth(float windowWidth) => 26f;

        public void DrawHeaderSlot(Rect r)
        {
            string tip = Loc.T("Check again");
            if (_items != null && !_noAvatar) tip += "\n" + Loc.F("Checked: {0}. Nothing was changed.", _checkedName);
            var icon = StudioGUI.Icon("Refresh", "", tip);
            if (icon.image == null) icon = new GUIContent("⟳", tip);
            if (GUI.Button(r, icon, EditorStyles.toolbarButton)) Queue();
        }

        bool Skipped()
        {
            foreach (var i in _items)
                if (i.code == "features.off" || i.code == "perf.off" || i.code == "sdk.none" || i.code == "descriptor.none" || i.code == "perf.failed") return true;
            return false;
        }

        void DrawResults()
        {
            if (_fix == null) return;
            if (_fix.Count > 0)
                StudioGUI.Banner(StudioGUI.BannerKind.Problem, Loc.F("Not ready: {0} to fix first", _fix.Count), null, null,
                    Loc.T("Avistry checks a few common problems. The VRChat SDK Builder runs its own checks too."));
            else if (Skipped())
                StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Nothing to fix, but some checks were skipped"), null, null,
                    Loc.T("See Good to know for what was not checked."));
            else
                StudioGUI.Banner(StudioGUI.BannerKind.Success, Loc.T("Ready to upload"), null, null,
                    Loc.T("Avistry checks a few common problems. The VRChat SDK Builder runs its own checks too."));

            DrawGroup(_fix, ref _fixOpen, Loc.T("Fix first"), "console.erroricon.sml", 3, false);
            DrawGroup(_worth, ref _worthOpen, Loc.T("Worth fixing"), "console.warnicon.sml", 0);
            DrawGroup(_know, ref _knowOpen, Loc.T("Good to know"), "console.infoicon.sml", 0);
            if (StudioMode.Advanced && _atUpload != null) DrawAtUpload();
        }

        void DrawAtUpload()
        {
            StudioGUI.Card(ref _atUploadOpen, Loc.T("At upload"), _atUpload.Count.ToString());
            if (_atUploadOpen)
            {
                foreach (var line in _atUpload) GUILayout.Label(line, EditorStyles.wordWrappedLabel);
                GUILayout.Label(Loc.T("Read from your avatar before the build, in the order the tools run. The real result is known only after a build."), StudioGUI.Hint);
                if (_atUploadNdmf && _atUploadAvatar != null
                    && GUILayout.Button(new GUIContent(Loc.T("Open NDMF Console"), Loc.T("Opens NDMF's own window on this avatar. Avistry builds nothing.")),
                        EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    var host = _host;
                    CommunityTools.OpenLater(CommunityTools.Ndmf, _atUploadAvatar, ok =>
                    {
                        if (!ok) host?.NavShell?.Toast(Loc.T("NDMF Console did not open. Use Tools > NDM Framework > Show NDMF Console."), MessageType.Warning);
                    });
                }
            }
            StudioGUI.EndCard();
        }

        // maxRows 0 means all of them; otherwise the first rows show and the rest sit behind Show more.
        void DrawGroup(List<UploadRow> rows, ref bool open, string title, string iconName, int maxRows, bool showCount = true)
        {
            if (rows == null || rows.Count == 0) return;
            StudioGUI.Card(ref open, title, showCount ? rows.Count.ToString() : null);
            if (open)
            {
                var icon = StudioGUI.Icon(iconName, "");
                int shown = maxRows > 0 && !_fixAll ? Mathf.Min(maxRows, rows.Count) : rows.Count;
                for (int i = 0; i < shown; i++) DrawRow(rows[i], icon);
                if (maxRows > 0) StudioGUI.ShowMore(ref _fixAll, rows.Count - maxRows, Loc.T("problems"));
            }
            StudioGUI.EndCard();
        }

        void DrawRow(UploadRow row, GUIContent icon)
        {
            var i = row.first;
            string line = Short(i.text);
            if (row.all.Count > 1) line = Loc.F("{0} (and {1} more like it)", line, row.all.Count - 1);
            var tip = new System.Text.StringBuilder();
            foreach (var one in row.all) { if (tip.Length > 0) tip.Append('\n'); tip.Append(one.text); }
            if (!string.IsNullOrEmpty(i.fixLabel)) tip.Append('\n').Append(Loc.F("Checks can fix it: {0}", i.fixLabel));
            _detailOpen ??= new HashSet<string>();
            bool details = _detailOpen.Contains(row.key);
            string key = row.key;
            bool nav = i.module != null;
            // Show details only adds something when the row hides text; otherwise the menu would be empty weight.
            bool hasMore = row.all.Count > 1 || i.text != Short(i.text);
            var spec = new StudioGUI.RowSpec
            {
                name = line,
                tooltip = tip.ToString(),
                icon = icon,
                primary = nav ? new GUIContent(i.goLabel) : i.act != null ? new GUIContent(i.actLabel) : null,
                primaryEnabled = true,
                menu = !hasMore && i.menuAct == null ? null : (System.Action<GenericMenu>)(menu =>
                {
                    if (hasMore)
                        menu.AddItem(new GUIContent(Loc.T("Show details")), details, () =>
                        {
                            if (!_detailOpen.Remove(key)) _detailOpen.Add(key);
                            _host?.Repaint();
                        });
                    if (i.menuAct != null) menu.AddItem(new GUIContent(i.menuLabel), false, () => i.menuAct(_host));
                }),
            };
            if (StudioGUI.ListRow(spec) == StudioGUI.RowHit.Primary)
            {
                if (nav) _host?.Navigate(i.module, i.page, i.focus);
                else i.act();
                GUIUtility.ExitGUI();
            }
            if (!details) return;
            foreach (var one in row.all) GUILayout.Label(one.text, StudioGUI.Hint);
        }
    }
}

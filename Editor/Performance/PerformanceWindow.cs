using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    [InitializeOnLoad]
    internal sealed class PerformanceModule : IAvistryModule
    {
        static PerformanceModule() => ModuleRegistry.Register(new PerformanceModule());

        public string Id => "performance";
        public string Name => Loc.T("Performance");
        public string Summary => Loc.T("See your avatar's PC and Android rank, what blocks a better one, and which tool fixes it.");
        public string FootprintNote => Loc.T("Reads your avatar and changes nothing on its own. Add on a fix puts a community tool's component on the avatar root when you confirm; it works at upload, is not uploaded itself, and Ctrl+Z removes it.");
        public ModuleFootprint Footprint => ModuleFootprint.AddsToAvatar;
        public bool AlwaysOn => false;
        public bool Available => true;

        public void Open() => PerformanceWindow.Open();
    }

    internal class PerformanceWindow : AvistryShellWindow
    {
        protected override string HomeModule => AvistryContext.Performance;
        protected override Vector2 MinSize => new Vector2(520, 420);

        [MenuItem("Tools/Avistry/Performance", false, 21)]
        internal static void Open() => OpenModule(AvistryContext.Performance, typeof(PerformanceWindow))?.Performance.PickSelection();
    }

    [Serializable]
    internal sealed partial class PerformanceView : IModuleView, IModuleHeaderSlot, IAvatarChipExtras
    {
        [SerializeField] GameObject _root;
        [SerializeField] bool _pinned, _includeSwaps = true, _androidAdvice, _rankProblemsOnly = true;
        [NonSerialized] bool _showAllTextures;
        [SerializeField] bool _cardRank = true, _cardFix = true, _cardDeep;
        // Opened only by Show textures or Expand all; never saved, so the window does not reopen with a long page.
        [NonSerialized] bool _cardDetails, _showAllGaps;
        [SerializeField] int _detailPlatform;
        [SerializeField] int _whatIfCap;
        [SerializeField] Vector2 _scroll;

        [NonSerialized] bool _adviceAll;
        // What the counts were when "since" started, per avatar, for this session only.
        [NonSerialized] Dictionary<int, PerfSnapshot> _baselines;
        [NonSerialized] PerfReport _report;
        [NonSerialized] bool _stale = true;
        [NonSerialized] bool _refreshNow, _refreshPaintRequested, _refreshPainted, _refreshPaused, _moduleEnabled;
        [NonSerialized] double _refreshAt;
        [NonSerialized] BuildTarget _buildTarget;
        [NonSerialized] string _error;
        [NonSerialized] IModuleHost _host;
        // Android build target and no saved choice yet: Android is listed first and its advice is on.
        [NonSerialized] bool _androidFirst;
        [NonSerialized] bool _autoPickChecked;
        // The first part using each texture, for Edit in Textures. Cleared with each new measurement.
        [NonSerialized] Dictionary<Texture, KeyValuePair<Renderer, Material>> _editParts;

        const string PrefAndroid = PerfSettings.AndroidKey, PrefSwaps = PerfSettings.SwapsKey, PrefIntro = "Avistry.Intro.Performance";
        const double RefreshDelay = 1.0;
        static bool s_pro;
        static GUIStyle s_chip, s_cell;

        public void Activate(IModuleHost host)
        {
            _host = host;
            EditorApplication.hierarchyChanged += OnWorldChanged;
            EditorApplication.projectChanged += OnWorldChanged;
            Undo.undoRedoPerformed += OnWorldChanged;
            ObjectChangeEvents.changesPublished += OnObjectsChanged;
            EditorApplication.update += Tick;
            Selection.selectionChanged += OnSelection;
            ModuleRegistry.Changed += OnModulesChanged;
            AvistryContext.AvatarChanged += OnSharedAvatar;
            _autoPickChecked = false;
            _refreshPaused = false;
            _moduleEnabled = ModuleRegistry.IsEnabled(AvistryContext.Performance);
            _includeSwaps = EditorPrefs.GetBool(PrefSwaps, _includeSwaps);
            ReadBuildTarget(EditorUserBuildSettings.activeBuildTarget);
            OnSharedAvatar();
            RefreshNow();
        }

        public void Deactivate()
        {
            EditorApplication.hierarchyChanged -= OnWorldChanged;
            EditorApplication.projectChanged -= OnWorldChanged;
            Undo.undoRedoPerformed -= OnWorldChanged;
            ObjectChangeEvents.changesPublished -= OnObjectsChanged;
            EditorApplication.update -= Tick;
            Selection.selectionChanged -= OnSelection;
            ModuleRegistry.Changed -= OnModulesChanged;
            AvistryContext.AvatarChanged -= OnSharedAvatar;
            _host = null;
            ResetRefreshPaint();
        }

        public string Page => null;
        public string Focus => null;
        public void Apply(string page, string focus) { }

        void Repaint() => _host?.Repaint();

        // Follows the avatar chosen in the avatar chip or another module. Pinned only stops it following the Hierarchy selection.
        void OnSharedAvatar()
        {
            var root = AvistryContext.CurrentAvatar;
            if (root != null) SetRoot(root.gameObject);
        }

        void SetRoot(GameObject root)
        {
            if (root == _root) return;
            _root = root;
            _report = null;
            _error = null;
            _editParts = null;
            ResetShowAll();
            RefreshNow();
        }

        // A long list a viewer opened for one avatar must not stay open for the next one.
        void ResetShowAll() { _adviceAll = _showAllTextures = _showAllGaps = _trianglesAll = _costPartsAll = false; }

        void ResetRefreshPaint() => _refreshPaintRequested = _refreshPainted = false;

        void MarkStale()
        {
            _stale = true;
            _refreshAt = EditorApplication.timeSinceStartup + (_report == null ? 0 : RefreshDelay);
            ResetRefreshPaint();
        }

        void RefreshNow()
        {
            _refreshNow = true;
            _autoPickChecked = false;
            MarkStale();
            Repaint();
        }

        void OnModulesChanged()
        {
            bool enabled = ModuleRegistry.IsEnabled(AvistryContext.Performance);
            bool resumed = enabled && !_moduleEnabled;
            _moduleEnabled = enabled;
            if (resumed) RefreshNow();
            else
            {
                if (!enabled) ResetRefreshPaint();
                Repaint();
            }
        }

        void OnWorldChanged()
        {
            _autoPickChecked = false;
            MarkStale();
        }

        void OnObjectsChanged(ref ObjectChangeEventStream stream)
        {
            if (_root == null) return;
            var scene = _root.scene;
            for (int i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        MarkStale();
                        return;
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                        if (change.scene != scene || !TouchesAvatar(change.instanceId)) break;
                        MarkStale();
                        return;
                    case ObjectChangeKind.UpdatePrefabInstances:
                        stream.GetUpdatePrefabInstancesEvent(i, out var updated);
                        if (updated.scene != scene) break;
                        foreach (int id in updated.instanceIds)
                        {
                            if (!TouchesAvatar(id)) continue;
                            MarkStale();
                            return;
                        }
                        break;
                }
            }
        }

        bool TouchesAvatar(int instanceId)
        {
            var changed = EditorUtility.InstanceIDToObject(instanceId);
            var target = changed is Component component ? component.transform : (changed as GameObject)?.transform;
            return target != null && (target.IsChildOf(_root.transform) || _root.transform.IsChildOf(target));
        }

        void OnSelection()
        {
            if (_pinned) return;
            PickSelection();
            Repaint();
        }

        internal void PickSelection()
        {
            var go = Selection.activeGameObject;
            if (go == null || EditorUtility.IsPersistent(go)) return;
            var root = PerfScan.FindRoot(go, requireAvatar: true);
            if (root == null || root.gameObject == _root) return;
            SetRoot(root.gameObject);
            // The other modules follow the avatar this window follows.
            AvistryContext.SetCurrentAvatar(root);
        }

        // A scene with exactly one avatar needs no picking. Runs from Tick, never inside OnGUI.
        void TryAutoPick()
        {
            _autoPickChecked = true;
            if (_root != null) return;
            var d = Vrc.FindDescriptors();
            if (d.Count != 1) return;
            SetRoot(d[0].gameObject);
            AvistryContext.SetCurrentAvatar(d[0].transform);
        }

        void ReadBuildTarget(BuildTarget buildTarget)
        {
            _buildTarget = buildTarget;
            _androidFirst = buildTarget == BuildTarget.Android && !EditorPrefs.HasKey(PrefAndroid);
            _androidAdvice = EditorPrefs.GetBool(PrefAndroid, _androidFirst);
        }

        static bool RefreshBlocked => EditorApplication.isCompiling || EditorApplication.isUpdating
            || EditorApplication.isPlayingOrWillChangePlaymode || TogglePreview.Active || ToggleRecorder.Active
            || AnimationMode.InAnimationMode();

        bool RefreshDue => _root == null ? !_autoPickChecked
            : _stale && (_refreshNow || EditorApplication.timeSinceStartup >= _refreshAt);

        // A repaint for this request confirms the view is showing. The next update does the scan outside OnGUI.
        void NoteRepaint()
        {
            if (RefreshDue && !RefreshBlocked) _refreshPainted = true;
        }

        void Tick()
        {
            if (_host?.Alive != true || !ModuleRegistry.IsEnabled(AvistryContext.Performance)) return;
            if (RefreshBlocked)
            {
                _refreshPaused = true;
                ResetRefreshPaint();
                return;
            }
            if (_refreshPaused)
            {
                _refreshPaused = false;
                OnWorldChanged();
            }
            var buildTarget = EditorUserBuildSettings.activeBuildTarget;
            if (buildTarget != _buildTarget)
            {
                ReadBuildTarget(buildTarget);
                RefreshNow();
            }
            if (_root == null && _report != null)
            {
                _report = null;
                _editParts = null;
                _autoPickChecked = false;
            }
            if (!RefreshDue) return;
            if (!_refreshPainted)
            {
                if (!_refreshPaintRequested) { _refreshPaintRequested = true; Repaint(); }
                return;
            }
            ResetRefreshPaint();
            if (_root == null) TryAutoPick();
            if (_root != null) Rescan();
            Repaint();
        }

        void Rescan()
        {
            _stale = false;
            _refreshNow = false;
            _error = null;
            _editParts = null;
            _thryReading = null;
            if (_root == null) { _report = null; return; }
            try
            {
                ToolUsage.Invalidate(_root.transform);
                _report = PerfMeasure.Measure(_root.transform, Settings);
                KeepBaseline();
                Learn.Did(LearnEvents.PerfMeasured);
            }
            catch (Exception e)
            {
                _report = null;
                _error = e.Message;
                Debug.LogException(e);
            }
            if (_report != null && !_stale) RefreshThryTextureMemory();
        }

        // The same click as the Open Modules button; tests call it.
        internal void OpenModules() => _host?.Navigate(AvistryContext.Modules);

        PerfSettings Settings => new PerfSettings(_includeSwaps, _androidAdvice);

        void Reapply()
        {
            if (_report != null) PerfMeasure.Reapply(_report, Settings);
        }

        // The first measurement of an avatar is the starting point; later ones are compared to it until Reset.
        // Counting swapped-in textures differently changes texture memory, so that starts over.
        void KeepBaseline()
        {
            if (_report == null || _root == null) return;
            _baselines ??= new Dictionary<int, PerfSnapshot>();
            int id = _root.GetInstanceID();
            if (!_baselines.TryGetValue(id, out var b) || b.includeSwaps != _includeSwaps) _baselines[id] = PerfSnapshot.Of(_report, _includeSwaps);
        }

        PerfSnapshot Baseline() => _baselines != null && _root != null && _baselines.TryGetValue(_root.GetInstanceID(), out var b) && b.includeSwaps == _includeSwaps ? b : null;

        // Changes since the baseline, headline counts first; empty when nothing moved.
        List<string> SinceChanges(PerfSnapshot b)
        {
            var lines = new List<string>();
            foreach (var c in PerfMeasure.Compare(b, _report).changes)
            {
                float d = c.after - c.before;
                if (c.mobile || Mathf.Abs(d) < 0.05f) continue;
                lines.Add(PerfLimits.Name(c.metric) + " " + Signed(c.metric, d));
            }
            return lines;
        }

        static string Signed(PerfMetric m, float d) => (d > 0 ? "+" : "-") + PerfLimits.Format(m, Mathf.Abs(d));

        static void EnsureStyles()
        {
            if (s_chip != null && s_pro == EditorGUIUtility.isProSkin) return;
            s_pro = EditorGUIUtility.isProSkin;
            s_chip = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, normal = { textColor = new Color(0.08f, 0.08f, 0.08f) } };
            s_cell = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
        }

        // ---- Shell bar: Refresh slot and the avatar chip menu ----

        public float HeaderSlotWidth(float windowWidth) => ModuleRegistry.IsEnabled("performance") ? 26f : 0f;

        public void DrawHeaderSlot(Rect r)
        {
            string tip = _report != null ? Loc.F("Measured {0}", _report.when.ToString("HH:mm")) + "\n" + Loc.T("Count again") : Loc.T("Count again");
            var icon = StudioGUI.Icon("Refresh", "", tip);
            if (icon.image == null) icon = new GUIContent("⟳", tip);
            // Tick counts on the next update, never inside OnGUI.
            if (GUI.Button(r, icon, EditorStyles.toolbarButton)) RefreshNow();
        }

        public void AddAvatarItems(GenericMenu menu)
        {
            menu.AddItem(new GUIContent(Loc.T("Follow selection"), Loc.T("On: this window switches to the avatar you click in the Hierarchy. Off: it stays on the avatar in the chip.")), !_pinned, () =>
            {
                _pinned = !_pinned;
                if (!_pinned) PickSelection();
                Repaint();
            });
        }

        // ---- Page ----

        [NonSerialized] bool _hintHidden, _hintThisSession, _hintDismissed;
        // Where the texture list sits in the scroll view, so Show on the texture card can bring it into view.
        [NonSerialized] float _textureY;
        [NonSerialized] bool _scrollToTextures;
        [NonSerialized] Dictionary<string, bool> _fixOpenState;
        [NonSerialized] bool _trianglesAll, _costPartsAll;
        // Where the Rank card header was last drawn, so the Measure settings popover opens under it.
        [NonSerialized] Rect _rankHeader;

        public void OnGUI(Rect area)
        {
            EnsureStyles();
            if (Event.current.type == EventType.Layout)
            {
                _hintHidden = EditorPrefs.GetBool(PrefIntro, false);
                // Shown once: the pref is set as soon as it is on screen, and it stays until Got it in this session.
                if (!_hintHidden && !_hintDismissed) { _hintThisSession = true; EditorPrefs.SetBool(PrefIntro, true); }
                // The goal is shared by every open Performance view, so a view that did not change it rebuilds its advice here.
                if (_report != null && _report.adviceGoal != PerfLimits.Goal) Reapply();
                if (_scrollToTextures && _cardDetails && _textureY >= 0f)
                {
                    _scrollToTextures = false;
                    _scroll.y = Mathf.Max(0f, _textureY - 8f);
                }
            }
            if (!ModuleRegistry.IsEnabled("performance"))
            {
                if (StudioGUI.EmptyState(Loc.T("Performance is switched off"), Loc.T("Switch it on to measure your avatar. It only reads your avatar unless you press Add on a fix."), Loc.T("Switch it on")))
                    ModuleRegistry.SetEnabled("performance", true);
                return;
            }
            if (Event.current.type == EventType.Repaint) NoteRepaint();
            if (_root == null)
            {
                if (StudioGUI.NoAvatarState()) GUIUtility.ExitGUI();
                return;
            }
            if (!string.IsNullOrEmpty(_error))
            {
                string error = _error;
                if (StudioGUI.Banner(StudioGUI.BannerKind.Problem, Loc.F("Could not measure this avatar: {0}", error), Loc.T("Copy message"), null,
                        Loc.T("Press Refresh. If it keeps happening, copy this message into a bug report.")))
                    EditorGUIUtility.systemCopyBuffer = error;
                return;
            }
            if (_report == null)
            {
                // The Rank card frame shows at once so the page keeps its shape while measuring.
                StudioGUI.BeginPage(ref _scroll);
                PerfCard(ref _cardRank, Loc.T("Rank"), null, "perf-rank");
                StudioGUI.LoadingState(Loc.T("Measuring your avatar"), Repaint);
                StudioGUI.EndPage();
                return;
            }

            StudioGUI.BeginPage(ref _scroll);
            if (!_hintHidden || _hintThisSession) DrawIntroHint();
            DrawRankCard();
            DrawFixCard();
            DrawDetailsCard();
            if (StudioMode.Advanced)
            {
                DrawDeepCard();
            }
            StudioGUI.EndPage();
        }

        // One line: the hint is cut to the room left of the button, and the button keeps a 12 px gap and the right edge.
        void DrawIntroHint()
        {
            var r = GUILayoutUtility.GetRect(0, 20f, GUILayout.ExpandWidth(true));
            var label = new GUIContent(Loc.T("Got it"));
            float bw = Mathf.Ceil(EditorStyles.miniButton.CalcSize(label).x) + 8f;
            var br = new Rect(r.xMax - bw, r.y + 1f, bw, r.height - 2f);
            string text = Loc.T("Start with the first fix below. This window only reads your avatar unless you press Add.");
            if (Event.current.type == EventType.Repaint)
            {
                float room = Mathf.Max(0f, br.x - 12f - r.x);
                string shown = StudioGUI.Fit(text, StudioGUI.Hint, room);
                GUI.Label(new Rect(r.x, r.y, room, r.height), new GUIContent(shown, shown != text ? text : null), StudioGUI.Hint);
            }
            if (GUI.Button(br, label, EditorStyles.miniButton))
            {
                EditorPrefs.SetBool(PrefIntro, true);
                _hintHidden = true; _hintDismissed = true; _hintThisSession = false;
                GUIUtility.ExitGUI();
            }
        }

        string SummaryText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Loc.F("Avatar: {0}", _root.name));
            sb.AppendLine(Loc.F("PC: {0}", PerfLimits.RankName(_report.pcWorst)));
            sb.AppendLine(Loc.F("Android: {0}", PerfLimits.RankName(_report.mobileWorst)));
            sb.AppendLine(Verdict(_report.pcWorst, false));
            for (int i = 0; i < _report.advice.Count && i < 3; i++) sb.AppendLine("- " + _report.advice[i].title);
            return sb.ToString();
        }

        static void Chip(Rect r, PerfRank rank, string text, string tooltip = null)
        {
            r.height = Mathf.Min(r.height, 18); r.y += 1;
            StudioGUI.DrawRoundedBox(r, PerfLimits.RankColor(rank), Color.clear, 4f);
            GUI.Label(r, new GUIContent(text, tooltip), s_chip);
        }

        // A header click leaves keyboard focus on the card, which then draws a stuck gold outline; clear it on the click.
        static void PerfCard(ref bool open, string title, string summary, string learnId, Action<GenericMenu> menu = null)
        {
            bool before = open;
            StudioGUI.Card(ref open, title, summary, learnId, menu);
            if (open != before) { GUIUtility.keyboardControl = 0; GUI.FocusControl(null); }
        }

        // ---- Rank card ----

        // Simple hides Android unless it matters: Poor or worse, or worse than PC. Decided from the report, so Layout and Repaint agree.
        bool ShowAndroid => StudioMode.Advanced || _androidFirst || _report.mobileWorst >= PerfRank.Poor || _report.mobileWorst > _report.pcWorst;

        void DrawRankCard()
        {
            PerfCard(ref _cardRank, Loc.T("Rank"), null, "perf-rank", FillRankMenu);
            if (Event.current.type == EventType.Repaint) _rankHeader = GUILayoutUtility.GetLastRect();
            if (_cardRank)
            {
                DrawRankChips();
                bool both = ShowAndroid;
                // One sentence about the worse of the platforms shown.
                bool androidWorse = both && _report.mobileWorst > _report.pcWorst;
                GUILayout.Label(androidWorse ? Verdict(_report.mobileWorst, true) : Verdict(_report.pcWorst, false), StudioGUI.Hint);
                if (_report.coverage.Count > 0)
                    StudioGUI.Banner(StudioGUI.BannerKind.Warning, _report.coverage[0], null, null, string.Join("\n", _report.coverage));
                if (StudioMode.Advanced) DrawSince();
            }
            StudioGUI.EndCard();
        }

        void DrawRankChips()
        {
            var r = GUILayoutUtility.GetRect(0, 22, GUILayout.ExpandWidth(true));
            bool both = ShowAndroid;
            float x = r.x;
            void One(string label, bool mobile, PerfRank worst)
            {
                float lw = Mathf.Ceil(EditorStyles.boldLabel.CalcSize(new GUIContent(label)).x) + 4f;
                string tip = Event.current.type == EventType.Repaint
                    ? (mobile ? Loc.T("Only matters if you upload a Quest/Android version.") + "\n" : "") + PerfLimits.RankReasons(_report, mobile)
                    : null;
                GUI.Label(new Rect(x, r.y, lw, r.height), new GUIContent(label, tip), EditorStyles.boldLabel);
                x += lw;
                Chip(new Rect(x, r.y, 80, r.height), worst, PerfLimits.RankName(worst), tip);
                x += 80 + 12;
            }
            if (_androidFirst) One(Loc.T("Android"), true, _report.mobileWorst);
            One(Loc.T("PC"), false, _report.pcWorst);
            if (both && !_androidFirst) One(Loc.T("Android"), true, _report.mobileWorst);
        }

        // The goal and the measuring settings live in the card menu, so the card itself stays two lines.
        void FillRankMenu(GenericMenu menu)
        {
            var goal = PerfLimits.Goal;
            foreach (var rank in new[] { PerfRank.Good, PerfRank.Medium, PerfRank.Poor })
            {
                var pick = rank;
                menu.AddItem(new GUIContent(Loc.T("Aim for") + "/" + PerfLimits.RankName(rank)), goal == rank, () =>
                {
                    PerfLimits.Goal = pick;
                    Reapply();
                    Repaint();
                });
            }
            if (!StudioMode.Advanced) return;
            menu.AddSeparator("");
            // Anchored to the header rect from the last repaint; a menu callback has no rect of its own.
            var anchor = new Rect(_rankHeader.xMax - 24f, _rankHeader.yMax - 2f, 24f, 2f);
            menu.AddItem(new GUIContent(Loc.T("Measure settings") + "…"), false, () => StudioGUI.Popover(anchor, new Vector2(340f, 232f), DrawMeasureSettings, EditorWindow.focusedWindow));
        }

        // The measuring switches live here, not in the menu, so the menu stays short.
        void DrawMeasureSettings(Rect area)
        {
            GUILayout.Label(Loc.T("Aim for"), EditorStyles.boldLabel);
            var goals = new[] { PerfRank.Good, PerfRank.Medium, PerfRank.Poor };
            var cells = Array.ConvertAll(goals, g => new GUIContent(PerfLimits.RankName(g)));
            int cur = Mathf.Max(0, Array.IndexOf(goals, PerfLimits.Goal));
            int pick = StudioGUI.Segmented(cur, cells, null, 20f);
            if (pick != cur) { PerfLimits.Goal = goals[pick]; Reapply(); }
            bool android = EditorGUILayout.ToggleLeft(Loc.T("Also show advice for Android"), _androidAdvice);
            if (android != _androidAdvice) { _androidAdvice = android; EditorPrefs.SetBool(PrefAndroid, android); Reapply(); }
            bool swaps = EditorGUILayout.ToggleLeft(Loc.T("Count textures that only an animation swaps in"), _includeSwaps);
            if (swaps != _includeSwaps) { _includeSwaps = swaps; EditorPrefs.SetBool(PrefSwaps, swaps); Reapply(); KeepBaseline(); }
            GUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_report == null || _root == null || Baseline() == null))
                    if (GUILayout.Button(Loc.T("Reset the Since line"), EditorStyles.miniButton))
                        _baselines[_root.GetInstanceID()] = PerfSnapshot.Of(_report, _includeSwaps);
                if (GUILayout.Button(Loc.T("Copy summary"), EditorStyles.miniButton) && _report != null) EditorGUIUtility.systemCopyBuffer = SummaryText();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(Loc.T("Expand all"), EditorStyles.miniButton)) SetAllCards(true);
                if (GUILayout.Button(Loc.T("Collapse all"), EditorStyles.miniButton)) SetAllCards(false);
            }
        }

        void SetAllCards(bool open)
        {
            _cardRank = _cardFix = _cardDetails = _cardDeep = open;
            Repaint();
        }

        // What moved since the starting point of this avatar, as one line. Reset is in the measure settings.
        void DrawSince()
        {
            var b = Baseline();
            if (b == null) return;
            var changes = SinceChanges(b);
            if (changes.Count == 0) return;
            StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.F("Since {0}: {1}", b.when.ToString("HH:mm"), string.Join(", ", changes.GetRange(0, Math.Min(3, changes.Count)))),
                null, null, string.Join("\n", changes));
        }

        static string Verdict(PerfRank rank, bool mobile) =>
            mobile ? (
                rank <= PerfRank.Good ? Loc.T("Fine. Most Quest and phone users will see your avatar.") :
                rank == PerfRank.Medium ? Loc.T("Okay, but some Quest and phone users may hide it in crowded worlds.") :
                rank == PerfRank.Poor ? Loc.T("Poor is hidden by default on Android, so most Quest and phone users see your fallback avatar. Worth improving.") :
                Loc.T("Very Poor is hidden by default on Android, so Quest and phone users see your fallback avatar instead."))
            : rank <= PerfRank.Good ? Loc.T("Fine. Most people will see your avatar.") :
            rank == PerfRank.Medium ? Loc.T("Okay, but some people may hide it in crowded worlds.") :
            rank == PerfRank.Poor ? Loc.T("Many people will hide it. Worth improving.") :
            Loc.T("Many people will not see it, and it can slow down their game.");

        // ---- What to fix first ----

        const int FixesShown = 2;
        const float FixButtonW = 110f;

        void DrawFixCard()
        {
            // Cards at or under the goal are only good to know, so the simple view leaves them out.
            var all = _report.advice;
            var fix = StudioMode.Simple ? all.FindAll(a => a.severity > 0) : all;
            int needing = all.FindAll(a => a.severity > 0).Count;
            PerfCard(ref _cardFix, Loc.T("What to fix first"), needing == 0 ? Loc.T("Nothing to fix") : needing.ToString(), "perf-fix");
            if (_cardFix)
            {
                if (fix.Count == 0) StudioGUI.HintLine(Loc.F("Nothing blocks your goal of {0}.", PerfLimits.RankName(PerfLimits.Goal)));
                int shown = _adviceAll ? fix.Count : Math.Min(FixesShown, fix.Count);
                string toolShown = null;
                int group = -1;
                for (int i = 0; i < shown; i++)
                {
                    var item = fix[i];
                    // In More options the opened list is grouped by how urgent it is.
                    if (StudioMode.Advanced && _adviceAll && item.severity != group)
                    {
                        group = item.severity;
                        StudioGUI.SubHead(StudioGUI.PriorityLabel(item.Priority));
                    }
                    DrawFix(item, i, ref toolShown);
                }
                StudioGUI.ShowMore(ref _adviceAll, fix.Count - FixesShown, Loc.T("fixes"));
            }
            StudioGUI.EndCard();
        }

        // The numbers the card is about, so its header says everything and needs no body to be understood.
        static string FixHeader(PerfAdviceItem item)
        {
            if (item.metric < 0) return item.title;
            var m = (PerfMetric)item.metric;
            string name = item.afterQuestTools ? Loc.F("{0} on Android after VRCQuestTools", PerfLimits.Name(m))
                : item.mobile ? Loc.F("{0} on Android", PerfLimits.Name(m)) : PerfLimits.Name(m);
            string from = PerfLimits.Format(m, item.value), to = PerfLimits.Format(m, item.target);
            if (item.uploadCap > 0)
                return Loc.F("{0}: {1} → about {2} at upload ({3} cap {4})", name, from, PerfLimits.Format(m, item.atUpload), CommunityTools.NameOf(CommunityTools.Aao), item.uploadCap);
            if (PerfLimits.IsFlag(m) || m == PerfMetric.BoundsSize || item.value <= item.target) return Loc.F("{0}: {1} → {2}", name, from, to);
            return Loc.F("{0}: {1} → {2} (cut {3})", name, from, to, PerfLimits.Format(m, item.value - item.target));
        }

        bool FixOpen(string key, int index)
        {
            if (_fixOpenState != null && _fixOpenState.TryGetValue(key, out bool open)) return open;
            return false;
        }

        void DrawFix(PerfAdviceItem item, int index, ref string toolShown)
        {
            string key = item.metric >= 0 ? "m" + item.metric + (item.mobile ? "a" : "p") : item.title;
            bool open = FixOpen(key, index);
            var rep = _report;
            var m = item.metric >= 0 ? (PerfMetric)item.metric : PerfMetric.Triangles;
            int selectable = item.metric >= 0 ? rep.ComponentsOf(m).Count : 0;
            bool isTextures = item.metric == (int)PerfMetric.TextureMemory;
            string toolId = item.tools != null && item.tools.Length > 0 ? item.tools[0] : null;

            // One tool button on the first card that needs one; later cards keep it in their menu.
            string primaryLabel = null, primaryTip = null;
            Action primary = null;
            bool primaryIsTool = false, primaryIsSelect = false, primaryIsShow = false, primaryIsModels = false;
            // Add goes on the first card it fits, even when an earlier card already shows a tool button.
            // The renderer scan only runs when no earlier button would win, so a repaint stays cheap.
            Renderer[] found = null;
            var act = PerfAdvice.MainAction(item, item == PerfAdvice.AddCard(rep, StudioMode.Advanced), toolShown == null, selectable > 0);
            if ((act == PerfCardAction.SelectModels || act == PerfCardAction.Link || act == PerfCardAction.None) && item.metric >= 0 && selectable == 0 && !isTextures)
            {
                found = rep.RenderersFor(m);
                if (found != null && found.Length > 0) act = PerfCardAction.Select;
            }
            switch (act)
            {
                case PerfCardAction.AddOptimiser:
                    primaryLabel = Loc.T("Add");
                    primaryTip = Loc.F("Adds {0} to the avatar root, after you confirm. It does this work when you upload; the component itself is not uploaded.", CommunityTools.NameOf(item.setupTool));
                    primary = AddOptimiser;
                    toolShown ??= item.setupTool;
                    break;
                case PerfCardAction.OpenTool:
                {
                    var c = ToolContent(toolId);
                    bool ready = ToolInstalled(toolId);
                    // The tool's name is too long for the button; it goes in the tooltip and the menu.
                    primaryLabel = !ready ? Loc.T("Get") : item.toolLabel ?? Loc.T("Open");
                    primaryTip = ready && item.toolTip != null ? item.toolTip : c.text + "\n" + c.tooltip;
                    string id = toolId;
                    primary = () => RunTool(id);
                    primaryIsTool = true;
                    toolShown ??= toolId;
                    break;
                }
                case PerfCardAction.ShowTextures:
                    primaryLabel = Loc.T("Show"); primaryTip = Loc.T("Opens the texture list in Details.");
                    primary = ShowTextures;
                    primaryIsShow = true;
                    break;
                case PerfCardAction.Select:
                    primaryLabel = Loc.F("Select ({0})", selectable > 0 ? selectable : found.Length); primaryTip = Loc.T("Selects these in the Hierarchy so you can find them. Nothing is changed.");
                    // Mesh counts keep no component list, so the renderers under the avatar are the thing to find.
                    if (selectable > 0) primary = () => rep.SelectComponents(m);
                    else primary = () => Selection.objects = Array.ConvertAll(found, r => (UnityEngine.Object)r.gameObject);
                    primaryIsSelect = true;
                    break;
                case PerfCardAction.SelectModels:
                    primaryLabel = Loc.T("Select model files"); primaryTip = Loc.T("Selects the model files in the Project window. Nothing is changed.");
                    primary = () => PerfAdvice.SelectModelFiles(rep);
                    primaryIsModels = true;
                    break;
                case PerfCardAction.Link:
                {
                    primaryLabel = item.linkLabel;
                    var li = item;
                    primary = () => _host?.Navigate(li.linkModule, li.linkPage, li.linkFocus);
                    break;
                }
            }

            // The explanation lives in the tooltip, so an opened card shows only what it has to show.
            string tip = string.IsNullOrEmpty(item.detail) ? item.title : item.title + "\n" + item.detail;
            if (toolId != null && !primaryIsTool && toolShown == toolId)
                tip += "\n" + Loc.F("Also fixed by {0}", CommunityTools.NameOf(toolId));

            var row = GUILayoutUtility.GetRect(0, 22, GUILayout.ExpandWidth(true));
            float right = row.xMax;
            var menuRect = new Rect(right - 24f, row.y, 24f, row.height);
            right = menuRect.x - 2f;
            // The action column stays at every width; a narrow row shortens its text instead of dropping the button.
            bool inline = primary != null;
            if (inline)
            {
                float w = Mathf.Min(row.width * 0.42f, FixButtonW, Mathf.Max(44f, Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(primaryLabel)).x) + 12f));
                var br = new Rect(right - w, row.y + 2f, w, row.height - 4f);
                if (GUI.Button(br, new GUIContent(primaryLabel, primaryTip), EditorStyles.miniButton))
                {
                    primary();
                    GUIUtility.ExitGUI();
                }
                right = br.x - 4f;
            }
            // Rows without an action keep the same right edge, so the arrows and menus line up.
            else
                right -= Mathf.Min(row.width * 0.42f, FixButtonW) + 4f;
            var foldRect = new Rect(row.x, row.y, Mathf.Max(0f, right - row.x), row.height);
            // The header's text area is the row minus the chip and padding; shorten to it with an ellipsis, the full text goes in the tooltip.
            string header = FixHeader(item), shown = StudioGUI.Fit(header, EditorStyles.boldLabel, Mathf.Max(0f, foldRect.width - 31f));
            if (shown != header) tip = header + "\n" + tip;
            bool next = StudioGUI.Foldout(foldRect, open, new GUIContent(shown, tip));
            if (next != open) (_fixOpenState ??= new Dictionary<string, bool>())[key] = next;

            bool hasMenu = false;
            var local = item;
            string primaryText = primaryLabel;
            Action<GenericMenu> fill = menu =>
            {
                if (primary != null && (!inline || primaryIsTool)) menu.AddItem(primaryIsTool ? ToolContent(toolId) : new GUIContent(primaryText), false, () => primary());
                if (selectable > 0 && !primaryIsSelect)
                    menu.AddItem(new GUIContent(Loc.F("Select ({0})", selectable), Loc.T("Selects these in the Hierarchy so you can find them. Nothing is changed.")), false, () => rep.SelectComponents(m));
                if (isTextures && !primaryIsShow)
                    menu.AddItem(new GUIContent(Loc.T("Show the texture list")), false, ShowTextures);
                if (local.selectModels && !primaryIsModels)
                    menu.AddItem(new GUIContent(Loc.T("Select model files")), false, () => PerfAdvice.SelectModelFiles(rep));
                if (ExtraTools(local, toolId, primaryIsTool))
                {
                    foreach (var tid in local.tools)
                    {
                        if (primaryIsTool && tid == toolId) continue;
                        var content = ToolContent(tid);
                        string id = tid;
                        menu.AddItem(content, false, () => RunTool(id));
                    }
                    menu.AddSeparator("");
                    menu.AddItem(new GUIContent(Loc.T("How do I add a tool?")), false, () => _host?.Navigate(AvistryContext.Modules, "tools"));
                }
            };
            hasMenu = (primary != null && (!inline || primaryIsTool)) || (selectable > 0 && !primaryIsSelect) || (isTextures && !primaryIsShow) || (item.selectModels && !primaryIsModels) || ExtraTools(item, toolId, primaryIsTool);
            StudioGUI.OverflowButton(menuRect, hasMenu ? fill : null);

            if (!next)
                return;
            GUILayout.BeginHorizontal();
            GUILayout.Space(16);
            GUILayout.BeginVertical();
            if (!string.IsNullOrEmpty(item.detail) && item.metric < 0) GUILayout.Label(item.detail, StudioGUI.Hint);
            if (item.questShaders) DrawQuestShaders();
            if (item.metric == (int)PerfMetric.Triangles && !item.mobile) DrawPartRows(3, ref _trianglesAll);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        // Tools beyond the one on the card header: they go in the menu, with the way to add one.
        static bool ExtraTools(PerfAdviceItem item, string toolId, bool primaryIsTool) =>
            item.tools != null && item.tools.Length > (primaryIsTool ? 1 : 0);

        void ShowTextures()
        {
            _cardDetails = true;
            _scrollToTextures = true;
            _textureY = -1f;
            Repaint();
        }

        // Materials grouped by shader; each name selects the material in the Project window.
        void DrawQuestShaders()
        {
            foreach (var g in _report.android.shaderGroups)
            {
                GUILayout.Label(Loc.F("{0} ({1})", g.shader, g.materials.Count), EditorStyles.miniBoldLabel);
                int shown = 0;
                foreach (var m in g.materials)
                {
                    if (m == null) continue;
                    if (shown++ >= 6) { GUILayout.Label(Loc.F("+{0} more", g.materials.Count - 6), StudioGUI.Hint); break; }
                    StudioGUI.ObjectName(m.name, m, EditorStyles.miniLabel);
                }
            }
        }

        static bool ToolInstalled(string id) => CommunityTools.IsReady(id);

        // Open for a tool that is here, Get for one that is not.
        static GUIContent ToolContent(string id)
        {
            var tool = CommunityTools.Find(id);
            string name = tool != null ? tool.Name : id;
            if (tool != null && tool.Ready)
                return new GUIContent(Loc.F("Open {0}", name), CommunityTools.MenuOf(id) != null ? Loc.T("Opens the tool's own window; Avistry changes nothing") : Loc.T("Installed in this project. Opens its page."));
            if (CommunityTools.Problem(tool) is { } problem)
                return new GUIContent(Loc.F("Fix {0}", name), problem + " " + Loc.T("Opens its page."));
            return new GUIContent(Loc.F("Get {0}", name), Loc.T("Opens the download page in your browser. Avistry never installs anything for you."));
        }

        void RunTool(string id)
        {
            if (CommunityTools.IsReady(id) && CommunityTools.MenuOf(id) != null)
            {
                CommunityTools.OpenLater(id, _root, ok =>
                {
                    if (!ok) _host?.NavShell?.Toast(Loc.F("{0} is installed, but its menu has a different name in your version. Look under Tools or Thry in the menu bar.", CommunityTools.NameOf(id)), MessageType.Warning);
                });
                return;
            }
            string page = CommunityTools.PageOf(id);
            if (page != null) Application.OpenURL(page);
        }

        void AddOptimiser()
        {
            var c = PerfAdvice.AddOptimiser(_root, out string code, out string message);
            AfterSetup(c, code, message);
        }

        void CapAtUpload(GameObject root, int cap)
        {
            var c = PerfAdvice.CapTexturesAtUpload(root, cap, out string code, out string message);
            AfterSetup(c, code, message);
        }

        // Counts again at once, so the card shows what the tool now handles.
        void AfterSetup(Component added, string code, string message)
        {
            if (code == PerfAdvice.Cancelled) return;
            if (!string.IsNullOrEmpty(message)) _host?.NavShell?.Toast(message, added != null ? MessageType.Info : MessageType.Warning);
            RefreshNow();
        }
    }
}

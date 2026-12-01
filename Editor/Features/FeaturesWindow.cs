using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class FeaturesWindow : AvistryShellWindow
    {
        protected override string HomeModule => AvistryContext.Features;
        protected override Vector2 MinSize => new Vector2(480, 420);

        [MenuItem("Tools/Avistry/Animations & Toggles", false, 20)]
        static void OpenFromMenu() => Open(null, null);

        // Opens the module on this avatar and, when given, scrolls to and expands that feature. Both may be null.
        internal static void Open(Component descriptor, string featureId) =>
            OpenModule(AvistryContext.Features, typeof(FeaturesWindow))?.ShowFeatures(descriptor, featureId);
    }

    // The Animations & Toggles module (plan 5). The graph comes from FeatureScanner; this file holds state, the
    // header and the tabs. Lists live in the partials. Nothing here scans inside OnGUI: a stale graph is rebuilt
    // once through delayCall.
    [Serializable]
    internal sealed partial class FeaturesView : IModuleView, IAvatarChipExtras
    {
        enum Tab { Overview, Menu, Materials, Checks, Create }


        [SerializeField] Component _descriptor;
        [SerializeField] bool _pinned;
        bool _advanced => StudioMode.Advanced;
        [SerializeField] int _tab;
        [NonSerialized] int _filter;
        [NonSerialized] string _search = "";
        [SerializeField] Vector2 _scroll;

        [NonSerialized] FeatureGraph _graph;
        [NonSerialized] int _scannedVersion = -1;
        [NonSerialized] bool _scanQueued, _descriptorsDirty = true;
        [NonSerialized] List<Component> _descriptors = new List<Component>();
        [NonSerialized] FeatureActions.Result _result;
        [NonSerialized] List<FeatureCopies.CopyInfo> _copies = new List<FeatureCopies.CopyInfo>();
        [NonSerialized] string _focusId;
        // The finding a link from another module points at: highlighted while Checks stays open, scrolled to once.
        [NonSerialized] string _checkFocus;
        // Which row with that code: Before you upload lists one row per finding and several share a code.
        [NonSerialized] int _checkIndex;
        [NonSerialized] bool _checkScroll;
        // The switch the last jump went to; kept after the scroll so history can record and return to it.
        [NonSerialized] string _navFocus;
        [NonSerialized] UnityEngine.Object _paramsAsset;
        [NonSerialized] IModuleHost _host;

        static GUIStyle s_title, s_body, s_bold, s_chip, s_row, s_box;

        // Set by "Make a switch for this" in the Hierarchy menu; Show opens the Create tab with these parts added.
        static GameObject[] s_createParts;

        internal static void RequestCreate(GameObject[] parts) => s_createParts = parts;

        // "Make a switch" after Save as colour version: the Create tab opens with one swap per material slot.
        internal static void RequestColourSwitch(Component descriptor, List<(Renderer renderer, int slot, Material off, Material on)> pairs)
        {
            if (descriptor == null || pairs == null || pairs.Count == 0) return;
            ToggleCreatorGUI.RequestColourSwitch(descriptor, pairs);
            AvistryContext.SetCurrentAvatar(descriptor.transform);
            // A pinned view ignores the shared avatar, so point it here or the request would be dropped.
            foreach (var v in s_open) if (v._pinned && v._descriptor != descriptor) v.Show(descriptor, null);
        }

        // Shows this avatar and, when given, scrolls to and expands that feature. Both may be null.
        internal void Show(Component descriptor, string featureId)
        {
            EnsureCollections();
            if (descriptor != null) { _descriptor = descriptor; _pinned = true; }
            else PickSelection();
            if (s_createParts != null)
            {
                var parts = s_createParts;
                s_createParts = null;
                if (_descriptor != null) { _tab = (int)Tab.Create; _result = null; ToggleCreatorGUI.StartWithParts(_descriptor, parts); }
            }
            if (!string.IsNullOrEmpty(featureId)) { _tab = (int)Tab.Overview; _search = ""; _filter = 0; _focusId = featureId; _navFocus = featureId; _expanded.Add(featureId); }
            Rescan();
            var target = string.IsNullOrEmpty(featureId) || _graph == null ? null : _graph.features.FirstOrDefault(x => x.id == featureId);
            if (target != null) JumpToFeature(target);
        }

        // Unity may skip field initialisers when it restores this view, so missing collections are made here.
        void EnsureCollections()
        {
            _descriptors ??= new List<Component>();
            _copies ??= new List<FeatureCopies.CopyInfo>();
            _search ??= "";
            _query ??= "";
            _groups ??= new List<Group>();
            _expanded ??= new HashSet<string>();
            _openGroups ??= new HashSet<string>();
            _hay ??= new Dictionary<Feature, string>();
            _unused ??= new HashSet<Feature>();
            _mats ??= new List<MatView>();
            _matOpen ??= new HashSet<Material>();
            _editParts ??= new Dictionary<Material, Renderer>();
            _picked ??= new HashSet<string>();
            _techOpen ??= new HashSet<string>();
            _swapsOpen ??= new HashSet<Material>();
            _workingOpen ??= new HashSet<Material>();
            _broken ??= new HashSet<Feature>();
            _findingOf ??= new Dictionary<Feature, Finding>();
            _shown ??= new List<ShownGroup>();
            _order ??= new List<Feature>();
        }

        // Recording and previews are global, so only the last open view may stop them.
        static int s_activeViews;
        [NonSerialized] bool _active;
        static readonly List<FeaturesView> s_open = new List<FeaturesView>();

        // Test hook: tells every open view that the Hierarchy selection changed (Unity sends the real event later).
        internal static void AutoSelectionChanged() { foreach (var v in s_open.ToArray()) v.OnSelection(); }

        public void Activate(IModuleHost host)
        {
            if (!_active) { _active = true; s_activeViews++; }
            if (!s_open.Contains(this)) s_open.Add(this);
            _host = host;
            EnsureCollections();
            _descriptorsDirty = true;
            Selection.selectionChanged += OnSelection;
            EditorApplication.hierarchyChanged += OnHierarchy;
            Undo.undoRedoPerformed += OnUndo;
            ModuleRegistry.Changed += Repaint;
            AvistryContext.AvatarChanged += OnSharedAvatar;
            OnSharedAvatar();
            Learn.Did("features.opened");
        }

        public void Deactivate()
        {
            if (_active) { _active = false; s_activeViews--; }
            s_open.Remove(this);
            if (s_activeViews <= 0)
            {
                s_activeViews = 0;
                ToggleCreatorGUI.StopAll();
                ToggleRecorder.Cancel();
            }
            Selection.selectionChanged -= OnSelection;
            EditorApplication.hierarchyChanged -= OnHierarchy;
            Undo.undoRedoPerformed -= OnUndo;
            ModuleRegistry.Changed -= Repaint;
            AvistryContext.AvatarChanged -= OnSharedAvatar;
        }

        void Repaint() => _host?.Repaint();

        bool Alive => _host != null && _host.Alive;

        public string Page => ((Tab)_tab).ToString();

        public string Focus => _tab == (int)Tab.Overview ? _navFocus : _tab == (int)Tab.Checks && _checkFocus != null ? "check:" + _checkFocus + (_checkIndex > 0 ? "#" + _checkIndex : "") : null;

        public void Apply(string page, string focus)
        {
            EnsureCollections();
            if (!string.IsNullOrEmpty(page) && Enum.TryParse(page, out Tab t))
            {
                // Simple has no Materials tab; land where the view will really be so history stays true.
                if (StudioMode.Simple && t == Tab.Materials) t = Tab.Overview;
                if ((int)t != _tab) { ToggleCreatorGUI.StopAll(); _result = null; }
                _tab = (int)t;
                _navFocus = null;
                _checkFocus = null;
                _checkIndex = 0;
            }
            if (string.IsNullOrEmpty(focus)) return;
            // Other modules send these through Navigate: one finding by its code, or the list of what uses menu memory.
            if (focus == "slots") { _tab = (int)Tab.Checks; _slotsOpen = true; _navFocus = null; return; }
            if (focus.StartsWith("check:", StringComparison.Ordinal))
            {
                string code = focus.Substring(6);
                _checkIndex = 0;
                int hash = code.IndexOf('#');
                if (hash >= 0) { int.TryParse(code.Substring(hash + 1), out _checkIndex); code = code.Substring(0, hash); }
                if (code.StartsWith("features.", StringComparison.Ordinal)) code = code.Substring(9);
                _tab = (int)Tab.Checks; _navFocus = null; _checkFocus = code.Length > 0 ? code : null; _checkScroll = _checkFocus != null;
                return;
            }
            var f = _graph?.features.FirstOrDefault(x => x.id == focus);
            if (f != null) JumpToFeature(f);
            else { _tab = (int)Tab.Overview; _focusId = focus; _navFocus = focus; _expanded.Add(focus); }
        }

        // Follows the avatar picked in the avatar chip or another module. Follow selection only decides whether a
        // Hierarchy click changes the avatar (see OnSelection).
        void OnSharedAvatar()
        {
            var root = AvistryContext.CurrentAvatar;
            var type = Vrc.DescriptorType;
            if (root == null || type == null) return;
            var d = root.GetComponent(type);
            if (d == null || d == _descriptor) return;
            _descriptor = d;
            _graph = null;
            QueueScan();
            Repaint();
        }

        void OnHierarchy() { _descriptorsDirty = true; Repaint(); }

        void OnUndo() { ToggleCreatorGUI.StopAll(); if (_result != null) _result.undoName = ""; ToggleCreatorGUI.ForgetUndo(); FeatureScanner.Invalidate(); Repaint(); }

        void OnSelection()
        {
            if (_pinned) return;
            PickSelection();
            Repaint();
        }

        void PickSelection()
        {
            var go = Selection.activeGameObject;
            var type = Vrc.DescriptorType;
            if (go == null || type == null || EditorUtility.IsPersistent(go)) return;
            var d = go.GetComponentInParent(type);
            if (d == null) return;
            _descriptor = d;
            // The avatar picked here is the one the other modules show too (a pinned view stays on its own).
            if (!_pinned) AvistryContext.SetCurrentAvatar(d.transform);
        }

        // ---- scanning -----------------------------------------------------------------------------------------

        void Rescan()
        {
            _scanQueued = false;
            if (_host != null && !_host.Alive) return;
            if (_pickedFor != _descriptor) { _picked?.Clear(); _settingsId = null; _pickedFor = _descriptor; }
            if (_descriptor == null) { _graph = null; BuildView(); Repaint(); return; }
            _graph = FeatureScanner.Get(_descriptor);
            _scannedVersion = FeatureScanner.Version;
            _copies = _graph != null && _graph.record != null ? FeatureCopies.ListCopies(_descriptor) : new List<FeatureCopies.CopyInfo>();
            _paramsAsset = Vrc.GetParameters(_descriptor);
            BuildView();
            Repaint();
        }

        internal Component Descriptor => _descriptor;

        internal void ShowFeature(Feature f) => JumpToFeature(f);

        // One place for "go to this switch in the Overview", used by Open, the Menu tab and the Checks tab.
        void JumpToFeature(Feature f)
        {
            _tab = (int)Tab.Overview; _search = ""; _filter = 0; _focusId = f.id; _navFocus = f.id; _expanded.Add(f.id);
            foreach (var g in _groups) if (g.items.Contains(f)) _openGroups.Add(g.name);
        }

        void ForceRescan() { FeatureScanner.Invalidate(); Rescan(); }

        void QueueScan()
        {
            if (_scanQueued) return;
            _scanQueued = true;
            EditorApplication.delayCall += Rescan;
        }

        // ---- avatar chip menu ---------------------------------------------------------------------------------

        // The avatar chip in the shell bar owns the avatar choice; this page adds what only it knows about.
        public void AddAvatarItems(GenericMenu menu)
        {
            menu.AddItem(new GUIContent(Loc.T("Follow selection")), !_pinned, () => { _pinned = !_pinned; Repaint(); });
            bool inUse = _copies != null && _copies.Any(c => c.inUse);
            string copies = Loc.T("Avistry copies") + "/";
            StudioGUI.AddItem(menu, copies + Loc.T("Go back to my original files"), inUse, Loc.T("This avatar does not use Avistry copies."), () => Run(UseOriginals));
            StudioGUI.AddItem(menu, copies + Loc.T("Show files"), _copies != null && _copies.Count > 0, Loc.T("Avistry has not made any files for this avatar."), ShowCopyFiles);
        }

        // Selects the files in the Project window. Nothing is deleted.
        void ShowCopyFiles()
        {
            var objs = _copies.Select(c => AssetDatabase.LoadMainAssetAtPath(c.copyPath)).Where(o => o != null).ToArray();
            if (objs.Length == 0) return;
            Selection.objects = objs;
            EditorGUIUtility.PingObject(objs[0]);
            Notify(Loc.T("These are the files Avistry made. It never deletes them."), MessageType.Info);
        }

        // ---- styles -------------------------------------------------------------------------------------------

        static GUIStyle s_oneLine;

        static void EnsureStyles()
        {
            if (s_bold != null) return;
            s_title = new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, wordWrap = true };
            s_body = new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 12 };
            s_bold = new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
            s_chip = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip };
            s_row = new GUIStyle { padding = new RectOffset(6, 6, 4, 4) };
            s_box = new GUIStyle { padding = new RectOffset(10, 10, 6, 6), margin = new RectOffset(0, 0, 4, 4) };
            s_oneLine = new GUIStyle(EditorStyles.miniLabel) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
        }

        // ---- the one transient message ------------------------------------------------------------------------

        // Results, errors and Undo all go to the shell's toast, so no page keeps its own message row.
        internal void Notify(string text, MessageType type = MessageType.Info, string actionLabel = null, Action action = null, Action undo = null)
        {
            if (string.IsNullOrEmpty(text)) return;
            _host?.NavShell?.Toast(text.Replace('\n', ' '), type, actionLabel, action, undo);
        }

        // Keeps the Undo group the action made: Undo from the toast checks it is still the newest step.
        void ShowResult(FeatureActions.Result r)
        {
            string text = r.message;
            if (r.notes.Count + r.problems.Count > 0) text += " " + string.Join(" ", r.notes.Concat(r.problems));
            var type = !r.ok ? MessageType.Error : r.problems.Count > 0 ? MessageType.Warning : MessageType.Info;
            bool canUndo = r.ok && r.undoable && r.undoName.Length > 0;
            string name = r.undoName;
            Notify(text.Trim(), type, null, null, canUndo ? (Action)(() => UndoFromToast(name)) : null);
        }

        // The toast calls this from inside its own GUI event, so the undo itself runs after it.
        void UndoFromToast(string undoName)
        {
            EditorApplication.delayCall += () => { if (Alive) RunToastUndo(undoName); };
        }

        bool RunToastUndo(string undoName)
        {
            if (!UndoMark.IsNewest(undoName))
            {
                Notify(Loc.T("Something else changed since. Use Edit > Undo to step back."));
                return false;
            }
            ToggleCreatorGUI.StopAll();
            Undo.PerformUndo();
            FeatureScanner.Invalidate();
            _result = null;
            Rescan();
            return true;
        }

        // Test hook: what the toast's Undo does for the last result, without the delayCall and the host check.
        internal bool AutoToastUndo() => _result != null && _result.undoable && RunToastUndo(_result.undoName);

        [NonSerialized] bool _canUndoResult;

        // Undo is offered only while the action's own step is still the newest one; a Hierarchy click or any other
        // edit since then would make Unity undo that instead. Decided on Layout so both passes draw the same controls.
        bool CanUndoResult()
        {
            if (_result == null || !_result.ok || !_result.undoable || _result.undoName.Length == 0) return false;
            return UndoMark.IsNewest(_result.undoName);
        }

        internal bool AutoResultUndoOffered() { _canUndoResult = CanUndoResult(); return _canUndoResult; }

        internal void AutoUndoResult()
        {
            Undo.PerformUndo();
            FeatureScanner.Invalidate();
            _result = null;
        }

        // ---- GUI ----------------------------------------------------------------------------------------------

        public void OnGUI(Rect area)
        {
            EnsureStyles();
            if (_descriptorsDirty && Event.current.type == EventType.Layout)
            {
                _descriptorsDirty = false;
                _descriptors = Vrc.FindDescriptors();
                if (_descriptor == null && _descriptors.Count > 0)
                {
                    _descriptor = _descriptors[0];
                    QueueScan();
                    var shared = _descriptor.transform;
                    if (!_pinned && _descriptors.Count == 1) EditorApplication.delayCall += () => AvistryContext.SetCurrentAvatar(shared);
                }
            }
            if (Event.current.type == EventType.Layout)
            {
                StopTryOnOtherAvatar();
            }
            if (_descriptor != null && (_graph == null || _graph.descriptor != _descriptor || _scannedVersion != FeatureScanner.Version)) QueueScan();

            GUILayout.Space(2);
            if (!ModuleRegistry.IsEnabled(AvistryContext.Features))
            {
                if (StudioGUI.EmptyState(Loc.T("Animations & Toggles is switched off"), Loc.T("You turned this module off in Modules. Switch it on to see and change your avatar's switches."), Loc.T("Switch it on")))
                    ModuleRegistry.SetEnabled(AvistryContext.Features, true);
                return;
            }
            if (!Vrc.Available)
            {
                StudioGUI.EmptyState(Loc.T("The VRChat Avatars SDK was not found"), Loc.T("Add it with the VRChat Creator Companion, then open this window again."));
                return;
            }
            if (_descriptor == null)
            {
                if (StudioGUI.EmptyState(Loc.T("No avatar found"), Loc.T("Open a scene that has your avatar, or select it in the Hierarchy."), Loc.T("Look again"))) _descriptorsDirty = true;
                return;
            }
            if (_graph == null)
            {
                StudioGUI.LoadingState(Loc.T("Reading your avatar..."), Repaint);
                if (Event.current.type == EventType.Repaint) Repaint(); // the scan is queued; show its result as soon as it lands
                return;
            }
            DrawTabs();
        }

        [NonSerialized] StudioGUI.TabDef[] _tabDefs;
        [NonSerialized] bool _barShown;

        bool MaterialsTabShown => _advanced && _hasMatChanges;

        // Built on Layout and reused by the other events, so the tab strip never changes between the two passes.
        StudioGUI.TabDef[] BuildTabDefs()
        {
            var defs = new List<StudioGUI.TabDef>
            {
                new StudioGUI.TabDef { id = (int)Tab.Overview, controlId = "features.tabOverview", label = Loc.T("Overview"), tooltip = Loc.T("Every switch and slider in your menu"), enabled = true },
                new StudioGUI.TabDef { id = (int)Tab.Menu, controlId = "features.tabMenu", label = Loc.T("Menu"), tooltip = Loc.T("Your menu as players see it in VRChat"), enabled = true },
            };
            if (MaterialsTabShown)
                defs.Add(new StudioGUI.TabDef { id = (int)Tab.Materials, controlId = "features.tabMaterials", label = Loc.T("Materials"), tooltip = Loc.T("Switches that work by changing a material"), enabled = true });
            defs.Add(new StudioGUI.TabDef
            {
                id = (int)Tab.Checks, controlId = "features.tabChecks", label = Loc.T("Checks"), tooltip = Loc.T("What is wrong with your switches, menu or materials"), enabled = true,
                badge = _problemCount > 0 ? StudioGUI.TabBadge.Count : StudioGUI.TabBadge.None, count = _problemCount, badgeTint = _hasProblem ? StudioGUI.Danger : StudioGUI.Accent
            });
            defs.Add(new StudioGUI.TabDef { id = (int)Tab.Create, controlId = "features.tabCreate", label = Loc.T("Create"), tooltip = Loc.T("Make a new switch or slider"), enabled = true });
            return defs.ToArray();
        }

        void DrawTabs()
        {
            if (Event.current.type == EventType.Layout || _tabDefs == null)
            {
                if (StudioMode.Simple) _filter = _filter == 0 || _filter == 1 || _filter == 5 ? _filter : 0; // a filter that cannot be chosen must not hide rows
                if (_tab == (int)Tab.Materials && !MaterialsTabShown) _tab = (int)Tab.Overview;
                _tabDefs = BuildTabDefs();
                _barShown = _tab == (int)Tab.Overview && PickedFeatures().Count > 0;
            }
            var strip = GUILayoutUtility.GetRect(0, 24f, GUILayout.ExpandWidth(true));
            int picked = StudioGUI.TabStrip(strip, _tabDefs, _tab, true);
            if (picked != _tab) { ToggleCreatorGUI.StopAll(); _result = null; _navFocus = null; _checkFocus = null; _scroll = Vector2.zero; }
            _tab = picked;

            StudioGUI.BeginPage(ref _scroll);
            DrawBanners();
            switch ((Tab)_tab)
            {
                case Tab.Overview: DrawOverview(); break;
                case Tab.Menu: DrawMenuTab(); break;
                case Tab.Materials: DrawMaterialsTab(); break;
                case Tab.Checks: DrawChecksTab(); break;
                case Tab.Create: ToggleCreatorGUI.Draw(_descriptor, ForceRescan, this); break;
            }
            GUILayout.Space(8);
            StudioGUI.EndPage();
            if ((Tab)_tab == Tab.Overview && _barShown) DrawBulkBar();
        }

        // At most two one-line notes above the first block, and only while they apply.
        void DrawBanners()
        {
            if (_graph.failed) StudioGUI.Banner(StudioGUI.BannerKind.Problem, Loc.T("Your avatar's switches could not be read. Check the Console for details."));
            if (_copies.Any(c => c.inUse))
                StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Using Avistry copies of your files. Your originals are unchanged."), null, null,
                    Loc.T("Go back to the originals from the avatar menu at the top of this window."));
        }

        void UseOriginals()
        {
            if (!StudioDialog.Ask(Loc.T("Use the original files again?"),
                    Loc.T("Your avatar goes back to the menu, saved-value and animator files it had before Avistry. The copies stay in your project, and anything you hid shows up in the menu again."),
                    Loc.T("Use originals"), Loc.T("Cancel"))) return;
            int n = FeatureCopies.UseOriginals(_descriptor);
            Keep(new FeatureActions.Result { ok = true, undoable = n > 0, message = n > 0 ? Loc.F("Your avatar uses its original files again ({0} references changed).", n) : Loc.T("Nothing to change. Your avatar already uses its original files.") });
        }

        // Runs after the current GUI event, so dialogs and asset work never happen in the middle of layout.
        void Run(Action action)
        {
            EditorApplication.delayCall += () =>
            {
                if (!Alive) return;
                ToggleCreatorGUI.StopAll();
                action();
                FeatureScanner.Invalidate();
                Rescan();
            };
        }

        void RunAction(Func<FeatureGraph, FeatureActions.Result> action)
        {
            var g = _graph;
            Run(() =>
            {
                Keep(action(g));
            });
        }

        void Keep(FeatureActions.Result r)
        {
            if (r.cancelled) return;
            r.undoName = UndoMark.Now();
            _result = r;
            ShowResult(r);
        }

        // Test hooks: the window's own result handling, run now instead of after the event.
        internal static FeaturesView AutoViewOf(Component d) => s_open.FirstOrDefault(v => v._descriptor == d);

        internal void AutoRun(Func<FeatureGraph, FeatureActions.Result> action) => Keep(action(_graph));
    }
}

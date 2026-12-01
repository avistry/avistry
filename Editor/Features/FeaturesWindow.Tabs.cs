using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Menu, Materials and Checks tabs.
    internal sealed partial class FeaturesView
    {
        sealed class MatRow
        {
            internal string feature = "", property = "";
            internal Feature owner;
            internal HitState state;
        }

        sealed class SwapRow
        {
            internal Renderer renderer;
            internal string who = "";
            internal Material[] targets;
        }

        sealed class MatView
        {
            internal Material material;
            internal string family = "";
            internal bool locked, poiyomi;
            internal int unusedMarks;
            internal List<MatRow> rows = new List<MatRow>();
            internal List<SwapRow> swaps = new List<SwapRow>();
            internal bool NeedsFix => poiyomi && rows.Any(r => r.state != HitState.Works);
        }

        [NonSerialized] UnityEngine.Object _menuPage;
        // The menu row being renamed in place, and the shared-slot list under the slot check.
        [NonSerialized] string _renameKey;
        [NonSerialized] string _renameText = "";
        [NonSerialized] bool _renameFocus, _slotsOpen, _learnedChecks;
        // The menu row whose icon is being picked in place, and the picture chosen so far.
        [NonSerialized] string _iconKey;
        [NonSerialized] Texture2D _iconPick;
        [NonSerialized] List<MatView> _mats = new List<MatView>();
        [NonSerialized] HashSet<Material> _matOpen = new HashSet<Material>();
        // The first part on this avatar that uses each material, for Edit in Textures. Filled once per scan.
        [NonSerialized] Dictionary<Material, Renderer> _editParts = new Dictionary<Material, Renderer>();

        // Plain meaning under each finding, keyed by finding code. A switch keeps every Loc.T call a literal.
        static string MeaningFor(string code)
        {
            switch (code)
            {
                case "wd.mixed": return Loc.T("Mixed settings can make a part keep its last look after you turn a switch off. VRChat advises one setting for all layers.");
                case "poi.inactive": return Loc.T("Harmless unless a switch is meant to change these settings.");
                case "bits.over": return Loc.T("Your menu memory is full. Remove or hide a switch before adding more.");
                case "bits.near": return Loc.T("Your menu memory is almost full.");
                case "menu.full": return Loc.T("A menu page has more than 8 items; VRChat will not show the extra ones.");
                case "menu.empty": return Loc.T("This folder is empty in VRChat.");
                case "menu.cycle": return Loc.T("This folder points back to a page above it.");
                case "param.unused": return Loc.T("A saved value no switch uses. Safe to ignore.");
                case "menu.missing": return Loc.T("The menu item has no value to change, so it does nothing in VRChat.");
                case "menu.duplicate": return Loc.T("Two items with the same name are hard to tell apart in VRChat.");
                case "anim.missingpart": return Loc.T("The animation points at a part this avatar does not have, so it does nothing in VRChat. Point it at the right part.");
                case "anim.missingshape": return Loc.T("The part has no shape key with that name, so the animation changes nothing.");
                case "param.notincontroller": return Loc.T("The animations use a value the controller does not have, so VRChat skips it.");
                case "layer.weightzero": return Loc.T("VRChat never plays a layer that starts at weight 0 unless something turns it on.");
                case "state.empty": return Loc.T("Flipping this switch changes nothing because its states have no animation.");
                default: return null;
            }
        }


        // ---- Menu ---------------------------------------------------------------------------------------------

        void DrawMenuTab()
        {
            if (_graph.menus.Count == 0)
            {
                if (StudioGUI.EmptyState(Loc.T("No menu yet"), Loc.T("This avatar has no VRChat menu. Make your first switch in the Create tab."), Loc.T("Go to Create"))) _tab = (int)Tab.Create;
                return;
            }
            var page = _graph.menus.FirstOrDefault(p => !p.repeat && p.asset == _menuPage);
            if (page == null && _menuPage != null && _graph.record != null)
            {
                // The first edit on a page swaps it for an Avistry copy; stay on the page being edited.
                var e = _graph.record.FindByOriginal(FeatureCopies.GuidOf(_menuPage), AvistryFeatureRecord.Kind_Menu);
                var copy = e == null ? null : FeatureCopies.LoadGuid(e.copyGuid);
                page = _graph.menus.FirstOrDefault(p => !p.repeat && p.asset == copy);
                if (page != null) _menuPage = copy;
            }
            page = page ?? _graph.menus[0];
            var chain = new List<Vrc.MenuPage>();
            for (var p = page; p != null; p = p.parent) chain.Insert(0, p);
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < chain.Count; i++)
                {
                    var step = chain[i];
                    string name = i == 0 ? Loc.T("Main menu") : step.Name;
                    if (i == chain.Count - 1) StudioGUI.ObjectName(name, step.asset, s_bold, Loc.T("This is your menu as players see it in VRChat. Open goes into a folder."), GUILayout.ExpandWidth(false));
                    else
                    {
                        var asset = step.asset;
                        StudioGUI.Link(name, () => _menuPage = asset, null, null, GUILayout.ExpandWidth(false));
                        GUILayout.Label("›", GUILayout.ExpandWidth(false));
                    }
                }
                GUILayout.FlexibleSpace();
                GUILayout.Label(new GUIContent(Loc.F("{0} of 8 places used", page.controls.Count), Loc.T("VRChat shows at most 8 items on each page.")), s_chip, GUILayout.Width(120));
            }
            if (page.controls.Count == 0) StudioGUI.HintLine(Loc.T("This page is empty."));
            for (int i = 0; i < page.controls.Count; i++)
            {
                var c = page.controls[i];
                if (_renameKey == RowKey(c)) { DrawRenameField(c); continue; }
                if (_iconKey == RowKey(c)) { DrawIconField(c); continue; }
                DrawMenuRow(page, c);
            }
            if (page.controls.Count < Vrc.MaxControlsPerPage)
                StudioGUI.Link(Loc.T("Add a switch to this page..."), () => _tab = (int)Tab.Create, Loc.T("Go to Create and make a new switch."), EditorStyles.miniLabel);
        }

        void DrawMenuRow(Vrc.MenuPage page, Vrc.MenuControl c)
        {
            var f = c.type == Vrc.SubMenu ? null : _graph.FindByParam(c.PrimaryParam);
            bool folder = c.type == Vrc.SubMenu;
            string whyOpen = !folder ? null : c.subMenu == null ? Loc.T("This folder has no page, so it is empty in VRChat.") : c.cycle ? Loc.T("This folder points back to a page above it.") : null;
            string tip = ControlWord(c);
            if (_advanced && !folder) tip += "\n" + Loc.F("Value: {0}", string.Join(", ", c.AllParams));
            if (f != null && f.syncedBits > 0) tip += "\n" + Cost(f);
            var spec = new StudioGUI.RowSpec
            {
                name = string.IsNullOrEmpty(c.name) ? Loc.T("(no name)") : Vrc.Plain(c.name),
                tooltip = tip,
                rightText = ControlWord(c),
                icon = c.icon is Texture tex ? new GUIContent(tex) : null,
                primary = new GUIContent(folder ? Loc.T("Open") : Loc.T("Show"), folder ? Loc.T("Go into this folder.") : Loc.T("Show this switch in the Overview")),
                primaryEnabled = true,
                primaryWhy = folder ? whyOpen : f == null ? Loc.T("Avistry cannot tell what this item does (for example a plain button).") : null,
                menu = m => FillItemMenu(m, page, c, f, whyOpen),
            };
            var rr = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            var hit = StudioGUI.ListRow(rr, spec);
            StudioGUI.Count("features.menuRow", rr);
            if (hit == StudioGUI.RowHit.None) return;
            if (!string.IsNullOrEmpty(spec.primaryWhy)) return;
            if (folder) _menuPage = c.subMenu;
            else JumpToFeature(f);
        }

        void FillItemMenu(GenericMenu m, Vrc.MenuPage page, Vrc.MenuControl c, Feature f, string whyOpen)
        {
            var g0 = _graph;
            bool canEdit = FeatureActions.CanEditItem(g0, c, out string whyNoEdit);
            StudioGUI.AddItem(m, Loc.T("Rename..."), canEdit, whyNoEdit, () => { _renameKey = RowKey(c); _renameText = Vrc.Plain(c.name); _renameFocus = true; _iconKey = null; Repaint(); });
            string suggestion = canEdit ? FeatureActions.SuggestName(g0, c) : null;
            if (suggestion != null) m.AddItem(new GUIContent(Loc.F("Use suggested name '{0}'", suggestion)), false, () => RunAction(g => FeatureActions.RenameMenuItem(g, c, suggestion)));
            StudioGUI.AddItem(m, Loc.T("Move up"), canEdit && c.index > 0, canEdit ? Loc.T("It is already first.") : whyNoEdit, () => RunAction(g => FeatureActions.MoveMenuItem(g, c, -1)));
            StudioGUI.AddItem(m, Loc.T("Move down"), canEdit && c.index < page.controls.Count - 1, canEdit ? Loc.T("It is already last.") : whyNoEdit, () => RunAction(g => FeatureActions.MoveMenuItem(g, c, 1)));
            string why = f == null ? Loc.T("Folders and plain buttons cannot be hidden here.") : null;
            bool canHide = f != null && FeatureActions.CanHide(f, out why);
            StudioGUI.AddItem(m, Loc.T("Hide from the menu"), canHide, why, () => RunAction(g => FeatureActions.Hide(g, f)));
            if (whyOpen != null) m.AddItem(new GUIContent(Loc.T("Show in Checks")), false, () => _tab = (int)Tab.Checks);
            if (!_advanced) return;
            m.AddSeparator("");
            StudioGUI.AddItem(m, Loc.T("Set icon..."), canEdit, whyNoEdit, () => { _iconKey = RowKey(c); _iconPick = c.icon as Texture2D; _renameKey = null; Repaint(); });
            bool any = false;
            string moveTo = Loc.T("Move to folder") + "/";
            foreach (var target in g0.menus)
            {
                if (!FeatureActions.CanMoveTo(c, target, out _)) continue;
                any = true;
                var t = target;
                string where = t.path.Length == 0 ? Loc.T("Main menu") : t.path.Replace("/", " › ");
                m.AddItem(new GUIContent(moveTo + where), false, () => RunAction(g => FeatureActions.MoveMenuItemToPage(g, c, t, int.MaxValue)));
            }
            if (!any) m.AddDisabledItem(new GUIContent(moveTo + Loc.T("(no page with room)")));
        }

        static string RowKey(Vrc.MenuControl c) => (c.page != null && c.page.asset != null ? c.page.asset.GetInstanceID() : 0) + "#" + c.index;

        // Decided in Layout like any row; a click that ends the edit leaves the pass so the next one starts clean.
        void DrawRenameField(Vrc.MenuControl c)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUI.SetNextControlName("avistry.menu.rename");
                _renameText = EditorGUILayout.TextField(_renameText, GUILayout.MinWidth(40), GUILayout.ExpandWidth(true));
                if (_renameFocus && Event.current.type == EventType.Repaint) { _renameFocus = false; EditorGUI.FocusTextInControl("avistry.menu.rename"); }
                var e = Event.current;
                bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == "avistry.menu.rename";
                bool escape = e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape;
                if (GUILayout.Button(Loc.T("Rename"), EditorStyles.miniButton, GUILayout.Width(60)) || enter)
                {
                    string text = _renameText;
                    _renameKey = null;
                    RunAction(g => FeatureActions.RenameMenuItem(g, c, text));
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(Loc.T("Cancel"), EditorStyles.miniButton, GUILayout.Width(60)) || escape)
                {
                    _renameKey = null;
                    GUIUtility.ExitGUI();
                }
            }
        }

        // Same in-place pattern as the rename field: pick a picture, then apply it as one Undo step.
        void DrawIconField(Vrc.MenuControl c)
        {
            // Decided before the field so one event never draws a different set of controls than its layout pass.
            bool bigPick = _iconPick != null && (_iconPick.width > 256 || _iconPick.height > 256);
            using (new EditorGUILayout.HorizontalScope())
            {
                _iconPick = (Texture2D)EditorGUILayout.ObjectField(_iconPick, typeof(Texture2D), false, GUILayout.MinWidth(40), GUILayout.ExpandWidth(true));
                bool same = _iconPick == c.icon;
                if (StudioGUI.ButtonWhy(Loc.T("Set icon"), same ? Loc.T("This picture is already the icon.") : null, EditorStyles.miniButton, GUILayout.Width(70)))
                {
                    var pick = _iconPick;
                    _iconKey = null;
                    RunAction(g => FeatureActions.SetMenuItemIcon(g, c, pick));
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button(Loc.T("Cancel"), EditorStyles.miniButton, GUILayout.Width(60)))
                {
                    _iconKey = null;
                    GUIUtility.ExitGUI();
                }
            }
            if (bigPick) StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("This picture is bigger than 256 px. VRChat asks for 256 px or less at upload."));
        }

        // ---- Materials ----------------------------------------------------------------------------------------

        [NonSerialized] bool _matInit, _goodOpen;
        [NonSerialized] HashSet<Material> _swapsOpen = new HashSet<Material>();
        [NonSerialized] Material _matFocus;

        // A Checks row sends you to the card of the material it is about.
        void ShowMaterial(Material m)
        {
            EnsureMats();
            _tab = (int)Tab.Materials;
            if (m == null) return;
            _matOpen.Add(m);
            _matFocus = m;
        }

        void DrawMaterialsTab()
        {
            EnsureMats();
            if (_mats.Count == 0)
            {
                StudioGUI.EmptyState(Loc.T("Nothing to check here"), Loc.T("None of your switches change a material."));
                return;
            }
            StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Switches that change a material. Green keeps working after Poiyomi locks it, orange does not."), null, "animated-property",
                Loc.T("Poiyomi locks (optimises) materials when you upload, and settings that are not marked Animated stop working after that."));
            int shownCards = 0, hiddenCards = 0;
            foreach (var v in _mats)
            {
                // A long list shows its first few cards; one that is open or being jumped to always shows.
                if (!_matsAll && _matFocus != v.material && !_matOpen.Contains(v.material) && shownCards >= MatCardCap) { hiddenCards++; continue; }
                shownCards++;
                int total = v.rows.Count, bad = v.rows.Count(r => r.state != HitState.Works), good = total - bad;
                string family = v.poiyomi ? Loc.F("Poiyomi, {0}", v.locked ? Loc.T("locked") : Loc.T("unlocked")) : v.family;
                string state = total == 0 ? "" : bad == 0 ? Loc.T("all keep working") : Loc.F("{0} of {1} stop working", bad, total);
                bool open = _matOpen.Contains(v.material);
                var mat = v;
                bool now = StudioGUI.Card(ref open, v.material.name, state.Length > 0 ? family + "  ·  " + state : family, null, m => FillMaterialMenu(m, mat));
                StudioGUI.Count("features.matCard", GUILayoutUtility.GetLastRect());
                if (now != _matOpen.Contains(v.material)) { if (now) _matOpen.Add(v.material); else _matOpen.Remove(v.material); }
                if (now && _matFocus == v.material && Event.current.type == EventType.Repaint)
                {
                    _scroll.y = Mathf.Max(0, GUILayoutUtility.GetLastRect().y - 40);
                    _matFocus = null;
                    Repaint();
                }
                if (now)
                {
                    // The family is already in the card summary, so only the action sits here.
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.FlexibleSpace();
                        EditInTexturesButton(v.material);
                    }
                    DrawMatGroups(v, false);
                    if (good > 0)
                    {
                        bool shown = _matOpen.Contains(v.material) && _workingOpen.Contains(v.material);
                        bool more = EditorGUILayout.Foldout(shown, good == 1 ? Loc.T("Show 1 working change") : Loc.F("Show {0} working changes", good), true);
                        if (more != shown) { if (more) _workingOpen.Add(v.material); else _workingOpen.Remove(v.material); }
                        if (more) DrawMatGroups(v, true);
                    }
                    if (_swapsOpen.Contains(v.material)) foreach (var s in v.swaps) DrawSwap(s);
                    if (v.unusedMarks > 0)
                        StudioGUI.HintLine(v.unusedMarks == 1 ? Loc.T("1 other setting is marked Animated but no switch uses it. That is fine.") : Loc.F("{0} other settings are marked Animated but no switch uses them. That is fine.", v.unusedMarks));
                }
                StudioGUI.EndCard();
            }
            if (hiddenCards > 0)
                StudioGUI.Link(Loc.F("Show {0} more", hiddenCards), () => _matsAll = true, null, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
        }

        const int MatCardCap = 6;
        [NonSerialized] bool _matsAll;
        [NonSerialized] HashSet<Material> _workingOpen = new HashSet<Material>();

        void FillMaterialMenu(GenericMenu m, MatView v)
        {
            StudioGUI.AddItem(m, Loc.T("Mark as animated"), v.NeedsFix, Loc.T("Nothing to mark on this material."), () => { var mat = v.material; RunAction(g => FeatureActions.FixSliders(g, mat)); });
            bool on = _swapsOpen.Contains(v.material);
            StudioGUI.AddItem(m, Loc.T("Show swaps"), v.swaps.Count > 0, Loc.T("No switch swaps this material."), () => { if (on) _swapsOpen.Remove(v.material); else _swapsOpen.Add(v.material); Repaint(); }, on);
        }

        static string MarkAnimatedTip => Loc.T("Marks these settings as Animated on this material so they keep working after locking. You can undo with Ctrl+Z.");

        void DrawSwap(SwapRow s)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                StudioGUI.ObjectName(s.renderer != null ? s.renderer.name : "", s.renderer, EditorStyles.miniLabel, null, GUILayout.MinWidth(20), GUILayout.ExpandWidth(false));
                GUILayout.Label(Loc.F("{0} swaps it for", s.who), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                for (int i = 0; i < s.targets.Length; i++)
                {
                    var t = s.targets[i];
                    StudioGUI.ObjectName(t != null ? t.name : "", t, EditorStyles.miniLabel, null, GUILayout.MinWidth(20), GUILayout.ExpandWidth(false));
                }
                GUILayout.FlexibleSpace();
            }
        }

        // The first part of this avatar that uses the material, looked up once per scan.
        Renderer EditPart(Material m)
        {
            if (m == null || _descriptor == null) return null;
            if (!_editParts.TryGetValue(m, out var r))
            {
                var found = AvistryContext.FindPartsUsing(_descriptor.transform, m);
                r = found.Count > 0 ? found[0] : null;
                _editParts[m] = r;
            }
            return r;
        }

        void EditInTexturesButton(Material m)
        {
            var part = EditPart(m);
            if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Edit in Textures"), Loc.T("Opens this material's texture in Textures on the part that uses it.")),
                    part == null ? Loc.T("No part of this avatar uses this material.") : null, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                EditorApplication.delayCall += () => AvistryContext.RequestEditTexture(part, m);
        }

        // Rows are grouped by switch name so a switch with ten colour settings reads as one line.
        void DrawMatGroups(MatView v, bool working)
        {
            foreach (var grp in v.rows.Where(r => (r.state == HitState.Works) == working).GroupBy(r => r.feature))
            {
                var list = grp.ToList();
                string text = working ? Loc.F("{0}: keeps working", grp.Key) : Loc.F("{0}: stops working after locking", grp.Key);
                if (list.Count > 1) text += Loc.F(" ({0} settings)", list.Count);
                if (_advanced) text += " [" + string.Join(", ", list.Select(r => r.property).Distinct().OrderBy(x => x)) + "]";
                var col = working ? StudioGUI.TextDim : StudioGUI.Accent;
                var owner = list[0].owner;
                var old = GUI.contentColor;
                try
                {
                    GUI.contentColor = col;
                    if (owner != null) StudioGUI.Link(text, () => JumpToFeature(owner), Loc.T("Show this switch in the Overview"), EditorStyles.miniLabel, GUILayout.MinWidth(40));
                    else GUILayout.Label(text, EditorStyles.wordWrappedMiniLabel);
                }
                finally { GUI.contentColor = old; }
            }
        }

        // ---- Checks -------------------------------------------------------------------------------------------

        void DrawChecksTab()
        {
            if (!_learnedChecks && _graph.findings.Count > 0) { _learnedChecks = true; Learn.Did("features.checks"); }
            bool anyIssue = _graph.findings.Any(f => f.severity != FindingSeverity.Note);
            int focusSeen = 0;
            if (!anyIssue)
            {
                if (StudioGUI.EmptyState(Loc.T("All clear"), Loc.T("Avistry found nothing wrong with your switches, menu or materials."), Loc.T("Make a new switch"))) _tab = (int)Tab.Create;
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    StudioGUI.Link(Loc.T("Before you upload…"), () => _host?.Navigate(AvistryContext.UploadCheck), null, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                    GUILayout.FlexibleSpace();
                }
            }
            foreach (var sev in new[] { FindingSeverity.Problem, FindingSeverity.Warning })
            {
                var list = _graph.findings.Where(x => x.severity == sev).ToList();
                var pri = sev == FindingSeverity.Problem ? StudioGUI.Priority.FixFirst : StudioGUI.Priority.WorthFixing;
                if (StudioMode.Simple && list.Count > 0)
                {
                    // Simple hides the shared heading, but this list is long enough to need its count.
                    GUILayout.Space(6);
                    GUILayout.Label(StudioGUI.PriorityLabel(pri) + " (" + list.Count + ")", EditorStyles.boldLabel);
                }
                else StudioGUI.PriorityHeading(pri, list.Count);
                // Findings with the same words are one row; the menu reaches each of them.
                var groups = list.GroupBy(x => x.code + "|" + x.text).Select(g => g.ToList()).ToList();
                bool all = _checksAll.Contains(sev) || (_checkFocus != null && _checkScroll);
                int cap = all ? groups.Count : Mathf.Min(groups.Count, CheckRowCap);
                for (int i = 0; i < cap; i++) DrawFindingRow(groups[i][0], ref focusSeen, groups[i]);
                if (cap < groups.Count)
                {
                    foreach (var g in groups.Skip(cap)) focusSeen += g.Count;
                    var sv = sev;
                    StudioGUI.Link(Loc.F("Show {0} more", groups.Count - cap), () => _checksAll.Add(sv), null, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                }
            }
            if (_advanced)
            {
                var notes = _graph.findings.Where(x => x.severity == FindingSeverity.Note).ToList();
                int n = notes.Count + _graph.coverage.Count;
                if (n > 0)
                {
                    bool open = _goodOpen;
                    _goodOpen = StudioGUI.Card(ref open, Loc.F("Good to know ({0})", n), null, "upload-check");
                    if (_goodOpen)
                    {
                        foreach (var f in notes) DrawFindingRow(f, ref focusSeen);
                        foreach (var c in _graph.coverage) StudioGUI.CheckRow(StudioGUI.Check.Note, c);
                    }
                    StudioGUI.EndCard();
                }
            }
            // A code no row has (fixed already, or hidden in this view) leaves the list at the top.
            if (_checkScroll && Event.current.type == EventType.Repaint) { _checkScroll = false; _checkFocus = null; }
        }

        // One line, one primary: Fix when it really repairs, otherwise Show. The rest is in the ⋯ menu.
        const int CheckRowCap = 5;
        [NonSerialized] HashSet<FindingSeverity> _checksAll = new HashSet<FindingSeverity>();

        void DrawFindingRow(Finding f, ref int focusSeen, List<Finding> same = null)
        {
            int n = same == null ? 1 : same.Count;
            // The row a link from another module named (its code, and which one with that code) gets the highlight and the scroll.
            bool isFocus = _checkFocus != null && f.code == _checkFocus && _checkIndex >= focusSeen && _checkIndex < focusSeen + n;
            if (_checkFocus != null && f.code == _checkFocus) focusSeen += n;
            bool isSlots = f.code == "bits.near" || f.code == "bits.over";
            bool markFix = f.fix == null && f.material != null && f.code == "poi.breaks";
            string primaryLabel = null, primaryTip = null;
            Action primary = null;
            if (f.fix != null)
            {
                var fix = f.fix;
                primaryLabel = Loc.T("Fix");
                primaryTip = string.IsNullOrEmpty(f.fixLabel) ? Loc.T("Asks first, works on Avistry copies, and you can undo it with Ctrl+Z.") : f.fixLabel + "\n" + Loc.T("Asks first, works on Avistry copies, and you can undo it with Ctrl+Z.");
                primary = () => RunAction(g => fix(g));
            }
            else if (markFix)
            {
                var mat = f.material;
                primaryLabel = Loc.T("Fix");
                primaryTip = MarkAnimatedTip;
                primary = () => RunAction(g => FeatureActions.FixSliders(g, mat));
            }
            else
            {
                primaryTip = Loc.T("Go to where this is.");
                if (f.feature != null) { var to = f.feature; primaryLabel = Loc.T("Show"); primary = () => JumpToFeature(to); }
                else if (isSlots) { primaryLabel = Loc.T("Show"); primary = () => _slotsOpen = !_slotsOpen; }
                else if (f.material != null) { var mat = f.material; primaryLabel = Loc.T("Show"); primary = () => { if (MaterialsTabShown) ShowMaterial(mat); else StudioGUI.Reveal(mat); }; }
                else if (f.code.StartsWith("menu.", StringComparison.Ordinal)) { primaryLabel = Loc.T("Show"); primary = () => _tab = (int)Tab.Menu; }
                else if (f.ping != null) { var ping = f.ping; primaryLabel = Loc.T("Show"); primary = () => StudioGUI.Reveal(ping); }
            }
            string meaning = MeaningFor(f.code);
            var spec = new StudioGUI.RowSpec
            {
                name = n > 1 ? f.text + Loc.F(" (×{0})", n) : f.text,
                tooltip = meaning,
                selected = isFocus,
                primary = primaryLabel == null ? null : new GUIContent(primaryLabel, primaryTip),
                primaryEnabled = true,
                menu = m => { FillFindingMenu(m, f, isSlots); if (n > 1) FillSameMenu(m, same); },
            };
            var rr = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            var hit = StudioGUI.ListRow(rr, spec);
            StudioGUI.Count("features.checkRow", rr);
            if (hit == StudioGUI.RowHit.Primary) primary?.Invoke();
            if (isFocus && _checkScroll && Event.current.type == EventType.Repaint)
            {
                _scroll.y = Mathf.Max(0, rr.y - 40);
                _checkScroll = false;
                Repaint();
            }
            if (_slotsOpen && isSlots) DrawSlotUsers();
        }

        // One entry per finding of a grouped row, so none of them is out of reach.
        void FillSameMenu(GenericMenu m, List<Finding> same)
        {
            m.AddSeparator("");
            foreach (var x in same)
            {
                var to = x;
                string who = x.material != null ? x.material.name : x.feature != null ? x.feature.label : x.ping != null ? x.ping.name : "";
                if (who.Length == 0) continue;
                if (x.fix != null) m.AddItem(new GUIContent(Loc.F("Fix {0}", who)), false, () => RunAction(g => to.fix(g)));
                else if (x.material != null && x.code == "poi.breaks") m.AddItem(new GUIContent(Loc.F("Fix {0}", who)), false, () => RunAction(g => FeatureActions.FixSliders(g, to.material)));
                if (x.material != null) m.AddItem(new GUIContent(Loc.F("Show {0}", who)), false, () => { if (MaterialsTabShown) ShowMaterial(to.material); else StudioGUI.Reveal(to.material); });
                else if (x.feature != null) m.AddItem(new GUIContent(Loc.F("Show {0}", who)), false, () => JumpToFeature(to.feature));
                else if (x.ping != null) m.AddItem(new GUIContent(Loc.F("Show {0}", who)), false, () => StudioGUI.Reveal(to.ping));
            }
        }

        void FillFindingMenu(GenericMenu m, Finding f, bool isSlots)
        {
            if (f.feature != null) { var to = f.feature; m.AddItem(new GUIContent(Loc.T("Show in Overview")), false, () => JumpToFeature(to)); }
            if (f.material != null)
            {
                var mat = f.material;
                if (MaterialsTabShown) m.AddItem(new GUIContent(Loc.T("Show in Materials")), false, () => ShowMaterial(mat));
                if (f.code.StartsWith("poi.", StringComparison.Ordinal))
                    m.AddItem(new GUIContent(Loc.T("Mark as animated")), false, () => RunAction(g => FeatureActions.FixSliders(g, mat)));
                var part = EditPart(mat);
                StudioGUI.AddItem(m, Loc.T("Edit in Textures"), part != null, Loc.T("No part of this avatar uses this material."), () => EditorApplication.delayCall += () => AvistryContext.RequestEditTexture(part, mat));
            }
            if (f.ping != null) { var ping = f.ping; m.AddItem(new GUIContent(Loc.T("Select it")), false, () => StudioGUI.Reveal(ping)); }
            if (isSlots) m.AddItem(new GUIContent(Loc.T("See what uses them")), _slotsOpen, () => _slotsOpen = !_slotsOpen);
            if (f.code.StartsWith("menu.", StringComparison.Ordinal)) m.AddItem(new GUIContent(Loc.T("Show in Menu")), false, () => _tab = (int)Tab.Menu);
            if (m.GetItemCount() == 0) m.AddDisabledItem(new GUIContent(Loc.T("Nothing more to do here.")));
        }

        // The biggest holders of slots first. Hiding frees none, which is the part people get wrong.
        void DrawSlotUsers()
        {
            StudioGUI.HintLine(Loc.T("Hiding a switch does not free its slots. Removing it completely does."));
            foreach (var row in FeatureSlotUsers.Of(_graph))
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Space(16);
                    string label = row.hidden ? Loc.F("{0} (hidden)", row.label) : row.label;
                    if (row.feature != null) StudioGUI.Link(label, () => JumpToFeature(row.feature), Loc.T("Show this switch in the Overview"), EditorStyles.miniLabel, GUILayout.MinWidth(40));
                    else GUILayout.Label(label, EditorStyles.miniLabel, GUILayout.MinWidth(40));
                    GUILayout.FlexibleSpace();
                    if (row.owner.Length > 0) GUILayout.Label(row.owner, EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                    GUILayout.Label(row.bits == 1 ? Loc.T("1 slot") : Loc.F("{0} slots", row.bits), s_chip, GUILayout.Width(110));
                }
        }

        // ---- reading materials --------------------------------------------------------------------------------

        void BuildMaterials()
        {
            _mats = new List<MatView>();
            if (_graph == null) return;
            var map = new Dictionary<Material, MatView>();
            MatView Get(Material m)
            {
                if (!map.TryGetValue(m, out var v))
                {
                    var family = ShaderProfiles.Detect(m.shader);
                    v = new MatView { material = m, family = family.ToString(), poiyomi = family == ShaderFamily.Poiyomi };
                    if (v.poiyomi) v.locked = MaterialWriter.IsPoiyomiLocked(m);
                    map[m] = v;
                    _mats.Add(v);
                }
                return v;
            }
            foreach (var kv in _graph.renderUses)
                foreach (var use in kv.Value)
                {
                    var b = use.binding;
                    var owner = use.feature.parent ?? use.feature;
                    string who = owner.label;
                    if (b.kind == BindingKind.MaterialProperty)
                        foreach (var h in b.materials)
                        {
                            if (h.material == null) continue;
                            string prop = b.suffix.Length > 0 ? b.baseProperty + " (" + b.suffix + ")" : b.baseProperty;
                            var rows = Get(h.material).rows;
                            if (!rows.Any(r => r.feature == who && r.property == prop && r.state == h.state)) rows.Add(new MatRow { feature = who, owner = owner, property = prop, state = h.state });
                        }
                    else if (b.kind == BindingKind.MaterialSwap && b.swapTargets.Length > 0 && kv.Key != null)
                    {
                        var mats = kv.Key.sharedMaterials;
                        if (b.swapSlot >= 0 && b.swapSlot < mats.Length && mats[b.swapSlot] != null)
                        {
                            var targets = b.swapTargets.Where(t => t != null).Take(3).ToArray();
                            var sw = Get(mats[b.swapSlot]).swaps;
                            if (!sw.Any(s => s.renderer == kv.Key && s.who == who && s.targets.SequenceEqual(targets)))
                                sw.Add(new SwapRow { renderer = kv.Key, who = who, targets = targets });
                        }
                    }
                }
            foreach (var v in _mats)
            {
                if (!v.poiyomi) continue;
                try
                {
                    var marks = v.locked ? PoiyomiAnimationSettings.Read(v.material) : PoiyomiAnimationSettings.ReadUnlocked(v.material);
                    var used = new HashSet<string>(v.rows.Select(r => r.property));
                    v.unusedMarks = marks.Count(s => !used.Contains(s.Property));
                }
                catch (Exception) { v.unusedMarks = 0; }
            }
            _mats.Sort((a, b) => string.Compare(a.material.name, b.material.name, StringComparison.OrdinalIgnoreCase));
        }

    }
}

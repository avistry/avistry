using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class FeaturesView
    {
        sealed class Group
        {
            internal string name = "";
            internal bool adult, runs;
            internal int order;
            internal List<Feature> items = new List<Feature>();
        }

        sealed class ShownGroup
        {
            internal Group group;
            internal List<Feature> items;
            internal bool open;
            internal int visible;
        }

        const int GroupRowsShown = 5;
        [NonSerialized] HashSet<string> _allRows = new HashSet<string>();
        [NonSerialized] Dictionary<Feature, string> _tryWhy = new Dictionary<Feature, string>();

        [NonSerialized] List<Group> _groups = new List<Group>();
        [NonSerialized] HashSet<string> _expanded = new HashSet<string>();
        [NonSerialized] HashSet<string> _openGroups = new HashSet<string>();
        [NonSerialized] HashSet<string> _techOpen = new HashSet<string>();
        [NonSerialized] Dictionary<Feature, string> _hay = new Dictionary<Feature, string>();
        [NonSerialized] HashSet<Feature> _unused = new HashSet<Feature>();
        [NonSerialized] HashSet<Feature> _broken = new HashSet<Feature>();
        [NonSerialized] Dictionary<Feature, Finding> _findingOf = new Dictionary<Feature, Finding>();
        [NonSerialized] bool _groupsInit;
        [NonSerialized] string _groupsKey;
        [NonSerialized] bool _matsDirty = true;
        [NonSerialized] string _query = "";
        // What the last scan found, for the tab strip and the filter: counted once per scan, never per event.
        [NonSerialized] int _problemCount, _hiddenCount;
        [NonSerialized] bool _hasProblem, _hasMatChanges;
        // 0 = by what it does (clothes, hair...), 1 = by menu folder.
        [NonSerialized] int _groupBy;
        // The groups and rows this Layout decided to draw; the other events reuse them so both passes agree.
        [NonSerialized] List<ShownGroup> _shown = new List<ShownGroup>();
        [NonSerialized] List<Feature> _order = new List<Feature>();

        // Words are matched against the menu path and the name. This is a guide for sorting, not a promise.
        static readonly Regex Adult = new Regex(@"nsfw|dps|lewd|adult|r-?18|18\+", RegexOptions.Compiled);
        static readonly Regex Hair = new Regex(@"hair|bangs|ponytail|twin ?tail|braid", RegexOptions.Compiled);
        static readonly Regex Clothes = new Regex(@"cloth|outfit|wardrobe|shirt|jacket|hoodie|dress|skirt|pants|shorts|socks|stocking|shoes|boots|coat|sweater|uniform|\btops?\b|bottoms?|swimsuit|kimono", RegexOptions.Compiled);
        static readonly Regex Accessories = new Regex(@"accessor|prop|\bhat\b|glasses|mask|\bears?\b|tail|wing|horn|\bbag\b|necklace|\bring\b|glove|headphone|weapon|\bitems?\b|extra|bow|ribbon", RegexOptions.Compiled);
        static readonly Regex Colour = new Regex(@"colou?r|\bhue\b|glow|emission|tint|saturation|gradient|hues", RegexOptions.Compiled);
        static readonly Regex Effects = new Regex(@"effect|particle|sparkle|aura|trail|dissolve|audio|sound|fire|smoke|\bfx\b", RegexOptions.Compiled);
        static readonly Regex Body = new Regex(@"body|face|shape|size|breast|height|\beyes?\b|mouth|brow|cheek|morph|slim|width", RegexOptions.Compiled);

        const int GroupRuns = 8, GroupSystem = 9, GroupAdult = 6;

        static string[] GroupNames => new[]
        {
            Loc.T("Clothes and outfits"), Loc.T("Accessories and props"), Loc.T("Hair"), Loc.T("Body and face shapes"),
            Loc.T("Colours and glow"), Loc.T("Effects"), Loc.T("Adult content"), Loc.T("Menu tools and unsorted"),
            Loc.T("Other"), Loc.T("Other")
        };

        // Not in any menu: it plays by itself (a rule, a driver, a tool's own layer), so it has nothing to tap.
        static bool RunsByItself(Feature f) => !f.IsSystem && (f.kind == FeatureKind.Internal || (f.controls.Count == 0 && f.pathOverride.Length == 0));

        static int GroupIndex(Feature f)
        {
            if (f.IsSystem) return GroupSystem;
            if (RunsByItself(f)) return GroupRuns;
            string text = (f.MenuPath + " " + f.label).ToLowerInvariant();
            if (Adult.IsMatch(text)) return GroupAdult;
            if (Hair.IsMatch(text)) return 2;
            if (Clothes.IsMatch(text)) return 0;
            if (Accessories.IsMatch(text)) return 1;
            if (f.touchesColour || Colour.IsMatch(text)) return 4;
            if (Effects.IsMatch(text)) return 5;
            if (Body.IsMatch(text) || (f.changes.blendshapes > 0 && f.changes.gameObjects == 0)) return 3;
            return 7;
        }

        // The menu page a switch sits on, as words; the main menu has no folder.
        static string FolderOf(Feature f)
        {
            string path = f.MenuPath ?? "";
            int cut = path.LastIndexOf('/');
            return cut <= 0 ? Loc.T("Main menu") : path.Substring(0, cut).Replace("/", " › ");
        }

        void BuildView()
        {
            _groups = new List<Group>();
            _hay.Clear();
            _unused.Clear();
            _broken.Clear();
            _findingOf.Clear();
            _editParts.Clear();
            _matsDirty = true;
            _problemCount = _hiddenCount = 0;
            _hasProblem = _hasMatChanges = false;
            if (_graph == null) return;
            foreach (var fd in _graph.findings)
            {
                if (fd.code == "menu.unused" && fd.feature != null) _unused.Add(fd.feature);
                if (fd.severity != FindingSeverity.Note) { _problemCount++; if (fd.severity == FindingSeverity.Problem) _hasProblem = true; }
                if (fd.feature != null && !_findingOf.ContainsKey(fd.feature)) _findingOf[fd.feature] = fd;
            }
            foreach (var kv in _graph.renderUses)
            {
                foreach (var use in kv.Value)
                {
                    var b = use.binding;
                    if (b.kind == BindingKind.MaterialProperty && b.materials.Any(h => h.material != null)) { _hasMatChanges = true; break; }
                    if (b.kind == BindingKind.MaterialSwap && b.swapTargets.Length > 0) { _hasMatChanges = true; break; }
                }
                if (_hasMatChanges) break;
            }
            var names = GroupNames;
            var made = new Dictionary<string, Group>();
            var order = new List<Group>();
            foreach (var f in _graph.features)
            {
                if (f.hidden) _hiddenCount++;
                if (f.bindings.Any(b => !b.Resolved)) _broken.Add(f);
                int i = GroupIndex(f);
                // Menu groups follow the chosen grouping; the two last groups are always what they say.
                string name = i == GroupRuns || i == GroupSystem || _groupBy == 0 ? names[i] : FolderOf(f);
                if (!made.TryGetValue(name, out var g))
                {
                    g = new Group { name = name, order = _groupBy == 0 ? i : 0, adult = _groupBy == 0 && i == GroupAdult, runs = i == GroupRuns || i == GroupSystem };
                    made[name] = g;
                    order.Add(g);
                }
                g.items.Add(f);
                var words = new List<string> { f.label, f.MenuPath, f.ownerName };
                words.AddRange(f.paramNames);
                foreach (var b in f.bindings) if (b.gameObject != null && words.Count < 60) words.Add(b.gameObject.name);
                _hay[f] = string.Join(" ", words).ToLowerInvariant();
            }
            foreach (var g in order)
                g.items.Sort((a, b) => string.Compare(a.MenuPath + "/" + a.label, b.MenuPath + "/" + b.label, StringComparison.OrdinalIgnoreCase));
            // Menu groups first (in their natural order), then what runs by itself, then the systems.
            int Rank(Group g) => g.runs ? 1 : 0;
            _groups = order.OrderBy(Rank).ThenBy(g => g.order).ThenBy(g => g.name, StringComparer.OrdinalIgnoreCase).ToList();
            // Open groups are remembered by name, so a new language or grouping starts again with the first one open.
            string key = Loc.Current + "|" + _groupBy;
            if (key != _groupsKey) { _groupsKey = key; _groupsInit = false; _openGroups.Clear(); }
            if (!_groupsInit && _groups.Count > 0)
            {
                _groupsInit = true;
                var first = _groups.FirstOrDefault(g => !g.adult && !g.runs);
                if (first != null) _openGroups.Add(first.name);
            }
            if (_focusId != null)
                foreach (var g in _groups) if (g.items.Any(f => f.id == _focusId)) _openGroups.Add(g.name);
        }

        bool Visible(Feature f) => f.hidden || f.kind != FeatureKind.Internal || _advanced;

        bool Matches(Feature f)
        {
            switch (_filter)
            {
                case 1: if (!f.touchesColour) return false; break;
                case 2: if (f.syncedBits < 8) return false; break;
                case 3: if (!_unused.Contains(f)) return false; break;
                case 4: if (!f.builtAtUpload) return false; break;
                case 5: if (!f.hidden) return false; break;
            }
            return _query.Length == 0 || (_hay.TryGetValue(f, out var h) && h.Contains(_query));
        }

        // What the filter button says: the short word for the filter now in force.
        string FilterLabel()
        {
            switch (_filter)
            {
                case 1: return Loc.T("Colour changers");
                case 2: return Loc.T("Big switches");
                case 3: return Loc.T("Not in any menu");
                case 4: return Loc.T("Added by tools");
                case 5: return Loc.F("Hidden by me ({0})", _hiddenCount);
                default: return Loc.T("Everything");
            }
        }

        void RebuildShown()
        {
            _query = _search.Trim().ToLowerInvariant();
            bool filtering = _query.Length > 0 || _filter != 0;
            _shown.Clear();
            _order.Clear();
            foreach (var g in _groups)
            {
                var items = g.items.Where(Visible).Where(Matches).ToList();
                if (items.Count == 0) continue;
                bool open = filtering || _openGroups.Contains(g.name);
                int visible = items.Count;
                if (open && !_allRows.Contains(g.name) && items.Count > GroupRowsShown)
                {
                    // A row that was asked for by id must be drawn so the view can scroll to it.
                    int need = _focusId == null ? 0 : items.FindIndex(f => f.id == _focusId) + 1;
                    visible = Mathf.Max(GroupRowsShown, need);
                }
                _shown.Add(new ShownGroup { group = g, items = items, open = open, visible = visible });
                if (open) _order.AddRange(items.Take(visible));
            }
        }

        // ---- the page -----------------------------------------------------------------------------------------

        void DrawOverview()
        {
            if (Event.current.type == EventType.Layout || _shown == null) RebuildShown();
            DrawMemoryLine();
            DrawOverviewToolbar();
            if (Event.current.type == EventType.Layout) _tryWhy.Clear();
            bool filtering = _query.Length > 0 || _filter != 0;
            foreach (var sg in _shown)
            {
                var g = sg.group;
                string detail = "(" + sg.items.Count + ")";
                string tip = null;
                if (g.runs)
                {
                    // Systems are locked: they belong to VRChat or to other tools, so the count says how many.
                    int locked = sg.items.Count(x => x.IsSystem);
                    if (locked > 0) detail += " · " + Loc.F("{0} locked", locked);
                    tip = Loc.T("These play by themselves and are not in any menu.");
                    if (locked > 0) tip += "\n" + Loc.T("These belong to VRChat or to other tools on your avatar (gestures, walking, sitting). Leave them as they are.");
                }
                bool now = StudioGUI.Foldout(EditorGUILayout.GetControlRect(false, 22f), sg.open, new GUIContent(g.name, tip), detail);
                if (!filtering && now != sg.open) { if (now) _openGroups.Add(g.name); else _openGroups.Remove(g.name); }
                if (!sg.open) continue;
                for (int i = 0; i < sg.visible; i++) DrawFeatureRow(sg.items[i]);
                int more = sg.items.Count - sg.visible;
                bool all = _allRows.Contains(g.name);
                if (more > 0 || all)
                {
                    bool expanded = all;
                    if (ShowMoreSwitches(ref expanded, all ? sg.items.Count - GroupRowsShown : more))
                    {
                        if (expanded) _allRows.Add(g.name); else _allRows.Remove(g.name);
                    }
                }
            }
            if (_shown.Count == 0)
            {
                if (_graph.features.Count == 0)
                {
                    if (StudioGUI.EmptyState(Loc.T("No switches yet"), Loc.T("This avatar has no switches or sliders in its menu yet. Make your first one in the Create tab."), Loc.T("Go to Create"))) _tab = (int)Tab.Create;
                }
                else if (StudioGUI.EmptyState(Loc.T("Nothing matches"), Loc.F("No switch matches \"{0}\" with the filter {1}.", _search, FilterLabel()), Loc.T("Clear search and filter")))
                { _search = ""; _filter = 0; }
            }
            // A focus request no row picked up (the switch is filtered out or gone) must not scroll a later redraw.
            if (_focusId != null && Event.current.type == EventType.Repaint) _focusId = null;
        }

        // The noun is part of the sentence, so a translation can reorder the whole line.
        static bool ShowMoreSwitches(ref bool expanded, int count)
        {
            if (count <= 0) return false;
            bool clicked;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                clicked = GUILayout.Button(expanded ? Loc.T("Show fewer") : Loc.F("Show {0} more switches", count), EditorStyles.miniButton, GUILayout.ExpandWidth(false));
                GUILayout.FlexibleSpace();
            }
            if (clicked) expanded = !expanded;
            return clicked;
        }

        // One thin line: the number, and a bar that fills. A click opens the plain explanation.
        void DrawMemoryLine()
        {
            var r = GUILayoutUtility.GetRect(0, 18f, GUILayout.ExpandWidth(true));
            StudioGUI.Count("features.memory", r);
            bool click = StudioGUI.KeyboardButton(r, 61710, out _, out _);
            if (click)
            {
                string text = StudioGUI.MenuMemoryTip + UploadLines(_graph) + "\n\n" + Loc.T("This page lists every switch and slider in your VRChat menu. Your original files are never changed.");
                float h = EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(text), 314f) + 16f;
                StudioGUI.Popover(r, new Vector2(330f, Mathf.Max(130f, h)), rr => GUI.Label(rr, text, EditorStyles.wordWrappedLabel));
            }
            if (Event.current.type != EventType.Repaint) return;
            var content = new GUIContent(Loc.F("Menu memory {0}/{1}", _graph.syncedBits, Vrc.MaxSyncedBits) + UploadTail(_graph), StudioGUI.MenuMemoryTip);
            float w = Mathf.Ceil(s_oneLine.CalcSize(content).x) + 6f;
            GUI.Label(new Rect(r.x, r.y, w, r.height), content, s_oneLine);
            var infoR = new Rect(r.x + w, r.y, 22f, r.height);
            var bar = new Rect(infoR.xMax + 4f, r.center.y - 2.5f, Mathf.Max(0f, r.xMax - infoR.xMax - 4f), 5f);
            GUI.Label(infoR, "(i)", s_oneLine);
            var back = StudioGUI.TextDim; back.a = 0.2f;
            EditorGUI.DrawRect(bar, back);
            float used = Mathf.Clamp01(_graph.syncedBits / (float)Vrc.MaxSyncedBits);
            bar.width *= used;
            EditorGUI.DrawRect(bar, used >= 1f ? StudioGUI.Danger : used >= 0.8f ? StudioGUI.Accent : StudioGUI.Good);
        }

        // Shown only when MA or VRCFury add values at upload. An estimate, so it says so, and "about" when part of it
        // could not be counted.
        static string UploadTail(FeatureGraph g)
        {
            if (g.uploadAdds.Count == 0) return "";
            return g.uploadUnsure.Count > 0 ? Loc.F("  ·  about {0} at upload", g.uploadBits) : Loc.F("  ·  {0} at upload (estimate)", g.uploadBits);
        }

        static string UploadLines(FeatureGraph g)
        {
            if (g.uploadAdds.Count == 0) return "";
            var lines = new List<string>();
            foreach (var kv in g.uploadAdds) lines.Add(Loc.F("{0} adds about {1} at upload.", kv.Key, kv.Value));
            lines.AddRange(g.uploadUnsure);
            return "\n\n" + string.Join("\n", lines);
        }

        // [search][filter][⋯]: everything the list can be narrowed or managed by, in one row.
        void DrawOverviewToolbar()
        {
            // Narrow windows shrink the filter to a compact cell, so search, filter and ⋯ stay in one row.
            bool narrow = EditorGUIUtility.currentViewWidth < 480f;
            var filter = new GUIContent(FilterLabel(), Loc.T("Show only some of your switches"));
            using (new EditorGUILayout.HorizontalScope())
            {
                _search = StudioGUI.SearchField("ats_features_search", _search, Loc.T("Search your switches, e.g. jacket"));
                StudioGUI.Count("features.search");
                StudioGUI.MenuButton(filter, FillFilterMenu, null, GUILayout.Width(narrow ? 84f : 130f));
                StudioGUI.Count("features.filter");
                StudioGUI.OverflowButton(FillToolsMenu);
                StudioGUI.Count("features.tools");
            }
        }

        void AddFilter(GenericMenu m, int id, string label) => m.AddItem(new GUIContent(label), _filter == id, () => { _filter = id; Repaint(); });

        void FillFilterMenu(GenericMenu m)
        {
            AddFilter(m, 0, Loc.T("Everything"));
            AddFilter(m, 1, Loc.T("Colour changers"));
            if (_hiddenCount > 0 || _filter == 5) AddFilter(m, 5, Loc.F("Hidden by me ({0})", _hiddenCount));
            if (!_advanced) return;
            AddFilter(m, 3, Loc.T("Not in any menu"));
            AddFilter(m, 2, Loc.T("Big switches"));
            AddFilter(m, 4, Loc.T("Added by tools"));
        }

        void FillToolsMenu(GenericMenu m)
        {
            bool filtering = _query.Length > 0 || _filter != 0;
            string keepOpen = Loc.T("Groups stay open while you search or filter.");
            StudioGUI.AddItem(m, Loc.T("Open all"), !filtering, keepOpen, () => { foreach (var g in _groups) _openGroups.Add(g.name); Repaint(); });
            StudioGUI.AddItem(m, Loc.T("Close all"), !filtering, keepOpen, () => { _openGroups.Clear(); Repaint(); });
            m.AddSeparator("");
            m.AddItem(new GUIContent(Loc.T("Select...")), _selectMode, () => { _selectMode = !_selectMode; if (!_selectMode) _picked.Clear(); Repaint(); });
            StudioGUI.AddItem(m, Loc.T("Select all shown"), _selectMode, Loc.T("Turn on Select... first."), () =>
            {
                foreach (var f in _order) if (!f.IsSystem) _picked.Add(f.id);
                Repaint();
            });
            var hidden = _graph == null ? new List<Feature>() : _graph.features.Where(f => f.hidden && !f.IsSystem).ToList();
            StudioGUI.AddItem(m, Loc.F("Bring back all ({0})", hidden.Count), hidden.Count > 0, Loc.T("Nothing is hidden."), () => RunAction(g => FeatureActions.BringBackMany(g, hidden)));
            m.AddSeparator("");
            string by = Loc.T("Group by") + "/";
            m.AddItem(new GUIContent(by + Loc.T("Type")), _groupBy == 0, () => { _groupBy = 0; BuildView(); Repaint(); });
            m.AddItem(new GUIContent(by + Loc.T("Menu folder")), _groupBy == 1, () => { _groupBy = 1; BuildView(); Repaint(); });
        }

        // ---- rows ---------------------------------------------------------------------------------------------

        void DrawFeatureRow(Feature f)
        {
            bool trying = IsTrying(f), broken = _broken.Contains(f);
            bool tryable = !f.hidden && !f.IsSystem && TryKind(f);
            string cannotTry = null;
            if (tryable && !trying)
            {
                if (!_tryWhy.TryGetValue(f, out cannotTry)) _tryWhy[f] = cannotTry = TogglePreview.CannotTry(f);
                if (string.IsNullOrEmpty(cannotTry)) cannotTry = null;
            }
            var spec = new StudioGUI.RowSpec
            {
                name = f.label,
                tooltip = Event.current.type == EventType.Repaint ? RowTip(f, broken, cannotTry) : null,
                indent = _selectMode ? 18f : 0f,
                selected = _picked.Contains(f.id),
                dim = cannotTry != null,
                menu = m => FillRowMenu(m, f),
            };
            if (broken) { spec.chip = Loc.T("Broken"); spec.chipTint = StudioGUI.Danger; }
            else if (f.hidden) { spec.chip = Loc.T("Hidden"); spec.chipTint = StudioGUI.InfoBlue; }
            else if (SwitchHandsOff(f)) { spec.chip = Loc.T("Locked"); spec.chipTint = StudioGUI.Danger; spec.tooltip = Loc.T("Hands off: the AI helper cannot change this."); }
            else if (AgentLive.Marked("switch", f.id)) { spec.chip = Loc.T("AI"); spec.chipTint = StudioGUI.CardAccent; }
            if (_filter == 2) spec.rightText = Cost(f);
            if (tryable)
            {
                spec.primary = new GUIContent(trying ? Loc.T("Stop") : Loc.T("Try"),
                    trying ? Loc.T("Put your avatar back as it was.") : Loc.T("See it on your avatar now, without Play mode. Nothing is changed."));
                spec.primaryEnabled = true;
                // A button that cannot be pressed is not drawn; the greyed name and the row's tooltip say why.
                if (cannotTry != null) { spec.primary = null; spec.primaryEnabled = false; }
            }
            var rr = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            // Drawn before the row so it gets the click first.
            if (_selectMode && !f.IsSystem)
            {
                bool on = _picked.Contains(f.id);
                bool now = EditorGUI.Toggle(new Rect(rr.x + 3f, rr.y + 3f, 16f, 16f), on);
                if (now != on) { if (now) { _picked.Add(f.id); _anchorId = f.id; } else _picked.Remove(f.id); }
            }
            // The name is greyed (the row's text colour, no chip) when it cannot be tried; the tooltip says why.
            var hit = StudioGUI.ListRow(rr, spec);
            if (tryable) StudioGUI.Count("features.rowTry", rr);
            StudioGUI.Count("features.rowMenu", rr);
            if (hit == StudioGUI.RowHit.Primary)
            {
                if (trying) ToggleCreatorGUI.StopAll(); else StartTry(f);
            }
            else if (hit == StudioGUI.RowHit.Row) OnRowClick(f, rr, spec, broken);
            // A click must not leave the keyboard-focus outline on the row.
            if (hit != StudioGUI.RowHit.None) { GUI.FocusControl(null); GUIUtility.keyboardControl = 0; }

            if (f.id == _focusId && Event.current.type == EventType.Repaint)
            {
                _scroll.y = Mathf.Max(0, rr.y - 40);
                _focusId = null;
                Repaint();
            }
            if (trying) DrawTryControls(f);
            if (_settingsId == f.id) DrawSettings(f);
            if (_advanced && _expanded.Contains(f.id)) DrawDetails(f);
        }

        // Ctrl or Shift picks rows in both views; a plain click selects the part on the avatar, and on a Broken row
        // the chip jumps to what is wrong.
        void OnRowClick(Feature f, Rect rr, in StudioGUI.RowSpec spec, bool broken)
        {
            var e = Event.current;
            if (e.control || e.command) { TogglePick(f); return; }
            if (e.shift) { PickRange(f); return; }
            if (_selectMode && !f.IsSystem) { TogglePick(f); return; }
            if (broken && rr.width >= 240f && _filter != 2)
            {
                // The chip sits right before the primary and overflow columns (see StudioGUI.ListRow).
                float w = EditorStyles.miniBoldLabel.CalcSize(new GUIContent(spec.chip)).x + 12f;
                float right = rr.xMax - 90f;
                if (new Rect(right - w, rr.y, w, rr.height).Contains(e.mousePosition)) { ShowBrokenFinding(f); return; }
            }
            ShowOnAvatar(f);
        }

        void ShowBrokenFinding(Feature f)
        {
            var finding = _graph.findings.FirstOrDefault(x => x.code == "anim.missingpart" && x.feature == f);
            Apply("Checks", "check:" + (finding?.Address ?? FindingAddress.Make("anim.missingpart", 0)));
        }

        string RowTip(Feature f, bool broken, string cannotTry)
        {
            string tip = SubLine(f);
            if (cannotTry != null) tip += "\n" + cannotTry;
            if (broken) tip += "\n" + Loc.T("Part of it points at something the avatar no longer has.");
            else if (!f.hidden && !f.IsSystem && !FeatureActions.CanHide(f, out string hideWhy)) tip += "\n" + hideWhy;
            return tip;
        }

        static string Cost(Feature f) => f.syncedBits <= 0 ? "" : f.syncedBits == 1 ? Loc.T("1 slot") : Loc.F("{0} slots", f.syncedBits);

        static string KindWord(Feature f)
        {
            switch (f.kind)
            {
                case FeatureKind.Switch: return Loc.T("Switch");
                case FeatureKind.Slider: return Loc.T("Slider");
                case FeatureKind.PickOne: return Loc.T("Pick one");
                case FeatureKind.PickOneOption: return Loc.T("Option");
                case FeatureKind.Preset: return Loc.T("Preset");
                case FeatureKind.Group: return Loc.T("Group");
                default: return Loc.T("Runs by itself (not in the menu)");
            }
        }

        string SubLine(Feature f)
        {
            var parts = new List<string>();
            if (f.MenuPath.Length > 0) parts.Add(f.MenuPath);
            string what = Describe(f.changes);
            parts.Add(what.Length > 0 ? KindWord(f) + ": " + what : KindWord(f));
            switch (f.owner)
            {
                case OwnerKind.Component: parts.Add(Loc.F("Built at upload ({0})", f.ownerName)); break;
                case OwnerKind.Generated: parts.Add(Loc.F("Made by {0}", f.ownerName)); break;
                case OwnerKind.System: parts.Add(Loc.F("System: {0}", f.ownerName)); break;
                default: if (f.ownerName.Length > 0) parts.Add(f.ownerName); break;
            }
            if (f.syncedBits > 0) parts.Add(Cost(f));
            return string.Join("  ·  ", parts);
        }

        // Whole sentences per count, so a translation never has to glue a number onto a noun.
        static string Describe(Changes c)
        {
            var parts = new List<string>();
            int n;
            if ((n = c.gameObjects) > 0) parts.Add(n == 1 ? Loc.T("shows or hides 1 part") : Loc.F("shows or hides {0} parts", n));
            if ((n = c.blendshapes) > 0) parts.Add(n == 1 ? Loc.T("moves 1 shape key") : Loc.F("moves {0} shape keys", n));
            if ((n = c.colour) > 0) parts.Add(n == 1 ? Loc.T("changes colour on 1 setting") : Loc.F("changes colour on {0} settings", n));
            if ((n = c.visibility) > 0) parts.Add(n == 1 ? Loc.T("changes 1 material look") : Loc.F("changes {0} material looks", n));
            if ((n = c.texture) > 0) parts.Add(n == 1 ? Loc.T("changes 1 texture") : Loc.F("changes {0} textures", n));
            if ((n = c.otherProps) > 0) parts.Add(n == 1 ? Loc.T("changes 1 material setting") : Loc.F("changes {0} material settings", n));
            if ((n = c.swaps) > 0) parts.Add(n == 1 ? Loc.T("swaps 1 material") : Loc.F("swaps {0} materials", n));
            if ((n = c.components) > 0) parts.Add(n == 1 ? Loc.T("switches 1 component") : Loc.F("switches {0} components", n));
            if ((n = c.transforms) > 0) parts.Add(n == 1 ? Loc.T("moves 1 object") : Loc.F("moves {0} objects", n));
            return string.Join(", ", parts.Take(3));
        }

        static string ControlWord(Vrc.MenuControl c)
        {
            switch (c.type)
            {
                case Vrc.Toggle: return Loc.T("switch");
                case Vrc.Button: return Loc.T("button");
                case Vrc.SubMenu: return Loc.T("folder");
                case Vrc.Radial: return Loc.T("slider");
                case Vrc.TwoAxis: return Loc.T("joystick (2 directions)");
                default: return Loc.T("joystick (4 directions)");
            }
        }

        // ---- the row's ⋯ menu ---------------------------------------------------------------------------------

        Transform HandsOffRoot => _descriptor != null ? _descriptor.transform : AvistryContext.CurrentAvatar;

        bool SwitchHandsOff(Feature f) => f != null && AgentApi.IsHandsOff(HandsOffRoot, AgentApi.HandsOffSwitch, f.id);

        void FillRowMenu(GenericMenu m, Feature f)
        {
            string why;
            if (!f.hidden && !f.IsSystem && TryKind(f) && !IsTrying(f) && _tryWhy.TryGetValue(f, out var tryWhy) && !string.IsNullOrEmpty(tryWhy))
                StudioGUI.AddItem(m, Loc.T("Try on avatar"), false, tryWhy, null);
            bool canSettings = FeatureActions.CanEditSettings(f, out why);
            StudioGUI.AddItem(m, Loc.T("Settings..."), canSettings, why, () => OpenSettings(f));
            if (f.hidden) m.AddItem(new GUIContent(Loc.T("Bring back")), false, () => RunAction(g => FeatureActions.BringBack(g, f)));
            else
            {
                bool canHide = FeatureActions.CanHide(f, out why);
                StudioGUI.AddItem(m, Loc.T("Hide from the menu"), canHide, why, () => RunAction(g => FeatureActions.Hide(g, f)));
            }
            StudioGUI.AddItem(m, Loc.T("Select in Hierarchy"), HasObjects(f), Loc.T("This one does not point at a part of the avatar."), () => ShowOnAvatar(f));
            bool hasFinding = _findingOf.TryGetValue(f, out var finding);
            StudioGUI.AddItem(m, Loc.T("Show in Checks"), hasFinding, Loc.T("Nothing to check here."), () =>
            {
                Apply("Checks", "check:" + finding.Address);
            });
            bool locked = SwitchHandsOff(f);
            m.AddItem(new GUIContent(locked ? Loc.T("Let the AI helper change this") : Loc.T("Hands off for the AI helper"), Loc.T("The AI helper can still see this switch, but cannot change it.")), false, () =>
            {
                AgentApi.SetHandsOff(HandsOffRoot, AgentApi.HandsOffSwitch, new[] { f.id }, Vrc.Plain(f.label) ?? f.label, null, !locked);
                Repaint();
            });
            m.AddSeparator("");
            bool canRemove = FeatureActions.CanRemove(f, out why);
            StudioGUI.AddItem(m, Loc.T("Remove..."), canRemove, why, () => RunAction(g => FeatureActions.Remove(g, f)));
            if (!_advanced) return;
            m.AddSeparator("");
            if (FeaturePlayTest.Applies(f))
            {
                if (FeaturePlayTest.IsMa(f))
                    StudioGUI.AddItem(m, Loc.T("Try in Modular Avatar"), FeaturePlayTest.CanOpenReactionDebugger(f, out why), why,
                        () => FeaturePlayTest.OpenReactionDebuggerLater(f, ok => { if (!ok) Notify(Loc.T("Could not open Modular Avatar's Reaction Debugger. Look for it in the GameObject > Modular Avatar menu."), MessageType.Warning); }));
                StudioGUI.AddItem(m, Loc.T("Test in Play mode..."), FeaturePlayTest.CanPlayTest(_graph.root, out why), why, () => RunAction(g => FeaturePlayTest.Run(g, f, true)));
            }
            bool open = _expanded.Contains(f.id);
            m.AddItem(new GUIContent(Loc.T("Show details")), open, () => { if (open) _expanded.Remove(f.id); else _expanded.Add(f.id); Repaint(); });
            var fix = MaterialsToMark(f);
            string mark = Loc.T("Mark as animated");
            if (fix.Count == 0) StudioGUI.AddItem(m, mark, false, Loc.T("Nothing to mark for this one."), null);
            else if (fix.Count == 1) m.AddItem(new GUIContent(mark), false, () => RunAction(g => FeatureActions.FixSliders(g, fix[0])));
            else foreach (var mat in fix) { var one = mat; m.AddItem(new GUIContent(mark + "/" + one.name), false, () => RunAction(g => FeatureActions.FixSliders(g, one))); }
        }

        void EnsureMats()
        {
            if (!_matsDirty) return;
            _matsDirty = false;
            BuildMaterials();
            // The first card starts open; after that the flags are the user's.
            if (!_matInit && _mats.Count > 0) { _matInit = true; _matOpen.Add(_mats[0].material); }
        }

        // Poiyomi materials where this switch changes a setting that stops working after locking.
        List<Material> MaterialsToMark(Feature f)
        {
            EnsureMats();
            return _mats.Where(v => v.NeedsFix && v.rows.Any(r => r.owner == f && r.state != HitState.Works)).Select(v => v.material).ToList();
        }

        static bool HasObjects(Feature f) =>
            f.bindings.Any(b => b.gameObject != null || b.renderer != null) || f.components.Any(c => c != null);

        void ShowOnAvatar(Feature f)
        {
            var objs = f.bindings.Select(b => b.gameObject != null ? (UnityEngine.Object)b.gameObject : b.renderer).Where(o => o != null).Distinct().ToList();
            if (objs.Count == 0) objs = f.components.Where(c => c != null).Select(c => (UnityEngine.Object)c.gameObject).Distinct().ToList();
            if (objs.Count == 0) { Notify(Loc.T("This one does not point at a part of the avatar.")); return; }
            Selection.objects = objs.ToArray();
            EditorGUIUtility.PingObject(objs[0]);
        }

        // ---- details ------------------------------------------------------------------------------------------

        void BeginInset()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(20f);
            GUILayout.BeginVertical();
        }

        static void EndInset()
        {
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        // Opens in place under its row: what it changes, how it sits in the menu, and (closed) the technical side.
        void DrawDetails(Feature f)
        {
            BeginInset();
            string why;
            StudioGUI.SubHead(Loc.T("Changes"));
            string what = Describe(f.changes);
            GUILayout.Label(what.Length > 0 ? KindWord(f) + ": " + what : KindWord(f), EditorStyles.miniLabel);
            if (!f.hidden && !FeatureActions.CanHide(f, out why)) GUILayout.Label(why, StudioGUI.Hint);
            var parts = f.bindings.Where(b => b.gameObject != null).Select(b => b.gameObject).Distinct().ToList();
            foreach (var go in parts.Take(12))
                StudioGUI.ObjectName(go.name, go, EditorStyles.miniLabel, null, GUILayout.MinWidth(40));
            if (parts.Count > 12) GUILayout.Label(Loc.F("and {0} more", parts.Count - 12), StudioGUI.Hint);

            StudioGUI.SubHead(Loc.T("Menu and links"));
            foreach (var c in f.controls) GUILayout.Label(Loc.F("In the menu: {0} ({1})", c.path, ControlWord(c)), EditorStyles.miniLabel);
            if (f.controls.Count == 0) GUILayout.Label(Loc.T("Not in any menu."), EditorStyles.miniLabel);
            // In-window jumps: the history records them, so Back returns to this switch.
            foreach (var e in f.links)
                if (e.to != null) { var to = e.to; StudioGUI.Link(Loc.F("Also sets: {0}", to.label), () => JumpToFeature(to), null, EditorStyles.miniLabel, GUILayout.MinWidth(40)); }
            foreach (var e in f.linkedFrom)
                if (e.to != null) { var to = e.to; StudioGUI.Link(Loc.F("Set by: {0}", to.label), () => JumpToFeature(to), null, EditorStyles.miniLabel, GUILayout.MinWidth(40)); }
            foreach (var c in f.components)
            {
                if (c == null) continue;
                StudioGUI.ObjectName(Loc.F("Built by {0} on '{1}'", c.GetType().Name, c.gameObject.name), c.gameObject, EditorStyles.miniLabel, null, GUILayout.MinWidth(40));
            }
            if (f.builtAtUpload && f.owner == OwnerKind.Component && f.components.Any(c => c != null && !c.GetType().FullName.StartsWith("nadena.dev.modular_avatar.", StringComparison.Ordinal)))
                GUILayout.Label(Loc.T("Built at upload. Edit it in VRCFury."), StudioGUI.Hint);

            bool tech = _techOpen.Contains(f.id);
            bool now = StudioGUI.Foldout(tech, new GUIContent(Loc.T("Technical")));
            if (now != tech) { if (now) _techOpen.Add(f.id); else _techOpen.Remove(f.id); }
            if (now) DrawTechnical(f);
            EndInset();
        }

        void DrawTechnical(Feature f)
        {
            foreach (var p in f.parameters)
            {
                var e = p.entry;
                if (e == null) GUILayout.Label(Loc.F("Value {0}: not in the value list", p.name), EditorStyles.miniLabel);
                else StudioGUI.ObjectName(Loc.F("Value {0}: {1}, starts at {2}, {3}, {4}, {5} bits", p.name, e.TypeName, e.defaultValue, e.saved ? Loc.T("remembered") : Loc.T("not remembered"), e.synced ? Loc.T("synced") : Loc.T("not synced"), e.Bits),
                    _paramsAsset, EditorStyles.miniLabel, null, GUILayout.MinWidth(40));
            }
            foreach (var ln in f.layers)
                GUILayout.Label(Loc.F("Layer {0}: {1} states, Write Defaults on in {2}, off in {3}", ln.Label, ln.states.Count, ln.wdOn, ln.wdOff), EditorStyles.miniLabel);
            foreach (var c in f.clips.Take(12))
            {
                string text = Loc.F("Clip {0}: {1} changes", c.name, c.bindings.Count);
                if (c.clip != null) StudioGUI.ObjectName(text, c.clip, EditorStyles.miniLabel, null, GUILayout.MinWidth(40));
                else GUILayout.Label(text, EditorStyles.miniLabel);
            }
            if (f.clips.Count > 12) GUILayout.Label(Loc.F("and {0} more clips", f.clips.Count - 12), StudioGUI.Hint);
        }
    }
}

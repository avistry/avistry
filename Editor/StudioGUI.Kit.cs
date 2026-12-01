using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The shared building blocks of the page skeleton: Card, SubHead, Banner, NotesRow, Segmented, the menu buttons,
    // the page frame and the one-line text helpers. Every "what is drawn" decision here comes from the arguments or
    // from the rect width, never from hover, so Layout and Repaint always see the same controls.
    static partial class StudioGUI
    {
        internal const float PageGutter = 10f;
        const float OverflowW = 22f, OverflowH = 18f, BannerH = 24f;

        // One-line styles. They are rebuilt when the editor skin flips because their colours depend on it.
        static GUIStyle s_oneLine, s_oneLineHint, s_pageTitle, s_pagePad, s_subHead, s_segLabel, s_bannerText, s_bannerMark;
        static bool s_kitPro;

        static void KitSkinCheck()
        {
            if (s_oneLine != null && s_kitPro == Pro) return;
            s_kitPro = Pro;
            s_oneLine = new GUIStyle(EditorStyles.miniLabel) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            s_oneLineHint = new GUIStyle(Hint) { wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            s_pageTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, wordWrap = false, clipping = TextClipping.Clip };
            s_pagePad = new GUIStyle { padding = new RectOffset((int)PageGutter, (int)PageGutter, 8, 8) };
            s_subHead = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = TextDim }, margin = new RectOffset(0, 0, 0, 2) };
            // White base so the caller's content colour is the text colour; the mini label's own grey made inactive cells look disabled.
            s_segLabel = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, wordWrap = false, normal = { textColor = Color.white } };
            s_bannerText = new GUIStyle(EditorStyles.label) { fontSize = 12, wordWrap = false, clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
            s_bannerMark = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(), clipping = TextClipping.Overflow, normal = { textColor = Color.white } };
        }

        static GUIStyle OneLine { get { KitSkinCheck(); return s_oneLine; } }
        static GUIStyle OneLineHint { get { KitSkinCheck(); return s_oneLineHint; } }
        static GUIStyle PageTitleStyle { get { KitSkinCheck(); return s_pageTitle; } }
        static GUIStyle PagePad { get { KitSkinCheck(); return s_pagePad; } }
        static GUIStyle SubHeadStyle { get { KitSkinCheck(); return s_subHead; } }
        static GUIStyle BannerMarkStyle { get { KitSkinCheck(); return s_bannerMark; } }
        static GUIStyle BannerText { get { KitSkinCheck(); return s_bannerText; } }
        static GUIStyle SegLabel { get { KitSkinCheck(); return s_segLabel; } }

        static readonly Dictionary<(string, int, int), string> s_fitCache = new Dictionary<(string, int, int), string>();

        // Ellipsize is a binary search over CalcSize, so the result is remembered per text, width and style.
        internal static string Fit(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var key = (text, Mathf.FloorToInt(width), style.GetHashCode());
            if (s_fitCache.TryGetValue(key, out string fitted)) return fitted;
            if (s_fitCache.Count > 512) s_fitCache.Clear();
            return s_fitCache[key] = Ellipsize(text, style, width);
        }

        static readonly GUIContent s_tipOnly = new GUIContent();

        // Unity shows no tooltip on a greyed control, so the reason rides on an invisible label over it.
        internal static void TipOver(Rect r, string tooltip)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(tooltip)) return;
            s_tipOnly.text = "";
            s_tipOnly.tooltip = tooltip;
            GUI.Label(r, s_tipOnly, GUIStyle.none);
        }

        // ---- Card ----

        static readonly HashSet<string> s_cardsOpened = new HashSet<string>();

        // The only container. Title, one-line state summary, optional (i) and optional ⋯. Always call EndCard.
        // primary opens the card once per editor session, then leaves the open flag to the user.
        internal static bool Card(ref bool open, string title, string summary = null, string learnId = null, Action<GenericMenu> menu = null, bool primary = false)
        {
            if (primary && Event.current.type == EventType.Layout && !string.IsNullOrEmpty(title) && s_cardsOpened.Add(title))
            {
                string key = "Avistry.Card.Opened." + title;
                if (!SessionState.GetBool(key, false)) { SessionState.SetBool(key, true); open = true; }
            }
            var r = EditorGUILayout.BeginVertical(GroupStyle);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, GroupBg);
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), HeaderLine);
            }
            var tr = GUILayoutUtility.GetRect(0, 24f, GUILayout.ExpandWidth(true));
            bool hasMenu = menu != null;
            bool info = !string.IsNullOrEmpty(learnId) && Glossary.Get(learnId) != null;
            float reserve = (hasMenu ? OverflowW + 2f : 0f) + (info ? InfoHit + 2f : 0f);
            var hit = new Rect(tr.x, tr.y, Mathf.Max(0f, tr.width - reserve), tr.height);
            open = FoldoutWithDetail(hit, open, title, summary, null);
            float right = tr.xMax;
            if (hasMenu)
            {
                OverflowButton(new Rect(right - OverflowW, tr.y, OverflowW, tr.height), menu);
                right -= OverflowW + 2f;
            }
            if (info) DrawInfo(new Rect(right - InfoHit, tr.center.y - InfoHit * 0.5f, InfoHit, InfoHit), learnId);
            return open;
        }

        internal static void EndCard() => EditorGUILayout.EndVertical();

        // Level three of the hierarchy: an unframed heading inside a card.
        internal static void SubHead(string title)
        {
            GUILayout.Space(6);
            GUILayout.Label(title, SubHeadStyle);
        }

        // ---- Banner and notes ----

        internal enum BannerKind { Info, Warning, Problem, Success }

        static Color BannerTint(BannerKind k) => k switch
        {
            BannerKind.Problem => Danger,
            BannerKind.Warning => Accent,
            BannerKind.Success => Good,
            _ => InfoBlue,
        };

        static string BannerMark(BannerKind k) => k switch
        {
            BannerKind.Problem => "✕",
            BannerKind.Warning => "!",
            BannerKind.Success => "✓",
            _ => "i",
        };

        // One line, one optional action. The full text is the tooltip when the line is cut.
        internal static bool Banner(BannerKind kind, string text, string actionLabel = null, string learnId = null, string tooltip = null) =>
            BannerCore(kind, text, actionLabel, learnId, tooltip, null, out _);

        // The same line with a × cell at the right edge: the one way to say "not now" without choosing the action.
        internal static bool Banner(BannerKind kind, string text, string actionLabel, string dismissTip, out bool dismissed, string tooltip = null) =>
            BannerCore(kind, text, actionLabel, null, tooltip, dismissTip ?? Loc.T("Dismiss"), out dismissed);

        static bool BannerCore(BannerKind kind, string text, string actionLabel, string learnId, string tooltip, string dismissTip, out bool dismissed)
        {
            dismissed = false;
            var r = GUILayoutUtility.GetRect(0, BannerH, GUILayout.ExpandWidth(true));
            GUILayout.Space(2);
            var tint = BannerTint(kind);
            if (Event.current.type == EventType.Repaint)
            {
                var fill = tint; fill.a = 0.14f;
                var line = tint; line.a = 0.7f;
                DrawRoundedBox(r, fill, line, 4f);
            }
            float right = r.xMax - 3f;
            bool clicked = false;
            if (dismissTip != null)
            {
                var xr = new Rect(right - 20f, r.y + 2f, 20f, r.height - 4f);
                dismissed = GUI.Button(xr, new GUIContent("×", dismissTip), EditorStyles.miniButton);
                right = xr.x - 4f;
            }
            if (!string.IsNullOrEmpty(actionLabel))
            {
                float w = Mathf.Min(r.width * 0.5f, Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(actionLabel)).x) + 12f);
                var br = new Rect(right - w, r.y + 2f, w, r.height - 4f);
                clicked = GUI.Button(br, new GUIContent(actionLabel, tooltip), EditorStyles.miniButton);
                right = br.x - 4f;
            }
            if (!string.IsNullOrEmpty(learnId) && Glossary.Get(learnId) != null)
            {
                DrawInfo(new Rect(right - InfoHit, r.center.y - InfoHit * 0.5f, InfoHit, InfoHit), learnId);
                right -= InfoHit + 2f;
            }
            if (Event.current.type == EventType.Repaint)
            {
                var markRect = new Rect(r.x + 4f, r.y, 14f, r.height);
                var old = GUI.contentColor;
                GUI.contentColor = Pro ? tint : Color.Lerp(tint, Color.black, 0.4f);
                GUI.Label(markRect, BannerMark(kind), BannerMarkStyle);
                GUI.contentColor = old;
                var tr = new Rect(markRect.xMax + 2f, r.y, Mathf.Max(0f, right - markRect.xMax - 2f), r.height);
                string shown = Fit(text, BannerText, tr.width);
                bool cut = shown != text;
                GUI.Label(tr, new GUIContent(shown, cut ? (string.IsNullOrEmpty(tooltip) ? text : text + "\n" + tooltip) : tooltip), BannerText);
            }
            return clicked;
        }

        internal struct Note
        {
            public string text, tooltip;
            public Check state;
            public string actionLabel;
            public Action action;
        }

        // Replaces stacked CheckRows: nothing when empty, one "Notes (n)" line when closed. Problems do not belong here.
        internal static void NotesRow(ref bool open, IList<Note> notes, string label = null, float height = 20f, float indent = 0f)
        {
            if (notes == null || notes.Count == 0) return;
            var row = GUILayoutUtility.GetRect(0, height, GUILayout.ExpandWidth(true));
            row.xMin += indent;
            int id = GUIUtility.GetControlID(FocusType.Keyboard, row);
            open = DisclosureInput(row, open, id, out bool focused, out bool hover);
            if (Event.current.type == EventType.Repaint)
            {
                // A footnote, not a card: no box, caption colour, the arrow is part of the text.
                GUI.Label(new Rect(row.x + 2f, row.y, row.width - 2f, row.height),
                    (open ? "▾ " : "▸ ") + (label ?? Loc.T("Notes")) + " (" + notes.Count + ")", Hint);
                if (focused) DrawRoundedBorder(row, CardAccent, 4f);
                if (GUI.enabled) EditorGUIUtility.AddCursorRect(row, MouseCursor.Link);
            }
            if (!open) return;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                string mark = n.state == Check.Ok ? "✓" : n.state == Check.Problem ? "✕" : "!";
                var col = n.state == Check.Ok ? Good : n.state == Check.Problem ? Danger : Accent;
                using (new EditorGUILayout.HorizontalScope())
                {
                    var old = GUI.contentColor;
                    GUI.contentColor = col;
                    GUILayout.Label(mark, EditorStyles.boldLabel, GUILayout.Width(16));
                    GUI.contentColor = old;
                    GUILayout.Label(new GUIContent(n.text, n.tooltip), CheckLabel, GUILayout.MinWidth(20));
                    if (!string.IsNullOrEmpty(n.actionLabel) && GUILayout.Button(n.actionLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        n.action?.Invoke();
                }
            }
        }

        // ---- Segmented ----

        internal static int Segmented(int current, GUIContent[] cells, bool[] enabled = null, float height = 22f, params GUILayoutOption[] options)
        {
            var opts = new GUILayoutOption[(options?.Length ?? 0) + 1];
            opts[0] = GUILayout.ExpandWidth(true);
            if (options != null) Array.Copy(options, 0, opts, 1, options.Length);
            var r = GUILayoutUtility.GetRect(0, height, opts);
            return Segmented(r, current, cells, enabled);
        }

        // Equal-width cells. A disabled cell keeps its tooltip as the reason; labels never change with width.
        internal static int Segmented(Rect r, int current, GUIContent[] cells, bool[] enabled = null)
        {
            if (cells == null || cells.Length == 0) return current;
            float w = r.width / cells.Length;
            int result = current;
            for (int i = 0; i < cells.Length; i++)
            {
                var cell = new Rect(r.x + i * w + 1f, r.y, w - 2f, r.height);
                bool on = enabled == null || i >= enabled.Length || enabled[i];
                bool prev = GUI.enabled;
                GUI.enabled = prev && on;
                bool click = KeyboardButton(cell, 61100 + i, out bool hover, out bool focus);
                GUI.enabled = prev;
                if (Event.current.type == EventType.Repaint)
                {
                    bool sel = i == current;
                    var border = sel || hover ? CardAccent : CardBorder;
                    var fill = sel ? CardTryFill : hover ? TabActiveBg : CardInset;
                    DrawRoundedBox(cell, fill, border, 4f);
                    if (focus) DrawRoundedBorder(new Rect(cell.x + 2f, cell.y + 2f, cell.width - 4f, cell.height - 4f), CardBarWhat, 3f);
                    var old = GUI.contentColor;
                    var c = sel ? CardAccent : CardText;
                    if (!on) c.a = 0.45f;
                    GUI.contentColor = c;
                    GUI.Label(cell, cells[i].text, SegLabel);
                    GUI.contentColor = old;
                }
                TipOver(cell, string.IsNullOrEmpty(cells[i].tooltip) ? cells[i].text : cells[i].tooltip);
                if (click && on && i != current) { result = i; GUI.changed = true; }
            }
            return result;
        }

        // ---- Menu buttons ----

        // A dropdown that builds its menu when clicked. Returns true on the click that opened it.
        internal static bool MenuButton(GUIContent label, Action<GenericMenu> fill, GUIStyle style = null, params GUILayoutOption[] options)
        {
            style ??= EditorStyles.miniPullDown;
            var r = GUILayoutUtility.GetRect(label, style, options);
            if (!EditorGUI.DropdownButton(r, label, FocusType.Keyboard, style)) return false;
            var menu = new GenericMenu();
            fill?.Invoke(menu);
            menu.DropDown(r);
            return true;
        }

        // The main part returns true; the arrow part opens the menu of the other ways to do it.
        internal static bool SplitButton(GUIContent main, Action<GenericMenu> fill, bool primary = false, float height = 26f)
        {
            const float arrowW = 24f;
            var r = GUILayoutUtility.GetRect(0, height, GUILayout.ExpandWidth(true));
            var mainRect = new Rect(r.x, r.y, Mathf.Max(0f, r.width - arrowW), r.height);
            var arrowRect = new Rect(mainRect.xMax, r.y, arrowW, r.height);
            bool clicked = GUI.Button(mainRect, main, primary ? PrimaryStyle(height) : GUI.skin.button);
            if (GUI.Button(arrowRect, new GUIContent("", Loc.T("More ways to do this")), primary ? PrimaryStyle(height) : GUI.skin.button))
            {
                var menu = new GenericMenu();
                fill?.Invoke(menu);
                menu.DropDown(arrowRect);
            }
            if (Event.current.type == EventType.Repaint) DrawChevronDown(arrowRect);
            return clicked;
        }

        static readonly Vector3[] s_chevron = new Vector3[3];

        static void DrawChevronDown(Rect r)
        {
            Vector3 c = r.center;
            s_chevron[0] = c + new Vector3(-3.5f, -1.5f);
            s_chevron[1] = c + new Vector3(0f, 2f);
            s_chevron[2] = c + new Vector3(3.5f, -1.5f);
            using (new Handles.DrawingScope(EditorStyles.label.normal.textColor)) Handles.DrawAAPolyLine(2f, s_chevron);
        }

        // The one "more actions" control: a fixed 22x18 ⋯ everywhere. A null menu keeps the column but draws nothing.
        internal static void OverflowButton(Rect r, Action<GenericMenu> fill)
        {
            var b = new Rect(r.center.x - OverflowW * 0.5f, r.center.y - OverflowH * 0.5f, OverflowW, OverflowH);
            if (fill == null) return; // no invisible tab stop where nothing is drawn
            bool click = KeyboardButton(b, 61200, out bool hover, out bool focus);
            if (Event.current.type == EventType.Repaint)
            {
                if (hover || focus) DrawRounded(b, Color.Lerp(HeaderBg, CardAccent, .2f), 4f);
                if (focus) DrawRoundedBorder(b, CardAccent, 4f);
                var dot = CardText;
                for (int i = -1; i <= 1; i++)
                    EditorGUI.DrawRect(new Rect(b.center.x + i * 5f - 1.5f, b.center.y - 1.5f, 3f, 3f), dot);
            }
            TipOver(b, Loc.T("More actions"));
            if (!click) return;
            var menu = new GenericMenu();
            fill(menu);
            menu.DropDown(b);
        }

        internal static Rect OverflowButton(Action<GenericMenu> fill)
        {
            var r = GUILayoutUtility.GetRect(OverflowW, OverflowH, GUILayout.Width(OverflowW), GUILayout.Height(OverflowH));
            OverflowButton(r, fill);
            return r;
        }

        // A disabled item always says why, in brackets, so nothing is greyed out without a reason.
        internal static void AddItem(GenericMenu m, string path, bool enabled, string whyNot, GenericMenu.MenuFunction fn, bool on = false)
        {
            if (enabled) { m.AddItem(new GUIContent(path), on, fn); return; }
            string label = string.IsNullOrEmpty(whyNot) ? path : path + " (" + NoSubmenuText(whyNot.TrimEnd('.')) + ")";
            m.AddDisabledItem(new GUIContent(label), on);
        }

        // A slash would turn the reason into a sub-menu.
        static string NoSubmenuText(string s) => s.Replace('/', '∕');

        // ---- One-line text ----

        internal static void HintLine(string line, string tooltip = null)
        {
            var r = GUILayoutUtility.GetRect(0, 16f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(line)) return;
            string shown = Fit(line, OneLineHint, r.width);
            GUI.Label(r, new GUIContent(shown, tooltip ?? (shown != line ? line : null)), OneLineHint);
        }

        // The status bar and Scene hints keep their first clauses; the full list lives in Help > Keyboard shortcuts.
        internal static string CapClauses(string hint, int max = 2)
        {
            if (string.IsNullOrEmpty(hint) || max <= 0) return hint;
            const string sep = " · ";
            int end = 0;
            for (int i = 0; i < max; i++)
            {
                int next = hint.IndexOf(sep, end, StringComparison.Ordinal);
                if (next < 0) return hint;
                if (i == max - 1) return hint.Substring(0, next);
                end = next + sep.Length;
            }
            return hint;
        }

        // "Show 3 more parts" / "Show fewer". Returns true on the click that flipped it; nothing is drawn when there is nothing hidden.
        internal static bool ShowMore(ref bool expanded, int hiddenCount, string noun)
        {
            if (hiddenCount <= 0) return false;
            bool clicked;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                clicked = GUILayout.Button(expanded ? Loc.T("Show fewer") : Loc.F("Show {0} more {1}", hiddenCount, noun), EditorStyles.miniButton, GUILayout.ExpandWidth(false));
                GUILayout.FlexibleSpace();
            }
            if (clicked) expanded = !expanded;
            return clicked;
        }

        // ---- Blocking states ----

        // EmptyState with a disabled button that says why. The one-button look stays the same.
        internal static bool EmptyState(string title, string body, string button, string whyNot)
        {
            bool clicked = false;
            GUILayout.Space(12);
            var r = EditorGUILayout.BeginVertical(HelpEmptyBox);
            if (Event.current.type == EventType.Repaint)
            {
                var fill = TextDim; fill.a = 0.08f;
                DrawRounded(r, fill, 6f);
            }
            GUILayout.Label(title, HelpCentreTitle);
            GUILayout.Label(body, HelpCentreBody);
            if (button != null)
            {
                GUILayout.Space(6);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    clicked = ButtonWhy(new GUIContent(button), whyNot, null, GUILayout.Height(24), GUILayout.ExpandWidth(false));
                    GUILayout.FlexibleSpace();
                }
            }
            EditorGUILayout.EndVertical();
            return clicked;
        }

        static double s_spinRepaint;
        static GUIStyle s_loadingStyle;
        static bool s_loadingPro;

        internal static void LoadingState(string label, System.Action repaint = null)
        {
            GUILayout.Space(12);
            var r = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint) return;
            int frame = (int)(EditorApplication.timeSinceStartup * 10.0) % 12;
            var tex = EditorGUIUtility.IconContent("WaitSpin" + frame.ToString("00")).image;
            s_loadingStyle ??= new GUIStyle(HelpCentreBody) { alignment = TextAnchor.MiddleCenter };
            if (s_loadingPro != Pro) { s_loadingPro = Pro; s_loadingStyle = new GUIStyle(HelpCentreBody) { alignment = TextAnchor.MiddleCenter }; }
            GUI.Label(r, new GUIContent(" " + label, tex), s_loadingStyle);
            // Repaint a few times a second so the spinner turns without a timer in every caller.
            if (EditorApplication.timeSinceStartup - s_spinRepaint > 0.08)
            {
                s_spinRepaint = EditorApplication.timeSinceStartup;
                // Only the window that is loading; the Scene and Game views have nothing to turn.
                var target = repaint;
                if (target == null && EditorWindow.focusedWindow != null) target = EditorWindow.focusedWindow.Repaint;
                if (target != null) EditorApplication.delayCall += () => target();
            }
        }

        // "Pick your avatar" with one button. Returns true when it changed the current avatar.
        internal static bool NoAvatarState()
        {
            var selected = ModuleBar.SelectedAvatar();
            bool clicked = EmptyState(Loc.T("Pick your avatar"), Loc.T("Avistry works on one avatar at a time."),
                Loc.T("Use the selected avatar"), selected == null ? Loc.T("Select your avatar in the Hierarchy first.") : null);
            if (!clicked || selected == null) return false;
            AvistryContext.SetCurrentAvatar(selected);
            return true;
        }

        // Brings every first-run tip back. The keys are the ones tips have used so far plus any tip drawn this session.
        static readonly string[] s_knownIntroKeys =
            { "Avistry.Intro.Create", "Avistry.Intro.Modules", "Avistry.Intro.Performance", "Avistry.Features.FirstRunDone" };

        internal static void ResetIntros()
        {
            foreach (var k in s_knownIntroKeys) SetIntroHidden(k, false);
            foreach (var k in new List<string>(s_introHidden.Keys)) SetIntroHidden(k, false);
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        // ---- Page frame ----

        const float PageMaxWidth = 900f;

        // One title, hint, gutter and scroll recipe for the pages that are not tabs.
        internal static void BeginPage(ref Vector2 scroll, string title = null, string hint = null, Action rightSlot = null, float maxWidth = 0f)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            // Every page, module or not, stops at the same readable width, so switching modules does not move the edges.
            // A centred column: flexible space on both sides, so a wide window is not left-heavy.
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            GUILayout.BeginVertical(PagePad, GUILayout.ExpandWidth(true), GUILayout.MaxWidth(Mathf.Max(maxWidth, PageMaxWidth)));
            if (!string.IsNullOrEmpty(title) || rightSlot != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    // The module switcher names the page; only a sub-page passes a title.
                    if (!string.IsNullOrEmpty(title)) GUILayout.Label(title, PageTitleStyle, GUILayout.ExpandWidth(true));
                    else GUILayout.FlexibleSpace();
                    rightSlot?.Invoke();
                }
            }
            if (!string.IsNullOrEmpty(hint)) HintLine(hint);
        }

        internal static void EndPage()
        {
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
        }

        // ---- Toast strip ----

        internal enum ToastHit { None, Action, Undo, Close }

        internal struct ToastSpec
        {
            public string text;
            public MessageType type;
            public string actionLabel;
            public bool canUndo;
        }

        internal const float ToastHeight = 26f;

        // The one transient message. Text, one action, Undo and a close cross; the caller owns the timing.
        internal static ToastHit ToastStrip(Rect r, in ToastSpec t)
        {
            var tint = t.type == MessageType.Error ? Danger : t.type == MessageType.Warning ? Accent : InfoBlue;
            if (Event.current.type == EventType.Repaint)
            {
                var fill = tint; fill.a = Pro ? 0.28f : 0.2f;
                var line = tint; line.a = 0.8f;
                DrawRoundedBox(r, Color.Lerp(HeaderBg, fill, 0.8f), line, 4f);
            }
            var hit = ToastHit.None;
            float right = r.xMax - 3f;
            var close = new Rect(right - 20f, r.y + 3f, 20f, r.height - 6f);
            if (GUI.Button(close, new GUIContent("x", Loc.T("Dismiss")), EditorStyles.miniButton)) hit = ToastHit.Close;
            right = close.x - 3f;
            if (t.canUndo)
            {
                float w = Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(Loc.T("Undo"))).x) + 10f;
                var ur = new Rect(right - w, r.y + 3f, w, r.height - 6f);
                if (GUI.Button(ur, Loc.T("Undo"), EditorStyles.miniButton)) hit = ToastHit.Undo;
                right = ur.x - 3f;
            }
            if (!string.IsNullOrEmpty(t.actionLabel))
            {
                float w = Mathf.Min(r.width * 0.4f, Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(t.actionLabel)).x) + 10f);
                var ar = new Rect(right - w, r.y + 3f, w, r.height - 6f);
                if (GUI.Button(ar, t.actionLabel, EditorStyles.miniButton)) hit = ToastHit.Action;
                right = ar.x - 3f;
            }
            if (Event.current.type == EventType.Repaint)
            {
                var tr = new Rect(r.x + 8f, r.y, Mathf.Max(0f, right - r.x - 8f), r.height);
                string shown = Fit(t.text, OneLine, tr.width);
                GUI.Label(tr, new GUIContent(shown, shown != t.text ? t.text : null), OneLine);
            }
            return hit;
        }
    }
}

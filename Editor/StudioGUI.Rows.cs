using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The three row-shaped controls: ListRow, TabStrip and ToolRow. Control ids are created in the same order on every
    // event; only the drawing depends on the width, never which controls exist.
    static partial class StudioGUI
    {
        // ---- ListRow ----

        internal enum RowHit { None, Row, Primary }

        internal struct RowSpec
        {
            public string name, tooltip;
            public GUIContent icon;
            public string chip;
            public Color chipTint;
            public string rightText;
            public GUIContent primary;
            public bool primaryEnabled;
            public string primaryWhy;
            public Action<GenericMenu> menu;
            public bool selected;
            public float indent;
            public bool dim;
        }

        const float RowPrimaryW = 56f, RowOverflowW = 24f, RowIconW = 18f, RowWideAt = 240f;

        static GUIStyle s_rowRight;
        static GUIStyle RowRightStyle => s_rowRight ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip, wordWrap = false };

        // [icon][name][chip][rightText][primary][⋯]. The primary and ⋯ columns are always reserved so rows line up.
        // Read Event.current.modifiers on RowHit.Row for Ctrl/Shift selection.
        internal static RowHit ListRow(in RowSpec s, float height = 22f)
        {
            var r = GUILayoutUtility.GetRect(0, height, GUILayout.ExpandWidth(true));
            return ListRow(r, s);
        }

        internal static RowHit ListRow(Rect r, in RowSpec s)
        {
            var e = Event.current;
            var overflow = new Rect(r.xMax - RowOverflowW - 2f, r.y, RowOverflowW, r.height);
            var primary = new Rect(overflow.x - RowPrimaryW - 2f, r.y + Mathf.Max(0f, (r.height - 20f) * 0.5f), RowPrimaryW, Mathf.Min(20f, r.height));
            var body = Rect.MinMaxRect(r.x, r.y, Mathf.Max(r.x, primary.x - 2f), r.yMax);

            var hit = RowHit.None;
            bool click = KeyboardButton(body, 61300, out bool hover, out bool focus);
            if (click) hit = RowHit.Row;

            bool hasPrimary = s.primary != null && (!string.IsNullOrEmpty(s.primary.text) || s.primary.image != null);
            if (hasPrimary)
            {
                bool enabled = s.primaryEnabled && string.IsNullOrEmpty(s.primaryWhy);
                bool prev = GUI.enabled;
                GUI.enabled = prev && enabled;
                bool pc = GUI.Button(primary, new GUIContent(s.primary.text, s.primary.image, enabled ? s.primary.tooltip : null), EditorStyles.miniButton);
                GUI.enabled = prev;
                if (!enabled) TipOver(primary, s.primaryWhy);
                if (pc && enabled) hit = RowHit.Primary;
            }
            OverflowButton(overflow, s.menu);

            if (e.type != EventType.Repaint) return hit;

            if (s.selected) DrawRounded(body, RowActive, 3f);
            else if (hover) DrawRounded(body, new Color(1f, 1f, 1f, Pro ? 0.05f : 0.35f), 3f);
            if (focus) DrawRoundedBorder(body, CardAccent, 3f);

            float x = r.x + 4f + s.indent;
            if (s.icon != null && s.icon.image != null)
            {
                GUI.DrawTexture(new Rect(x, r.center.y - 8f, 16f, 16f), s.icon.image, ScaleMode.ScaleToFit);
                x += RowIconW;
            }
            bool wide = r.width >= RowWideAt;
            float right = body.xMax - 4f;
            if (wide && !string.IsNullOrEmpty(s.rightText))
            {
                float w = Mathf.Ceil(RowRightStyle.CalcSize(new GUIContent(s.rightText)).x) + 4f;
                GUI.Label(new Rect(right - w, r.y, w, r.height), s.rightText, RowRightStyle);
                right -= w + 4f;
            }
            if (wide && !string.IsNullOrEmpty(s.chip))
            {
                float w = EditorStyles.miniBoldLabel.CalcSize(new GUIContent(s.chip)).x + 12f;
                var cr = new Rect(right - w, r.center.y - 8f, w, 16f);
                var fill = s.chipTint; fill.a = 0.22f;
                var line = s.chipTint; line.a = 0.8f;
                DrawRoundedBox(cr, fill, line, 4f);
                var old = GUI.contentColor;
                GUI.contentColor = Pro ? s.chipTint : Color.Lerp(s.chipTint, Color.black, 0.45f);
                GUI.Label(cr, s.chip, HelpChipLabel);
                GUI.contentColor = old;
                right -= w + 4f;
            }
            var nameRect = Rect.MinMaxRect(x, r.y, Mathf.Max(x, right), r.yMax);
            string shown = Fit(s.name, RowLabel, nameRect.width);
            string tip = s.tooltip;
            if (shown != s.name) tip = string.IsNullOrEmpty(tip) ? s.name : s.name + "\n" + tip;
            if (!wide && (!string.IsNullOrEmpty(s.chip) || !string.IsNullOrEmpty(s.rightText)))
                tip = (string.IsNullOrEmpty(tip) ? "" : tip + "\n") + (s.chip + " " + s.rightText).Trim();
            // Only the name is dimmed, so the overflow button stays at full strength.
            var oldContent = GUI.contentColor;
            if (s.dim) GUI.contentColor = new Color(oldContent.r, oldContent.g, oldContent.b, oldContent.a * 0.55f);
            GUI.Label(nameRect, new GUIContent(shown, tip), RowLabel);
            GUI.contentColor = oldContent;
            return hit;
        }

        // ---- TabStrip ----

        internal enum TabBadge { None, Dot, Check, Count }

        internal struct TabDef
        {
            public int id;
            public string controlId, label, tooltip;
            public SelectGlyph? glyph;
            public string icon;
            public TabBadge badge;
            public int count;
            public Color badgeTint;
            public bool enabled;
            public string whyNot;
        }

        static readonly Dictionary<string, float> s_tabLabelWidth = new Dictionary<string, float>();

        static float TabLabelWidth(string label)
        {
            if (string.IsNullOrEmpty(label)) return 0f;
            if (!s_tabLabelWidth.TryGetValue(label, out float w))
            {
                if (s_tabLabelWidth.Count > 128) s_tabLabelWidth.Clear();
                s_tabLabelWidth[label] = w = TabLabel.CalcSize(new GUIContent(label)).x;
            }
            return w;
        }

        // Labels sit under the icon only when every label fits its cell, decided from the strip width and the
        // measured labels alone; otherwise every cell is an icon with its label in the tooltip.
        internal static bool TabLabelsFit(float width, TabDef[] tabs)
        {
            if (tabs == null || tabs.Length == 0) return true;
            float cell = width / tabs.Length - 4f;
            foreach (var t in tabs)
                if (TabLabelWidth(t.label) > cell) return false;
            return true;
        }

        // Returns the clicked tab's id, or currentId when nothing was clicked.
        internal static int TabStrip(Rect r, TabDef[] tabs, int currentId, bool packed = false)
        {
            if (tabs == null || tabs.Length == 0) return currentId;
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, TabBg);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), HeaderLine);
            }
            bool labels = !packed && TabLabelsFit(r.width, tabs);
            float w = r.width / tabs.Length;
            float[] widths = packed ? PackedWidths(r.width, tabs) : null;
            float cx = r.x;
            int result = currentId;
            for (int i = 0; i < tabs.Length; i++)
            {
                var t = tabs[i];
                var cell = packed ? new Rect(cx, r.y, widths[i], r.height) : new Rect(r.x + i * w, r.y, w, r.height);
                cx += cell.width;
                if (!string.IsNullOrEmpty(t.controlId)) Count(t.controlId, cell);
                bool active = t.id == currentId;
                bool prev = GUI.enabled;
                GUI.enabled = prev && t.enabled;
                bool click = KeyboardButton(cell, 61400 + i, out bool hover, out bool focus);
                GUI.enabled = prev;
                if (e.type == EventType.Repaint)
                {
                    if (active)
                    {
                        EditorGUI.DrawRect(new Rect(cell.x, cell.y, cell.width, cell.height - 1), TabActiveBg);
                        EditorGUI.DrawRect(new Rect(cell.x, cell.yMax - 3, cell.width, 3), Accent);
                    }
                    else if (hover) EditorGUI.DrawRect(new Rect(cell.x, cell.y, cell.width, cell.height - 1), new Color(1, 1, 1, 0.03f));
                    if (focus) DrawRoundedBorder(new Rect(cell.x + 2, cell.y + 2, cell.width - 4, cell.height - 6), CardAccent, 3f);

                    var old = GUI.color;
                    if (!t.enabled) GUI.color = new Color(1, 1, 1, 0.35f);
                    if (packed)
                    {
                        DrawPackedTab(cell, t, active);
                        GUI.color = old;
                        goto tabDrawn;
                    }
                    bool hasIcon = t.glyph.HasValue || !string.IsNullOrEmpty(t.icon);
                    var iconRect = labels
                        ? new Rect(cell.center.x - 8f, cell.y + 3f, 16f, 16f)
                        : new Rect(cell.center.x - 9f, cell.center.y - 10f, 18f, 18f);
                    // The badge owns the top-right corner; a narrow cell moves the icon left instead of covering it.
                    if (t.badge != TabBadge.None)
                    {
                        float clash = iconRect.xMax + 1f - BadgeRect(cell, t).x;
                        if (clash > 0f) iconRect.x -= Mathf.Min(clash, Mathf.Max(0f, iconRect.x - cell.x - 1f));
                    }
                    bool drawn = false;
                    if (t.glyph.HasValue) drawn = DrawToolGlyph(iconRect, t.glyph.Value, active ? CardAccent : CardText);
                    if (!drawn && !string.IsNullOrEmpty(t.icon))
                    {
                        var image = Icon(t.icon, "").image;
                        if (image != null) { GUI.DrawTexture(iconRect, image, ScaleMode.ScaleToFit); drawn = true; }
                    }
                    if (labels || !drawn)
                        GUI.Label(new Rect(cell.x + 1, labels && hasIcon ? cell.y + 19f : cell.y, cell.width - 2f, labels && hasIcon ? 14f : cell.height - 1f), t.label, TabLabel);
                    GUI.color = old;
                    DrawTabBadge(cell, t);
                }
                tabDrawn:
                string tip = string.IsNullOrEmpty(t.tooltip) ? t.label : t.tooltip;
                if (!labels && !string.IsNullOrEmpty(t.label) && tip != t.label) tip = t.label + "\n" + tip;
                if (!t.enabled && !string.IsNullOrEmpty(t.whyNot)) tip += "\n\n" + t.whyNot;
                TipOver(cell, tip);
                if (click && t.enabled) result = t.id;
            }
            return result;
        }

        static float[] s_packedW = new float[0];

        static float PackedBadgeW(in TabDef t)
        {
            switch (t.badge)
            {
                case TabBadge.Dot: return 12f;
                case TabBadge.Check: return 16f;
                case TabBadge.Count: return Mathf.Max(14f, EditorStyles.miniBoldLabel.CalcSize(new GUIContent(t.count > 99 ? "99+" : t.count.ToString())).x + 6f) + 4f;
            }
            return 0f;
        }

        // Content-width tabs packed to the left; a tab strip that is too wide shrinks every tab by the same factor.
        static float[] PackedWidths(float total, TabDef[] tabs)
        {
            if (s_packedW.Length != tabs.Length) s_packedW = new float[tabs.Length];
            float sum = 0f;
            for (int i = 0; i < tabs.Length; i++)
            {
                var t = tabs[i];
                float cw = TabLabelWidth(t.label) + 26f + PackedBadgeW(t);
                if (t.glyph.HasValue || !string.IsNullOrEmpty(t.icon)) cw += 20f;
                s_packedW[i] = cw;
                sum += cw;
            }
            if (sum > total && sum > 0f)
                for (int i = 0; i < tabs.Length; i++) s_packedW[i] *= total / sum;
            return s_packedW;
        }

        // [icon] label [badge] on one line, so the badge belongs to its tab.
        static void DrawPackedTab(Rect cell, in TabDef t, bool active)
        {
            float x = cell.x + 13f;
            if (t.glyph.HasValue || !string.IsNullOrEmpty(t.icon))
            {
                var iconRect = new Rect(x, cell.center.y - 9f, 18f, 18f);
                bool drawn = t.glyph.HasValue && DrawToolGlyph(iconRect, t.glyph.Value, active ? CardAccent : CardText);
                if (!drawn && !string.IsNullOrEmpty(t.icon))
                {
                    var image = Icon(t.icon, "").image;
                    if (image != null) GUI.DrawTexture(iconRect, image, ScaleMode.ScaleToFit);
                }
                x += 20f;
            }
            float lw = TabLabelWidth(t.label);
            GUI.Label(new Rect(x, cell.y, lw + 2f, cell.height - 1f), t.label, TabLabel);
            x += lw + 5f;
            var tint = t.badgeTint.a > 0f ? t.badgeTint : Accent;
            switch (t.badge)
            {
                case TabBadge.Dot:
                    DrawRounded(new Rect(x, cell.center.y - 4f, 7f, 7f), tint, 3.5f);
                    break;
                case TabBadge.Check:
                {
                    var old = GUI.contentColor;
                    GUI.contentColor = t.badgeTint.a > 0f ? t.badgeTint : Good;
                    GUI.Label(new Rect(x - 2f, cell.center.y - 8f, 16f, 14f), "✓", MiniRight);
                    GUI.contentColor = old;
                    break;
                }
                case TabBadge.Count:
                {
                    string n = t.count > 99 ? "99+" : t.count.ToString();
                    float bw = Mathf.Max(14f, EditorStyles.miniBoldLabel.CalcSize(new GUIContent(n)).x + 6f);
                    var br = new Rect(x - 1f, cell.center.y - 8f, bw, 14f);
                    DrawRounded(br, Color.Lerp(tint, Color.black, 0.35f), 7f);
                    var old = GUI.contentColor;
                    GUI.contentColor = Color.white;
                    GUI.Label(br, n, HelpChipLabel);
                    GUI.contentColor = old;
                    break;
                }
            }
        }

        static GUIStyle s_badgeText;
        static bool s_badgePro;

        static GUIStyle BadgeText
        {
            get
            {
                if (s_badgeText == null || s_badgePro != Pro)
                {
                    s_badgePro = Pro;
                    s_badgeText = new GUIStyle(HelpChipLabel) { fontSize = Mathf.Max(8, (HelpChipLabel.fontSize > 0 ? HelpChipLabel.fontSize : 10) - 1) };
                }
                return s_badgeText;
            }
        }

        static string BadgeCount(in TabDef t) => t.count > 99 ? "99+" : t.count.ToString();

        // The badge sits in the top-right corner of its cell, above the label line, never in the middle.
        static Rect BadgeRect(Rect cell, in TabDef t)
        {
            float w = 7f, h = 7f;
            if (t.badge == TabBadge.Check) { w = 10f; h = 12f; }
            else if (t.badge == TabBadge.Count) { w = Mathf.Max(12f, BadgeText.CalcSize(new GUIContent(BadgeCount(t))).x + 5f); h = 12f; }
            return new Rect(cell.xMax - w - 3f, cell.y + 2f, w, h);
        }

        static void DrawTabBadge(Rect cell, in TabDef t)
        {
            if (t.badge == TabBadge.None) return;
            var tint = t.badgeTint.a > 0f ? t.badgeTint : Accent;
            var br = BadgeRect(cell, t);
            switch (t.badge)
            {
                case TabBadge.Dot:
                    DrawRounded(br, tint, 3.5f);
                    break;
                case TabBadge.Check:
                {
                    var old = GUI.contentColor;
                    GUI.contentColor = t.badgeTint.a > 0f ? t.badgeTint : Good;
                    GUI.Label(br, "✓", BadgeText);
                    GUI.contentColor = old;
                    break;
                }
                case TabBadge.Count:
                {
                    DrawRounded(br, Color.Lerp(tint, Color.black, 0.35f), 6f);
                    var old = GUI.contentColor;
                    GUI.contentColor = Color.white;
                    GUI.Label(br, BadgeCount(t), BadgeText);
                    GUI.contentColor = old;
                    break;
                }
            }
        }

        // ---- ToolRow ----

        internal struct ToolDef
        {
            public int id;
            public SelectGlyph glyph;
            public GUIContent content;
            public string menuPath;
            public bool enabled;
            public string whyNot;
        }

        static int s_toolPick = int.MinValue, s_toolPickKey;
        static readonly List<int> s_toolVisible = new List<int>();

        static int ToolSetKey(ToolDef[] tools, int visibleCount)
        {
            int h = tools.Length * 31 + visibleCount;
            for (int i = 0; i < tools.Length; i++) h = h * 17 + tools[i].id;
            return h;
        }

        // A short palette plus "More ▾", so More options adds menu items instead of cells. The active tool is always
        // on screen: when it is not among the first visibleCount it takes the last visible cell. A pick from the
        // More menu arrives on the next Layout (menus run outside the GUI event), so call ToolRow early in the tab.
        internal static int ToolRow(int activeId, ToolDef[] tools, int visibleCount, float width) =>
            ToolRow(activeId, tools, visibleCount, width, null);

        // Same, but a pick from the More menu is also passed to onPick at once, outside the GUI event.
        internal static int ToolRow(int activeId, ToolDef[] tools, int visibleCount, float width, Action<int> onPick)
        {
            var r = GUILayoutUtility.GetRect(0, 28f, GUILayout.ExpandWidth(true));
            if (tools == null || tools.Length == 0) return activeId;
            if (width <= 0f) width = r.width;
            visibleCount = Mathf.Clamp(visibleCount, 1, tools.Length);
            int key = ToolSetKey(tools, visibleCount);
            int result = activeId;
            if (Event.current.type == EventType.Layout && s_toolPick != int.MinValue && s_toolPickKey == key)
            {
                result = s_toolPick;
                s_toolPick = int.MinValue;
            }

            s_toolVisible.Clear();
            int activeIndex = -1;
            for (int i = 0; i < tools.Length; i++) if (tools[i].id == activeId) activeIndex = i;
            for (int i = 0; i < visibleCount; i++) s_toolVisible.Add(i);
            if (activeIndex >= visibleCount) s_toolVisible[visibleCount - 1] = activeIndex;

            bool more = tools.Length > visibleCount;
            int cells = visibleCount + (more ? 1 : 0);
            float cw = Mathf.Min(56f, Mathf.Floor(width / cells));
            for (int c = 0; c < visibleCount; c++)
            {
                var t = tools[s_toolVisible[c]];
                var cell = new Rect(r.x + c * cw, r.y, cw - 2f, 26f);
                bool prev = GUI.enabled;
                GUI.enabled = prev && t.enabled;
                bool click = SelectionCell(cell, t.glyph, t.content, t.id == activeId, false);
                GUI.enabled = prev;
                if (!t.enabled) TipOver(cell, string.IsNullOrEmpty(t.whyNot) ? t.content.text : t.content.text + "\n" + t.whyNot);
                if (click && t.enabled) result = t.id;
            }
            if (more)
            {
                var cell = new Rect(r.x + visibleCount * cw, r.y, cw - 2f, 26f);
                bool click = KeyboardButton(cell, 61500, out bool hover, out bool focus);
                if (Event.current.type == EventType.Repaint)
                {
                    DrawRoundedBox(cell, hover ? TabActiveBg : CardInset, hover || focus ? CardAccent : CardBorder, 4f);
                    GUI.Label(new Rect(cell.x, cell.y, cell.width - 8f, cell.height), Loc.T("More"), SegLabel);
                    DrawChevronDown(new Rect(cell.xMax - 12f, cell.y, 8f, cell.height));
                }
                TipOver(cell, Loc.T("More tools"));
                if (click)
                {
                    var menu = new GenericMenu();
                    for (int i = 0; i < tools.Length; i++)
                    {
                        if (s_toolVisible.Contains(i)) continue;
                        var t = tools[i];
                        int id = t.id;
                        AddItem(menu, string.IsNullOrEmpty(t.menuPath) ? t.content.text : t.menuPath, t.enabled, t.whyNot, () =>
                        {
                            s_toolPick = id;
                            s_toolPickKey = key;
                            onPick?.Invoke(id);
                            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
                        }, id == activeId);
                    }
                    menu.DropDown(cell);
                }
            }
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        static readonly HashSet<string> CommonLayerFields = new HashSet<string>
            { "id", "name", "enabled", "expanded", "groupId", "groupName", "opacity", "blend", "maskMode", "islands", "invertMask", "strokes",
              "clipToBelow", "hasPaintMask", "paintMaskStartsHidden", "maskStrokes", "chR", "chG", "chB", "chA" };

        [NonSerialized] bool _showPaintNotes, _showSaveNotes;
        [SerializeField] bool _openPickPart = true;
        [SerializeField] bool _openSelectionTools = true;
                [SerializeField] bool _openSaveResult = true;
        [SerializeField] bool _openBrush = true, _openColour = true, _openLayerSettings;

        static readonly string[] FavouriteBrushes = { "Soft round", "Hard round", "Airbrush", "Pencil", "Bristle" };

        static readonly List<(BrushPreset preset, bool user)> FavouriteBrushPresets = BrushLibrary.BuiltIn
            .Where(p => FavouriteBrushes.Contains(p.name)).Select(p => (p, false)).ToList();

        static string NoSubmenu(string s) => s.Replace("/", "∕");

        // The display order. The enum values are saved in window layouts and never change; this array only orders them.
        static readonly (Tab tab, string icon, SelectGlyph? glyph, string label)[] TabDefs =
        {
            (Tab.Target, "Settings", null, "Pick"),
            (Tab.Colour, "Grid.FillTool", SelectGlyph.Recolour, "Recolour"),
            (Tab.Select, "Grid.BoxTool", SelectGlyph.Click, "Limit"),
            (Tab.Paint, "Grid.PaintTool", SelectGlyph.Paint, "Paint"),
            (Tab.Layers, "Grid.PaintTool", SelectGlyph.Blend, "Layers"),
            (Tab.Save, "SaveAs", null, "Save"),
        };

        static string TabTip(Tab tab) => tab switch
        {
            Tab.Target => Loc.T("Choose the part and the texture to edit"),
            Tab.Colour => Loc.T("Quick recolour of whole materials (shadows, rim, outline… follow along)"),
            Tab.Select => Loc.T("Optional: pick pieces to limit edits to (S)"),
            Tab.Paint => Loc.T("Paint with brushes (B)"),
            Tab.Layers => Loc.T("The layers you painted and their settings"),
            Tab.Save => Loc.T("Save the result as a new PNG"),
            _ => "",
        };

        static readonly string[] TabIds = TabDefs.Select(d => "tab." + d.tab.ToString().ToLowerInvariant()).ToArray();
        static readonly StudioGUI.TabDef[] s_tabStrip = new StudioGUI.TabDef[TabDefs.Length];

        // What the pinned notices show is decided on Layout, so Layout and Repaint lay out the same lines.
        [NonSerialized] bool _noticeNewToUnity;
        [NonSerialized] UpdateNoticeKind _noticeUpdate;

        const float TabsHeight = 36f, ContextHeight = 28f, FooterHeight = 32f, NoticeLine = 24f;

        void DrawPanelArea(Rect panel)
        {
            NoteCurrentPartForRecents();
            if (Event.current.type == EventType.Layout)
            {
                _noticeNewToUnity = !NewToUnityDismissed;
                _noticeUpdate = RefreshUpdateNotice();
            }
            bool context = _tab != Tab.Target;
            float contextH = context ? ContextHeight : 0f;
            bool footer = panel.height >= 160f && NextStep(out _, out _) != null;
            float noticeH = ((_noticeNewToUnity ? 1 : 0) + (_noticeUpdate != UpdateNoticeKind.None ? 1 : 0)) * NoticeLine;
            bool pinNotices = noticeH > 0f && panel.height - TabsHeight - contextH - (footer ? FooterHeight : 0f) - noticeH >= 100f;
            float top = pinNotices ? noticeH : 0f;
            var noticeR = new Rect(panel.x, panel.y, panel.width, noticeH);
            var tabsR = new Rect(panel.x, panel.y + top, panel.width, TabsHeight);
            var ctxR = new Rect(panel.x, tabsR.yMax, panel.width, contextH);
            var footR = new Rect(panel.x, panel.yMax - FooterHeight, panel.width, FooterHeight);
            var bodyR = new Rect(panel.x, ctxR.yMax, panel.width, Mathf.Max(0f, (footer ? footR.y : panel.yMax) - ctxR.yMax));

            if (pinNotices)
            {
                GUILayout.BeginArea(noticeR);
                DrawNotices();
                GUILayout.EndArea();
            }
            DrawTabStrip(tabsR);
            if (context) DrawContextLine(ctxR);

            GUILayout.BeginArea(bodyR);
            _panelScroll = EditorGUILayout.BeginScrollView(_panelScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            _panelContentWidth = Mathf.Max(120f, bodyR.width - 14f);
            _learnViewportHeight = bodyR.height;
            float oldLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(_panelContentWidth * 0.36f, 64f, 110f);
            using (new EditorGUILayout.VerticalScope(PanelPadStyle, GUILayout.Width(_panelContentWidth)))
            {
                if (_revealLearnControl != null && LearnPulse.Active) LearnPulse.PanelControlDrawn = RevealLearnControl;
                try
                {
                    if (!TabAvailable(_tab, out _)) _tab = Tab.Target;
                    ValidateMatchCardsReveal();
                    if (_tab != Tab.Select || (!_needsRebuild && _layerLimitTargetId != null && PendingLayerLimit == null))
                    {
                        _layerLimitTargetId = null;
                        _layerLimitUsesFaces = false;
                    }
                    switch (_tab)
                    {
                        case Tab.Target: DrawTargetTab(); break;
                        case Tab.Select: DrawSelectTab(); break;
                        case Tab.Paint: DrawPaintTab(); break;
                        case Tab.Layers: DrawLayersTab(); break;
                        case Tab.Save: DrawSaveTab(); break;
                        case Tab.Colour: DrawColourTab(); break;
                    }
                    if (!pinNotices && noticeH > 0f) DrawNotices();
                }
                finally { LearnPulse.PanelControlDrawn = null; }
            }
            EditorGUIUtility.labelWidth = oldLabelWidth;
            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();

            if (footer) DrawFooter(footR);
        }

        // Pinned above the tabs when there is room, otherwise at the end of the tab. One Banner line each.
        void DrawNotices()
        {
            if (_noticeNewToUnity) DrawNewToUnityBanner();
            if (_noticeUpdate != UpdateNoticeKind.None) DrawUpdateBanner(_noticeUpdate);
        }

        void DrawTabStrip(Rect r)
        {
            for (int i = 0; i < TabDefs.Length; i++)
            {
                var (tab, icon, glyph, label) = TabDefs[i];
                bool available = TabAvailable(tab, out var why);
                var badge = TabBadgeOf(tab, out int count);
                s_tabStrip[i] = new StudioGUI.TabDef
                {
                    id = (int)tab, controlId = TabIds[i], label = StudioGUI.Label(TabIds[i], label), tooltip = TabTip(tab),
                    glyph = glyph, icon = icon, badge = badge, count = count, enabled = available, whyNot = why,
                    badgeTint = tab == Tab.Save && badge == StudioGUI.TabBadge.Dot ? StudioGUI.Accent : default,
                };
            }
            int picked = StudioGUI.TabStrip(r, s_tabStrip, (int)_tab);
            if (picked != (int)_tab) SetTab((Tab)picked);
        }

        StudioGUI.TabBadge TabBadgeOf(Tab t, out int count)
        {
            count = 0;
            switch (t)
            {
                case Tab.Target:
                    return _comp != null ? StudioGUI.TabBadge.Check : StudioGUI.TabBadge.None;
                case Tab.Colour:
                    return RecolourChanged || (ByPart && Parts.Count > 0) ? StudioGUI.TabBadge.Dot : StudioGUI.TabBadge.None;
                case Tab.Select:
                    count = _selection.Count;
                    return count > 0 ? StudioGUI.TabBadge.Count : StudioGUI.TabBadge.None;
                case Tab.Save:
                    switch (CurrentSaveState)
                    {
                        case SaveState.NotSaved: return StudioGUI.TabBadge.Dot;
                        case SaveState.Saved: return StudioGUI.TabBadge.Check;
                    }
                    break;
            }
            return StudioGUI.TabBadge.None;
        }

        static readonly System.Text.RegularExpressions.Regex s_guidPrefix = new System.Text.RegularExpressions.Regex("^[0-9a-fA-F]{8}_");
        static readonly System.Text.RegularExpressions.Regex s_baseColor = new System.Text.RegularExpressions.Regex("_?Base_?colou?r$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // "e03219b5_HumanBody_Base_color" reads as "HumanBody_color"; the full name stays in the tooltip.
        internal static string ShortTextureLabel(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string t = s_guidPrefix.Replace(name, "");
            string shorter = s_baseColor.Replace(t, "_color");
            return string.IsNullOrEmpty(shorter) || shorter == "_color" ? t : shorter;
        }

        // One clickable line under the tabs on every tab but Pick. Clicking goes back to Pick.
        void DrawContextLine(Rect r)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.HeaderBg);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), StudioGUI.HeaderLine);
            }
            var slot = CurrentSlot;
            if (slot != null && slot.texture == null) _needsRebuild = true;
            bool ready = _comp != null && slot != null && slot.texture != null;
            string text, tip;
            if (ready)
            {
                text = _material != null ? ShortTextureLabel(slot.texture.name) + " · " + ShortTextureLabel(_material.name) : ShortTextureLabel(slot.texture.name);
                tip = Loc.T("Change part or texture") + "\n" + AssetDatabase.GetAssetPath(slot.texture);
            }
            else
            {
                text = WaitingForPreview ? Loc.T("Preview queued…") : _renderer == null
                    ? Loc.T("Nothing to edit yet. Start in Pick.") : Loc.T("Pick a texture in Pick.");
                tip = WaitingForPreview ? PreviewWaitText : Loc.T("Change part or texture");
            }
            bool click = StudioGUI.KeyboardButton(r, 61700, out bool hover, out bool focus);
            if (Event.current.type == EventType.Repaint)
            {
                if (hover) EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, r.height - 1), new Color(1, 1, 1, 0.04f));
                if (focus) StudioGUI.DrawRoundedBorder(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 5), StudioGUI.CardAccent, 3f);
                float x = r.x + 8f;
                if (ready)
                {
                    var thumb = new Rect(x, r.y + 4f, 20f, 20f);
                    EditorGUI.DrawRect(thumb, StudioGUI.CanvasBg);
                    GUI.DrawTexture(thumb, slot.texture, ScaleMode.ScaleToFit);
                    x = thumb.xMax + 6f;
                }
                var label = new Rect(x, r.y, Mathf.Max(0f, r.xMax - x - 8f), r.height - 1f);
                GUI.Label(label, new GUIContent(StudioGUI.Fit(text, EditorStyles.miniLabel, label.width), tip), EditorStyles.miniLabel);
            }
            StudioGUI.TipOver(r, tip);
            if (click) SetTab(Tab.Target);
        }

        string NextStep(out Tab next, out string note)
        {
            next = _tab;
            note = null;
            bool hasLayers = _recipe.layers.Count > 0;
            switch (_tab)
            {
                case Tab.Target:
                    if (_material == null || _statusFix == StatusFix.RetryPreview) return null;
                    next = Tab.Colour;
                    note = Loc.T("Quick recolour, or go on to edit the texture.");
                    return NextTabLabel(next);
                case Tab.Colour:
                    if (_comp == null) return null;
                    if (ByPart && Parts.Count > 0)
                    {
                        next = Tab.Save;
                        note = Loc.T("Save the coloured parts as a new PNG.");
                        return NextTabLabel(next);
                    }
                    next = Tab.Select;
                    note = RecolourChanged ? Loc.F("Press ‘{0}’ to finish changing the material colours.", Loc.T("Keep changes")) :
                        Loc.T("Next, edit the texture itself.");
                    return NextTabLabel(next);
                case Tab.Select:
                    if (!TabAvailable(Tab.Paint, out _)) return null;
                    next = Tab.Paint;
                    note = HasFaceSelection ? Loc.T("New layers start with these faces.") : _selection.Count > 0
                        ? Loc.T("New layers start with these pieces.")
                        : Loc.T("New layers start on the whole texture.");
                    return NextTabLabel(next);
                case Tab.Paint:
                    if (!hasLayers) return null;
                    next = Tab.Save;
                    note = Loc.T("Happy with it? Save it as a PNG.");
                    return NextTabLabel(next);
                case Tab.Layers:
                    if (!hasLayers) return null;
                    next = Tab.Save;
                    note = Loc.T("Done editing? Save it as a PNG.");
                    return NextTabLabel(next);
            }
            return null;
        }

        static string NextTabLabel(Tab tab)
        {
            int index = Array.FindIndex(TabDefs, entry => entry.tab == tab);
            return Loc.F("Next: {0}", StudioGUI.Label(TabIds[index], TabDefs[index].label)) + " →";
        }

        // One button. What the next step does is its tooltip, in both views.
        void DrawFooter(Rect r)
        {
            string label = NextStep(out var next, out var note);
            if (label == null) return;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.HeaderBg);
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), StudioGUI.HeaderLine);
            }
            var content = new GUIContent(label, note);
            float bw = Mathf.Min(r.width - 16f, Mathf.Max(130f, GUI.skin.button.CalcSize(content).x + 16f));
            var br = new Rect(r.xMax - bw - 8f, r.y + 4f, bw, 24f);
            if (GUI.Button(br, content)) SetTab(next);
        }

        void RevealPanelGroup(string control)
        {
            if (RevealInPick(control) || RevealInLimit(control) || RevealInPaint(control) || RevealInLayers(control) || RevealInColourSave(control)) return;
            switch (control)
            {
                case "drafts.browse":
                    if (_tab == Tab.Save && CurrentSaveState == SaveState.Saved && _recipe.layers.Count == 0) _openSaveResult = true;
                    break;
                case "colour.swatches":
                case "colour.cover":
                case "colour.hue":
                case "colour.saturation":
                case "colour.brightness":
                case "colour.shiftTo":
                case "colour.matchBrightness":
                case "colour.tintColour":
                case "colour.tintStrength":
                case "colour.mainTint": _openRecolourControls = true; break;
                case "recolour.poiyomiAnimated": break;
                case "recolour.poiyomiClearAnimation":
                    _openPoiyomiAnimatedSettings = true;
                    break;
                case "save.continueEditing":
                case "save.showPng": _openSaveResult = true; break;
            }
        }

        // Scrolls the panel to this point once, after the group it precedes has been laid out.
        void ScrollMarker(string key)
        {
            if (_scrollToGroup != key) return;
            var r = GUILayoutUtility.GetRect(0f, 0f);
            if (Event.current.type != EventType.Repaint) return;
            _panelScroll.y = r.y;
            _scrollToGroup = null;
            Repaint();
        }

        void InfoRow(string controlId, string conceptId, Action draw)
        {
            StudioGUI.Count(controlId);
            using (new EditorGUILayout.HorizontalScope())
            {
                draw();
                StudioGUI.Info(conceptId);
            }
        }
    }
}

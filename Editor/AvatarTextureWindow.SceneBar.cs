using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        const int PlacedGradientView = -1;
        const float SceneBarWidth = 250f;
        static string s_workflowLanguage;
        static GUIContent[] s_workflowLabels;
        [SerializeField] bool _recolourInScene = true;
        [SerializeField] bool _sceneGradientOptions;
        [SerializeField] bool _sceneToolsCollapsed;
        [SerializeField] bool _sceneOnModelFold;
        [NonSerialized] SceneView _sceneBarView;
        [NonSerialized] bool _sceneShowGradientMode, _sceneBoneQueued;
        static GUIStyle s_sceneSelectionButton;

        internal static AvatarTextureWindow SceneBarOwner;
        static readonly List<AvatarTextureWindow> s_open = new List<AvatarTextureWindow>();

        internal bool SceneBarVisible => _renderer != null && _uv != null && _matchPick == MatchPick.None && !_scenePickArmed && ShowingTextures;

        internal static AvatarTextureWindow SceneBarWindow()
        {
            if (SceneBarOwner != null && SceneBarOwner._uv != null) return SceneBarOwner;
            foreach (var w in s_open)
                if (w != null && !w._automationSandbox && w._uv != null && w.SceneBarVisible) return w;
            return SceneBarOwner;
        }

        void ClaimSceneBar()
        {
            if (!_automationSandbox) SceneBarOwner = this;
        }

        void ReleaseSceneBar()
        {
            if (SceneBarOwner != this) return;
            SceneBarOwner = null;
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>())
                if (w != this && !w._automationSandbox) { SceneBarOwner = w; break; }
        }

        void OnFocus() => ClaimSceneBar();

        int SceneBarMode => _tab == Tab.Colour ? 1 : _tool == Tool.Paint ? 2 : 0;

        internal string SceneSelectionHoverTip { get; private set; }

        internal void DrawSceneBar(SceneView scene, float availableWidth, float availableHeight, float panelSpace,
            ref (int view, Vector2 offset) details, ref float detailsTop)
        {
            SceneSelectionHoverTip = null;
            if (_uv == null) return;
            _sceneBarView = scene;
            float width = availableWidth > 1f ? Mathf.Min(SceneBarWidth, Mathf.Floor(availableWidth)) : SceneBarWidth;
            Action change = null;
            int mode = SceneBarMode;
            int view = mode == 2 ? (PickingForPaint ? 2 : PaintToolIndex + 3) : mode;
            bool showGradientMode = mode == 2 && !PickingForPaint && !MaskEditing
                && PaintToolIndex == 3 && SelectedGradient?.sceneProjection == true;
            if (showGradientMode && EditingPlacedSceneGradient) view = PlacedGradientView;
            _sceneShowGradientMode = showGradientMode;
            if (details.view != view) details = (view, Vector2.zero);
            bool canPaint = CanPaint(out string why);
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(64f, width * 0.43f);
            try
            {
                using (new GUILayout.VerticalScope(GUILayout.Width(width)))
                {
                    DrawSceneBarModes(mode, canPaint, why, width, ref change);
                    int paintToolKeyboard = mode == 2 ? GUIUtility.GetControlID(FocusType.Keyboard) : 0;
                    if (mode == 2 && ScenePainting && EmptyLockedPaintDestination is PaintLayer blockedPaint)
                        DrawSceneAllowNewPaint(width, blockedPaint, ref change);
                    // Restoring the Scene view stays one click away in every mode; starting it lives in the paint folds.
                    if (SceneIsIsolated && mode != 2) DrawSceneIsolation(width, true, canPaint, ref change);
                    DrawSceneGradientRecovery(width, ref change);
                    var toolsRect = SceneBarRow(width, 22f);
                    var show = new GUIContent(Loc.T("Tool controls"), _sceneToolsCollapsed
                        ? Loc.T("Show Avistry tool controls") : Loc.T("Fold tool controls to make room for the model"));
                    bool open = StudioGUI.Foldout(toolsRect, !_sceneToolsCollapsed, show);
                    if (open == _sceneToolsCollapsed) change = SetSceneToolsCollapsed;
                    StudioGUI.Count("scene.toolControls", toolsRect);
                    if (!_sceneToolsCollapsed)
                    {
                        if (availableHeight > 1f && (availableHeight < 650f || width < 190f))
                        {
                            var start = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(false));
                            var height = Mathf.Max(72f, Mathf.Floor(availableHeight * .62f) - 90f);
                            if (detailsTop > 0f && float.IsFinite(panelSpace))
                                height = Mathf.Max(1f, Mathf.Min(height, Mathf.Floor(panelSpace - detailsTop - 4f)));
                            DrawScrollableSceneTools(mode, canPaint, width, height, paintToolKeyboard, ref details.offset, ref change);
                            if (Event.current.type == EventType.Repaint) detailsTop = start.yMax;
                        }
                        else
                            DrawSceneBarDetails(mode, canPaint, width, paintToolKeyboard, ref change);
                    }
                }
            }
            finally { EditorGUIUtility.labelWidth = labelWidth; }
            change?.Invoke();
        }

        void DrawScrollableSceneTools(int mode, bool canPaint, float width, float height, int paintToolKeyboard,
            ref Vector2 offset, ref Action change)
        {
            var scrollbar = GUI.skin.verticalScrollbar;
            float contentWidth = Mathf.Max(1f, width - scrollbar.fixedWidth - scrollbar.margin.horizontal - 2f);
            using (var scroll = new EditorGUILayout.ScrollViewScope(offset, false, false,
                GUIStyle.none, scrollbar, GUIStyle.none, GUILayout.Width(width), GUILayout.MaxHeight(height)))
            {
                offset = scroll.scrollPosition;
                using (new GUILayout.VerticalScope(GUILayout.Width(contentWidth)))
                    DrawSceneBarDetails(mode, canPaint, contentWidth, paintToolKeyboard, ref change);
            }
            StudioGUI.Count("scene.toolScroll", GUILayoutUtility.GetLastRect());
        }

        static Rect SceneBarRow(float width, float height = 18f)
        {
            var rect = EditorGUILayout.GetControlRect(false, height);
            rect.width = Mathf.Min(rect.width, width);
            return rect;
        }

        static GUIContent SceneSliderLabel(GUIContent label, float width)
        {
            if (width >= StackedChoiceWidth && EditorStyles.label.CalcSize(label).x + 4f <= EditorGUIUtility.labelWidth)
                return label;
            GUILayout.Label(label, EditorStyles.miniLabel, GUILayout.MaxWidth(width));
            return GUIContent.none;
        }

        static float DrawSceneSlider(GUIContent label, float value, float min, float max, float width, string control)
        {
            label = SceneSliderLabel(label, width);
            var rect = SceneBarRow(width);
            float next = EditorGUI.Slider(rect, label, value, min, max);
            StudioGUI.Count(control, rect);
            return next;
        }

        void SetSceneToolsCollapsed()
        {
            Undo.RecordObject(this, "Toggle Avistry Scene controls");
            _sceneToolsCollapsed = !_sceneToolsCollapsed;
            SelectUiChanged();
        }

        static readonly SelectMode[] LimitPieceTools = { SelectMode.Click, SelectMode.Box, SelectMode.Lasso, SelectMode.Wand, SelectMode.Part, SelectMode.Tile };
        static readonly SelectMode[] LimitFaceTools = { SelectMode.Face, SelectMode.BoundaryLoop, SelectMode.FaceLoop, SelectMode.Vertex, SelectMode.Edge };

        // Click, Box and Lasso stay on the row; the rest are the More menu. More options adds the face tools to that
        // menu. The active tool is always listed so the row can show it.
        StudioGUI.ToolDef[] LimitToolDefs()
        {
            var list = new List<StudioGUI.ToolDef>();
            string arrows = "\n" + Loc.T("Click a choice, then use arrow keys or Shift+scroll to switch.");
            void Add(SelectMode mode, string prefix)
            {
                var glyph = (SelectGlyph)(int)mode;
                var label = SelectionLabel(glyph);
                string tip = label.tooltip ?? "";
                int hint = tip.IndexOf(arrows, StringComparison.Ordinal);
                if (hint >= 0) tip = tip.Substring(0, hint);
                list.Add(new StudioGUI.ToolDef
                {
                    id = (int)mode, glyph = glyph, content = new GUIContent(label.text, tip),
                    menuPath = prefix + label.text, enabled = true,
                });
            }
            foreach (var mode in LimitPieceTools) Add(mode, "");
            foreach (var mode in LimitFaceTools)
                if (Advanced || mode == _selectMode) Add(mode, Loc.T("Faces") + "/");
            return list.ToArray();
        }

        void DrawSceneBarLimit(float width, ref Action change)
        {
            int active = ScenePicking ? (int)_selectMode : -1;
            int picked = StudioGUI.ToolRow(active, LimitToolDefs(), 3, width,
                id => ChangeSceneBar("Choose selection tool", () => SetSelectMode((SelectMode)id, true)));
            StudioGUI.Count("scene.limitTools", GUILayoutUtility.GetLastRect());
            if (picked != active && picked >= 0)
            {
                var mode = (SelectMode)picked;
                change = () => ChangeSceneBar("Choose selection tool", () => SetSelectMode(mode, true));
            }
            if (_selectMode == SelectMode.Wand) DrawSelectModeOptions(width);

            var row = SceneBarRow(width, 24f);
            float half = Mathf.Floor((row.width - 3f) * 0.5f);
            var everything = new Rect(row.x, row.y, half, row.height);
            var nothing = new Rect(everything.xMax + 3f, row.y, half, row.height);
            if (StudioGUI.SelectionCell(everything, SelectGlyph.All, SelectionLabel(SelectGlyph.All), false, true)) SelectEverything();
            StudioGUI.Count("scene.limitEverything", everything);
            if (StudioGUI.SelectionCell(nothing, SelectGlyph.None, SelectionLabel(SelectGlyph.None), false, true)) SelectNothing();
            StudioGUI.Count("scene.limitNothing", nothing);

            DrawSceneLimitPaintAction(width, ref change);
            var pick = SceneBarRow(width, 24f);
            bool picking = _pickInScene;
            if (StudioGUI.SelectionCell(pick, SelectGlyph.Click, new GUIContent(Loc.T("Pick on the model"), Loc.T("Turn off to use the Scene view normally.")), _pickInScene, true))
                picking = !_pickInScene;
            StudioGUI.Count("scene.pickOnModel", pick);
            if (picking != _pickInScene)
                change = () => ChangeSceneBar("Select on model", () => { _pickInScene = picking; _hoverIsland = -1; CancelMarquee(); });
            if (Advanced) DrawSceneLimitMore(width);
        }

        void DrawSceneLimitPaintAction(float width, ref Action change)
        {
            var scene = _sceneBarView;
            if (PendingLayerLimit is Layer limitTarget)
            {
                using (new EditorGUI.DisabledScope(!CanApplyLayerLimit(limitTarget)))
                    if (SceneSelectionButton(width, "scene.applyLayerLimit", new GUIContent(LayerLimitLabel, LayerLimitPrompt(limitTarget))))
                        change = () => ApplyPendingLayerLimitFromView(limitTarget, scene);
                return;
            }
            bool can = CanPaintCurrentSelection;
            string why = can ? null : !CanPaint(out string blocked) ? blocked : Loc.T("Select pieces first.");
            var rect = SceneBarRow(width, 25f);
            bool previous = GUI.enabled;
            GUI.enabled = previous && can;
            // The count rides on this cell so the bar needs no prose line of its own.
            var paintContent = PaintSelectionContent();
            int count = SelectedElementCount;
            if (count > 0) paintContent = new GUIContent(Loc.F("Paint selected ({0})", count), paintContent.tooltip);
            bool click = StudioGUI.SelectionCell(rect, SelectGlyph.PaintSelected, paintContent, false, true);
            GUI.enabled = previous;
            if (!can) StudioGUI.TipOver(rect, why);
            StudioGUI.Count("scene.paintSelected", rect);
            if (click && can) change = PaintCurrentSceneSelection;
        }

        // More options: how a new pick combines with the old one, and the ways to adjust a selection.
        void DrawSceneLimitMore(float width)
        {
            var row = SceneBarRow(width, 24f);
            bool mask = WandMasksLayer;
            // Replace is the default, so it lives in the Refine menu; a changed operation stays visible beside it so it can be seen and undone.
            bool opCell = mask || _selectOp != SelectOp.Replace;
            float half = Mathf.Floor((row.width - 3f) * 0.5f);
            var op = new Rect(row.x, row.y, opCell ? half : 0f, row.height);
            var refine = opCell ? new Rect(op.xMax + 3f, row.y, half, row.height) : row;
            var glyphs = mask ? MaskActionGlyphs : OperationGlyphs;
            int current = mask ? (WandHides ? 1 : 0) : (int)_selectOp;
            void AddOperationItems(GenericMenu m)
            {
                for (int i = 0; i < glyphs.Length; i++)
                {
                    int pick = i;
                    m.AddItem(new GUIContent(SelectionLabel(glyphs[i]).text), i == current, () =>
                    {
                        if (mask) ChangeSceneBar("Set Wand mask action", () => _wandMaskAction = pick == 1 ? WandMaskAction.Hide : WandMaskAction.Reveal);
                        else ChangeSceneBar("Set selection operation", () => _selectOp = (SelectOp)pick);
                    });
                }
            }
            if (opCell)
            {
                var currentLabel = SelectionLabel(glyphs[current]);
                if (StudioGUI.SelectionCell(op, glyphs[current], new GUIContent(currentLabel.text + " ▾", currentLabel.tooltip), false, true))
                {
                    var menu = new GenericMenu();
                    AddOperationItems(menu);
                    menu.DropDown(op);
                }
                StudioGUI.Count("scene.limitOp", op);
            }
            else StudioGUI.Track("scene.limitOp", refine);

            var refineLabel = new GUIContent(Loc.T("Refine"), Loc.T("Adjust the selection: by bone, the other side, grow or shrink."));
            if (StudioGUI.SelectionCell(refine, SelectGlyph.Invert, new GUIContent(refineLabel.text + " ▾", refineLabel.tooltip), false, true))
            {
                var menu = new GenericMenu();
                StudioGUI.AddItem(menu, Loc.T("By bone…"), CanSelectByBone, Loc.T("Pick a part that bends with a skeleton"), () =>
                {
                    _sceneBoneQueued = true;
                    SceneView.RepaintAll();
                });
                StudioGUI.AddItem(menu, Loc.T("Add other side"), CanMirrorSelection, Loc.T("Select a piece first"), () => AddMirroredSelection());
                if (!opCell)
                {
                    menu.AddSeparator("");
                    AddOperationItems(menu);
                }
                menu.AddSeparator("");
                StudioGUI.AddItem(menu, Loc.T("Grow"), _selection.Count > 0, Loc.T("Select a piece first"), () => GrowSelection(1));
                StudioGUI.AddItem(menu, Loc.T("Shrink"), _selection.Count > 0, Loc.T("Select a piece first"), () => GrowSelection(-1));
                StudioGUI.AddItem(menu, Loc.T("Invert"), _uv != null, Loc.T("Nothing to invert yet."), InvertSelection);
                menu.DropDown(refine);
            }
            StudioGUI.Count("scene.limitRefine", refine);
            // The bone picker is a popup, so it opens here where the Refine rect is valid, not inside the menu callback.
            if (_sceneBoneQueued && Event.current.type == EventType.Repaint)
            {
                _sceneBoneQueued = false;
                PopupWindow.Show(refine, new BonePopup(this));
            }
        }

        static string SceneSelectionSummary(int selected, bool faces)
        {
            string plural = selected == 1 ? "" : "s";
            return faces ? Loc.F("{0} face{1} selected", selected, plural) : Loc.F("{0} piece{1} selected", selected, plural);
        }

        static bool SceneSelectionButton(float width, string controlId, GUIContent content)
        {
            s_sceneSelectionButton ??= new GUIStyle(EditorStyles.miniButton) { wordWrap = true, fixedHeight = 0f };
            float height = Mathf.Max(18f, s_sceneSelectionButton.CalcHeight(content, Mathf.Max(1f, width - 6f)));
            var rect = SceneBarRow(width, height);
            bool clicked = GUI.Button(rect, content, s_sceneSelectionButton);
            StudioGUI.Count(controlId, rect);
            return clicked;
        }

        void DrawSceneBarDetails(int mode, bool canPaint, float width, int paintToolKeyboard, ref Action change)
        {
            if (mode == 1) DrawSceneBarRecolour(width, ref change);
            else if (mode == 2) DrawSceneBarPaint(canPaint, width, paintToolKeyboard, ref change);
            else DrawSceneBarLimit(width, ref change);
        }

        void DrawSceneViewGuides(Rect wire, Rect spotlight)
        {
            if (SceneToolCell(wire, SelectGlyph.Wire, SelectionLabel(SelectGlyph.Wire), SceneUvWireEnabled))
                SetSceneUvWire(!SceneUvWireEnabled);
            if (SceneToolCell(spotlight, SelectGlyph.Spotlight, SelectionLabel(SelectGlyph.Spotlight), _focusWhilePainting))
            {
                Undo.RecordObject(this, "Toggle Spotlight");
                _focusWhilePainting = !_focusWhilePainting;
                SelectUiChanged();
            }
            StudioGUI.Count("scene.uvWire", wire);
            StudioGUI.Count("scene.spotlight", spotlight);
        }

        void DrawSceneBarModes(int mode, bool canPaint, string why, float width, ref Action change)
        {
            if (s_workflowLabels == null || s_workflowLanguage != Loc.Current)
            {
                s_workflowLanguage = Loc.Current;
                s_workflowLabels = new[] {
                    new GUIContent(Loc.T("Limit"), Loc.T("Choose where painting is allowed: select pieces on the model")),
                    new GUIContent(Loc.T("Recolour"), Loc.T("Adjust colours while looking at the model")),
                    new GUIContent(Loc.T("Paint"), Loc.T("Paint on the model"))
                };
            }
            int active = PickingForPaint ? 0 : mode;
            var cells = new[] { s_workflowLabels[0], s_workflowLabels[1],
                canPaint ? s_workflowLabels[2] : new GUIContent(s_workflowLabels[2].text, why) };
            int next = StudioGUI.Segmented(active, cells, new[] { true, true, canPaint }, 22f, GUILayout.Width(width));
            StudioGUI.Count("scene.workflow", GUILayoutUtility.GetLastRect());
            if (next != active) change = () => SetSceneBarMode(next);
        }

        void SetSceneBarMode(int mode)
        {
            if (mode == 0) SetSceneBarInput(Tool.Select, true);
            else if (mode == 2)
            {
                if (PickingForPaint) ToggleScenePaintPicking(false);
                else if (CanPaint(out var why)) SetSceneBarInput(Tool.Paint, true);
                else Toast(why, MessageType.Warning);
            }
            else if (mode == 1)
                ChangeSceneBar("Recolour on model", () =>
                {
                    SetTab(Tab.Colour);
                    _recolourInScene = true;
                    if (!ByPart && !Recolour.Supports(_material) && CanRecolourPieces) EnterByPart();
                });
        }

        bool CanRecolourPieces => _comp != null && _uv != null && MaterialMainTexture is Texture2D main &&
            _slots.Exists(slot => slot.texture == main && slot.role == TextureRole.Color);

        void DrawSceneBarRecolour(float width, ref Action change)
        {
            bool materialColour = Recolour.Supports(_material);
            if (materialColour)
            {
                // Text cells: the icon-only pair left a beginner guessing what the row did.
                int scope = StudioGUI.Segmented(ByPart ? 1 : 0, new[]
                {
                    new GUIContent(Loc.T("Material"), Loc.T("Recolour everything on the selected materials, through the shader's colour settings (no new PNG)")),
                    new GUIContent(Loc.T("Pieces"), Loc.T("Colour one piece of the model, then the next: each group keeps its own colour. Changes the texture (save it in Save)")),
                }, null, 22f, GUILayout.Width(width));
                var scopeRect = GUILayoutUtility.GetLastRect();
                StudioGUI.Count("SceneTool.Material", new Rect(scopeRect.x, scopeRect.y, scopeRect.width * 0.5f, scopeRect.height));
                StudioGUI.Count("SceneTool.Piece", new Rect(scopeRect.center.x, scopeRect.y, scopeRect.width * 0.5f, scopeRect.height));
                if (scope != (ByPart ? 1 : 0))
                    change = () => ChangeSceneBar("Change recolour scope", () =>
                    {
                        if (scope == 1) EnterByPart();
                        else LeaveByPart();
                    });
            }
            if (!materialColour && !ByPart)
            {
                if (!CanRecolourPieces)
                {
                    GUILayout.Label(Loc.T("Pick a part with a colour texture to recolour it here."), StudioGUI.Hint);
                    return;
                }
                // Same layout as the Pieces mode, so the sliders are visible before the first click.
                if (GUILayout.Button(Loc.T("Recolour pieces"), EditorStyles.miniButton))
                    change = () => ChangeSceneBar("Recolour pieces", EnterByPart);
                using (new EditorGUI.DisabledScope(true)) DrawSceneBarColourSliders(null, width);
                DrawSceneMoreInPanel(width);
                return;
            }

            if (ByPart)
            {
                var part = CurrentPart;
                if (part == null || !MainSlotEdited)
                {
                    GUILayout.Label(MainSlotEdited ? Loc.T("Click a piece to recolour it.") : CanRecolourPieces
                        ? Loc.T("Open the main colour texture to recolour pieces.")
                        : Loc.T("Pick a part with a colour texture to recolour it here."), StudioGUI.Hint);
                    if (!MainSlotEdited && CanRecolourPieces && GUILayout.Button(Loc.T("Open main colour texture"), EditorStyles.miniButton))
                        change = QueuePrepareByPart;
                }
                else if (!part.IsTint) DrawSceneBarColourSliders(part, width);
                DrawSceneMoreInPanel(width);
                return;
            }

            if (_rcSessionFor != _material)
            {
                if (GUILayout.Button(Loc.T("Start recolouring"), EditorStyles.miniButton))
                    change = () => { KeepRecolourBeforeSwitch(); StartRecolourSession(); };
                return;
            }
            if (MaterialWriter.IsPoiyomiLocked(_material))
            {
                GUILayout.Label(Loc.T("Open Recolour in Avistry to unlock this material."), StudioGUI.Hint);
                return;
            }
            FinalizeRecolourIfIdle();
            DrawSceneBarColourSliders(null, width);
            DrawSceneMoreInPanel(width);
        }

        // Tint, colour match and the rest of the Recolour tab live in the panel; this link brings the window forward.
        void DrawSceneMoreInPanel(float width)
        {
            var row = SceneBarRow(width, 18f);
            var content = new GUIContent(Loc.T("More in the panel") + " ›", Loc.T("Tint, Colour Match and applying the colours are in the Recolour tab of the Avistry window."));
            StudioGUI.Count("scene.recolourMore", row);
            if (!GUI.Button(row, content, EditorStyles.linkLabel)) return;
            Focus();
            Repaint();
        }

        void DrawSceneBarColourSliders(RecolourPartLayer part, float width)
        {
            var current = part != null ? part.Settings : _rc;
            EditorGUI.BeginChangeCheck();
            float hue = DrawSceneSlider(new GUIContent(Loc.T("Hue")), current.hue, -180f, 180f, width, "scene.recolourHue");
            float saturation = DrawSceneSlider(new GUIContent(Loc.T("Saturation")), current.saturation, -1f, 1f, width, "scene.recolourSaturation");
            float brightness = DrawSceneSlider(new GUIContent(Loc.T("Brightness")), current.brightness, -1f, 1f, width, "scene.recolourBrightness");
            if (!EditorGUI.EndChangeCheck()) return;
            if (part != null) SetPartValues(part, hue, saturation, brightness);
            else
            {
                Undo.RecordObject(this, "Recolour");
                _rc.hue = hue;
                _rc.saturation = saturation;
                _rc.brightness = brightness;
                ApplyRecolour();
            }
        }

        void SetSceneBarInput(Tool tool, bool enabled)
        {
            if (tool == Tool.Paint && !CanPaint(out _)) return;
            ChangeSceneBar(tool == Tool.Paint ? "Paint on model" : "Select on model", () =>
            {
                if (enabled) SetTab(tool == Tool.Paint ? Tab.Paint : Tab.Select);
                if (tool == Tool.Paint)
                {
                    _paintInScene = enabled;
                    if (enabled && MaskEditing && PaintToolIndex >= 3) SetPaintTool(0);
                }
                else
                {
                    _pickInScene = enabled;
                    _hoverIsland = -1;
                    if (!enabled) CancelMarquee();
                }
            });
        }

        void ChangeSceneBar(string action, Action change)
        {
            EndStroke();
            CancelMarquee();
            CancelGradientDrag();
            CancelSceneGradient();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(this, action);
            change();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            SelectUiChanged();
        }

        void DrawSceneBarSelect(float width, bool onModel = true)
        {
            var captionRow = onModel ? SceneBarRow(width, 24f) : default;
            DrawSelectModeStrip(onModel, width);
            DrawSelectModeOptions(width);
            if (onModel && width >= 178f)
            {
                float half = (width - 10f) * .5f;
                using (new GUILayout.HorizontalScope())
                {
                    using (new GUILayout.VerticalScope(GUILayout.Width(half))) DrawSelectOpSwitch(half, true);
                    GUILayout.Space(6f);
                    using (new GUILayout.VerticalScope(GUILayout.Width(half))) DrawSelectionSetActions(half, true);
                }
            }
            else
            {
                DrawSelectOpSwitch(width, onModel);
                DrawSelectionSetActions(width, onModel);
            }
            if (onModel) DrawSelectionExtraActions(width);
            if (onModel)
            {
                var spotlight = new Rect(captionRow.xMax - 26f, captionRow.y, 26f, captionRow.height);
                var wire = new Rect(spotlight.x - 29f, captionRow.y, 26f, captionRow.height);
                var wireLabel = SelectionLabel(SelectGlyph.Wire);
                var spotLabel = SelectionLabel(SelectGlyph.Spotlight);
                DrawSceneViewGuides(wire, spotlight);
                var pointer = Event.current.mousePosition;
                var hover = wire.Contains(pointer) ? wireLabel : spotlight.Contains(pointer) ? spotLabel : _hoveredSelection;
                if (hover != null) ShowSceneToolTip(hover);
                var caption = hover ?? _focusedSelection ?? SelectionLabel((SelectGlyph)_selectMode);
                GUI.Label(new Rect(captionRow.x + 4f, captionRow.y, Mathf.Max(0f, wire.x - captionRow.x - 8f), captionRow.height), caption, EditorStyles.miniBoldLabel);
            }
        }

        void DrawSceneBarPaint(bool canPaint, float width, int keyboard, ref Action change)
        {
            using (new EditorGUI.DisabledScope(!canPaint))
            {
                int toolIndex = PaintToolIndex;
                bool mask = MaskEditing;
                if (!mask && _tab == Tab.Paint && PickingForPaint)
                {
                    DrawSceneBarLimit(width, ref change);
                    return;
                }
                int shown = mask && toolIndex >= 3 ? -1 : toolIndex;
                int selected = PaintToolPalette(shown, mask, width, scene: true, keyboard: keyboard);
                StudioGUI.Count("scene.paintTools", GUILayoutUtility.GetLastRect());
                if (selected != shown)
                    change = () => ChangeSceneBar("Select paint tool", () =>
                    {
                        if (_tab != Tab.Paint) SetTab(Tab.Paint);
                        SetPaintTool(selected);
                    });

                if (!_paintInScene) DrawScenePaintOnModelButton(width, ref change);
                if (!mask && toolIndex <= 2) DrawSceneBarLayer(width);
                if (!mask && (toolIndex == 0 || toolIndex == 2)) DrawScenePaintColours(width, Advanced && toolIndex == 0);
                if (mask && toolIndex == 2)
                {
                    GUILayout.Label(new GUIContent(Loc.T("On the mask"), Loc.T("What a fill does to the layer mask")), EditorStyles.miniLabel);
                    int action = _maskFillHides ? 1 : 0;
                    int fill = ToolPalette(action, MaskFillGlyphs, PaintLabels.maskFill, width, scene: true);
                    StudioGUI.Count("scene.maskFillAction", GUILayoutUtility.GetLastRect());
                    if (fill != action)
                        change = () => ChangeSceneBar("Set mask fill action", () => _maskFillHides = fill == 1);
                }
                if (toolIndex == 2) DrawSceneFillSettings(width, ref change);
                else if (!mask) DrawScenePaintVariant(toolIndex, width, ref change);
                if (toolIndex != 2 && toolIndex != 3) DrawScenePaintSize(width);
                DrawLimitChip(width, true);
                if (toolIndex != 3) DrawSceneBrushFold(toolIndex, width, ref change);
                DrawSceneOnModelFold(width, canPaint, ref change);
            }
        }

        // Shown only while painting on the model is off, so the way back is on the first screen when it is needed.
        void DrawScenePaintOnModelButton(float width, ref Action change)
        {
            var row = SceneBarRow(width, 22f);
            var content = new GUIContent(Loc.T("Paint on the model"), Loc.T("Drag on the model in the Scene view. Alt+drag and right-drag still move the camera."));
            StudioGUI.Count("scene.paintOnModel", row);
            if (GUI.Button(row, content, EditorStyles.miniButton))
                change = () => SetSceneBarInput(Tool.Paint, true);
        }

        void DrawScenePaintVariant(int tool, float width, ref Action change)
        {
            if (tool == 3) DrawSceneGradientControls(width, ref change);
            else if (tool == 4)
            {
                int kind = _brush.blendKind == StrokeTool.Smudge ? 1 : 0;
                int next = ToolPalette(kind, BlendGlyphs, PaintLabels.blend, width, scene: true);
                StudioGUI.Count("scene.blendKind", GUILayoutUtility.GetLastRect());
                if (next != kind)
                    change = () => ChangeSceneBar("Change blend tool", () =>
                    {
                        _brush.blendKind = next == 1 ? StrokeTool.Smudge : StrokeTool.Blur;
                    });
                DrawSceneBlendAmount(width);
            }
        }

        void DrawSceneGradientControls(float width, ref Action change)
        {
            if (_sceneShowGradientMode) DrawSceneGradientMode(width, ref change);
            var placed = SelectedGradient;
            if (EditingPlacedSceneGradient)
            {
                DrawPlacedSceneGradientControls(placed, width, ref change);
                return;
            }
            EditorGUI.BeginChangeCheck();
            var rampRect = SceneBarRow(width);
            var ramp = EditorGUI.GradientField(rampRect, new GUIContent(Loc.T("Colours"),
                Loc.T("Edit the colours and opacity of the next gradient.")), NewGradientRamp(_grad.colours));
            bool rampChanged = EditorGUI.EndChangeCheck();
            StudioGUI.Count("scene.gradientRamp", rampRect);

            var shape = (GradientShape)ToolPalette((int)_grad.shape, GradientShapeGlyphs, PaintLabels.gradientShape, width, scene: true);
            StudioGUI.Count("scene.gradientShape", GUILayoutUtility.GetLastRect());
            DrawScenePaintStrength(3, width);

            var options = new GUIContent(Loc.T("Gradient options"), GradientOptionsTip());
            var optionsRect = SceneBarRow(width);
            _sceneGradientOptions = StudioGUI.Foldout(optionsRect, _sceneGradientOptions, options);
            StudioGUI.Count("scene.gradientOptions", optionsRect);

            float flatness = _grad.flatness;
            var blend = _grad.blend;
            var edge = _grad.edge;
            var colours = _grad.colours;
            if (_sceneGradientOptions)
            {
                if (shape == GradientShape.Ellipse)
                    flatness = DrawSceneSlider(new GUIContent(Loc.T("Flatness")), _grad.flatness, .05f, 1f, width, "scene.newGradientFlatness");
                DrawGradientDirection(width);
                colours = DrawGradientColourChoice(new GUIContent(Loc.T("Source")), width);
                StudioGUI.Count("scene.gradientSource", GUILayoutUtility.GetLastRect());
                blend = DrawSceneGradientBlendChoice(_grad.blend, "scene.newGradientBlend", width);
                edge = DrawGradientEdgeChoice(_grad.edge, "scene.newGradientEdge", width);
                if (SceneGradientActive) DrawSceneGradientStopsButton(_sceneBarView, width, ref change);
                if (placed != null && !placed.sceneProjection &&
                    GUI.Button(SceneBarRow(width), Loc.T("Edit selected gradient"), EditorStyles.miniButton))
                    change = OpenPlacedSceneGradientInPaint;
            }

            if (rampChanged || shape != _grad.shape)
            {
                change = () => ChangeSceneBar("Edit new gradient settings", () =>
                {
                    if (rampChanged) StoreCustomGradientRamp(ramp);
                    _grad.shape = shape;
                    _grad.flatness = flatness;
                });
            }
            else if (edge != _grad.edge || blend != _grad.blend)
                change = () => ChangeSceneBar("Edit new gradient settings", () =>
                {
                    _grad.edge = edge;
                    _grad.blend = blend;
                });
            else if (colours != _grad.colours)
                change = () => ChangeSceneBar("Change gradient colours", () => _grad.colours = colours);
            else if (flatness != _grad.flatness)
            {
                Undo.RecordObject(this, "Adjust gradient flatness");
                _grad.flatness = flatness;
                SelectUiChanged();
            }
        }

        // The notes that used to be in the Scene view message are here and in the Learn card.
        static string GradientOptionsTip() =>
            Loc.T("Choose a colour source, direction or detailed stop editor.") + "\n" +
            Loc.T("The line can extend past the model.") + " " + Loc.T("Shared texture pixels have one colour.");

    }
}

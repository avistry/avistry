using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        static string BrushLabel(string name) => name switch
        {
            "Soft round" => Loc.T("Soft round"),
            "Hard round" => Loc.T("Hard round"),
            "Pencil" => Loc.T("Pencil"),
            "Airbrush" => Loc.T("Airbrush"),
            "Marker" => Loc.T("Marker"),
            "Calligraphy" => Loc.T("Calligraphy"),
            "Bristle" => Loc.T("Bristle"),
            "Spray" => Loc.T("Spray"),
            "Chalk" => Loc.T("Chalk"),
            "Splatter" => Loc.T("Splatter"),
            "Smooth blend" => Loc.T("Smooth blend"),
            "Basic hard" => Loc.T("Basic hard"),
            "Basic soft" => Loc.T("Basic soft"),
            "Soft airbrush" => Loc.T("Soft airbrush"),
            "Square" => Loc.T("Square"),
            "Dots" => Loc.T("Dots"),
            "Dry brush" => Loc.T("Dry brush"),
            "Sponge chalk" => Loc.T("Sponge chalk"),
            "Textured spray" => Loc.T("Textured spray"),
            "Grunge" => Loc.T("Grunge"),
            "Ink splatter" => Loc.T("Ink splatter"),
            "Scratches" => Loc.T("Scratches"),
            "Chips" => Loc.T("Chips"),
            "Cracks" => Loc.T("Cracks"),
            "Drips" => Loc.T("Drips"),
            "Stars" => Loc.T("Stars"),
            "Stitches" => Loc.T("Stitches"),
            "Rivets" => Loc.T("Rivets"),
            "Fur" => Loc.T("Fur"),
            _ => name,
        };

        // The Paint tab body. The tool row, the Painting on row and the Limit chip are always drawn; the cards follow
        // the tool, and the paint mode strip sits last. Layers, their settings and History live in the Layers tab and
        // the canvas toolbar.
        [SerializeField] bool _openPaintToolCard = true;
        [NonSerialized] bool _openPaintNotes;
        [NonSerialized] bool _brushOptionsDrawn;

        void DrawPaintTab()
        {
            bool mask = MaskEditing;
            if (mask && (_brush.gradientTool || _brush.blendTool)) SetPaintTool(0);
            if (_revealLayerList && Event.current.type == EventType.Repaint) _revealLayerList = false;
            _brushOptionsDrawn = false;
            bool picking = PickingForPaint;
            DrawPaintToolRow(mask, picking);
            if (picking)
            {
                DrawPaintSelectionBar(true);
                return;
            }

            int tool = PaintToolIndex;
            if (mask) DrawMaskEditingBanner();
            else
            {
                DrawPaintingOnRow(tool);
                DrawLimitChip(PanelContentWidth, false);
            }
            DrawPaintAttention(mask);

            if (!(mask || tool == 1 || tool == 4)) DrawPaintColourCard();
            switch (tool)
            {
                case 2: DrawFillCard(mask); break;
                case 3: DrawGradientCard(); break;
                default: DrawBrushCard(mask, tool); break;
            }
            if (tool == 4) DrawBlendCard();
            if (!_brushOptionsDrawn)
            {
                GUILayout.Space(2);
                DrawPaintModeStrip(PanelContentWidth, false);
            }
        }

        // Whole-percent slider for a 0..1 value; the stored value only changes when the shown percent does.
        static float PercentSlider(GUIContent label, float value)
        {
            int percent = Mathf.RoundToInt(value * 100f);
            int next = EditorGUILayout.IntSlider(label, percent, 0, 100);
            return next == percent ? value : next / 100f;
        }

        void DrawPaintToolRow(bool mask, bool picking)
        {
            int toolIndex = picking ? -1 : PaintToolIndex;
            int newTool = PaintToolPalette(toolIndex, mask, PanelContentWidth, scene: false, picking: picking);
            StudioGUI.Count("paint.tools", GUILayoutUtility.GetLastRect());
            if (newTool != toolIndex) ChangeSceneBar("Select paint tool", () => SetPaintTool(newTool));
        }

        // Which layer the next stroke lands on, with the actions that change that: eye, name and opacity, then one menu.
        void DrawPaintingOnRow(int tool)
        {
            var layer = ActiveLayer as PaintLayer;
            var row = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            var eye = new Rect(row.x, row.y, 22f, row.height);
            var pick = layer != null ? new Rect(eye.xMax + 2f, row.y, Mathf.Max(1f, row.width - 24f), row.height)
                : new Rect(row.x, row.y, row.width, row.height);

            if (layer != null)
            {
                var icon = StudioGUI.Icon(layer.enabled ? "scenevis_visible_hover" : "scenevis_hidden_hover", layer.enabled ? "" : "–",
                    layer.enabled ? Loc.T("Hide layer") : Loc.T("Show layer"));
                if (GUI.Button(eye, icon, GUIStyle.none))
                {
                    Undo.RecordObject(_recipe, "Toggle layer");
                    layer.enabled = !layer.enabled;
                    MarkEdited();
                }
                StudioGUI.Count("paint.layerEye", eye);
            }

            string text = layer != null ? Loc.F("Painting on: {0} · {1:0}%", layer.name, layer.opacity * 100f)
                : Loc.T("Painting on: new layer");
            string tip = layer != null
                ? Loc.F("Painting on “{0}”. Click to pick another layer or open its settings.", layer.name)
                : (tool == 3 ? Loc.T("A new layer starts on the first drag.") : Loc.T("A new layer starts on the first stroke."))
                  + "\n" + Loc.T("Click to start a paint layer, or pick one.");
            var content = new GUIContent(StudioGUI.Fit(text, EditorStyles.miniPullDown, pick.width - 18f), tip);
            bool clicked = EditorGUI.DropdownButton(pick, content, FocusType.Keyboard, EditorStyles.miniPullDown);
            StudioGUI.Count("paint.layerMenu", pick);
            if (!clicked) return;

            var menu = new GenericMenu();
            bool any = false;
            if (_recipe != null)
                for (int i = _recipe.layers.Count - 1; i >= 0; i--)
                {
                    if (!(_recipe.layers[i] is PaintLayer candidate)) continue;
                    any = true;
                    var chosen = candidate;
                    menu.AddItem(new GUIContent(Loc.T("Pick layer") + "/" + chosen.name.Replace('/', '∕')), chosen == layer, () =>
                    {
                        Undo.RecordObject(this, "Pick layer");
                        _activeLayerId = chosen.id;
                        Repaint();
                    });
                }
            if (!any) menu.AddDisabledItem(new GUIContent(Loc.T("Pick layer") + " (" + Loc.T("No paint layers yet") + ")"));
            bool canPaint = _recipe != null && !_needsRebuild && CanPaint(out _);
            StudioGUI.AddItem(menu, Loc.T("New paint layer"), canPaint, Loc.T("Pick a part and texture first."),
                () => InsertLayer(new PaintLayer(), "Add layer"));
            menu.AddSeparator("");
            StudioGUI.AddItem(menu, Loc.T("Pick pieces to paint on"), _uv != null && !PickingForPaint && !MaskSelectedForEditing && canPaint,
                Loc.T("Pick a part and texture first."), () =>
                {
                    Undo.RecordObject(this, "Pick for paint");
                    SetPickForPaint(true);
                });
            StudioGUI.AddItem(menu, Loc.T("Limit to pieces…"), true, null, () => SetTab(Tab.Select));
            StudioGUI.AddItem(menu, Loc.T("Layer settings…"), _recipe != null, Loc.T("Nothing to edit yet."), () => SetTab(Tab.Layers));
            menu.DropDown(pick);
        }

        // One banner for the first problem and one "Notes (n)" row for the rest, so the tab never stacks sentences.
        void DrawPaintAttention(bool mask)
        {
            string problem = null, action = null;
            Action fix = null;
            var notes = new List<StudioGUI.Note>();
            void Add(StudioGUI.Check kind, string text, string tip) =>
                notes.Add(new StudioGUI.Note { state = kind, text = text, tooltip = tip });

            if (mask)
            {
                var ml = ActiveLayer;
                if (ml != null && ml.opacity <= 0.001f) problem = Loc.T("This layer is at 0% opacity, so the mask has nothing to show.");
                if (ml != null && ml.maskMode != MaskMode.WholeTexture)
                {
                    int limited = ml.maskMode == MaskMode.SelectedFaces ? ml.faces.Count : ml.islands.Count;
                    Add(StudioGUI.Check.Note, Loc.F("This layer is also limited to {0} pieces; revealing can't show it outside them.", limited), null);
                }
            }
            else
            {
                var pl = ActiveLayer as PaintLayer;
                var blocked = EmptyLockedPaintDestination;
                if (blocked != null)
                {
                    problem = EmptyPaintLockMessage;
                    if (pl == blocked)
                    {
                        action = Loc.T("Allow new paint");
                        fix = () => AllowNewPaint(_recipe, _comp, pl);
                    }
                }
                foreach (var n in EmissionNotes()) Add(n.kind, n.text, n.tip);
                if (pl != null)
                    foreach (var n in PaintLayerNotes(pl))
                    {
                        if (problem == null && n.kind == StudioGUI.Check.Problem) problem = n.text;
                        else Add(n.kind, n.text, n.tip);
                    }
            }

            if (problem != null)
            {
                bool clicked = StudioGUI.Banner(StudioGUI.BannerKind.Problem, problem, action);
                if (action != null) StudioGUI.Count("paint.allowNewPaint");
                if (clicked) fix?.Invoke();
            }
            StudioGUI.NotesRow(ref _openPaintNotes, notes);
        }

        // Editing a layer mask: one accent banner with the three things you do while it lasts.
        void DrawMaskEditingBanner()
        {
            var layer = ActiveLayer;
            var r = GUILayoutUtility.GetRect(0, 26f, GUILayout.ExpandWidth(true));
            GUILayout.Space(2);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, new Color(StudioGUI.Accent.r, StudioGUI.Accent.g, StudioGUI.Accent.b, 0.18f));
                EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), StudioGUI.Accent);
            }
            float W(string s) => Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(s)).x) + 8f;
            string doneText = Loc.T("Done"), overlayText = Loc.T("Overlay"), invertText = Loc.T("Invert");
            float x = r.xMax - 4f;
            var done = new Rect(x - W(doneText), r.y + 3f, W(doneText), r.height - 6f);
            var overlay = new Rect(done.x - 3f - W(overlayText), done.y, W(overlayText), done.height);
            var invert = new Rect(overlay.x - 3f - W(invertText), done.y, W(invertText), done.height);
            var title = new Rect(r.x + 8f, r.y, Mathf.Max(0f, invert.x - r.x - 12f), r.height);

            string name = layer != null ? layer.name : "";
            string text = Loc.F("Mask of “{0}”", name);
            if (Event.current.type == EventType.Repaint)
                GUI.Label(title, new GUIContent(StudioGUI.Fit(text, EditorStyles.boldLabel, title.width), Loc.T("Show reveals the layer. Hide covers it.")), EditorStyles.boldLabel);

            if (GUI.Button(invert, new GUIContent(invertText, Loc.T("Swap hidden and shown")), EditorStyles.miniButton) && layer != null)
                InvertPaintMask(layer);
            StudioGUI.Count("paint.maskInvert", invert);
            _showMaskOverlay = GUI.Toggle(overlay, _showMaskOverlay, new GUIContent(overlayText, Loc.T("Show hidden areas in red")), EditorStyles.miniButton);
            StudioGUI.Count("paint.maskOverlay", overlay);
            var oldBg = GUI.backgroundColor;
            GUI.backgroundColor = StudioGUI.InfoBlue;
            bool finished = GUI.Button(done, new GUIContent(doneText, Loc.T("Finish editing the mask and return to painting layers")), EditorStyles.miniButton);
            GUI.backgroundColor = oldBg;
            StudioGUI.Count("paint.maskDone", done);
            if (finished) SetMaskEditing(null, false);
        }

        // ---- Brush card ----

        void DrawBrushCard(bool mask, int tool)
        {
            string title = tool == 1 ? (mask ? Loc.T("Hide") : Loc.T("Eraser")) : mask ? Loc.T("Mask brush") : Loc.T("Brush");
            string summary = ActiveBrushLabel + " · " + Loc.F("{0:0} px", _brush.size);
            if (StudioGUI.Card(ref _openBrush, title, summary))
            {
                DrawBrushPresetChip();
                DrawBrushSizeRow();
                DrawStrengthRow(tool);
                if (Advanced) DrawBrushSettingsFold(mask, tool);
                // Inside the card so it has the card's width; Fill and Gradient have no Brush card and draw it last.
                GUILayout.Space(2);
                DrawPaintModeStrip(PanelContentWidth, false);
                _brushOptionsDrawn = true;
            }
            StudioGUI.EndCard();
        }

        void DrawBrushSizeRow()
        {
            float size = DrawBrushSize(Loc.T("Size (px)"), PanelContentWidth, "paint.brushPresetSize");
            StudioGUI.Count("paint.size", GUILayoutUtility.GetLastRect());
            if (size == _brush.size) return;
            Undo.RecordObject(this, "Change brush size");
            _brush.size = size;
            Repaint();
            SceneView.RepaintAll();
        }

        void DrawStrengthRow(int tool)
        {
            string tip = tool == 1 ? Loc.T("How strongly one stroke erases")
                : tool == 4 ? Loc.T("How strong one blend stroke is. The result goes on a Paint layer (a “Blending” layer is added if needed), so you can erase or undo it.")
                : Loc.T("How strong one stroke (or fill) is");
            EditorGUI.BeginChangeCheck();
            float strength = PercentSlider(new GUIContent(Loc.T("Strength"), tip), _brush.opacity);
            StudioGUI.Count("paint.strength", GUILayoutUtility.GetLastRect());
            if (EditorGUI.EndChangeCheck())
            {
                _brush.opacity = strength;
                MarkBrushEdited();
            }
        }

        // The edge slider lives inside the closed Brush settings fold; the Soft round and Hard round brushes
        // cover the simple view, so the card keeps to Size and Strength.
        void DrawHardnessRow()
        {
            EditorGUI.BeginChangeCheck();
            float hardness = EditorGUILayout.Slider(new GUIContent(Loc.T("Hardness"), Loc.T("0 = soft edge, 1 = hard edge")), _brush.shape.hardness, 0f, 1f);
            StudioGUI.Count("paint.edgeSoftness", GUILayoutUtility.GetLastRect());
            if (EditorGUI.EndChangeCheck())
            {
                _brush.shape.hardness = hardness;
                MarkBrushEdited();
            }
        }

        static GUIStyle s_presetChipName;

        // The current brush as one button: its name and a live stroke preview. It opens the Brush picker.
        void DrawBrushPresetChip()
        {
            var r = GUILayoutUtility.GetRect(0, 30f, GUILayout.ExpandWidth(true));
            r.width = Mathf.Min(r.width, PanelContentWidth);
            bool click = StudioGUI.KeyboardButton(r, 61610, out bool hover, out bool focus);
            StudioGUI.Count("paint.brushPicker", r);
            if (Event.current.type == EventType.Repaint)
            {
                StudioGUI.DrawRoundedBox(r, hover ? StudioGUI.TabActiveBg : StudioGUI.ListBg, hover || focus ? StudioGUI.CardAccent : StudioGUI.HeaderLine, 4f);
                float split = Mathf.Floor(r.width * 0.42f);
                s_presetChipName ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                var label = new Rect(r.x + 8f, r.y, Mathf.Max(0f, split - 10f), r.height);
                GUI.Label(label, new GUIContent(StudioGUI.Fit(ActiveBrushLabel, s_presetChipName, label.width), Loc.T("Choose a brush")), s_presetChipName);
                var well = new Rect(r.x + split, r.y + 3f, Mathf.Max(0f, r.width - split - 24f), r.height - 6f);
                DrawBrushPreviewAt(well);
                Vector3 c = new Vector3(r.xMax - 11f, r.center.y);
                var chevron = new[] { c + new Vector3(-3.5f, -1.5f), c + new Vector3(0f, 2f), c + new Vector3(3.5f, -1.5f) };
                using (new Handles.DrawingScope(EditorStyles.label.normal.textColor)) Handles.DrawAAPolyLine(2f, chevron);
            }
            if (click) OpenBrushPicker(r, 0);
        }

        // The brush-settings fold: more options for the same brush, grouped so no setting stands alone.
        void DrawBrushSettingsFold(bool mask, int tool)
        {
            StudioGUI.Count("paint.moreBrushSettings");
            _foldBrushAdvanced = StudioGUI.Foldout(_foldBrushAdvanced, new GUIContent(Loc.T("Brush settings"),
                Loc.T("Shape, dynamics, colour and pen settings of this brush")));
            if (!_foldBrushAdvanced) return;
            DrawHardnessRow();
            DrawBrushSettings(mask, tool);
        }

        // ---- Fill and Blend cards ----

        void DrawFillCard(bool mask)
        {
            if (StudioGUI.Card(ref _openPaintToolCard, Loc.T("Fill"), FillScopeSummary()))
            {
                DrawFillSettings();
                DrawStrengthRow(2);
            }
            StudioGUI.EndCard();
        }

        void DrawBlendCard()
        {
            string kind = _brush.blendKind == StrokeTool.Smudge ? Loc.T("Smudge") : Loc.T("Blur");
            if (StudioGUI.Card(ref _openPaintToolCard, Loc.T("Blend"), kind)) DrawBlendSettings();
            StudioGUI.EndCard();
        }

        static readonly StrokeTool[] BlendTools = { StrokeTool.Blur, StrokeTool.Smudge };

        void DrawBlendSettings()
        {
            StrokeTool current = _brush.blendKind == StrokeTool.Smudge ? StrokeTool.Smudge : StrokeTool.Blur;
            StrokeTool kind = current;
            StudioGUI.Count("paint.blendKind");
            kind = BlendTools[ToolPalette(Array.IndexOf(BlendTools, current), BlendGlyphs, PaintLabels.blend, PanelContentWidth, scene: false)];
            bool smudge = kind == StrokeTool.Smudge;
            StudioGUI.Count("paint.blendAmount");
            float amount = EditorGUILayout.Slider(new GUIContent(smudge ? Loc.T("Smudge length") : Loc.T("Blur amount"),
                smudge ? Loc.T("How far colour is dragged, as a share of the brush size") : Loc.T("How soft, as a share of the brush size")),
                _brush.blendAmount, 0.1f, 3f);
            StudioGUI.Count("paint.dontSpill");
            bool stay = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Stay in piece"),
                Loc.T("Recommended: never pulls in colour from empty texture space or a neighbouring part, so seams stay clean.")), _brush.blendKeepIsland);

            bool discrete = kind != current || stay != _brush.blendKeepIsland;
            if (!discrete && amount == _brush.blendAmount) return;
            if (discrete)
            {
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
            }
            Undo.RecordObject(this, "Change blend tool settings");
            if (kind != current) _brush.blendKind = kind;
            _brush.blendAmount = amount;
            _brush.blendKeepIsland = stay;
            if (discrete)
            {
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
            }
            Repaint();
            SceneView.RepaintAll();
        }

        // ---- Gradient card ----

        // One control set: it edits the selected gradient, or sets up the next drag when none is being edited.
        void DrawGradientCard()
        {
            var sel = SelectedGradient;
            bool editing = sel != null && (sel.sceneProjection ? !_sceneGradientUseDefaults : !_textureGradientUseDefaults);
            string summary = editing ? Loc.F("Editing “{0}” · a new drag uses the defaults", sel.name) : Loc.T("Next drag");
            bool open = StudioGUI.Card(ref _openPaintToolCard, Loc.T("Gradient"), summary, null, menu =>
            {
                bool idle = !_needsRebuild && _gradDrag == null;
                string busy = Loc.T("Finish the current drag first.");
                StudioGUI.AddItem(menu, Loc.T("Edit the selected gradient"), sel != null && idle, sel == null ? Loc.T("Select a gradient layer first.") : busy,
                    () => ChooseGradientSettings(false), editing);
                StudioGUI.AddItem(menu, Loc.T("Draw a new gradient"), idle, busy, () => ChooseGradientSettings(true), !editing);
                menu.AddSeparator("");
                StudioGUI.AddItem(menu, Loc.T("Copy these settings to the selected layer"), sel != null && !editing,
                    sel == null ? Loc.T("Select a gradient layer first.") : Loc.T("Choose Draw a new gradient first."), () => ApplyGradientDefaults(sel));
            });
            if (open)
            {
                if (editing)
                {
                    DrawSelectedGradientSettings(sel, true);
                    float opacity = PercentSlider(new GUIContent(Loc.T("Opacity"), Loc.T("How strong this gradient is")), sel.opacity);
                    StudioGUI.Count("paint.gradientOpacity", GUILayoutUtility.GetLastRect());
                    if (opacity != sel.opacity) EditGradientLayer(sel, l => l.opacity = opacity);
                }
                else DrawGradientSettings();
            }
            StudioGUI.EndCard();
        }

        void ChooseGradientSettings(bool useDefaults)
        {
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(this, "Choose gradient settings");
            _textureGradientUseDefaults = useDefaults;
            _sceneGradientUseDefaults = useDefaults;
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Repaint();
            SceneView.RepaintAll();
        }

        // Moved controls keep their ids; where a control is now always on screen there is nothing to open.
        partial void RevealInPaintCore(string id, ref bool handled)
        {
            switch (id)
            {
                case "paint.tools":
                case "paint.pickForPaint":
                case "paint.paintSelected":
                case "paint.limitChip":
                case "paint.onAvatar":
                case "paint.smoothJoins":
                case "paint.mirror":
                case "paint.mirrorAxis":
                case "paint.mirrorCheck":
                case "paint.mirrorPlane":
                case "paint.uvAreaLimit":
                case "paint.lockTransparent":
                case "paint.dontSpill":
                case "paint.allowNewPaint":
                case "paint.maskDone":
                case "paint.maskInvert":
                case "paint.maskOverlay":
                case "paint.fillScope":
                case "paint.layerEye":
                case "paint.layerMenu":
                    handled = true;
                    break;
                case "paint.strength":
                case "paint.brushHardness":
                case "paint.size":
                case "paint.brushPresetSize":
                case "paint.brushPicker":
                case "paint.brushes":
                case "paint.moreBrushes":
                case "paint.brushShapes":
                case "paint.brushShapeGrid":
                    _openBrush = true;
                    handled = true;
                    break;
                case "paint.edgeSoftness":
                case "paint.moreBrushSettings":
                case "paint.brushDots":
                    _openBrush = true;
                    _foldBrushAdvanced = true;
                    handled = true;
                    break;
                case "paint.blendKind":
                case "paint.blendAmount":
                case "paint.fillKind":
                case "paint.colourRange":
                case "paint.fillCloseGaps":
                case "paint.fillGrow":
                case "paint.maskFill":
                case "paint.gradientColours":
                case "paint.gradientBar":
                case "paint.gradientSets":
                case "paint.gradientShape":
                case "paint.gradientFlatness":
                case "paint.gradientEdge":
                case "paint.gradientDither":
                case "paint.gradientBlend":
                case "paint.gradientDirection":
                case "paint.gradientApply":
                case "paint.gradientOpacity":
                case "paint.textureGradientMode":
                    _openPaintToolCard = true;
                    handled = true;
                    break;
                case "colour.main":
                case "colour.secondColour":
                case "colour.swap":
                case "colour.eyedropper":
                case "colour.recent":
                case "colour.palettes":
                case "colour.eyedropperOptions":
                case "colour.pickReference":
                    if (_tab != Tab.Paint) return;
                    _openColour = true;
                    handled = true;
                    break;
            }
        }

        static GUIStyle _panelPad;
        static GUIStyle PanelPadStyle => _panelPad ??= new GUIStyle { padding = new RectOffset(4, 4, 4, 6) };

        int WrapToolbar(int selected, GUIContent[] contents, GUIStyle style = null, float rowHeight = 22f, float width = -1f,
            bool navigate = false, int keyboard = 0)
        {
            style ??= GUI.skin.button;
            if (width <= 0f) width = _panelContentWidth - 16f;
            float widest = 0f;
            foreach (var c in contents) widest = Mathf.Max(widest, style.CalcSize(c).x);
            int perRow = Mathf.Clamp(Mathf.FloorToInt(width / (widest + 4f)), 1, contents.Length);
            int rows = Mathf.CeilToInt(contents.Length / (float)perRow);
            perRow = Mathf.CeilToInt(contents.Length / (float)rows);
            var rect = GUILayoutUtility.GetRect(0f, rowHeight * rows, GUILayout.ExpandWidth(true));
            rect.width = Mathf.Min(rect.width, width);
            return navigate ? DrawStepSelectionGrid(rect, selected, contents, perRow, style, keyboard)
                : GUI.SelectionGrid(rect, selected, contents, perRow, style);
        }

        // Kept for the Layers tab: the layer's own limit buttons now live under Mask and limit there.
        void DrawPaintLayerLimitActions(PaintLayer layer)
        {
            if (MaskSelectedForEditing || _needsRebuild) return;
            bool hasLimit = layer.maskMode != MaskMode.WholeTexture;
            bool hasSelection = CanApplyLayerLimit(layer);
            if (!hasLimit && !hasSelection) return;

            bool faces = hasSelection ? HasFaceSelection : layer.maskMode == MaskMode.SelectedFaces;
            bool exclude = LayerLimitExcludesSelection(layer);
            string edit = hasSelection
                ? exclude ? ExcludeSelectionLabel(faces) : Loc.T("Use current selection")
                : faces ? Loc.T("Pick faces") : Loc.T("Pick pieces");
            var use = new GUIContent(edit);
            var remove = new GUIContent(HasFaceSelection ? Loc.T("Remove layer limit") : Loc.T("Paint everywhere"),
                Loc.T("Remove the selection limit from this layer"));
            int action = WrapToolbar(-1, hasLimit ? new[] { use, remove } : new[] { use }, EditorStyles.miniButton, 19f, PanelContentWidth);
            StudioGUI.Count("paint.layerLimit", GUILayoutUtility.GetLastRect());
            if (action == 0)
            {
                if (hasSelection) ChangeSceneBar(edit, () => CaptureLayerLimitSelection(layer, faces, exclude));
                else if (faces) PickFacesForLayer(layer);
                else PickPiecesForLayer(layer);
            }
            else if (action == 1)
            {
                Undo.RecordObject(_recipe, "Remove limit");
                layer.maskMode = MaskMode.WholeTexture;
                MarkEdited();
            }
        }

        List<(StudioGUI.Check kind, string text, string tip)> EmissionNotes()
        {
            var notes = new List<(StudioGUI.Check, string, string)>();
            if (CurrentSlot == null || CurrentSlot.role != TextureRole.Color) return notes;
            foreach (var g in LookCheck.StrongEmissions(_material))
                if (g.map == null || g.map != CurrentSlot.texture)
                    notes.Add((StudioGUI.Check.Note, g.map != null
                        ? Loc.F("{0} adds a lot of light on top of this texture (from “{1}”), so paint here may barely show on the model. Edit that texture instead to change the look.", g.label, g.map.name)
                        : Loc.F("{0} adds a lot of light on top of this texture, so paint here may barely show on the model. Edit the material's emission instead to change the look.", g.label), null));
            return notes;
        }

        List<(StudioGUI.Check kind, string text, string tip)> PaintLayerNotes(PaintLayer pl)
        {
            var notes = new List<(StudioGUI.Check, string, string)>();
            if (pl.clipToBelow)
            {
                var clipBase = ClipBaseOf(ActiveIndex);
                if (clipBase != null)
                {
                    bool hidden = ClipBaseShowsNothing(clipBase);
                    notes.Add((hidden ? StudioGUI.Check.Problem : StudioGUI.Check.Note, hidden
                        ? ClipBlockedText(clipBase)
                        : Loc.F("Clipped to “{0}”: paint only shows where that layer shows.", clipBase.name), null));
                }
            }
            if (!pl.enabled) notes.Add((StudioGUI.Check.Note, Loc.T("This layer is hidden; it will be shown again when you paint."), null));
            if (pl.opacity <= 0.001f) notes.Add((StudioGUI.Check.Problem, Loc.T("This layer is at 0% opacity, so paint won't show."), null));
            // The Limited-to chip owns the piece limit, so it is not repeated as a note.
            if (pl.maskMode == MaskMode.SelectedFaces && !HasCurrentFaceLimit(pl))
                notes.Add((StudioGUI.Check.Problem,
                    Loc.T("This face limit does not match the current UV mesh. Pick new faces or choose Everything."), null));
            if (BlendToolActive && (pl.blend != BlendMode.Normal || pl.HasActiveAdditionalBlends))
                notes.Add((StudioGUI.Check.Note, Loc.F("Blur and smudge go on a new “Blending” layer above “{0}”. They need just Normal blend mode.", pl.name), null));
            return notes;
        }

        void MarkBrushEdited()
        {
            _brush.edited = true;
            Repaint();
            SceneView.RepaintAll();
        }

        float PanelContentWidth => _panelContentWidth - 30f;

        bool ActiveBrushIsUser => _brush.presetIsUser || !BrushLibrary.BuiltIn.Any(preset => preset.name == _brush.presetName);

        string ActiveBrushLabel => (ActiveBrushIsUser ? _brush.presetName : BrushLabel(_brush.presetName)) + (_brush.edited ? "*" : "");

        const float ChipThumbW = 32f, ChipThumbH = 14f;
        static GUIStyle _chipStyle;
        static GUIStyle ChipStyle => _chipStyle ??= new GUIStyle(EditorStyles.miniButton)
            { padding = new RectOffset((int)ChipThumbW + 8, 2, 2, 2), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
        BrushChipThumbs _chipThumbs;

        void DrawChipThumb(Rect chip, BrushPreset p)
        {
            if (Event.current.type != EventType.Repaint) return;
            var r = new Rect(chip.x + 4, chip.y + (chip.height - ChipThumbH) * 0.5f, ChipThumbW, ChipThumbH);
            EditorGUI.DrawRect(r, StudioGUI.CanvasBg);
            _chipThumbs ??= new BrushChipThumbs();
            float ppp = EditorGUIUtility.pixelsPerPoint;
            var tex = _chipThumbs.Get(p, Mathf.RoundToInt(r.width * ppp), Mathf.RoundToInt(r.height * ppp));
            var old = GUI.color;
            GUI.color = new Color(0.92f, 0.92f, 0.92f, 1f);
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        void DrawBrushButtons(List<(BrushPreset preset, bool user)> list)
        {
            float avail = PanelContentWidth;
            const float spacing = 3f;
            float usualWidth = 84f + ChipThumbW + 8f;
            int preferredColumns = Mathf.Clamp(Mathf.FloorToInt((avail + spacing) / (usualWidth + spacing)), 2, 5);
            BrushPreset apply = null;
            bool applyUser = false;
            bool activeUser = ActiveBrushIsUser;
            string keepsSize = Loc.T("Keeps your current brush size.");
            var chips = new (GUIContent label, float width, bool active)[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var (preset, user) = list[i];
                bool on = _brush.presetName == preset.name && user == activeUser;
                string name = user ? "★ " + preset.name : BrushLabel(preset.name);
                string tip = user ? Loc.T("Your saved brush") : on && _brush.edited
                    ? Loc.T("Click to reset to the original brush") : null;
                var label = new GUIContent("*" + name, name + "\n" + (tip == null ? "" : tip + "\n") + keepsSize);
                chips[i] = (label, ChipStyle.CalcSize(label).x + 4f, on);
                if (!on || !_brush.edited) label.text = name;
            }

            for (int i = 0; i < list.Count;)
            {
                int cols = preferredColumns;
                while (cols > 1)
                {
                    float width = (avail - (cols - 1) * spacing) / cols;
                    int end = Mathf.Min(i + cols, chips.Length);
                    int fit = i;
                    while (fit < end && chips[fit].width <= width) fit++;
                    if (fit == end) break;
                    cols--;
                }
                float bw = (avail - (cols - 1) * spacing) / cols;
                using (new EditorGUILayout.HorizontalScope())
                {
                    for (int j = i; j < i + cols && j < list.Count; j++)
                    {
                        var (p, user) = list[j];
                        var (label, _, on) = chips[j];
                        bool now = GUILayout.Toggle(on, label, ChipStyle, GUILayout.Width(bw), GUILayout.Height(20));
                        DrawChipThumb(GUILayoutUtility.GetLastRect(), p);
                        if (now != on) { apply = p; applyUser = user; }
                    }
                }
                i += cols;
            }
            if (apply != null) ApplyBrushPreset(apply, applyUser);
        }

        void ApplyBrushPreset(BrushPreset preset, bool user)
        {
            Undo.RecordObject(this, Loc.T("Choose brush preset"));
            SetBrushPreset(preset, user);
        }

        void SetBrushPreset(BrushPreset preset, bool user)
        {
            float size = _brush.size;
            preset.ApplyTo(_brush);
            _brush.size = size;
            _brush.presetIsUser = user;
            BrushStampCache.RequestWarm(_brush.shape);
            Repaint();
            SceneView.RepaintAll();
        }

        float DrawBrushSize(string label, float width, string restoreControl, bool scene = false)
        {
            var source = ActiveBrushIsUser ? (IEnumerable<BrushPreset>)BrushLibrary.User : BrushLibrary.BuiltIn;
            var preset = source.FirstOrDefault(brush => brush.name == _brush.presetName);
            var title = new GUIContent(label, Loc.T("Brush diameter in source texture pixels. [ and ] change it."));
            float Slider()
            {
                var content = scene ? SceneSliderLabel(title, width) : title;
                var size = StudioGUI.LogSlider(content, _brush.size, BrushSettings.MinSize, BrushSettings.MaxSize, null);
                if (scene) StudioGUI.Count("scene.brushSize", GUILayoutUtility.GetLastRect());
                return size;
            }
            float saved = preset != null && float.IsFinite(preset.size)
                ? Mathf.Clamp(preset.size, BrushSettings.MinSize, BrushSettings.MaxSize) : _brush.size;
            bool canRestore = !Mathf.Approximately(saved, _brush.size);
            string tip = canRestore ? Loc.F("Use preset size ({0:0.#} px)", saved) : null;
            if (width < 175f)
            {
                using (new EditorGUILayout.VerticalScope())
                {
                    float size = Slider();
                    var rect = GUILayoutUtility.GetRect(0f, canRestore ? EditorGUIUtility.singleLineHeight : 0f, GUILayout.MaxWidth(width));
                    if (!canRestore) return size;
                    bool restore = GUI.Button(rect, new GUIContent(Loc.T("Use preset size"), tip), EditorStyles.miniButton);
                    StudioGUI.Count(restoreControl, rect);
                    return restore ? saved : size;
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                float previousLabelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Min(previousLabelWidth, width * 0.38f);
                float size;
                try { size = Slider(); }
                finally { EditorGUIUtility.labelWidth = previousLabelWidth; }
                float buttonWidth = canRestore ? 24f : 0f;
                var rect = GUILayoutUtility.GetRect(buttonWidth, EditorGUIUtility.singleLineHeight, GUILayout.Width(buttonWidth));
                if (!canRestore) return size;
                bool restore = GUI.Button(rect, StudioGUI.Icon("Refresh", "", tip), EditorStyles.miniButton);
                StudioGUI.Count(restoreControl, rect);
                return restore ? saved : size;
            }
        }

        // Draws the live stroke preview of the current brush into a well, e.g. on the preset chip.
        void DrawBrushPreviewAt(Rect r)
        {
            if (Event.current.type != EventType.Repaint || r.width < 4f || r.height < 4f) return;
            EditorGUI.DrawRect(r, StudioGUI.CanvasBg);
            if (_brush.opacity <= 0f) return;
            if (_brushPreview == null) _brushPreview = new BrushPreview();
            float ppp = EditorGUIUtility.pixelsPerPoint;
            var tex = _brushPreview.Get(_brush, Mathf.RoundToInt(r.width * ppp), Mathf.RoundToInt(r.height * ppp), _brush.opacity);
            var old = GUI.color;
            GUI.color = _brush.mode == BrushMode.Erase
                ? new Color(1f, 0.6f, 0.6f, 1f)
                : MaskEditing || BlendToolActive ? new Color(0.92f, 0.92f, 0.92f, 1f)
                : new Color(_brush.color.r, _brush.color.g, _brush.color.b, 1f);
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        void DrawBrushTip(float width = -1f)
        {
            var sh = _brush.shape;
            EnsureBrushAlphaLabels();
            var tip = SteppedChoice(new GUIContent(Loc.T("Tip"), Loc.T("Choose a simple tip, a brush shape or paint that runs down the surface.")),
                sh.tip, AllBrushTips, (rect, value) =>
                {
                    int next = EditorGUI.Popup(rect, Array.IndexOf(AllBrushTips, value), _brushTipLabels);
                    return next >= 0 ? AllBrushTips[next] : value;
                }, width);
            if (width > 0f) StudioGUI.Count("scene.brushTip", GUILayoutUtility.GetLastRect());
            if (tip != sh.tip)
            {
                Undo.RecordObject(this, Loc.T("Change brush tip"));
                sh.tip = tip;
                if (tip == BrushTip.Stamp)
                {
                    if (!BrushStampLibrary.IsValid(sh.alphaId, sh.alphaVersion))
                    { sh.alphaId = "procedural_round"; sh.alphaVersion = BrushStampLibrary.Version; }
                    sh.jitterVersion = 1;
                }
                BrushStampCache.RequestWarm(sh);
                MarkBrushEdited();
            }
        }

        static readonly bool[] BrushDotModes = { false, true };

        static readonly BristleLoad[] BristleLoads = { BristleLoad.Dry, BristleLoad.Natural, BristleLoad.Loaded };
        string _bristleLoadLanguage;
        GUIContent[] _bristleLoadLabels;

        void DrawBristleLoad(float width = -1f)
        {
            var shape = _brush.shape;
            if (shape?.tip != BrushTip.Bristle) return;
            if (_bristleLoadLabels == null || _bristleLoadLanguage != Loc.Current)
            {
                _bristleLoadLanguage = Loc.Current;
                _bristleLoadLabels = new[]
                {
                    new GUIContent(Loc.T("Dry"), Loc.T("Fine hairs leave broken tracks.")),
                    new GUIContent(Loc.T("Natural"), Loc.T("Separate hairs follow the stroke.")),
                    new GUIContent(Loc.T("Loaded"), Loc.T("Fuller tracks blend into a solid stroke.")),
                };
            }
            GUILayout.Label(Loc.T("Bristle paint load"), EditorStyles.miniLabel);
            int current = Array.IndexOf(BristleLoads, shape.bristleLoad);
            int next = WrapToolbar(current, _bristleLoadLabels, EditorStyles.miniButton, 18f, width, navigate: true);
            if (next == current || next < 0) return;
            Undo.RecordObject(this, Loc.T("Bristle paint load"));
            shape.bristleLoad = BristleLoads[next];
            MarkBrushEdited();
            Learn.Did(LearnEvents.BristleLoadChanged);
        }

        void DrawBrushDotSize(float width = -1f)
        {
            var shape = _brush.shape;
            if (!shape.HasDots) return;
            bool scale = shape.dotSize <= 0f;
            var modes = new[] { Loc.T("Fixed size"), Loc.T("Scale with brush") };
            bool nextScale = SteppedChoice(new GUIContent(Loc.T("Dots"), Loc.T("Change the spread with Size. Fixed dots keep their own diameter.")),
                scale, BrushDotModes, (rect, current) => EditorGUI.Popup(rect, current ? 1 : 0, modes) == 1, width);
            StudioGUI.Count(width > 0f ? "scene.brushDots" : "paint.brushDots", GUILayoutUtility.GetLastRect());
            float size = shape.dotSize;
            if (!scale)
            {
                var label = new GUIContent(Loc.T("Dot size (px)"), Loc.T("Diameter in source texture pixels, before jitter or pen pressure."));
                if (width > 0f)
                {
                    var row = SceneBarRow(width);
                    float previousLabelWidth = EditorGUIUtility.labelWidth;
                    EditorGUIUtility.labelWidth = Mathf.Min(EditorStyles.label.CalcSize(label).x + 4f, Mathf.Max(48f, row.width - 42f));
                    try { size = EditorGUI.DelayedFloatField(row, label, size); }
                    finally { EditorGUIUtility.labelWidth = previousLabelWidth; }
                }
                else size = EditorGUILayout.DelayedFloatField(label, size);
            }
            if (nextScale) size = 0f;
            else if (scale) size = shape.tip == BrushTip.Spray ? BrushShape.SprayDotSize : BrushShape.SplatterDotSize;
            else size = float.IsFinite(size) ? Mathf.Clamp(size, 1f, BrushShape.MaxDotSize) : shape.dotSize;
            if (size == shape.dotSize) return;
            Undo.RecordObject(this, Loc.T("Change dot size"));
            shape.dotSize = size;
            MarkBrushEdited();
        }

        // The Brush settings fold, grouped under four sub-headings. Saving and deleting brushes is in the Brush picker.
        void DrawBrushSettings(bool mask, int tool)
        {
            var sh = _brush.shape;
            StudioGUI.SubHead(Loc.T("Shape"));
            DrawBrushTip();
            EditorGUI.BeginChangeCheck();
            sh.spacing = EditorGUILayout.Slider(new GUIContent(Loc.T("Spacing"), Loc.T("Distance between dabs. Higher = dotted line.")),
                sh.spacing, 0.02f, Mathf.Max(4f, sh.spacing));
            if (sh.tip == BrushTip.Bristle || sh.tip == BrushTip.Spray)
                sh.density = EditorGUILayout.IntSlider(new GUIContent(sh.tip == BrushTip.Bristle ? Loc.T("Bristles") : Loc.T("Particles")), sh.density, 1, 48);
            if (sh.tip == BrushTip.Round || sh.tip == BrushTip.Square || sh.tip == BrushTip.Stamp)
                sh.roundness = EditorGUILayout.Slider(new GUIContent(Loc.T("Roundness"), Loc.T("Lower = flat tip (calligraphy, marker)")), sh.roundness, 0.05f, 1f);
            if (sh.tip != BrushTip.Spray)
                sh.angle = EditorGUILayout.Slider(new GUIContent(Loc.T("Angle")), sh.angle, -180f, 180f);
            if (EditorGUI.EndChangeCheck()) MarkBrushEdited();
            if (sh.tip == BrushTip.Stamp)
            {
                var row = GUILayoutUtility.GetRect(0, 20f, GUILayout.ExpandWidth(true));
                row.width = Mathf.Min(row.width, PanelContentWidth);
                if (GUI.Button(row, new GUIContent(Loc.F("Shape: {0}", CurrentBrushAlphaLabel()), Loc.T("Choose a stamp shape")), EditorStyles.miniPullDown))
                    OpenBrushPicker(row, 1);
                StudioGUI.Count("paint.brushShapes", row);
            }
            DrawBristleLoad();
            DrawBrushDotSize();

            StudioGUI.SubHead(Loc.T("Dynamics"));
            EditorGUI.BeginChangeCheck();
            sh.buildUp = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Airbrush (build up)"), Loc.T("Paint keeps building up while you brush over the same spot")), sh.buildUp);
            if (sh.buildUp) sh.flow = EditorGUILayout.Slider(new GUIContent(Loc.T("Flow"), Loc.T("How much each dab adds")), sh.flow, 0.01f, 1f);
            sh.grain = EditorGUILayout.Slider(new GUIContent(Loc.T("Grain"), Loc.T("Paper texture in the paint (chalk, pencil)")), sh.grain, 0f, 1f);
            if (sh.grain > 0f) sh.grainSize = EditorGUILayout.Slider(new GUIContent(Loc.T("Grain size (px)")), sh.grainSize, 1f, 64f);
            sh.scatter = EditorGUILayout.Slider(new GUIContent(Loc.T("Scatter"), Loc.T("Random offset of each dab")), sh.scatter, 0f, 3f);
            sh.sizeJitter = EditorGUILayout.Slider(new GUIContent(Loc.T("Size jitter")), sh.sizeJitter, 0f, 1f);
            sh.opacityJitter = EditorGUILayout.Slider(new GUIContent(Loc.T("Opacity jitter")), sh.opacityJitter, 0f, 1f);
            if (sh.tip == BrushTip.Stamp && sh.jitterVersion > 0)
            {
                float angleJitter = EditorGUILayout.Slider(new GUIContent(Loc.T("Angle jitter")), sh.angleJitter, 0f, 1f);
                if (angleJitter != sh.angleJitter)
                {
                    Undo.RecordObject(this, Loc.T("Change brush jitter"));
                    sh.angleJitter = angleJitter;
                }
            }
            if (Event.current.type == EventType.Layout) _penShown = _penInput || _brush.pen != null;
            bool colourSettings = tool == 0 && !mask;
            if (colourSettings)
            {
                StudioGUI.SubHead(Loc.T("Colour"));
                DrawBrushColourSettings(sh);
            }
            if (EditorGUI.EndChangeCheck()) MarkBrushEdited();

            if (_penShown)
            {
                StudioGUI.SubHead(Loc.T("Pen"));
                DrawPenControls(-1f, false);
            }
        }

        void DrawBrushColourSettings(BrushShape shape)
        {
            shape.colorJitter = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Colour variety per stroke"),
                Loc.T("Each stroke gets a slightly different colour: natural variation for hair strands, fabric or skin.")), shape.colorJitter);
            if (shape.colorJitter)
            {
                EditorGUI.indentLevel++;
                shape.jitterHue = EditorGUILayout.Slider(new GUIContent(Loc.T("Hue (°)"), Loc.T("How far the hue may move, either way")), shape.jitterHue, 0f, 180f);
                shape.jitterSaturation = EditorGUILayout.Slider(new GUIContent(Loc.T("Saturation")), shape.jitterSaturation, 0f, 1f);
                shape.jitterLuminosity = EditorGUILayout.Slider(new GUIContent(Loc.T("Luminosity")), shape.jitterLuminosity, 0f, 1f);
                shape.jitterSubBlend = EditorGUILayout.Slider(new GUIContent(Loc.T("Blend with second colour"), Loc.T("Up to this much of the second colour is mixed into each stroke")), shape.jitterSubBlend, 0f, 1f);
                EditorGUI.indentLevel--;
            }
            _brush.colorMixing = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Colour mixing (blends with what's there)"),
                Loc.T("The brush picks up the colours underneath and mixes them with its own, like wet paint.")), _brush.colorMixing);
            if (_brush.colorMixing)
            {
                EditorGUI.indentLevel++;
                _brush.amountOfPaint = EditorGUILayout.Slider(new GUIContent(Loc.T("Amount of paint"), Loc.T("1 = only the brush colour. Lower = more of the colour underneath shows through.")), _brush.amountOfPaint, 0.05f, 1f);
                _brush.colorStretch = EditorGUILayout.Slider(new GUIContent(Loc.T("Colour stretch"), Loc.T("How far the colours underneath are pulled together, as a share of the brush size")), _brush.colorStretch, 0.1f, 2f);
                EditorGUI.indentLevel--;
            }
        }

        bool SaveNamedBrush(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return false;
            string name = input.Trim();
            if (BrushLibrary.User.Any(preset => preset.name == name))
            {
                if (!StudioDialog.Ask(Loc.T("Replace saved brush"), Loc.F("Replace “{0}” with the current brush settings?", name),
                        Loc.T("Replace"), Msg.BtnCancel)) return false;
            }
            else if (BrushLibrary.BuiltIn.Any(preset => string.Equals(preset.name, name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(BrushLabel(preset.name).Trim(), name, StringComparison.OrdinalIgnoreCase)))
            {
                Toast(Loc.F("“{0}” is a built-in brush. Give your brush a different name.", name), MessageType.Warning, 5f);
                return false;
            }

            Undo.RecordObject(this, Loc.T("Save this brush"));
            BrushLibrary.Save(BrushPreset.From(_brush, name));
            _brush.presetName = name;
            _brush.presetIsUser = true;
            _brush.edited = false;
            _newBrushName = "";
            Toast(Loc.F("Saved brush “{0}”. It's under My brushes in the brush picker.", name), MessageType.Info, 3f);
            return true;
        }
    }
}


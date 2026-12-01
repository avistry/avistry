using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The small shared Textures surface several tabs call: inline Tool cards, the Limit chip, the paint mode strip
    // and the Reveal hooks. It draws the same controls in the panel and in the Scene bar from one state.
    partial class AvatarTextureWindow
    {
        internal enum ToolCard { None, Mask, Decals, Maps, FaceShadow, CopySettings, CheckMaterials }

        // One rare tool open at a time, in the home tab of the tool. Not saved: a new window starts with none open.
        [NonSerialized] ToolCard _toolCard;

        static Tab ToolCardHome(ToolCard c) => c switch
        {
            ToolCard.Mask or ToolCard.Decals => Tab.Layers,
            ToolCard.Maps or ToolCard.FaceShadow => Tab.Save,
            ToolCard.CopySettings or ToolCard.CheckMaterials => Tab.Target,
            _ => Tab.Target,
        };

        static string ToolCardTitle(ToolCard c) => c switch
        {
            ToolCard.Mask => Loc.T("Add a mask"),
            ToolCard.Decals => Loc.T("Flatten decals"),
            ToolCard.Maps => Loc.T("Make maps"),
            ToolCard.FaceShadow => Loc.T("Face shadow"),
            ToolCard.CopySettings => Loc.T("Copy settings from another part"),
            ToolCard.CheckMaterials => Loc.T("Check materials"),
            _ => "",
        };

        bool ToolCardOpen(ToolCard c) => c != ToolCard.None && _toolCard == c;

        // Opens the card in its home tab whatever More options is, so a hint can lead straight to a rare tool.
        internal void OpenToolCard(ToolCard c)
        {
            if (c == ToolCard.None) { CloseToolCard(); return; }
            var home = ToolCardHome(c);
            if (_tab != home) SetTab(home);
            if (_tab != home) return;
            _toolCard = c;
            Repaint();
        }

        internal void CloseToolCard()
        {
            if (_toolCard == ToolCard.None) return;
            _toolCard = ToolCard.None;
            Repaint();
        }

        // What the slot shows is decided on Layout, so a card opened or closed mid-frame cannot change the controls.
        [NonSerialized] ToolCard _toolCardDrawn;

        // Draws the open Tool card of this tab, if any, as a Card with a Close button.
        void DrawToolCardSlot(Tab home)
        {
            if (Event.current.type == EventType.Layout)
                _toolCardDrawn = _toolCard != ToolCard.None && ToolCardHome(_toolCard) == home ? _toolCard : ToolCard.None;
            var c = _toolCardDrawn;
            if (c == ToolCard.None) return;

            bool open = true;
            StudioGUI.Card(ref open, ToolCardTitle(c));
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent(Loc.T("Close"), Loc.T("Close this tool")), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    CloseToolCard();
            }
            switch (c)
            {
                case ToolCard.Mask: DrawMaskBuilderGroup(); break;
                case ToolCard.Decals: DrawDecalsGroup(); break;
                case ToolCard.Maps: DrawMapsGroup(); break;
                case ToolCard.FaceShadow: DrawFaceShadowGroup(); break;
                case ToolCard.CopySettings: DrawAdvancedCopy(); break;
                case ToolCard.CheckMaterials: DrawAuditGroup(); break;
            }
            StudioGUI.EndCard();
        }

        // ---- Limit chip ----

        [NonSerialized] bool _limitChipShown, _limitChipFaces, _limitChipFromLayer, _limitChipNewLayer, _limitChipAreaOnly;
        [NonSerialized] int _limitChipCount;

        void RefreshLimitChip()
        {
            _limitChipShown = false;
            if (_recipe == null || _uv == null) return;
            var layer = ActiveLayer;
            if (layer != null && layer.maskMode != MaskMode.WholeTexture)
            {
                _limitChipFromLayer = true;
                _limitChipFaces = layer.maskMode == MaskMode.SelectedFaces;
                _limitChipCount = _limitChipFaces ? layer.faces.Count : layer.islands.Count;
                _limitChipShown = true;
            }
            else if (SelectedElementCount > 0)
            {
                _limitChipFromLayer = false;
                _limitChipFaces = HasFaceSelection;
                _limitChipCount = SelectedElementCount;
                _limitChipShown = true;
            }
            _limitChipNewLayer = false;
            if (_limitChipShown && HasFaceSelection && layer != null && !MatchesFaceSelection(layer) && _brush.mode != BrushMode.Erase)
            {
                _limitChipFromLayer = false;
                _limitChipFaces = true;
                _limitChipCount = SelectedElementCount;
                _limitChipNewLayer = true;
            }
            _limitChipAreaOnly = !_limitChipShown && _uvPaintLimit != UvPaintLimit.None;
            if (_limitChipAreaOnly) _limitChipShown = true;
        }

        // A read-only chip that opens the owner of the limit. Nothing is drawn when painting is not limited.
        internal void DrawLimitChip(float width, bool scene)
        {
            if (Event.current.type == EventType.Layout) RefreshLimitChip();
            if (!_limitChipShown) return;
            var r = scene ? SceneBarRow(width, 20f) : GUILayoutUtility.GetRect(0, 20f, GUILayout.ExpandWidth(true));
            if (!scene) r.width = Mathf.Min(r.width, Mathf.Max(width, 1f));
            string text = _limitChipAreaOnly ? Loc.T("Limited to part of the texture")
                : _limitChipFaces
                ? (_limitChipCount == 1 ? Loc.T("Limited to 1 face") : Loc.F("Limited to {0} faces", _limitChipCount))
                : (_limitChipCount == 1 ? Loc.T("Limited to 1 piece") : Loc.F("Limited to {0} pieces", _limitChipCount));
            string tip = _limitChipFromLayer
                ? Loc.T("This layer only shows on these pieces. Click to change or remove the limit.")
                : Loc.T("Painting stays on the selected pieces. Click to paint on them or change the limit.");
            if (_limitChipAreaOnly) tip = Loc.T("New brush and Fill marks stay inside the paint area. Click to turn it off.");
            else if (_limitChipNewLayer) tip += " " + Loc.T("The next stroke starts a new layer limited to these faces.");
            // A small pill hugging its text, so it can't be mistaken for the full-width layer dropdown above it.
            float pillW = Mathf.Min(r.width, Mathf.Ceil(EditorStyles.miniLabel.CalcSize(new GUIContent(text)).x) + 28f);
            var pill = new Rect(r.x, r.y + 2f, pillW, r.height - 4f);
            bool click = StudioGUI.KeyboardButton(pill, 61600, out bool hover, out bool focus);
            if (Event.current.type == EventType.Repaint)
            {
                var tint = StudioGUI.Accent;
                var fill = tint; fill.a = hover ? 0.45f : 0.3f;
                StudioGUI.DrawRoundedBox(pill, fill, tint, pill.height * 0.5f);
                if (focus) StudioGUI.DrawRoundedBorder(new Rect(pill.x + 2f, pill.y + 2f, pill.width - 4f, pill.height - 4f), StudioGUI.CardAccent, 3f);
                var label = new Rect(pill.x + 9f, pill.y, Mathf.Max(0f, pill.width - 24f), pill.height);
                GUI.Label(label, new GUIContent(StudioGUI.Fit(text, EditorStyles.miniLabel, label.width), tip), EditorStyles.miniLabel);
                Vector3 c = new Vector3(pill.xMax - 10f, pill.center.y);
                var chevron = new[] { c + new Vector3(-3.5f, -1.5f), c + new Vector3(0f, 2f), c + new Vector3(3.5f, -1.5f) };
                using (new Handles.DrawingScope(EditorStyles.label.normal.textColor)) Handles.DrawAAPolyLine(2f, chevron);
            }
            StudioGUI.Count(scene ? "scene.limitChip" : "paint.limitChip", pill);
            if (!click) return;

            var menu = new GenericMenu();
            bool inPaint = _tab == Tab.Paint && !MaskEditing && _uv != null;
            StudioGUI.AddItem(menu, Loc.T("Pick for paint"), inPaint && !PickingForPaint, Loc.T("Open the Paint tab first."), () =>
            {
                Undo.RecordObject(this, "Pick for paint");
                SetPickForPaint(true);
            });
            StudioGUI.AddItem(menu, PaintSelectionContent().text, CanPaintCurrentSelection, Loc.T("Select pieces first."), PaintCurrentSceneSelection);
            StudioGUI.AddItem(menu, GradientSelectionContent().text, CanGradientCurrentSelection, Loc.T("Select pieces first."), GradientCurrentSceneSelection);
            menu.AddSeparator("");
            StudioGUI.AddItem(menu, Loc.T("Turn off paint area"), _uvPaintLimit != UvPaintLimit.None, Loc.T("No paint area is set."), () =>
            {
                Undo.RecordObject(this, "Change paint area");
                _uvPaintLimit = UvPaintLimit.None;
                Repaint();
                SceneView.RepaintAll();
            });
            var layer = _limitChipFromLayer ? ActiveLayer : null;
            StudioGUI.AddItem(menu, Loc.T("Use whole texture"), true, null, () => AffectEverything(layer));
            StudioGUI.AddItem(menu, Loc.T("Change the limit…"), _recipe != null, Loc.T("Nothing to edit yet."), () =>
            {
                SetTab(Tab.Layers);
                if (_tab == Tab.Layers) _openLayerSettings = _foldLayerWhere = true;
            });
            menu.DropDown(pill);
        }

        // ---- Paint mode strip ----

        // One row of toggles bound to the same fields in the Paint tab and the Scene bar, so the two always agree.
        internal void DrawPaintModeStrip(float width, bool scene)
        {
            if (!scene)
            {
                DrawBrushOptionsButton(width);
                return;
            }
            bool more = Advanced;
            const float overflow = 26f;
            var row = scene ? SceneBarRow(width, 26f) : GUILayoutUtility.GetRect(0, 26f, GUILayout.ExpandWidth(true));
            if (!scene) row.width = Mathf.Min(row.width, Mathf.Max(width, 1f));
            float cw = Mathf.Floor((row.width - (more ? overflow : 0f)) / 4f);
            string onModelText = Loc.T("On the model"), joinsText = Loc.T("Smooth joins"), mirrorText = Loc.T("Mirror"), spotText = Loc.T("Spotlight");
            // All four names or none: labels show only when the longest one fits its cell (Mirror also holds its arrow).
            float need = Mathf.Max(StudioGUI.SelectionCellWidth(new GUIContent(onModelText)), StudioGUI.SelectionCellWidth(new GUIContent(joinsText)),
                StudioGUI.SelectionCellWidth(new GUIContent(spotText)), StudioGUI.SelectionCellWidth(new GUIContent(mirrorText)) + 16f);
            bool labels = cw - 2f >= need;
            string p = scene ? "scene." : "paint.";
            int i = 0;
            Rect Next() => new Rect(row.x + cw * i++, row.y, cw - 2f, row.height);

            var rect = Next();
            if (ModeCell(rect, SelectGlyph.Paint, onModelText,
                    Loc.T("Drag on the model in the Scene view. Alt+drag and right-drag still move the camera."), _paintInScene, true, null, labels))
            {
                Undo.RecordObject(this, "Toggle paint on model");
                _paintInScene = !_paintInScene;
                Repaint();
                SceneView.RepaintAll();
            }
            StudioGUI.Count(scene ? "scene.onModel" : "paint.onAvatar", rect);

            rect = Next();
            string joinTip = Loc.T("On the model, supported brush tips follow the surface across UV seams and keep their size.");
            if (_brush.surfaceBrush && _paintInScene && !_brush.fillTool)
            {
                if (BlendToolActive && _brush.blendKind == StrokeTool.Smudge)
                    joinTip += "\n" + Loc.T("Smudge is painted flat on the texture, so it stops at seams. Blur crosses them.");
                else if (_brush.shape != null && !_brush.shape.SurfaceCapable)
                    joinTip += "\n" + Loc.T("This brush tip is painted flat on the texture, so it stops at seams. Round tips without scatter cross them.");
                else if (_brush.stayInsideIslands && Advanced)
                    joinTip += "\n" + Loc.T("The 3D brush can cross a joined seam before the brush centre reaches it.");
            }
            if (ModeCell(rect, SelectGlyph.Blur, joinsText,
                    joinTip,
                    _brush.surfaceBrush, _paintInScene, Loc.T("Turn on On the model first."), labels))
            {
                Undo.RecordObject(this, "Toggle smooth joins");
                _brush.surfaceBrush = !_brush.surfaceBrush;
                Repaint();
                SceneView.RepaintAll();
            }
            StudioGUI.Count(p + "smoothJoins", rect);

            rect = Next();
            string mirrorWhy = GradientToolActive ? Loc.T("Gradients aren't mirrored (they're layers across the texture).")
                : MirrorNeedsClassicAxis ? MirrorClassicHint : null;
            var arrow = new Rect(rect.xMax - 16f, rect.y, 16f, rect.height);
            var body = new Rect(rect.x, rect.y, rect.width - 16f, rect.height);
            bool mirrorClick = ModeCell(body, SelectGlyph.Replace, mirrorText,
                Loc.T("Also paint the mirror image on the other side of the model. Right-click or use the arrow for the direction."),
                _symmetry && mirrorWhy == null, mirrorWhy == null, mirrorWhy, labels);
            StudioGUI.Count(p + "mirror", rect);
            bool arrowClick = StudioGUI.KeyboardButton(arrow, 61601, out bool arrowHover, out _);
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                if (arrowHover) StudioGUI.DrawRounded(arrow, StudioGUI.TabActiveBg, 3f);
                Vector3 c = arrow.center;
                var chevron = new[] { c + new Vector3(-3f, -1.5f), c + new Vector3(0f, 1.5f), c + new Vector3(3f, -1.5f) };
                using (new Handles.DrawingScope(EditorStyles.label.normal.textColor)) Handles.DrawAAPolyLine(2f, chevron);
            }
            StudioGUI.TipOver(arrow, Loc.T("Mirror direction"));
            bool rightClick = e.type == EventType.MouseDown && e.button == 1 && body.Contains(e.mousePosition);
            if (rightClick) e.Use();
            if (mirrorClick && mirrorWhy == null) SetSymmetryEnabled(!_symmetry);
            if (arrowClick || rightClick) StudioGUI.Popover(rect, new Vector2(320f, more ? 360f : 250f), DrawMirrorOptions, this);

            rect = Next();
            if (ModeCell(rect, SelectGlyph.Spotlight, spotText,
                    Loc.T("While painting, dim everything outside the selected pieces and hide the orange selection."),
                    _focusWhilePainting, CanvasPainting, Loc.T("Spotlight works while the Paint tab is open."), labels))
            {
                Undo.RecordObject(this, "Toggle Spotlight");
                _focusWhilePainting = !_focusWhilePainting;
                Repaint();
                SceneView.RepaintAll();
            }
            StudioGUI.Count(p + "spotlight", rect);
            if (!more) return;

            // Lock alpha and Paint area sit behind the strip's own menu, so the strip stays four chips.
            var menuRect = new Rect(row.xMax - overflow, row.y, overflow, row.height);
            var paintLayer = ActiveLayer as PaintLayer;
            StudioGUI.OverflowButton(menuRect, menu =>
            {
                StudioGUI.AddItem(menu, Loc.T("Lock alpha"), paintLayer != null, Loc.T("Pick a Paint layer first."), () =>
                {
                    Undo.RecordObject(_recipe, "Only recolour existing paint");
                    paintLayer.lockTransparent = !paintLayer.lockTransparent;
                    MarkEdited();
                }, paintLayer != null && paintLayer.lockTransparent);
                menu.AddItem(new GUIContent(Loc.T("Paint area") + "…"), _uvPaintLimit != UvPaintLimit.None,
                    () => StudioGUI.Popover(menuRect, new Vector2(300f, 190f), DrawPaintAreaOptions, this));
            });
            StudioGUI.Count(p + "lockTransparent", menuRect);
            StudioGUI.Count(scene ? "scene.paintArea" : "paint.uvAreaLimit", menuRect);
        }

        // The Paint tab keeps the four modes (and Lock alpha, Paint area) behind one labelled button, so no icon row stays
        // unnamed at narrow widths. The Scene bar keeps its cells.
        void DrawBrushOptionsButton(float width)
        {
            var row = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            var content = new GUIContent(Loc.T("Brush options"), Loc.T("On the model, Smooth joins, Mirror and Spotlight"));
            bool click = EditorGUI.DropdownButton(row, content, FocusType.Keyboard, EditorStyles.miniPullDown);
            StudioGUI.Count("paint.onAvatar", row);
            if (!click) return;

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Loc.T("On the model")), _paintInScene, () =>
            {
                Undo.RecordObject(this, "Toggle paint on model");
                _paintInScene = !_paintInScene;
                Repaint();
                SceneView.RepaintAll();
            });
            StudioGUI.AddItem(menu, Loc.T("Smooth joins"), _paintInScene, Loc.T("Turn on On the model first."), () =>
            {
                Undo.RecordObject(this, "Toggle smooth joins");
                _brush.surfaceBrush = !_brush.surfaceBrush;
                Repaint();
                SceneView.RepaintAll();
            }, _brush.surfaceBrush);
            string mirrorWhy = GradientToolActive ? Loc.T("Gradients aren't mirrored (they're layers across the texture).")
                : MirrorNeedsClassicAxis ? MirrorClassicHint : null;
            StudioGUI.AddItem(menu, Loc.T("Mirror"), mirrorWhy == null, mirrorWhy, () => SetSymmetryEnabled(!_symmetry), _symmetry && mirrorWhy == null);
            menu.AddItem(new GUIContent(Loc.T("Mirror direction") + "…"), false,
                () => StudioGUI.Popover(row, new Vector2(320f, Advanced ? 360f : 250f), DrawMirrorOptions, this));
            StudioGUI.AddItem(menu, Loc.T("Spotlight"), CanvasPainting, Loc.T("Spotlight works while the Paint tab is open."), () =>
            {
                Undo.RecordObject(this, "Toggle Spotlight");
                _focusWhilePainting = !_focusWhilePainting;
                Repaint();
                SceneView.RepaintAll();
            }, _focusWhilePainting);
            if (Advanced)
            {
                menu.AddSeparator("");
                var paintLayer = ActiveLayer as PaintLayer;
                StudioGUI.AddItem(menu, Loc.T("Lock alpha"), paintLayer != null, Loc.T("Pick a Paint layer first."), () =>
                {
                    Undo.RecordObject(_recipe, "Only recolour existing paint");
                    paintLayer.lockTransparent = !paintLayer.lockTransparent;
                    MarkEdited();
                }, paintLayer != null && paintLayer.lockTransparent);
                menu.AddItem(new GUIContent(Loc.T("Paint area") + "…"), _uvPaintLimit != UvPaintLimit.None,
                    () => StudioGUI.Popover(row, new Vector2(300f, 190f), DrawPaintAreaOptions, this));
            }
            menu.DropDown(row);
        }

        // The mirror options reuse the panel's own controls, so the popover adds no second way to change anything.
        Vector2 _mirrorOptionsScroll;
        void DrawMirrorOptions(Rect area)
        {
            _mirrorOptionsScroll = EditorGUILayout.BeginScrollView(_mirrorOptionsScroll);
            DrawMirrorOptionsBody(area.width - 16f);
            EditorGUILayout.EndScrollView();
        }

        // Paint area holds the range limit and the piece rule together: both decide where a brush mark may land.
        void DrawPaintAreaOptions(Rect area)
        {
            bool stay = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Stay in piece"),
                Loc.T("Flat brushes stay on pieces under the brush centre. The 3D brush can also cross joined seams.")), _brush.stayInsideIslands);
            StudioGUI.Count("paint.dontSpill", GUILayoutUtility.GetLastRect());
            if (stay != _brush.stayInsideIslands)
            {
                Undo.RecordObject(this, "Stay in piece");
                _brush.stayInsideIslands = stay;
                Repaint();
                SceneView.RepaintAll();
            }
            DrawPaintUvLimit(area.width);
        }

        // A toggle cell that keeps its tooltip, and the reason when it is greyed out.
        bool ModeCell(Rect r, SelectGlyph glyph, string label, string tip, bool on, bool enabled, string whyNot, bool showLabel)
        {
            bool prev = GUI.enabled;
            GUI.enabled = prev && enabled;
            bool click = StudioGUI.SelectionCell(r, glyph, new GUIContent(label, tip), on, showLabel);
            GUI.enabled = prev;
            if (!enabled && !string.IsNullOrEmpty(whyNot)) StudioGUI.TipOver(r, label + "\n" + whyNot);
            return click && enabled;
        }

        // ---- Reveal hooks ----

        // A lane that moves a control into its tab implements its own core in its own Panel.*.cs file, e.g.
        //   partial void RevealInPickCore(string id, ref bool handled) { if (id == "pick.partList") { _openPickPart = true; handled = true; } }
        // With no implementation the call disappears and the old RevealPanelGroup cases apply.
        bool RevealInPick(string id) { bool handled = false; RevealInPickCore(id, ref handled); return handled; }
        bool RevealInLimit(string id) { bool handled = false; RevealInLimitCore(id, ref handled); return handled; }
        bool RevealInPaint(string id) { bool handled = false; RevealInPaintCore(id, ref handled); return handled; }
        bool RevealInLayers(string id) { bool handled = false; RevealInLayersCore(id, ref handled); return handled; }
        bool RevealInColourSave(string id) { bool handled = false; RevealInColourSaveCore(id, ref handled); return handled; }

        partial void RevealInPickCore(string id, ref bool handled);
        partial void RevealInLimitCore(string id, ref bool handled);
        partial void RevealInPaintCore(string id, ref bool handled);
        partial void RevealInLayersCore(string id, ref bool handled);
        partial void RevealInColourSaveCore(string id, ref bool handled);
    }
}

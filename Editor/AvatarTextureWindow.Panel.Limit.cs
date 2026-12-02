using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        [NonSerialized] bool _bonePending;
        [NonSerialized] Rect _refineAnchor;

        // Limit is one card: pick a tool, say what is selected, refine it, then paint on it. Wand and Tile options show only
        // while their tool is active; the rest of the tools are in More.
        void DrawSelectTab()
        {
            if (_uv == null) { StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("This part has no UV data, so pieces can't be selected.")); return; }
            if (_bonePending && Event.current.type == EventType.Layout)
            {
                _bonePending = false;
                UnityEditor.PopupWindow.Show(_refineAnchor, new BonePopup(this));
            }

            var limitTarget = PendingLayerLimit;
            bool faces = SelectionUsesFaces(limitTarget);
            int selected = SelectedElementCount;
            if (limitTarget != null)
                selected = faces ? (HasSelectionForLayerLimit(true) ? _selectedFaces.Count : 0) : _selection.Count(IsCurrentPiece);
            string summary = faces ? Loc.F("{0} of {1} faces", selected, _uv.TriangleCount) : Loc.F("{0} of {1} pieces", selected, _uv.islandCount);
            StudioGUI.Card(ref _openSelectionTools, faces ? Loc.T("Limit to faces") : Loc.T("Limit to pieces"), summary, "island", (System.Action<GenericMenu>)FillHandsOffSelectionMenu, true);
            Action handoff = null;
            if (_openSelectionTools)
            {
                DrawLimitTools();
                DrawLimitSetRow(faces);
                handoff = DrawPaintSelected(limitTarget);
            }
            StudioGUI.EndCard();
            handoff?.Invoke();
        }

        // Click, Box and Lasso are always there; every other tool is a menu item, so More options adds items, not cells.
        void DrawLimitTools()
        {
            var tools = new List<StudioGUI.ToolDef>
            {
                LimitTool(SelectMode.Click, null), LimitTool(SelectMode.Box, null), LimitTool(SelectMode.Lasso, null),
                LimitTool(SelectMode.Wand, null), LimitTool(SelectMode.Part, null), LimitTool(SelectMode.Tile, null),
                LimitTool(SelectMode.Face, Loc.T("Faces") + "/"), LimitTool(SelectMode.BoundaryLoop, Loc.T("Faces") + "/"),
            };
            foreach (var mode in new[] { SelectMode.FaceLoop, SelectMode.Vertex, SelectMode.Edge })
                if (Advanced || _selectMode == mode) tools.Add(LimitTool(mode, Loc.T("Faces") + "/"));
            int picked = StudioGUI.ToolRow((int)_selectMode, tools.ToArray(), 3, PanelContentWidth, id => SetSelectMode((SelectMode)id, true));
            if (Event.current.type == EventType.Repaint) StudioGUI.Track("limit.clickAvatar", GUILayoutUtility.GetLastRect());
            if (picked != (int)_selectMode) SetSelectMode((SelectMode)picked, true);

            if (_selectMode == SelectMode.Wand) DrawSelectModeOptions();
            else if (_selectMode == SelectMode.Tile) DrawTileButtons();
        }

        StudioGUI.ToolDef LimitTool(SelectMode mode, string menuFolder)
        {
            var glyph = (SelectGlyph)(int)mode;
            var content = SelectionLabel(glyph);
            return new StudioGUI.ToolDef
            {
                id = (int)mode, glyph = glyph, content = content, menuPath = menuFolder == null ? null : NoSubmenu(menuFolder + content.text), enabled = true,
            };
        }

        // The pieces of each UV tile, one button each, while the Tile tool is on.
        void DrawTileButtons()
        {
            if (!HasOtherTiles) return;
            var counts = _uv.TileCounts();
            string tip = Loc.T("Select every piece in this tile. Shift adds, Ctrl removes.") + "\n" +
                Loc.T("Pieces in other tiles sit outside this texture. You can select and spotlight them, but paint and masks don't reach them.");
            float maxW = Mathf.Max(60f, PanelContentWidth);
            var style = EditorStyles.miniButton;
            var items = new List<(Vector2Int key, GUIContent content, float width)>();
            foreach (var kv in counts.OrderBy(k => k.Key.y).ThenBy(k => k.Key.x).Take(16))
            {
                var content = new GUIContent(TileLabel(kv.Key) + (kv.Key == Vector2Int.zero ? " •" : ""),
                    Loc.F("Tile {0} · {1} piece{2}", TileLabel(kv.Key), kv.Value, kv.Value == 1 ? "" : "s") + (kv.Key == Vector2Int.zero ? Loc.T("  (this texture)") : "") + "\n" + tip);
                items.Add((kv.Key, content, Mathf.Min(maxW, style.CalcSize(content).x + 4f)));
            }
            int index = 0;
            while (index < items.Count)
            {
                float used = 0f;
                using (new EditorGUILayout.HorizontalScope())
                {
                    int start = index;
                    while (index < items.Count && (index == start || used + items[index].width <= maxW))
                    {
                        if (GUILayout.Button(items[index].content, style, GUILayout.Width(items[index].width)))
                            SelectTile(items[index].key, SelectOpOf(Event.current));
                        used += items[index].width + 2f;
                        index++;
                    }
                    GUILayout.FlexibleSpace();
                }
            }
            if (counts.Count > 16) StudioGUI.HintLine(Loc.F("and {0} more tiles", counts.Count - 16));
        }

        // [Replace ▾] [Everything] [Nothing] [Invert] [Refine ▾] as one row of equal cells. Replace, Invert and Refine are More options;
        // a Replace that was changed earlier stays visible so it can be seen and undone. When the row would be too tight,
        // Invert moves into the Refine menu instead of wrapping.
        void DrawLimitSetRow(bool faces)
        {
            bool op = Advanced || WandMasksLayer || _selectOp != SelectOp.Replace;
            const float gap = 3f, height = 20f, pad = 14f;
            // Cells are sized to their words (the Replace pull-down keeps room for its arrow) so Everything is never clipped;
            // when they do not fit, Invert moves into the Refine menu instead of shrinking them.
            var style = EditorStyles.miniButton;
            float W(string t, float extra = 0f) => style.CalcSize(new GUIContent(t)).x + pad + extra;
            string opText = SelectionLabel(WandMasksLayer ? MaskActionGlyphs[WandHides ? 1 : 0] : OperationGlyphs[(int)_selectOp]).text;
            float opW = op ? W(opText, 10f) : 0f;
            float baseCell = Mathf.Max(W(SelectionLabel(SelectGlyph.All).text), W(SelectionLabel(SelectGlyph.None).text), W(Loc.T("Refine"), 10f));
            GUILayout.Space(2f);
            var line = GUILayoutUtility.GetRect(0f, height, GUILayout.ExpandWidth(true));
            float avail = line.width;
            bool Fits(int n, bool withOp) => Mathf.Max(baseCell, withOp ? opW : 0f) * n + gap * (n - 1) <= avail;
            // Equal cells: all of them in one row if they fit, else Invert goes into Refine, else Replace goes there too.
            int all = (op ? 1 : 0) + 2 + (Advanced ? 2 : 0);
            bool invertInMenu = Advanced && !Fits(all, op);
            bool opInMenu = invertInMenu && op && !Fits(all - 1, true);
            if (opInMenu) op = false;
            var cells = new List<Action<Rect>>();
            if (op) cells.Add(DrawLimitOperation);
            cells.Add(r => DrawLimitCommand(r, SelectGlyph.All, "limit.everything", SelectEverything));
            cells.Add(r => DrawLimitCommand(r, SelectGlyph.None, "limit.nothing", SelectNothing));
            if (Advanced && !invertInMenu) cells.Add(r => DrawLimitCommand(r, SelectGlyph.Invert, "limit.invert", InvertSelection));
            if (Advanced) cells.Add(r => DrawRefine(r, faces, invertInMenu, opInMenu));
            float w = (line.width - gap * (cells.Count - 1)) / cells.Count;
            for (int i = 0; i < cells.Count; i++) cells[i](new Rect(line.x + i * (w + gap), line.y, w, height));
        }

        void DrawLimitCommand(Rect r, SelectGlyph glyph, string controlId, Action run)
        {
            var content = SelectionLabel(glyph);
            StudioGUI.Count(controlId, r);
            if (GUI.Button(r, new GUIContent(content.text, content.tooltip), EditorStyles.miniButton)) run();
        }

        void DrawLimitOperation(Rect r)
        {
            bool mask = WandMasksLayer;
            var choices = mask ? MaskActionGlyphs : OperationGlyphs;
            int current = mask ? (WandHides ? 1 : 0) : (int)_selectOp;
            var label = new GUIContent(SelectionLabel(choices[current]).text, SelectionLabel(choices[current]).tooltip);
            StudioGUI.Count(mask ? "limit.wandMaskAction" : "limit.operation", r);
            if (!EditorGUI.DropdownButton(r, label, FocusType.Keyboard, EditorStyles.miniPullDown)) return;
            var menu = new GenericMenu();
            for (int i = 0; i < choices.Length; i++)
            {
                int pick = i;
                var c = SelectionLabel(choices[i]);
                menu.AddItem(new GUIContent(c.text), i == current, () =>
                {
                    if (mask) ChangeSceneBar("Set Wand mask action", () => _wandMaskAction = pick == 1 ? WandMaskAction.Hide : WandMaskAction.Reveal);
                    else ChangeSceneBar("Set selection operation", () => _selectOp = (SelectOp)pick);
                });
            }
            menu.DropDown(r);
        }

        // By bone, the other side of the mirror, and in More options Grow and Shrink: the ways to change a selection.
        void DrawRefine(Rect r, bool faces, bool withInvert = false, bool withOperation = false)
        {
            var label = new GUIContent(Loc.T("Refine"), Loc.T("Change the selection: by bone, the other side, or grow and shrink it."));
            StudioGUI.Count("limit.refine", r);
            StudioGUI.Track("select.byBone", r);
            StudioGUI.Track("select.mirror", r);
            if (withInvert) StudioGUI.Track("limit.invert", r);
            if (withOperation) StudioGUI.Track(WandMasksLayer ? "limit.wandMaskAction" : "limit.operation", r);
            if (Event.current.type == EventType.Repaint) _refineAnchor = r;
            if (EditorGUI.DropdownButton(r, label, FocusType.Keyboard, EditorStyles.miniPullDown))
            {
                var menu = new GenericMenu();
                StudioGUI.AddItem(menu, Loc.T("By bone…"), CanSelectByBone, Loc.T("Pick a part that bends with a skeleton"), () => { _bonePending = true; Repaint(); });
                StudioGUI.AddItem(menu, Loc.T("Add other side"), CanMirrorSelection, Loc.T("Select a piece first"), () => AddMirroredSelection());
                if (withOperation)
                {
                    menu.AddSeparator("");
                    bool mask = WandMasksLayer;
                    var choices = mask ? MaskActionGlyphs : OperationGlyphs;
                    int current = mask ? (WandHides ? 1 : 0) : (int)_selectOp;
                    for (int i = 0; i < choices.Length; i++)
                    {
                        int pick = i;
                        menu.AddItem(new GUIContent(SelectionLabel(choices[i]).text), i == current, () =>
                        {
                            if (mask) ChangeSceneBar("Set Wand mask action", () => _wandMaskAction = pick == 1 ? WandMaskAction.Hide : WandMaskAction.Reveal);
                            else ChangeSceneBar("Set selection operation", () => _selectOp = (SelectOp)pick);
                        });
                    }
                }
                if (withInvert)
                {
                    menu.AddSeparator("");
                    StudioGUI.AddItem(menu, SelectionLabel(SelectGlyph.Invert).text, _uv != null, Loc.T("Nothing to invert yet."), InvertSelection);
                }
                if (Advanced && !faces)
                {
                    menu.AddSeparator("");
                    StudioGUI.AddItem(menu, Loc.T("Grow"), _selection.Count > 0, Loc.T("Select a piece first"), () => GrowSelection(1));
                    StudioGUI.AddItem(menu, Loc.T("Shrink"), _selection.Count > 0, Loc.T("Select a piece first"), () => GrowSelection(-1));
                }
                menu.DropDown(r);
            }
        }

        // Paint selected, with the gradient in its menu, in both views so a selection can be painted from here. While a layer waits for its limit, applying it takes this place.
        Action DrawPaintSelected(Layer limitTarget)
        {
            Action handoff = null;
            if (limitTarget != null)
            {
                StudioGUI.Banner(StudioGUI.BannerKind.Info, LayerLimitPrompt(limitTarget));
                using (new EditorGUI.DisabledScope(!CanApplyLayerLimit(limitTarget)))
                {
                    if (GUILayout.Button(LayerLimitLabel)) handoff = () => ApplyPendingLayerLimit(limitTarget);
                    StudioGUI.Count("limit.applyToLayer", GUILayoutUtility.GetLastRect());
                }
                return handoff;
            }
            var paint = PaintSelectionContent();
            string sentence = SelectedElementCount == 0 ? Loc.T("New layers start on the whole texture.") :
                HasFaceSelection ? Loc.T("New layers start with these faces.") : Loc.T("New layers start with these pieces.");
            bool can = CanPaintCurrentSelection;
            GUILayout.Space(2f);
            bool clicked;
            Rect row;
            using (new EditorGUI.DisabledScope(!can))
            {
                clicked = StudioGUI.SplitButton(new GUIContent(paint.text, paint.tooltip + "\n" + sentence), menu =>
                {
                    var gradient = GradientSelectionContent();
                    StudioGUI.AddItem(menu, gradient.text, CanGradientCurrentSelection, Loc.T("Select pieces first."), GradientCurrentSceneSelection);
                }, SelectedElementCount > 0);
                row = GUILayoutUtility.GetLastRect();
            }
            StudioGUI.Count("limit.paintSelected", row);
            StudioGUI.Track("limit.gradientSelected", row);
            if (!can) StudioGUI.TipOver(row, paint.text + "\n" + sentence);
            if (clicked) handoff = PaintCurrentSelection;
            return handoff;
        }

        (Rect first, Rect second) PanelSelectionActionRow(GUIContent first, GUIContent second)
        {
            const float height = 24f, gap = 3f;
            float leftMin = StudioGUI.SelectionCellWidth(first);
            float rightMin = second == null ? 0f : StudioGUI.SelectionCellWidth(second);
            bool stack = second != null && leftMin + rightMin + gap > PanelContentWidth;
            var row = GUILayoutUtility.GetRect(0f, stack ? height * 2f + gap : height, GUILayout.ExpandWidth(true));
            if (second == null) return (row, default);
            if (stack) return (new Rect(row.x, row.y, row.width, height), new Rect(row.x, row.y + height + gap, row.width, height));
            float space = Mathf.Max(0f, row.width - gap);
            float leftWidth = Mathf.Clamp(space * .5f, leftMin, Mathf.Max(leftMin, space - rightMin));
            return (new Rect(row.x, row.y, leftWidth, height), new Rect(row.x + leftWidth + gap, row.y, Mathf.Max(0f, space - leftWidth), height));
        }

        partial void RevealInLimitCore(string id, ref bool handled)
        {
            switch (id)
            {
                case "limit.everything":
                case "limit.nothing":
                case "limit.invert":
                case "limit.operation":
                case "limit.wandMaskAction":
                case "limit.wandOutput":
                case "limit.paintSelected":
                case "limit.gradientSelected":
                case "limit.applyToLayer":
                case "limit.refine":
                case "select.byBone":
                case "select.mirror":
                    _openSelectionTools = true;
                    handled = true;
                    break;
            }
        }
    }
}

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        const float StatusHeight = 22f;

        Vector2 _pan, _panelScroll, _lastCanvasSize;
        float _zoom;
        bool _viewFit = true;
        bool _panning;
        bool CanvasPainting => _tab == Tab.Paint && _tool == Tool.Paint && !PickingForPaint;
        // Shown unless hidden, so a saved window keeps the grid it had before the View menu owned it.
        [SerializeField] bool _hideTileGrid;
        // The simple view has no switch for the grid, and the Tile tool needs it to pick anything.
        bool TileGridShown => !_hideTileGrid || !Advanced || _selectMode == SelectMode.Tile;
        [System.NonSerialized] double _canvasDrawnAt;
        bool CanvasSelecting => _tool == Tool.Select || PickingForPaint;
        bool CanvasImagePlacement => CanvasPainting || _tab == Tab.Select;
        Texture2D _selOverlay, _checker;
        Vector3[] _selSegments = System.Array.Empty<Vector3>();

        Texture2D _focusOverlay;
        string _focusKey;
        Vector3[] _focusSegments = System.Array.Empty<Vector3>();

        void DestroyCanvasResources()
        {
            if (_selOverlay != null) DestroyImmediate(_selOverlay);
            if (_checker != null) DestroyImmediate(_checker);
            if (_focusOverlay != null) DestroyImmediate(_focusOverlay);
            _selOverlay = _checker = _focusOverlay = null;
            _focusKey = null;
            _brushPreview?.Dispose();
            _chipThumbs?.Dispose();
            DestroyColourResources();
            _brushPreview = null;
            _chipThumbs = null;
        }

        void DrawToolbar(Rect r)
        {
            var button = EditorStyles.toolbarButton;
            var dropdown = EditorStyles.toolbarDropDown;
            var toolbar = EditorStyles.toolbar;
            bool showingOriginal = DisplayingOriginal;
            var view = new GUIContent(Loc.T("View"), Loc.T("What the texture view and avatar show"));
            var compare = new GUIContent(Loc.T("Compare"), Loc.T("Show the original texture"));
            var history = new GUIContent(Loc.T("History"), Loc.T("Undo, redo and earlier steps of this edit"));
            float viewWidth = ToolbarItemWidth(dropdown, view), compareWidth = ToolbarItemWidth(button, compare),
                historyWidth = ToolbarItemWidth(dropdown, history);

            // Too narrow for three buttons: Compare and History move into the View menu so nothing is clipped.
            bool narrow = r.width < viewWidth + compareWidth + historyWidth + 8f;

            Rect viewRect = default;
            GUILayout.BeginArea(r);
            StudioGUI.Count("tab.toolbar");
            using (new EditorGUILayout.HorizontalScope(toolbar))
            {
                GUILayout.Space(4f);
                if (GUILayout.Button(view, dropdown, GUILayout.Width(viewWidth)))
                {
                    var anchor = GUILayoutUtility.GetLastRect();
                    BuildCanvasViewMenu(narrow ? anchor : (Rect?)null).DropDown(anchor);
                }
                if (Event.current.type == EventType.Repaint) viewRect = GUILayoutUtility.GetLastRect();

                if (!narrow)
                {
                    var oldBg = GUI.backgroundColor;
                    if (showingOriginal) GUI.backgroundColor = StudioGUI.Accent;
                    bool orig = GUILayout.Toggle(showingOriginal, compare, button, GUILayout.Width(compareWidth));
                    GUI.backgroundColor = oldBg;
                    if (orig != showingOriginal) SetCompare(orig);

                    if (GUILayout.Button(history, dropdown, GUILayout.Width(historyWidth)))
                    {
                        StudioGUI.Popover(GUILayoutUtility.GetLastRect(), HistoryPopoverSize(), DrawHistoryPopover, this);
                    }
                }
                GUILayout.FlexibleSpace();
            }
            GUILayout.EndArea();
            // The highlight lives in the View menu, so Learn points at the View button; tracked in window space, outside the area.
            if (Event.current.type == EventType.Repaint)
                StudioGUI.Track("limit.showOnAvatar", new Rect(r.x + viewRect.x, r.y + viewRect.y, viewRect.width, viewRect.height));
        }

        void SetCompare(bool on)
        {
            if (_sceneStrokeDraft != null) EndStroke();
            _showOriginal = on;
            _dirty = true;
        }

        static float ToolbarItemWidth(GUIStyle style, GUIContent content) =>
            Mathf.Ceil(style.CalcSize(content).x) + style.margin.horizontal;

        // Two labelled groups: what the texture view shows, and what the avatar and Scene view show.
        void FitView() { _zoom = 0; Repaint(); }

        // The Scene view has no canvas toast when the Avistry window is docked behind it or shows another module.
        void SceneNotifyIfCanvasHidden(SceneView sv, string text, double seconds)
        {
            if (sv != null && EditorApplication.timeSinceStartup - _canvasDrawnAt > 0.5)
                sv.ShowNotification(new GUIContent(text), seconds);
        }

        GenericMenu BuildCanvasViewMenu(Rect? historyAnchor = null)
        {
            var menu = new GenericMenu();
            if (historyAnchor is Rect anchor)
            {
                menu.AddItem(new GUIContent(Loc.T("Compare")), DisplayingOriginal, () => SetCompare(!DisplayingOriginal));
                menu.AddItem(new GUIContent(Loc.T("History") + "…"), false, () => StudioGUI.Popover(anchor, HistoryPopoverSize(), DrawHistoryPopover, this));
                menu.AddSeparator("");
            }
            menu.AddDisabledItem(new GUIContent(Loc.T("Texture view")));
            menu.AddItem(new GUIContent(Loc.T("UV wireframe")), _showWire, () =>
            {
                Undo.RecordObject(this, "Toggle texture UV wireframe");
                _showWire = !_showWire;
                Repaint();
            });
            menu.AddItem(new GUIContent(Loc.T("Selected pieces (orange)")), _showSelection, () => { _showSelection = !_showSelection; Repaint(); });
            menu.AddItem(new GUIContent(Loc.T("Transparency checkerboard")), _alphaBlend, () => { _alphaBlend = !_alphaBlend; Repaint(); });
            menu.AddItem(new GUIContent(Loc.T("Fit") + "  (F)"), false, FitView);
            foreach (int size in WorkSizes)
            {
                int pick = size;
                menu.AddItem(new GUIContent(Loc.T("Preview size") + "/" + Loc.F("{0} px", size)), _workSize == size, () => SetPreviewSize(pick));
            }
            if (Advanced)
                menu.AddItem(new GUIContent(Loc.T("Show tile grid")), !_hideTileGrid, () =>
                {
                    Undo.RecordObject(this, "Toggle tile grid");
                    _hideTileGrid = !_hideTileGrid;
                    Repaint();
                });
            menu.AddSeparator("");
            menu.AddDisabledItem(new GUIContent(Loc.T("On the model")));
            menu.AddItem(new GUIContent(Loc.T("UV wireframe on the model")), SceneUvWireEnabled, () => SetSceneUvWire(!SceneUvWireEnabled));
            menu.AddItem(new GUIContent(Loc.T("Highlight selection in the Scene view")), _highlightInScene, () => { _highlightInScene = !_highlightInScene; SceneView.RepaintAll(); });
            menu.AddItem(new GUIContent(Loc.T("Live preview on the avatar")), _previewOnAvatar, () => { _previewOnAvatar = !_previewOnAvatar; _dirty = true; Repaint(); });
            return menu;
        }

        // Undo and Redo are Unity's own, the list below them is this edit's layer steps (one name in both views).
        Vector2 HistoryPopoverSize()
        {
            int rows = Mathf.Min(_history.Count, HistoryShown) + 1;
            return new Vector2(280f, 62f + Mathf.Min(rows, 10) * 20f + (_history.Count > HistoryShown ? 18f : 0f));
        }

        [System.NonSerialized] Vector2 _historyScroll;

        void DrawHistoryPopover(Rect area)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent(Loc.T("Undo"), Loc.T("Undo the last change (Ctrl+Z)")), EditorStyles.miniButton))
                {
                    Undo.PerformUndo();
                    GUIUtility.ExitGUI();
                }
                StudioGUI.Count("history.undo", GUILayoutUtility.GetLastRect());
                if (GUILayout.Button(new GUIContent(Loc.T("Redo"), Loc.T("Redo the change you took back (Ctrl+Y)")), EditorStyles.miniButton))
                {
                    Undo.PerformRedo();
                    GUIUtility.ExitGUI();
                }
                StudioGUI.Count("history.redo", GUILayoutUtility.GetLastRect());
            }
            _historyScroll = EditorGUILayout.BeginScrollView(_historyScroll);
            DrawHistory();
            EditorGUILayout.EndScrollView();
        }

        Texture2D Checker
        {
            get
            {
                if (_checker != null) return _checker;
                _checker = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
                Color a = new Color(0.30f, 0.30f, 0.30f), b = new Color(0.22f, 0.22f, 0.22f);
                _checker.SetPixels(new[] { a, b, b, a });
                _checker.Apply();
                return _checker;
            }
        }

        void DrawCanvas(Rect area)
        {
            _canvasDrawnAt = EditorApplication.timeSinceStartup;
            var r = new Rect(area.x, area.y, area.width, area.height - StatusHeight);
            var status = new Rect(area.x, r.yMax, area.width, StatusHeight);
            EditorGUI.DrawRect(r, StudioGUI.CanvasBg);
            HandleCanvasDrop(r);

            if (_comp == null)
            {
                if (_canvasDrop != CanvasDrop.None)
                {
                    DrawCanvasDropHint(r);
                    DrawStatusBar(status, null, null, null, null);
                    return;
                }
                DrawCanvasEmptyState(r);
                DrawToast(r);
                DrawStatusBar(status, null, null, null, null);
                return;
            }

            if (r.size != _lastCanvasSize)
            {
                if (_viewFit || _lastCanvasSize == Vector2.zero) _zoom = 0;
                else _pan += (r.size - _lastCanvasSize) * 0.5f;
                _lastCanvasSize = r.size;
            }
            if (_zoom <= 0) Frame(r);
            HandleCanvasInput(r);

            GUI.BeginClip(r);
            var texRect = new Rect(_pan.x, _pan.y, _comp.Width * _zoom, _comp.Height * _zoom);
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTextureWithTexCoords(texRect, Checker, new Rect(0, 0, texRect.width / 16f, texRect.height / 16f));
                GUI.DrawTexture(texRect, DisplayingOriginal ? _comp.SourcePreview : _comp.Preview, ScaleMode.StretchToFill, _alphaBlend);
                if (CanvasPainting && MaskEditing && _showMaskOverlay && !DisplayingOriginal)
                {
                    var overlay = _comp.MaskOverlay(ActiveLayer, _uv);
                    if (overlay != null) GUI.DrawTexture(texRect, overlay, ScaleMode.StretchToFill, true);
                }
                var focusFaces = FocusFaces();
                var focus = focusFaces ?? FocusIslands();
                // Only the tabs that choose pieces get the heavy fill; elsewhere the selection is a thin outline.
                bool strongSelection = _tab == Tab.Select || _tab == Tab.Paint || PartPicking;
                if (focus != null)
                {
                    GUI.DrawTexture(texRect, FocusOverlay(focus, faces: focusFaces != null), ScaleMode.StretchToFill, true);
                    if (_showWire && _focusSegments.Length > 0)
                    {
                        var old = Handles.matrix;
                        Handles.matrix = Matrix4x4.TRS(new Vector3(texRect.x, texRect.yMax, 0), Quaternion.identity, new Vector3(texRect.width, -texRect.height, 1));
                        Handles.color = new Color(1f, 1f, 1f, 0.12f);
                        Handles.DrawLines(_focusSegments);
                        Handles.matrix = old;
                    }
                }
                else if (_showSelection && _uv != null && HighlightElements.Count > 0)
                {
                    PrepareCanvasSelection(_showWire || !strongSelection);
                    if (strongSelection) GUI.DrawTexture(texRect, _selOverlay, ScaleMode.StretchToFill, true);
                }
                if (focus == null && CanvasPainting && _uv != null && _uv.islandCount > 0)
                    GUI.DrawTexture(texRect, FocusOverlay(null, 170), ScaleMode.StretchToFill, true);
                if (focus == null && _uv != null && (_showWire || (_showSelection && !strongSelection && HighlightElements.Count > 0)))
                {
                    var old = Handles.matrix;
                    Handles.matrix = Matrix4x4.TRS(new Vector3(texRect.x, texRect.yMax, 0), Quaternion.identity, new Vector3(texRect.width, -texRect.height, 1));
                    if (_showWire)
                    {
                        Handles.color = new Color(1f, 1f, 1f, 0.22f);
                        Handles.DrawLines(_uv.lineSegments);
                    }
                    if (_showSelection && _selSegments.Length > 0)
                    {
                        Handles.color = new Color(1f, 0.6f, 0.1f, strongSelection ? 0.9f : 0.4f);
                        Handles.DrawLines(_selSegments);
                    }
                    Handles.matrix = old;
                }
                if (CanvasPainting && GradientToolActive) DrawGradientOverlay();
                else if (CanvasPainting) DrawPaintUvLimitGuide(texRect);
                if (CanvasImagePlacement) DrawImageHandlesOverlay();
                if (CanvasPainting && !_panning) DrawCanvasBrushCursor(new Rect(0, 0, r.width, r.height));
            }
            GUI.EndClip();

            if (_panning) EditorGUIUtility.AddCursorRect(r, MouseCursor.Pan);
            DrawOriginalTag(r);
            DrawMarqueeCanvas(r);
            if (TileGridShown) DrawTileGrid(r);
            DrawToast(r);
            DrawCanvasDropHint(r);

            var focusedFaces = FocusFaces();
            var focused = focusedFaces ?? FocusIslands();
            // The Pick tab has no selection tool in use, so it shows only the size and zoom.
            bool selecting = CanvasSelecting && _tab != Tab.Target;
            string context = PartPicking ? SceneSelectionSummary(HighlightElements.Count, HighlightUsesFaces) :
                selecting ? CanvasSelectionStatus() : focused != null
                ? (focusedFaces != null
                    ? (focused.Count == 1 ? Loc.T("focus: 1 face") : Loc.F("focus: {0} faces", focused.Count))
                    : (focused.Count == 1 ? Loc.T("focus: 1 piece") : Loc.F("focus: {0} pieces", focused.Count)))
                : null;
            string navigation = Loc.T("Wheel zoom  ·  Right-drag pan");
            string right = _matchPick != MatchPick.None ? Loc.T("Colour Match: click the colour here or in the Scene view  ·  Esc cancels")
                : CanvasPainting
                ? (_eyedropperArmed ? Loc.T("Eyedropper: click to pick a colour  ·  I cancel")
                   : MaskEditing ? Loc.F("Mask of “{0}”: B reveal  ·  E hide  ·  G fill  ·  red = hidden", ActiveLayer.name)
                   : BlendToolActive ? (_brush.blendKind == StrokeTool.Smudge ? Loc.T("Drag to smudge colour along the stroke  ·  [ ] size  ·  B back to the brush") : Loc.T("Drag to blur  ·  [ ] size  ·  B back to the brush"))
                   : GradientToolActive ? (TextureGradientForHandles != null
                       ? Loc.T("Drag to draw a gradient  ·  Shift snaps 45°  ·  drag the dots to adjust  ·  Ctrl+click pick colour")
                       : Loc.T("Drag to draw a gradient  ·  Shift snaps 45°  ·  Ctrl+click pick colour"))
                   : _brush.fillTool ? Loc.T("Click to fill  ·  I or Ctrl+click picks a colour")
                                    : Loc.T("Drag paint  ·  I or Ctrl+click pick colour  ·  [ ] size  ·  E erase"))
                : PartPicking ? Loc.T("Click a piece to choose where the colour goes.")
                : selecting ? CanvasSelectHint() : navigation;
            if (CanvasImagePlacement && SelectedImage != null && _matchPick == MatchPick.None && !_eyedropperArmed)
                right = ImageHandlesHint();
            if (PartPicking)
                right = StudioGUI.Label("colour.onePiece", "Pieces") + Loc.T(": click a piece to add or remove it  ·  Shift add  ·  Ctrl remove  ·  Right-drag pan");
            string sizeTip = Advanced
                ? Loc.F("Preview {0} × {1} px · Source {2} × {3} px", _comp.Width, _comp.Height, _comp.SourceWidth, _comp.SourceHeight)
                : Loc.T("Zoom the texture view");
            DrawStatusBar(status, $"{_comp.Width}×{_comp.Height}", context, right, sizeTip);
        }

        void DrawCanvasEmptyState(Rect r)
        {
            // What is shown is decided from state on Layout, so a button cannot appear or vanish between the two passes.
            if (Event.current.type == EventType.Layout) _canvasEmpty = CanvasEmptyKind();
            float w = Mathf.Min(360f, Mathf.Max(80f, r.width - 24f));
            var box = new Rect(r.center.x - w / 2f, r.center.y - 80f, w, 170f);
            GUILayout.BeginArea(box);
            switch (_canvasEmpty)
            {
                case CanvasEmpty.Loading:
                    StudioGUI.LoadingState(PreviewWaitText, Repaint);
                    break;
                case CanvasEmpty.PickPart:
                    if (StudioGUI.EmptyState(Loc.T("Pick a part to start"), Loc.T("Drop a part, mesh, material or saved edit here."),
                            _tab != Tab.Target ? Msg.BtnGoToPick : null, null)) SetTab(Tab.Target);
                    break;
                case CanvasEmpty.NoTexture:
                    if (StudioGUI.EmptyState(Loc.T("No texture yet"), Loc.T("Create one to start painting."),
                            _tab != Tab.Target ? Msg.BtnGoToPick : null, null)) SetTab(Tab.Target);
                    break;
                case CanvasEmpty.PickAnotherMesh:
                    StudioGUI.Count("canvas.pickAnotherMesh");
                    if (StudioGUI.EmptyState(Loc.T("This part can't be edited"), SlotStatusText(), Msg.BtnPickMesh, null))
                        DrawPartListMenu();
                    break;
                case CanvasEmpty.RetryPreview:
                    if (StudioGUI.EmptyState(Loc.T("The preview did not load"),
                            string.IsNullOrEmpty(_status) ? Loc.T("Try again.") : _status, Loc.T("Retry preview"), null))
                        RetryTexturePreview();
                    break;
                default:
                    StudioGUI.EmptyState(Loc.T("No editable texture"),
                        string.IsNullOrEmpty(_status) ? Loc.T("This part has no editable texture.") : _status, null, null);
                    break;
            }
            GUILayout.EndArea();
        }

        enum CanvasEmpty { Other, Loading, PickPart, NoTexture, PickAnotherMesh, RetryPreview }
        [System.NonSerialized] CanvasEmpty _canvasEmpty;

        CanvasEmpty CanvasEmptyKind() =>
            _renderer == null ? CanvasEmpty.PickPart
            : WaitingForPreview ? CanvasEmpty.Loading
            : CanStartUnityTexture ? CanvasEmpty.NoTexture
            : _statusFix == StatusFix.PickAnotherMesh ? CanvasEmpty.PickAnotherMesh
            : _statusFix == StatusFix.RetryPreview ? CanvasEmpty.RetryPreview
            : CanvasEmpty.Other;


        string _toastText, _toastAction, _toastAction2, _lastToastAction, _lastToastAction2;
        System.Action _toastCallback, _toastCallback2;
        MessageType _toastType;
        double _toastUntil;
        Rect _toastRect;
        int _toastUndoGroup = -1, _toastHistoryRevision = -1;
        UnityEngine.Object _toastTarget;
        bool _toastShowUndo, _toastHover;
        double _toastLastTick;
        bool ToastHit(Vector2 p) => !string.IsNullOrEmpty(_toastText) && EditorApplication.timeSinceStartup <= _toastUntil && _toastRect.Contains(p);

        void Toast(string text, MessageType type = MessageType.Info, float seconds = 5f, string actionLabel = null, System.Action action = null)
            => Toast(text, type, seconds, actionLabel, action, null, null);

        void Toast(string text, MessageType type, float seconds, int undoGroup, UnityEngine.Object target = null)
            => Toast(text, type, seconds, null, null, null, null, undoGroup, target);

        // Unity's Undo takes back whatever is newest, even a selection or window change made since, so a layer edit
        // shown with Undo goes back through its own history step instead.
        void ToastLayerUndo(string text)
        {
            Toast(text, MessageType.Info, 6f, Undo.GetCurrentGroup());
            _toastHistoryRevision = _historyPos >= 0 ? _history[_historyPos].revision : -1;
        }

        void UndoFromToast()
        {
            int revision = _toastHistoryRevision;
            _toastUntil = 0;
            ToastTick();
            if (revision < 0) { Undo.PerformUndo(); return; }
            int index = _history.FindIndex(entry => entry.revision == revision);
            if (index >= 0 && index == _historyPos) GoToHistory(index - 1);
        }

        void Toast(string text, MessageType type, float seconds, string actionLabel, System.Action action, string actionLabel2, System.Action action2, int undoGroup = -1, UnityEngine.Object target = null)
        {
            ClearSceneTopologyFeedback();
            _toastUndoGroup = undoGroup;
            _toastHistoryRevision = -1;
            _toastTarget = target;
            _toastShowUndo = undoGroup >= 0;
            _toastHover = false;
            _toastLastTick = EditorApplication.timeSinceStartup;
            _toastText = text;
            _toastType = type;
            _toastAction = actionLabel;
            _toastCallback = action;
            _toastAction2 = actionLabel2;
            _toastCallback2 = action2;
            _lastToastAction = actionLabel;
            _lastToastAction2 = actionLabel2;
            _toastUntil = EditorApplication.timeSinceStartup + seconds;
            EditorApplication.update -= ToastTick;
            EditorApplication.update += ToastTick;
            Repaint();
        }

        void ToastTick()
        {
            double now = EditorApplication.timeSinceStartup;
            // Reading the toast should not race the timer, so the clock only runs while the mouse is away.
            if (_toastHover && now <= _toastUntil) _toastUntil += now - _toastLastTick;
            _toastLastTick = now;
            if (now > _toastUntil)
            {
                EditorApplication.update -= ToastTick;
                _toastText = null;
                _toastCallback = _toastCallback2 = null;
                ClearSceneTopologyFeedback();
                Repaint();
            }
        }

        // The one transient message, as a strip along the bottom of the canvas. A second action, when a toast has one,
        // sits in its own small button beside the strip.
        void DrawToast(Rect canvas)
        {
            if (string.IsNullOrEmpty(_toastText) || EditorApplication.timeSinceStartup > _toastUntil) return;
            float second = _toastAction2 != null
                ? Mathf.Min(canvas.width * 0.3f, Mathf.Ceil(EditorStyles.miniButton.CalcSize(new GUIContent(_toastAction2)).x) + 12f) : 0f;
            float w = Mathf.Min(canvas.width - 16f - (second > 0f ? second + 4f : 0f), 520f);
            // The Learn card owns the bottom-right corner; while it shows, the strip moves to the top edge instead.
            bool learnShowing = _lnKind != LearnToastKind.None && !Learn.Sandbox && LearnToastLive;
            float y = learnShowing ? canvas.y + 8f : canvas.yMax - StudioGUI.ToastHeight - 8f;
            var box = new Rect(canvas.x + 8f, y, Mathf.Max(80f, w), StudioGUI.ToastHeight);
            _toastRect = second > 0f ? new Rect(box.x, box.y, box.width + second + 4f, box.height) : box;
            if (Event.current.type == EventType.Repaint || Event.current.type == EventType.MouseMove) _toastHover = _toastRect.Contains(Event.current.mousePosition);
            else if (Event.current.type == EventType.MouseLeaveWindow) _toastHover = false;

            if (_toastTarget != null)
            {
                var body = new Rect(box.x, box.y, Mathf.Max(0f, box.width - 150f), box.height);
                EditorGUIUtility.AddCursorRect(body, MouseCursor.Link);
                var target = _toastTarget;
                if (GUI.Button(body, GUIContent.none, GUIStyle.none)) StudioGUI.Reveal(target);
            }
            var hit = StudioGUI.ToastStrip(box, new StudioGUI.ToastSpec
            {
                text = _toastText,
                type = _toastType,
                actionLabel = _toastAction,
                canUndo = _toastShowUndo,
            });
            if (second > 0f)
            {
                var r2 = new Rect(box.xMax + 4f, box.y + 3f, second, box.height - 6f);
                var cb2 = _toastCallback2;
                if (GUI.Button(r2, _toastAction2, EditorStyles.miniButton))
                {
                    _toastUntil = 0;
                    ToastTick();
                    cb2?.Invoke();
                    GUIUtility.ExitGUI();
                }
            }
            switch (hit)
            {
                case StudioGUI.ToastHit.Close:
                    _toastUntil = 0;
                    ToastTick();
                    break;
                case StudioGUI.ToastHit.Undo:
                    UndoFromToast();
                    GUIUtility.ExitGUI();
                    break;
                case StudioGUI.ToastHit.Action:
                    var cb = _toastCallback;
                    _toastUntil = 0;
                    ToastTick();
                    cb?.Invoke();
                    break;
            }
        }

        System.Collections.Generic.List<int> FocusIslands()
        {
            if (!CanvasPainting || !_focusWhilePainting || _uv == null || _comp == null) return null;
            if (_selection.Count > 0) return _selection;
            if (ActiveLayer is PaintLayer pl && pl.maskMode == MaskMode.SelectedIslands && !pl.invertMask && pl.islands.Count > 0)
                return pl.islands;
            return null;
        }

        Texture2D FocusOverlay(System.Collections.Generic.List<int> islands, byte dimAlpha = 236, bool faces = false)
        {
            string key;
            if (islands == null) key = $"{_comp.Width}x{_comp.Height}:{dimAlpha}:all{_uv.islandCount}";
            else
            {
                uint sum = 0, mix = 0;
                for (int i = 0; i < islands.Count; i++) { uint h = (uint)islands[i] * 2654435761u; sum += h; mix ^= (h << 13) | (h >> 19); }
                key = $"{_comp.Width}x{_comp.Height}:{dimAlpha}:{faces}:{islands.Count}:{sum}:{mix}";
            }
            if (_focusOverlay != null && key == _focusKey) return _focusOverlay;
            _focusKey = key;
            int ow = Mathf.Min(1024, _comp.Width);
            int oh = Mathf.Max(1, Mathf.RoundToInt(_comp.Height * (ow / (float)_comp.Width)));
            var set = islands == null ? null : new HashSet<int>(islands);
            var bg = StudioGUI.CanvasBg;
            var dim = new Color32((byte)(bg.r * 255), (byte)(bg.g * 255), (byte)(bg.b * 255), dimAlpha);
            var px = new Color32[ow * oh];
            System.Array.Fill(px, dim);
            System.Func<int, bool> selected = set == null ? null : faces ? set.Contains : t => set.Contains(_uv.triIsland[t]);
            _uv.Rasterize(ow, oh, selected, (pixel, t, a, b, c) => px[pixel] = default);

            if (_focusOverlay == null || _focusOverlay.width != ow || _focusOverlay.height != oh)
            {
                if (_focusOverlay != null) DestroyImmediate(_focusOverlay);
                _focusOverlay = new Texture2D(ow, oh, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            }
            _focusOverlay.SetPixels32(px);
            _focusOverlay.Apply(false);
            _focusSegments = selected == null ? System.Array.Empty<Vector3>() : _uv.SegmentsForTriangles(selected);
            return _focusOverlay;
        }

        void ShowEditsIfBeforeOn()
        {
            if (!_showOriginal) return;
            _showOriginal = false;
            _dirty = true;
            Toast(Loc.T("“Compare” was on, so you were seeing the original texture. Showing your edits again."), MessageType.Info, 4f);
        }

        // While Compare is on: an accent border and a plain corner tag. The Compare button owns turning it off.
        void DrawOriginalTag(Rect canvas)
        {
            if (!DisplayingOriginal) return;
            if (Event.current.type != EventType.Repaint) return;
            var accent = StudioGUI.Accent;
            StudioGUI.DrawBorder(canvas, new Color(accent.r, accent.g, accent.b, 0.6f), 2);
            var label = new GUIContent(Loc.T("Original"), Loc.T("Showing the original texture. Turn Compare off to see your edits."));
            var style = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = accent }, alignment = TextAnchor.MiddleLeft };
            float w = Mathf.Ceil(style.CalcSize(label).x) + 16f;
            var r = new Rect(canvas.x + 8f, canvas.y + 8f, w, 20f);
            EditorGUI.DrawRect(r, new Color(0.09f, 0.09f, 0.09f, 0.9f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, 3f, r.height), accent);
            GUI.Label(new Rect(r.x + 8f, r.y, r.width - 8f, r.height), label, style);
        }

        static GUIStyle _statusHint;
        static GUIStyle _statusZoom;

        // Left: "2048x2048 · 37% ▾" (the zoom part opens Fit / 100%), then the current selection or focus. Right: at most
        // two clauses of hint; the full list is Keyboard shortcuts in the gear menu (F1).
        void DrawStatusBar(Rect r, string size, string context, string hint, string sizeTip)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.StatusBg);
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), StudioGUI.HeaderLine);
            }
            if (DrawEditorActivity(r) || size == null) return;

            var style = StudioGUI.Status;
            _statusZoom ??= new GUIStyle(style) { alignment = TextAnchor.MiddleLeft };
            string zoomText = $"{_zoom * 100f:0}% ▾";
            float sizeW = Mathf.Ceil(style.CalcSize(new GUIContent(size + "  ·  ")).x);
            float zoomW = Mathf.Ceil(style.CalcSize(new GUIContent(zoomText)).x) + 6f;
            var sizeRect = new Rect(r.x + 4f, r.y, sizeW, r.height);
            var zoomRect = new Rect(sizeRect.xMax, r.y + 2f, zoomW, r.height - 4f);
            GUI.Label(sizeRect, new GUIContent(size + "  ·  ", sizeTip), style);
            bool click = StudioGUI.KeyboardButton(zoomRect, 61610, out bool hover, out bool focus);
            if (Event.current.type == EventType.Repaint)
            {
                if (hover || focus) StudioGUI.DrawRounded(zoomRect, StudioGUI.TabActiveBg, 3f);
                GUI.Label(new Rect(zoomRect.x + 3f, zoomRect.y, zoomRect.width, zoomRect.height), zoomText, _statusZoom);
            }
            StudioGUI.TipOver(zoomRect, Loc.T("Zoom the texture view"));
            StudioGUI.Count("canvas.zoom", zoomRect);
            if (click)
            {
                var menu = new GenericMenu();
                menu.AddItem(new GUIContent(Loc.T("Fit") + "  (F)"), false, FitView);
                menu.AddItem(new GUIContent("100%"), false, SetZoom100);
                menu.DropDown(zoomRect);
            }

            float x = zoomRect.xMax + 4f;
            if (!string.IsNullOrEmpty(context))
            {
                float cw = Mathf.Min(Mathf.Ceil(style.CalcSize(new GUIContent(context)).x), Mathf.Max(0f, r.xMax - x) * 0.4f);
                GUI.Label(new Rect(x, r.y, cw, r.height), new GUIContent(StudioGUI.Fit(context, style, cw), context), style);
                x += cw + 12f;
            }
            if (string.IsNullOrEmpty(hint) || x >= r.xMax - 20f) return;
            string flat = hint.Replace("  ·  ", " · ");
            _statusHint ??= new GUIStyle(style) { alignment = TextAnchor.MiddleRight };
            float hw = r.xMax - 6f - x;
            // Two clauses, else the first, else nothing: a hint is never drawn clipped or with an ellipsis.
            string shown = StudioGUI.CapClauses(flat, 2);
            if (_statusHint.CalcSize(new GUIContent(shown)).x > hw) shown = StudioGUI.CapClauses(flat, 1);
            if (_statusHint.CalcSize(new GUIContent(shown)).x > hw) return;
            GUI.Label(new Rect(r.xMax - 6f - hw, r.y, hw, r.height), new GUIContent(shown, hint), _statusHint);
        }

        // 100% means one preview pixel per screen pixel, kept around the middle of the canvas.
        void SetZoom100()
        {
            if (_comp == null || _zoom <= 0f) return;
            var centre = _lastCanvasSize * 0.5f;
            float old = _zoom;
            _viewFit = false;
            _zoom = 1f;
            _pan = centre - (centre - _pan) * (_zoom / old);
            Repaint();
        }

        void DrawCanvasBrushCursor(Rect clip)
        {
            var mp = Event.current.mousePosition;
            if (!clip.Contains(mp)) return;
            if (_eyedropperArmed || Event.current.control || Event.current.command) { DrawPickerCircle(mp); return; }
            bool gradient = GradientToolActive;
            float rPx = _brush.fillTool || gradient ? 6f : _brush.size * 0.5f / Mathf.Max(1, _comp.SourceWidth) * _comp.Width * _zoom;
            var c = new Vector3(mp.x, mp.y, 0);
            if (gradient && GradientHandleAt(mp) != GradHandle.None) EditorGUIUtility.AddCursorRect(new Rect(mp.x - 10, mp.y - 10, 20, 20), MouseCursor.MoveArrow);

            var uv = CanvasToUV(mp);
            string fillProblem = _brush.fillTool ? CanvasFillCursorProblem(uv) : null;
            bool offModel = !_brush.fillTool && !gradient && _uv != null && !_uv.HasIslandAtUV(uv);
            bool blocked = offModel || fillProblem != null;
            bool maskHides = MaskEditing && (_brush.fillTool ? _maskFillHides : _brush.mode == BrushMode.Erase);
            var ring = blocked ? StudioGUI.Danger : _brush.mode == BrushMode.Erase || maskHides ? new Color(1f, 0.55f, 0.55f)
                     : BlendToolActive ? new Color(0.55f, 0.85f, 1f) : Color.white;

            Handles.color = new Color(0, 0, 0, 0.7f);
            Handles.DrawWireDisc(c, Vector3.forward, rPx + 1f);
            Handles.color = ring;
            Handles.DrawWireDisc(c, Vector3.forward, rPx);
            if (blocked)
            {
                var style = new GUIStyle(EditorStyles.miniBoldLabel) { normal = { textColor = StudioGUI.Danger } };
                string text = fillProblem ?? (_brush.stayInsideIslands ? Loc.T("not part of the model: nothing will paint here")
                    : Loc.T("not part of the model: won't show on the avatar"));
                var size = style.CalcSize(new GUIContent(text));
                float x = mp.x + rPx + 6f;
                if (fillProblem != null && x + size.x + 6f > clip.xMax)
                    x = Mathf.Max(clip.xMin, mp.x - rPx - size.x - 12f);
                var lr = new Rect(x, mp.y - 8, size.x + 6, 16);
                EditorGUI.DrawRect(lr, new Color(0.08f, 0.08f, 0.08f, 0.9f));
                GUI.Label(new Rect(lr.x + 3, lr.y, size.x, 16), text, style);
            }
            if (!gradient && _brush.shape.hardness < 0.95f && rPx > 6)
            {
                Handles.color = new Color(1, 1, 1, 0.35f);
                Handles.DrawWireDisc(c, Vector3.forward, rPx * Mathf.Max(0.05f, _brush.shape.hardness));
            }
            DrawCanvasLinePreview(mp);
            Handles.color = Color.white;
            Handles.DrawLine(c + Vector3.left * 3, c + Vector3.right * 3);
            Handles.DrawLine(c + Vector3.up * 3, c + Vector3.down * 3);
            if (!gradient && !blocked) DrawCanvasMirrorCursor(mp, rPx);
        }

        void Frame(Rect r)
        {
            if (_comp == null) return;
            _zoom = Mathf.Min((r.width - 24) / _comp.Width, (r.height - 24) / _comp.Height);
            _zoom = Mathf.Max(_zoom, 0.01f);
            _viewFit = true;
            _pan = new Vector2((r.width - _comp.Width * _zoom) * 0.5f, (r.height - _comp.Height * _zoom) * 0.5f);
        }

        Vector2 CanvasToUV(Vector2 local) =>
            new Vector2((local.x - _pan.x) / (_comp.Width * _zoom), 1f - (local.y - _pan.y) / (_comp.Height * _zoom));

        void HandleCanvasInput(Rect r)
        {
            var e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            Vector2 local = e.mousePosition - r.position;
            bool inside = r.Contains(e.mousePosition);

            if ((_gradDrag != null || _imgDrag != null) && e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                CancelGradientDrag();
                CancelImageDrag();
                ReleaseGradientDragControl();
                ReleaseImageDragControl();
                e.Use();
            }

            switch (e.GetTypeForControl(id))
            {
                case EventType.ScrollWheel when inside:
                {
                    float old = _zoom;
                    _viewFit = false;
                    _zoom = Mathf.Clamp(_zoom * (e.delta.y > 0 ? 1f / 1.15f : 1.15f), 0.01f, 32f);
                    _pan = local - (local - _pan) * (_zoom / old);
                    e.Use();
                    Repaint();
                    break;
                }
                case EventType.MouseDown when inside && !ToastHit(e.mousePosition):
                    if (_marqueeActive || _gradDrag != null || _imgDrag != null) { e.Use(); break; }
                    if (e.button == 2 || e.button == 1 || (e.button == 0 && (e.alt || _spaceHeld)))
                    {
                        _panning = true;
                        GUIUtility.hotControl = id;
                        e.Use();
                    }
                    else if (e.button == 0)
                    {
                        var uv = CanvasToUV(local);
                        if (HandleCanvasMatchPick(uv)) { e.Use(); break; }
                        if (PartPicking) { PartPick(_uv.IslandsAtUV(uv), e.shift, e.control || e.command, null); e.Use(); break; }
                        bool pickColour = CanvasPainting && (e.control || e.command || _eyedropperArmed);
                        if (CanvasImagePlacement && !pickColour && BeginImageDrag(local, e))
                        {
                            GUIUtility.hotControl = _imgDragControl = id;
                            e.Use();
                        }
                        else if (CanvasPainting)
                        {
                            if (pickColour) PickColour(uv);
                            else if (GradientToolActive)
                            {
                                if (BeginGradientDrag(local)) GUIUtility.hotControl = _gradDragControl = id;
                            }
                            else if (CanPaint(out var why))
                            {
                                var pointer = BrushPointer(e, start: true);
                                var pointerUv = CanvasToUV(pointer.position - r.position);
                                if (e.shift && TryStraightLineCanvas(pointerUv, pointer.pressure)) { }
                                else
                                {
                                    BeginStroke(pointerUv, pointer.pressure, -1);
                                    if (_liveStroke != null) GUIUtility.hotControl = id;
                                }
                            }
                            else Toast(why, MessageType.Warning);
                            e.Use();
                        }
                        else if (CanvasSelecting && _uv != null)
                        {
                            if (TileGridShown && TileGridClick(r, e)) { e.Use(); break; }
                            if (CanvasSelectDown(uv, e)) GUIUtility.hotControl = id;
                            e.Use();
                        }
                    }
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (_panning) { _pan += e.delta; _viewFit = false; }
                    else if (_gradDrag != null) UpdateGradientDrag(local, e.shift);
                    else if (_imgDrag != null) UpdateImageDrag(local, e.shift);
                    else if (_marqueeActive && !_marqueeInScene) UpdateMarquee(CanvasToUV(local), e.mousePosition);
                    else if (_liveStroke != null)
                    {
                        var pointer = BrushPointer(e, start: false);
                        AddStrokePoint(CanvasToUV(pointer.position - r.position), pointer.pressure, true, -1);
                    }
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    if ((_marqueeActive || _gradDrag != null || _imgDrag != null) && e.button != 0) { e.Use(); break; }
                    if (_panning) _panning = false;
                    else if (_gradDrag != null)
                    {
                        UpdateGradientDrag(local, e.shift);
                        EndGradientDrag();
                        _gradDragControl = 0;
                    }
                    else if (_imgDrag != null)
                    {
                        UpdateImageDrag(local, e.shift);
                        EndImageDrag();
                        _imgDragControl = 0;
                    }
                    else if (_marqueeActive && !_marqueeInScene) EndMarqueeCanvas();
                    else
                    {
                        RememberLineAnchor(null);
                        EndStroke();
                    }
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
                case EventType.KeyDown when e.keyCode == KeyCode.Space && TrackSpacePan(e, inside):
                case EventType.KeyUp when e.keyCode == KeyCode.Space && TrackSpacePan(e, inside):
                    Repaint();
                    break;
                case EventType.MouseMove when CanvasPainting:
                case EventType.MouseLeaveWindow:
                    if (e.type == EventType.MouseLeaveWindow) _spaceHeld = false;
                    Repaint();
                    break;
                case EventType.KeyDown when e.keyCode == KeyCode.Escape && _marqueeActive && !_marqueeInScene:
                    CancelMarquee();
                    e.Use();
                    Repaint();
                    break;
                case EventType.KeyDown when e.keyCode == KeyCode.Escape && _matchPick != MatchPick.None:
                    CancelMatchPick();
                    e.Use();
                    break;
                case EventType.KeyDown when e.keyCode == KeyCode.F && inside:
                    Frame(r);
                    e.Use();
                    Repaint();
                    break;
            }
        }
    }
}

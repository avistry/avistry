using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [SerializeField] bool _scenePaintOptions;

        void DrawSceneAllowNewPaint(float width, PaintLayer paint, ref Action change)
        {
            const string control = "scene.allowNewPaint";
            var row = SceneBarRow(width);
            var content = StudioGUI.Content(control, "Allow new paint");
            content.tooltip = EmptyPaintLockMessage + " " + content.tooltip;
            if (GUI.Button(row, content, EditorStyles.miniButton))
            {
                var recipe = _recipe;
                var compositor = _comp;
                change = () => AllowNewPaint(recipe, compositor, paint);
            }
            StudioGUI.Count(control, row);
        }

        // Main colour and the eyedropper stay on the first screen. The second colour lives in the Brush fold.
        void DrawScenePaintColours(float width, bool second)
        {
            var row = SceneBarRow(width, 20f);
            const float pickWidth = 24f, gap = 3f;
            var picker = new Rect(row.xMax - pickWidth, row.y, pickWidth, 18f);
            var body = new Rect(row.x, row.y, Mathf.Max(1f, row.width - pickWidth - gap), row.height);
            var swatch = EditorGUI.PrefixLabel(new Rect(body.x, row.y, body.width, 18f), new GUIContent(Loc.T("Colour")));
            DrawScenePaintSwatch(swatch, true);
            bool armed = GUI.Toggle(picker, _eyedropperArmed,
                StudioGUI.Icon("Grid.PickingTool", "", Loc.T("Pick a colour from the texture or the model (I, or Ctrl+click)")), GUI.skin.button);
            StudioGUI.Count("scene.eyedropper", picker);
            if (armed == _eyedropperArmed) return;
            if (armed) SetPickForPaint(false);
            _eyedropperArmed = armed;
            Repaint();
            SceneView.RepaintAll();
        }

        void DrawSceneSecondColour(float width)
        {
            var row = SceneBarRow(width, 20f);
            const float swapWidth = 22f, gap = 3f;
            var swap = new Rect(row.xMax - swapWidth, row.y, swapWidth, 18f);
            var swatch = EditorGUI.PrefixLabel(new Rect(row.x, row.y, Mathf.Max(1f, row.width - swapWidth - gap), 18f),
                new GUIContent(Loc.T("Second colour")));
            DrawScenePaintSwatch(swatch, false);
            if (!GUI.Button(swap, new GUIContent("↔", StudioGUI.Label("colour.swap", "Swap colours") + " (X)"), EditorStyles.miniButton)) 
            {
                StudioGUI.Count("scene.swapColours", swap);
                return;
            }
            StudioGUI.Count("scene.swapColours", swap);
            SwapColours();
            SceneView.RepaintAll();
        }

        void DrawScenePaintSwatch(Rect rect, bool main)
        {
            HandleBrushColourCode(rect, main);
            var old = main ? _brush.color : _brush.subColor;
            var hint = main ? Loc.T("Main colour. Click for the colour wheel and sliders.")
                : Loc.T("Second colour: X swaps it with the main colour. Used by Colour variety per stroke and gradients.");
            var picked = EditorGUI.ColorField(rect, new GUIContent("", hint + " " + Loc.T("Right-click for colour codes.")), old, false, true, false);
            StudioGUI.Count(main ? "scene.mainColour" : "scene.secondColour", rect);
            if (picked == old) return;
            Undo.RecordObject(this, "Change brush colour");
            if (main) _brush.color = picked;
            else _brush.subColor = picked;
            Repaint();
            SceneView.RepaintAll();
        }

        void DrawSceneBrushPreset(float width, ref Action change)
        {
            var builtIn = BrushLibrary.BuiltIn;
            var saved = BrushLibrary.User;
            var choices = new int[builtIn.Length + saved.Count];
            var labels = new GUIContent[choices.Length];
            int current = -1;
            bool activeUser = ActiveBrushIsUser;
            string keepsSize = Loc.T("Keeps your current brush size.");
            for (int i = 0; i < choices.Length; i++)
            {
                bool user = i >= builtIn.Length;
                var brush = user ? saved[i - builtIn.Length] : builtIn[i];
                string label = user ? Loc.T("My brushes") + "/★ " + NoSubmenu(brush.name)
                    : Loc.T(BrushLibrary.CategoryOf(brush)) + "/" + NoSubmenu(BrushLabel(brush.name));
                choices[i] = i;
                if (brush.name == _brush.presetName && user == activeUser)
                {
                    current = i;
                    if (_brush.edited) label += "*";
                }
                labels[i] = new GUIContent(label, label + "\n" + keepsSize);
            }
            int next = SteppedChoice(new GUIContent(Loc.T("Brush"), keepsSize), current, choices,
                (rect, value) => EditorGUI.Popup(rect, value, labels), width);
            StudioGUI.Count("scene.brushPreset", GUILayoutUtility.GetLastRect());
            if (next != current && next >= 0)
            {
                bool fromSaved = next >= builtIn.Length;
                var preset = fromSaved ? saved[next - builtIn.Length] : builtIn[next];
                change = () => ChangeSceneBar(Loc.T("Choose brush preset"), () => SetBrushPreset(preset, fromSaved));
            }
        }

        // Only shown inside the Brush fold: the notes and the one-click fix for brushes that scatter.
        void DrawSceneBrushNotes(float width, ref Action change)
        {
            if (_brush.shape?.tip == BrushTip.Drips)
                GUILayout.Label(Loc.T("On the model, paint runs down the surface. On the texture, it runs toward the bottom."),
                    StudioGUI.Hint, GUILayout.MaxWidth(width));
            if (_brush.shape == null || (_brush.shape.tip != BrushTip.Spray && _brush.shape.scatter <= 0f)) return;
            GUILayout.Label(Loc.T("This brush scatters dots around the ring."), StudioGUI.Hint, GUILayout.MaxWidth(width));
            var smooth = BrushLibrary.BuiltIn[0];
            var smoothRect = SceneBarRow(width);
            if (GUI.Button(smoothRect, Loc.F("Use {0}", BrushLabel(smooth.name)), EditorStyles.miniButton))
                change = () => ChangeSceneBar(Loc.T("Choose brush preset"), () => SetBrushPreset(smooth, false));
            StudioGUI.Count("scene.smoothBrush", smoothRect);
        }

        // Size stays on the first screen; Strength and Hardness are in the Brush fold. The gradient tool's Opacity is the same slider.
        void DrawScenePaintSize(float width)
        {
            float size = DrawBrushSize(Loc.T("Size"), width, "scene.brushPresetSize", scene: true);
            if (size == _brush.size) return;
            Undo.RecordObject(this, "Change paint tool settings");
            _brush.size = size;
            Repaint();
            SceneView.RepaintAll();
        }

        void DrawScenePaintStrength(int tool, float width)
        {
            bool brush = tool != 2 && tool != 3;
            float strength = DrawSceneSlider(new GUIContent(tool == 3 ? Loc.T("Opacity") : Loc.T("Strength"),
                tool == 3 ? Loc.T("Layer opacity of new gradient layers") : Loc.T("How strong one stroke (or fill) is")),
                _brush.opacity, 0f, 1f, width, tool == 3 ? "scene.newGradientOpacity" : "scene.paintStrength");
            float hardness = _brush.shape.hardness;
            if (brush)
                hardness = DrawSceneSlider(new GUIContent(Loc.T("Hardness"), Loc.T("0 = soft edge, 1 = hard edge")),
                    hardness, 0f, 1f, width, "scene.brushHardness");
            if (strength == _brush.opacity && hardness == _brush.shape.hardness) return;
            Undo.RecordObject(this, "Change paint tool settings");
            _brush.opacity = strength;
            _brush.shape.hardness = hardness;
            MarkBrushEdited();
        }

        void DrawSceneBlendAmount(float width)
        {
            bool smudge = _brush.blendKind == StrokeTool.Smudge;
            GUILayout.Label(smudge ? Loc.T("Smudge length") : Loc.T("Blur amount"), EditorStyles.miniLabel);
            var rect = SceneBarRow(width);
            float amount = EditorGUI.Slider(rect, _brush.blendAmount, .1f, 3f);
            StudioGUI.Count("scene.blendAmount", rect);
            var scope = new GUIContent(Loc.T("Stay in piece"), Loc.T("Only blend within the same piece"));
            var scopeRect = SceneBarRow(width);
            bool stay = EditorGUI.ToggleLeft(scopeRect, scope, _brush.blendKeepIsland);
            StudioGUI.Count("scene.blendScope", scopeRect);
            if (amount == _brush.blendAmount && stay == _brush.blendKeepIsland) return;
            Undo.RecordObject(this, "Change blend tool settings");
            _brush.blendAmount = amount;
            _brush.blendKeepIsland = stay;
            Repaint();
            SceneView.RepaintAll();
        }

        [NonSerialized] bool _sceneBrushPresetInFold;

        bool PenDetected => _penInputTime > 0;
        [NonSerialized] bool _sceneBarPen;

        // Closed by default. Brush picker, second colour, Strength, Hardness, tip, alpha, dot size, bristle load and the pen controls for the
        // brush tools; just Strength for Fill. Recent colours sit here too, since they are a brush matter.
        void DrawSceneBrushFold(int tool, float width, ref Action change)
        {
            var fold = SceneBarRow(width, 22f);
            bool open = StudioGUI.Foldout(fold, _scenePaintOptions, new GUIContent(Loc.T("Brush"),
                Loc.T("Strength, hardness, tip, alpha, dot size and pen controls.")));
            StudioGUI.Count("scene.paintOptions", fold);
            if (open != _scenePaintOptions)
            {
                change = () =>
                {
                    Undo.RecordObject(this, "Toggle Avistry Scene controls");
                    _scenePaintOptions = open;
                    SelectUiChanged();
                };
            }
            // Decided on Layout so a pen touching the Scene view between two passes cannot change the controls.
            if (Event.current.type == EventType.Layout) _sceneBarPen = PenDetected || Advanced;
            if (!_scenePaintOptions) return;

            if (tool != 2 && tool != 3) DrawSceneBrushPreset(width, ref change);
            if (Advanced && tool == 0 && !MaskEditing) DrawSceneSecondColour(width);
            DrawScenePaintStrength(tool, width);
            if (tool != 2)
            {
                DrawBrushTip(width);
                DrawSceneBrushAlpha(width, ref change);
                DrawBrushDotSize(width);
                DrawBristleLoad(width);
                DrawSceneBrushNotes(width, ref change);
                if (_sceneBarPen) DrawPenControls(width, false);
            }
            if (!MaskEditing && (tool == 0 || tool == 2)) DrawRecentTiles(width, "scene.recentColours");
        }

        // Closed by default. One place for everything that decides where a stroke lands on the model.
        void DrawSceneOnModelFold(float width, bool canIsolate, ref Action change)
        {
            var fold = SceneBarRow(width, 22f);
            bool open = StudioGUI.Foldout(fold, _sceneOnModelFold, new GUIContent(Loc.T("On the model"),
                Loc.T("Painting on the model, mirroring, Spotlight and isolating the edited parts.")));
            StudioGUI.Count("scene.onModelFold", fold);
            if (open != _sceneOnModelFold)
            {
                change = () =>
                {
                    Undo.RecordObject(this, "Toggle Avistry Scene controls");
                    _sceneOnModelFold = open;
                    SelectUiChanged();
                };
            }
            if (!_sceneOnModelFold) return;

            DrawPaintModeStrip(width, true);
            if (_symmetry && MirrorNeedsClassicAxis) GUILayout.Label(MirrorClassicHint, StudioGUI.Hint);
            DrawSceneIsolation(width, SceneIsIsolated, canIsolate, ref change);
        }
    }
}

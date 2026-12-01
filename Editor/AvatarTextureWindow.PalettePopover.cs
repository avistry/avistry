using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The Colour card of the Paint tab: the main colour, then one strip of recent colours that ends with the
    // eyedropper. The palettes (Recent, Saved, Shades, Blend) and the eyedropper options share the gear menu.
    partial class AvatarTextureWindow
    {
        static readonly int[] PickAreaSizes = { 3, 5, 9, 15, 25 };

        void DrawPaintColourCard()
        {
            string summary = Loc.F("Main {0}", "#" + ColorUtility.ToHtmlStringRGB(_brush.color));
            if (StudioGUI.Card(ref _openColour, Loc.T("Colour"), summary))
            {
                DrawPaintColourCells();
                DrawRecentStrip();
            }
            StudioGUI.EndCard();
        }

        void DrawPaintColourCells()
        {
            bool more = Advanced;
            var row = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            row.width = Mathf.Min(row.width, PanelContentWidth);
            const float gap = 3f, swap = 24f;
            float swatch = more ? (row.width - swap - 2f * gap) * 0.5f : row.width;
            var main = new Rect(row.x, row.y, Mathf.Max(8f, swatch), row.height);
            HandleBrushColourCode(main, true);
            _brush.color = EditorGUI.ColorField(main, new GUIContent("", Loc.T("Main colour. Click for the colour wheel and sliders.") + " " +
                Loc.T("Right-click for colour codes.")), _brush.color, false, false, false);
            StudioGUI.Count("colour.main", main);
            if (!more) return;
            var swapRect = new Rect(main.xMax + gap, row.y, swap, row.height);
            var second = new Rect(swapRect.xMax + gap, row.y, Mathf.Max(8f, swatch), row.height);
            if (GUI.Button(swapRect, new GUIContent("↔", StudioGUI.Label("colour.swap", "Swap colours") + " (X)"), EditorStyles.miniButton)) SwapColours();
            StudioGUI.Count("colour.swap", swapRect);
            HandleBrushColourCode(second, false);
            _brush.subColor = EditorGUI.ColorField(second, new GUIContent("", Loc.T("Second colour: X swaps it with the main colour. Used by Colour variety per stroke and gradients.") + " " +
                Loc.T("Right-click for colour codes.")), _brush.subColor, false, false, false);
            StudioGUI.Count("colour.secondColour", second);
        }

        // The eyedropper and its settings menu end the recent strip, so the strip is one row of colour sources.
        // The gear holds picking settings and the palettes, so the basic view keeps the eyedropper alone.
        void DrawEyedropperCells(Rect row)
        {
            bool more = Advanced;
            const float gap = 3f, pick = 26f, gear = 24f;
            var options = new Rect(row.xMax - gear, row.y, gear, row.height);
            var picker = new Rect((more ? options.x - gap : row.xMax) - pick, row.y, pick, row.height);
            bool armed = GUI.Toggle(picker, _eyedropperArmed, StudioGUI.Icon("Grid.PickingTool", "", Loc.T("Pick a colour from the texture or the model (I, or Ctrl+click)")), GUI.skin.button);
            StudioGUI.Count("colour.eyedropper", picker);
            if (armed != _eyedropperArmed)
            {
                if (armed) SetPickForPaint(false);
                _eyedropperArmed = armed;
                Repaint();
            }
            if (!more) return;
            var oldBg = GUI.backgroundColor;
            if (_scenePickArmed) GUI.backgroundColor = StudioGUI.Accent;
            bool optionsClick = GUI.Button(options, StudioGUI.Icon("Settings", "", Loc.T("Colour settings")), EditorStyles.miniButton);
            GUI.backgroundColor = oldBg;
            if (optionsClick)
            {
                var menu = new GenericMenu();
                FillEyedropperMenu(menu, options);
                menu.DropDown(options);
            }
            StudioGUI.Count("colour.eyedropperOptions", options);
        }

        // Where the eyedropper reads from and what it does with a pick. Reached from the gear, which More options shows.
        void FillEyedropperMenu(GenericMenu menu, Rect anchor)
        {
            StudioGUI.AddItem(menu, Loc.T("Pick from the Scene view"), true, null, ToggleScenePick, _scenePickArmed);
            if (!Advanced) return;
            menu.AddItem(new GUIContent(StudioGUI.Label("colour.palettes", "Palettes") + "…"), false,
                () => StudioGUI.Popover(anchor, new Vector2(340f, 360f), DrawPalettesPopover, this));
            menu.AddSeparator("");
            var names = new[] { Loc.T("Image"), Loc.T("Original texture"), Loc.T("Current layer"), Loc.T("Top layer") };
            for (int i = 0; i < PickSources.Length && i < names.Length; i++)
            {
                var source = PickSources[i];
                menu.AddItem(new GUIContent(Loc.T("Reference") + "/" + names[i]), source == _pickSource, () => SetEyedropperReference(source));
            }
            menu.AddItem(new GUIContent(Loc.T("Show picker circle")), _showPickerCircle, () => { _showPickerCircle = !_showPickerCircle; Repaint(); });
            menu.AddItem(new GUIContent(Loc.T("Average colour")), _pickAverage, () => { _pickAverage = !_pickAverage; Repaint(); });
            foreach (int size in PickAreaSizes)
            {
                int chosen = size;
                string path = Loc.T("Area (px)") + "/" + size;
                if (_pickAverage) menu.AddItem(new GUIContent(path), _pickRadius * 2 + 1 == size, () => { _pickRadius = Mathf.Clamp((chosen - 1) / 2, 1, 12); Repaint(); });
                else menu.AddDisabledItem(new GUIContent(path));
            }
            var set = CurrentUserSet;
            StudioGUI.AddItem(menu, set != null ? Loc.F("Add picks to “{0}”", set.name) : Loc.T("Add picks to a colour set"), set != null || _autoRegisterPicks,
                Loc.T("Choose a saved colour set first."), () =>
                {
                    Undo.RecordObject(this, Loc.T("Add to colour set"));
                    _autoRegisterPicks = !_autoRegisterPicks;
                    Repaint();
                }, _autoRegisterPicks);
        }

        void ToggleScenePick()
        {
            _scenePickArmed = !_scenePickArmed;
            if (_scenePickArmed)
            {
                SetPickForPaint(false);
                SceneView.lastActiveSceneView?.Focus();
                Toast(Loc.T("Click anything in the Scene view to pick its colour. Shift+click = colour as seen on screen. Esc cancels."), MessageType.Info, 5f);
            }
            SceneView.RepaintAll();
            Repaint();
        }

        // Recent colours as one strip that ends with the eyedropper cells; the strip is counted once, as its eyedropper.
        void DrawRecentStrip()
        {
            bool more = Advanced;
            var row = GUILayoutUtility.GetRect(0, 22f, GUILayout.ExpandWidth(true));
            row.width = Mathf.Min(row.width, PanelContentWidth);
            // A name before the tiles, so a lone swatch reads as a recent colour.
            const float nameW = 44f;
            float reserved = nameW + (more ? 26f + 24f + 6f : 26f + 3f);
            // Decided from the panel width, not the rect: the Layout pass hands out a placeholder rect.
            int fit = Mathf.Max(0, Mathf.FloorToInt((PanelContentWidth - reserved) / 18f));
            int shown = Mathf.Min(fit, _recentColors.Count);
            int hit = -1;
            GUI.Label(new Rect(row.x, row.y + 1f, nameW, 20f), Loc.T("Recent"), EditorStyles.miniLabel);
            for (int i = 0; i < shown; i++)
            {
                var tile = new Rect(row.x + nameW + i * 18f, row.y + 3f, 16f, 16f);
                if (ColourTile(tile, _recentColors[i], Loc.T("Recent colour: click to use")) != 0) hit = i;
            }
            if (hit >= 0) SetMainColour(_recentColors[hit]);
            DrawEyedropperCells(row);
        }

        // The palette views that used to sit in the Palettes and eyedropper fold.
        void DrawPalettesPopover(Rect area)
        {
            float savedWidth = _panelContentWidth;
            _panelContentWidth = area.width + 30f;
            try
            {
                if (Event.current.type == EventType.Layout) CheckColourSetsSnapshot();
                var view = (PaletteView)GUILayout.Toolbar((int)_paletteView, new[]
                {
                    new GUIContent(Loc.T("Recent"), Loc.T("Recent colours: colours you used recently")),
                    new GUIContent(Loc.T("Saved"), Loc.T("Saved colours: your saved colours, or the colours of this texture")),
                    new GUIContent(Loc.T("Shades"), Loc.T("Shades: variations of the main colour (for shading and highlights)")),
                    new GUIContent(Loc.T("Blend"), Loc.T("Blend grid: blends between four corner colours")),
                }, EditorStyles.miniButton);
                if (view != _paletteView) { _paletteView = view; _renamingSet = false; }
                GUILayout.Space(2);
                switch (_paletteView)
                {
                    case PaletteView.History: DrawHistoryPalette(); break;
                    case PaletteView.ColourSet: DrawColourSetPalette(); break;
                    case PaletteView.Approximate: DrawApproximatePalette(); break;
                    case PaletteView.Intermediate: DrawIntermediatePalette(); break;
                }
            }
            finally { _panelContentWidth = savedWidth; }
        }
    }
}

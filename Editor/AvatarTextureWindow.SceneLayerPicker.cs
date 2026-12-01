using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // Reads the same rule the stroke code uses (PaintDestination), so the hint cannot drift from what a stroke does.
        internal bool NextStrokeMakesLayer => _recipe != null && !MaskEditing && !GradientToolActive && !BlendToolActive &&
            _brush.mode == BrushMode.Paint && PaintDestination() == null;

        // Where the next stroke lands, for the Scene overlay and the canvas hint. Null when the tool has no single target.
        internal string StrokeTargetName
        {
            get
            {
                if (_recipe == null || MaskEditing || GradientToolActive || BlendToolActive) return null;
                if (NextStrokeMakesLayer) return Loc.T("new layer");
                return ActiveLayer is PaintLayer paint ? paint.name : null;
            }
        }

        string StrokeTargetSuffix => StrokeTargetName is string name ? "  ·  → " + name : "";

        void DrawSceneBarLayer(float width)
        {
            var rect = SceneBarRow(width, 20f);
            string target = StrokeTargetName ?? Loc.T("none");
            string text = Loc.F("Painting on: {0} ▾", target);
            text = StudioGUI.Ellipsize(text, EditorStyles.miniButton, rect.width - 8f);
            var tip = new GUIContent(text, NextStrokeMakesLayer
                ? Loc.T("The next stroke starts a new paint layer. Click to pick another layer.")
                : Loc.T("The layer the next stroke paints on. Click to switch layers or add one."));
            using (new EditorGUI.DisabledScope(_liveStroke != null || _recipe == null))
            {
                StudioGUI.Count("scenebar.layer", rect);
                if (GUI.Button(rect, tip, EditorStyles.miniButton)) ShowSceneLayerMenu();
            }
        }

        void ShowSceneLayerMenu()
        {
            if (_recipe == null || _liveStroke != null) return;
            var menu = new GenericMenu();
            for (int i = _recipe.layers.Count - 1; i >= 0; i--)
            {
                if (!(_recipe.layers[i] is PaintLayer paint)) continue;
                string id = paint.id;
                menu.AddItem(new GUIContent(NoSubmenu(paint.name)), id == _activeLayerId, () => PickSceneLayer(id));
            }
            if (menu.GetItemCount() > 0) menu.AddSeparator("");
            var plain = new GUIContent(Loc.T("New paint layer"));
            if (HasFaceSelection) menu.AddDisabledItem(plain);
            else menu.AddItem(plain, false, () => AddSceneLayer(false));
            var onSelection = new GUIContent(Loc.T("New paint layer on selected pieces"));
            if (CanPaintCurrentSelection) menu.AddItem(onSelection, false, () => AddSceneLayer(true));
            else menu.AddDisabledItem(onSelection);
            menu.ShowAsContext();
        }

        internal void PickSceneLayer(string id)
        {
            if (_recipe == null || !_recipe.layers.Exists(l => l != null && l.id == id)) return;
            ChangeSceneBar("Choose layer", () => _activeLayerId = id);
        }

        internal void AddSceneLayer(bool onSelection)
        {
            if (_recipe == null) return;
            ChangeSceneBar("Add paint layer", () => InsertLayer(new PaintLayer(), "Add paint layer", onSelection));
        }
    }
}

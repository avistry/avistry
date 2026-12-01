using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // Kept for saved window layouts; the Combine layers disclosure moved into the Layer ⋯ menu.
        [SerializeField] bool _openLayerCombine;
        string _layerSettingsToReveal;
        [NonSerialized] bool _templatesRequested;
        [NonSerialized] Rect _layersAddRect;

        // Layers keep the name they were made with; only the untouched default names are shown translated.
        static string LayerDisplayName(Layer l) => l.name switch
        {
            "Hue / Saturation / Lightness" => Loc.T("Hue / Saturation / Lightness"),
            "Levels" => Loc.T("Levels"),
            "Gradient Map (recolour)" => Loc.T("Gradient Map (recolour)"),
            "Solid Colour" => Loc.T("Solid Colour"),
            "Ombré Gradient" => Loc.T("Ombré Gradient"),
            "Brightness / Contrast" => Loc.T("Brightness / Contrast"),
            "Colour Balance" => Loc.T("Colour Balance"),
            "Posterization" => Loc.T("Posterization"),
            "Invert colours" => Loc.T("Invert colours"),
            "Binarization" => Loc.T("Binarization"),
            "Tone Curve" => Loc.T("Tone Curve"),
            "Gradient" => Loc.T("Gradient"),
            "Image" => Loc.T("Image"),
            "Colour Match" => Loc.T("Colour Match"),
            "Paint" => Loc.T("Paint"),
            _ => l.name,
        };

        // The one row above the list: "Layers (n)", Add layer ▾ and the ⋯ menu of the selected layer.
        void DrawLayersHeader(ref Action pending)
        {
            int count = _recipe.layers.Count;
            // The card is never folded: a click on its title is ignored by resetting the flag every frame.
            bool open = true;
            var layer = ActiveLayer;
            StudioGUI.Card(ref open, count == 0 ? Loc.T("Layers") : Loc.F("Layers ({0})", count), "", null,
                layer != null ? (Action<GenericMenu>)(menu => FillLayerMenu(menu, layer)) : null);
            var title = GUILayoutUtility.GetLastRect();
            StudioGUI.Count(count == 0 ? "layers.start" : "layers.list", title);
            if (layer != null)
            {
                // These used to be buttons of their own; Show me still points at the menu that holds them now.
                StudioGUI.Count("layers.mergeDown", title);
                StudioGUI.Count("layers.groupDown", title);
                StudioGUI.Count("layers.mixedMergePreview", title);
                StudioGUI.Count("layers.combine", title);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                var add = StudioGUI.Icon("Toolbar Plus", " " + Loc.T("Add layer"), Loc.T("Add a layer above the selected one"));
                // Width follows the label so longer translations are not clipped.
                float addW = Mathf.Clamp(EditorStyles.miniPullDown.CalcSize(add).x + 8f, 104f, 140f);
                StudioGUI.MenuButton(add, FillAddLayerMenu, EditorStyles.miniPullDown, GUILayout.Width(addW), GUILayout.Height(18f));
                _layersAddRect = GUILayoutUtility.GetLastRect();
                StudioGUI.Count("layers.toolbar", _layersAddRect);
                if (count == 0) StudioGUI.Count("paint.gradientMap", _layersAddRect);
                if (Advanced) StudioGUI.Count("paint.templates", _layersAddRect);
            }
            StudioGUI.EndCard();
            // A menu callback cannot open a popup (it runs outside the GUI), so it only asks for it.
            if (_templatesRequested && Event.current.type == EventType.Repaint)
            {
                _templatesRequested = false;
                ShowTemplatesFrom(_layersAddRect);
            }
        }
    }
}

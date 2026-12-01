using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow : IShellMenuExtras
    {
        void ReloadAvistry()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || _saving)
            {
                Toast(Loc.T("Wait for Unity to finish, then reload Avistry."), MessageType.Info);
                return;
            }
            if (_liveStroke != null || _gradDrag != null || _imgDrag != null || _sceneGradientDraft != null ||
                _marqueeActive || _mixedMergePreview != null)
            {
                Toast(Loc.T("Finish the current edit or preview before reloading Avistry."), MessageType.Info);
                return;
            }
            if (_isolateMaterialSlots)
            {
                Toast(Loc.T("Restore the Scene view before reloading Avistry."), MessageType.Info);
                return;
            }

            var texture = CurrentSlot?.texture;
            float zoom = _zoom;
            bool picking = _pickForPaint;
            Glossary.Reload();
            _envStamp++;
            DestroyCanvasResources();
            DestroySceneResources();
            Rebuild();
            if (texture != null && CurrentSlot?.texture == texture)
            {
                _zoom = zoom;
                _pickForPaint = picking;
            }
            if (_comp != null) ComposeNow();
            if (string.IsNullOrEmpty(_status)) Toast(Loc.T("Avistry reloaded."), MessageType.Info);
            Repaint();
            SceneView.RepaintAll();
        }

        [NonSerialized] bool _showShortcutsNext;

        // F1 and the gear menu ask for the shortcuts list; it opens under the gear on the next Layout.
        void ShowShortcutsIfQueued()
        {
            if (!_showShortcutsNext || Event.current.type != EventType.Layout) return;
            _showShortcutsNext = false;
            PopupWindow.Show(ModuleBar.GearRect(position.width), new ShortcutsPopup());
        }

        bool IShellMenuExtras.HasShortcuts => true;
        string IShellMenuExtras.GuidePage => _tab.ToString();
        Action IShellMenuExtras.ReportProblem => () => CopyDiagnosticsFlow();

        void IShellMenuExtras.AddShellItems(GenericMenu menu) =>
            menu.AddItem(new GUIContent(Loc.T("Reload Avistry"), Loc.T("Refresh the tools and texture preview while keeping your layers.")), false, ReloadAvistry);

        sealed class ShortcutsPopup : PopupWindowContent
        {
            static readonly (string key, string what)[] Shortcuts =
            {
                ("S", "Limit tab (select pieces)"),
                ("B / E", "Brush / eraser"),
                ("G / Shift+G", "Fill / gradient"),
                ("J", "Smear / Soften (blur / smudge)"),
                ("I  or  Ctrl+click", "Pick a colour"),
                ("X", "Swap main / second colour"),
                ("[  ]", "Brush size"),
                ("1 – 0", "Brush strength, 10% to 100%"),
                ("Shift / Ctrl+click", "Add / remove pieces"),
                ("Ctrl+A", "Select every piece (Limit tab)"),
                ("Ctrl+Shift+A", "Select no pieces (Limit tab)"),
                ("Ctrl+I", "Invert the selected pieces (Limit tab)"),
                ("+  /  -", "Grow / shrink the selection (Limit tab)"),
                ("Shift+click", "Straight line from the last point (Paint)"),
                ("Shift+drag a gradient", "Snap the gradient line to 45°"),
                ("Wheel", "Zoom the texture"),
                ("Right or middle drag", "Pan the texture"),
                ("Space or Alt+drag", "Pan the texture"),
                ("Alt+click the eye", "Show only that layer"),
                ("Double-click a name", "Rename the layer"),
                ("F", "Fit the texture in view"),
                ("Esc", "Stop painting in the Scene view"),
                ("Ctrl+Z", "Undo (strokes, layers, saves to the avatar)"),
                ("Ctrl+Y", "Redo"),
                ("Ctrl+D", "Duplicate the selected layer"),
                ("Delete", "Delete the selected layer"),
                ("Alt+←  /  Alt+→", "Back / forward"),
                ("Mouse back / forward", "Back / forward"),
                ("Alt+1  /  2  /  3", "Textures / Animations & Toggles / Performance"),
                ("F1", "Show this list"),
            };

            static string ShortcutText(string s) => s switch
            {
                "Limit tab (select pieces)" => Loc.T("Limit tab (select pieces)"),
                "Snap the gradient line to 45°" => Loc.T("Snap the gradient line to 45°"),
                "Shift+drag a gradient" => Loc.T("Shift+drag a gradient"),
                "Brush / eraser" => Loc.T("Brush / eraser"),
                "Fill / gradient" => Loc.T("Fill / gradient"),
                "Smear / Soften (blur / smudge)" => Loc.T("Smear / Soften (blur / smudge)"),
                "I  or  Ctrl+click" => Loc.T("I  or  Ctrl+click"),
                "Pick a colour" => Loc.T("Pick a colour"),
                "Swap main / second colour" => Loc.T("Swap main / second colour"),
                "Brush size" => Loc.T("Brush size"),
                "Brush strength, 10% to 100%" => Loc.T("Brush strength, 10% to 100%"),
                "Select every piece (Limit tab)" => Loc.T("Select every piece (Limit tab)"),
                "Select no pieces (Limit tab)" => Loc.T("Select no pieces (Limit tab)"),
                "Invert the selected pieces (Limit tab)" => Loc.T("Invert the selected pieces (Limit tab)"),
                "Grow / shrink the selection (Limit tab)" => Loc.T("Grow / shrink the selection (Limit tab)"),
                "Shift+click" => Loc.T("Shift+click"),
                "Straight line from the last point (Paint)" => Loc.T("Straight line from the last point (Paint)"),
                "Space or Alt+drag" => Loc.T("Space or Alt+drag"),
                "Alt+click the eye" => Loc.T("Alt+click the eye"),
                "Show only that layer" => Loc.T("Show only that layer"),
                "Double-click a name" => Loc.T("Double-click a name"),
                "Rename the layer" => Loc.T("Rename the layer"),
                "Add / remove pieces" => Loc.T("Add / remove pieces"),
                "Wheel" => Loc.T("Wheel"),
                "Zoom the texture" => Loc.T("Zoom the texture"),
                "Right or middle drag" => Loc.T("Right or middle drag"),
                "Pan the texture" => Loc.T("Pan the texture"),
                "Fit the texture in view" => Loc.T("Fit the texture in view"),
                "Stop painting in the Scene view" => Loc.T("Stop painting in the Scene view"),
                "Undo (strokes, layers, saves to the avatar)" => Loc.T("Undo (strokes, layers, saves to the avatar)"),
                "Redo" => Loc.T("Redo"),
                "Duplicate the selected layer" => Loc.T("Duplicate the selected layer"),
                "Delete the selected layer" => Loc.T("Delete the selected layer"),
                "Alt+←  /  Alt+→" => Loc.T("Alt+←  /  Alt+→"),
                "Mouse back / forward" => Loc.T("Mouse back / forward"),
                "Back / forward" => Loc.T("Back / forward"),
                "Textures / Animations & Toggles / Performance" => Loc.T("Textures / Animations & Toggles / Performance"),
                "F1" => Loc.T("F1"),
                "Show this list" => Loc.T("Show this list"),
                _ => s,
            };

            public override Vector2 GetWindowSize() => new Vector2(340, 24 + Shortcuts.Length * 18 + 128);

            public override void OnGUI(Rect rect)
            {
                GUILayout.Label(Loc.T("Shortcuts"), EditorStyles.boldLabel);
                foreach (var (key, what) in Shortcuts)
                {
                    var r = EditorGUILayout.GetControlRect(false, 16);
                    GUI.Label(new Rect(r.x, r.y, 130, r.height), ShortcutText(key), EditorStyles.miniBoldLabel);
                    GUI.Label(new Rect(r.x + 130, r.y, r.width - 130, r.height), ShortcutText(what), EditorStyles.miniLabel);
                }
                GUILayout.Space(6);
                GUILayout.Label(Loc.T("B, E, G, Shift+G and J also work in the Scene view while On the model is on."), StudioGUI.Hint);
                GUILayout.Label(Loc.T("1 – 0 and X work there too."), StudioGUI.Hint);
                GUILayout.FlexibleSpace();
                GUILayout.Label(Loc.F("Avistry {0}  ·  by Avistry contributors", Version), EditorStyles.centeredGreyMiniLabel);
            }
        }
    }
}

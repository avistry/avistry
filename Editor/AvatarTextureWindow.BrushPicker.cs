using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The Brush picker: every brush, the stamp shapes and your own brushes in one popover opened from the preset chip,
    // so the panel itself only shows the current brush.
    partial class AvatarTextureWindow
    {
        [NonSerialized] string _brushSearch = "";
        [NonSerialized] int _brushPickerView;
        [NonSerialized] Vector2 _brushPickerScroll;

        // view 0 = brushes, 1 = stamp shapes (More options only).
        void OpenBrushPicker(Rect anchor, int view)
        {
            _brushPickerView = Advanced ? view : 0;
            StudioGUI.Popover(anchor, new Vector2(320f, Advanced ? 470f : 250f), DrawBrushPicker, this);
        }

        void DrawBrushPicker(Rect area)
        {
            // The grids size themselves from the panel width; inside the popover they must use the popover's.
            float savedWidth = _panelContentWidth;
            _panelContentWidth = area.width - 18f + 30f;
            try
            {
                bool more = Advanced;
                if (more)
                {
                    int view = StudioGUI.Segmented(_brushPickerView, new[]
                    {
                        new GUIContent(Loc.T("Brushes"), Loc.T("Choose a brush, or one of your own")),
                        new GUIContent(Loc.T("Shapes"), Loc.T("Stamp shapes for the stamp tip")),
                    });
                    StudioGUI.Count("paint.brushShapes");
                    _brushPickerView = view;
                    GUILayout.Space(4);
                }
                if (more && _brushPickerView == 1) DrawBrushShapesView();
                else DrawBrushListView(more);
            }
            finally { _panelContentWidth = savedWidth; }
        }

        void DrawBrushShapesView()
        {
            _brushPickerScroll = EditorGUILayout.BeginScrollView(_brushPickerScroll);
            DrawBrushAlphaChooser(false);
            EditorGUILayout.EndScrollView();
        }

        void DrawBrushListView(bool more)
        {
            if (more)
            {
                _brushSearch = EditorGUILayout.TextField(_brushSearch ?? "", EditorStyles.toolbarSearchField);
                GUILayout.Space(2);
            }
            _brushPickerScroll = EditorGUILayout.BeginScrollView(_brushPickerScroll);
            string search = more ? (_brushSearch ?? "").Trim() : "";
            StudioGUI.Count("paint.brushes");
            if (search.Length > 0)
            {
                var found = BrushLibrary.BuiltIn.Select(p => (preset: p, user: false))
                    .Concat(BrushLibrary.User.Select(p => (preset: p, user: true)))
                    .Where(item => BrushSearchText(item.preset, item.user).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                    .ToList();
                if (found.Count == 0) GUILayout.Label(Loc.T("No brush matches this search."), StudioGUI.Hint);
                else DrawBrushButtons(found);
            }
            else
            {
                DrawBrushButtons(FavouriteBrushPresets);
                if (more)
                {
                    StudioGUI.Count("paint.moreBrushes");
                    var rest = BrushLibrary.BuiltIn.Where(p => !FavouriteBrushes.Contains(p.name)).Select(p => (preset: p, user: false))
                        .Concat(BrushLibrary.User.Select(p => (preset: p, user: true)));
                    foreach (var category in rest.GroupBy(item => item.user ? "My brushes" : BrushLibrary.CategoryOf(item.preset)))
                    {
                        GUILayout.Label(Loc.T(category.Key), EditorStyles.miniBoldLabel);
                        DrawBrushButtons(category.ToList());
                    }
                }
            }
            EditorGUILayout.EndScrollView();
            if (more) DrawSaveBrushRow();
        }

        // A name and its category, so searching "chalk" or "texture" both work.
        static string BrushSearchText(BrushPreset preset, bool user) =>
            user ? preset.name + " " + Loc.T("My brushes") : BrushLabel(preset.name) + " " + preset.name + " " + Loc.T(BrushLibrary.CategoryOf(preset));

        void DrawSaveBrushRow()
        {
            StudioGUI.SubHead(Loc.T("Save this brush"));
            using (new EditorGUILayout.HorizontalScope())
            {
                _newBrushName = EditorGUILayout.TextField(_newBrushName ?? "");
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_newBrushName)))
                {
                    if (GUILayout.Button(new GUIContent(Loc.T("Save"), Loc.T("Save these settings as your own brush (kept on this computer, not in the project)")), EditorStyles.miniButton, GUILayout.Width(52)))
                    {
                        if (SaveNamedBrush(_newBrushName)) GUI.FocusControl(null);
                    }
                }
            }
            var mine = ActiveBrushIsUser ? BrushLibrary.User.FirstOrDefault(p => p.name == _brush.presetName) : null;
            if (mine != null && StudioGUI.DangerButton(new GUIContent(Loc.F("Delete my brush “{0}”", mine.name)), EditorStyles.miniButton))
            {
                if (StudioDialog.Ask(Loc.T("Delete brush"), Msg.M11DeleteBrush(mine.name), Msg.BtnDelete, Msg.BtnCancel))
                {
                    BrushLibrary.Delete(mine.name);
                    _brush.edited = true;
                }
            }
        }
    }
}

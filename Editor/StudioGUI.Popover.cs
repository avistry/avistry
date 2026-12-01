using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Moves a big, rarely used picker out of the page flow without leaving IMGUI. The popover body calls the same
    // window methods the panel did (same Undo names, same MarkEdited), so it adds no new way to change anything.
    static partial class StudioGUI
    {
        internal static void Popover(Rect anchor, Vector2 size, Action<Rect> draw, EditorWindow repaintTarget = null)
        {
            if (draw == null) return;
            PopupWindow.Show(anchor, new StudioPopover(size, draw, repaintTarget));
        }
    }

    internal sealed class StudioPopover : PopupWindowContent
    {
        const float Pad = 8f;

        readonly Vector2 _size;
        readonly Action<Rect> _draw;
        readonly EditorWindow _repaint;

        internal StudioPopover(Vector2 size, Action<Rect> draw, EditorWindow repaintTarget)
        {
            _size = size;
            _draw = draw;
            _repaint = repaintTarget;
        }

        public override Vector2 GetWindowSize() => _size;

        public override void OnGUI(Rect rect)
        {
            var inner = new Rect(Pad, Pad, Mathf.Max(0f, rect.width - Pad * 2f), Mathf.Max(0f, rect.height - Pad * 2f));
            EditorGUI.BeginChangeCheck();
            GUILayout.BeginArea(inner);
            try { _draw(new Rect(0f, 0f, inner.width, inner.height)); }
            finally { GUILayout.EndArea(); }
            if (!EditorGUI.EndChangeCheck()) return;
            if (_repaint != null) _repaint.Repaint();
            SceneView.RepaintAll();
        }

        internal void Close() => editorWindow?.Close();
    }
}

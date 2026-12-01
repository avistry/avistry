using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [NonSerialized] readonly Dictionary<string, Rect> _layerRowRects = new();
        [NonSerialized] string _layerDragId, _layerDropId;
        [NonSerialized] bool _layerDragActive, _layerDropAbove;
        [NonSerialized] Vector2 _layerDragStart;

        // Called once per row on every event, so the control list is the same on Layout and Repaint.
        void HandleLayerDrag(Layer l, Rect r, ref Action pending)
        {
            var e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type != EventType.Layout) _layerRowRects[l.id] = r;
            if (l is MixedMergeLayer) return;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && r.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        _layerDragId = l.id;
                        _layerDragStart = e.mousePosition;
                        _layerDragActive = false;
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    if (!_layerDragActive && (e.mousePosition - _layerDragStart).sqrMagnitude > 36f) _layerDragActive = true;
                    if (_layerDragActive)
                    {
                        UpdateLayerDropTarget(e.mousePosition.y);
                        e.Use();
                        Repaint();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    if (_layerDragActive)
                    {
                        string dragged = _layerDragId, target = _layerDropId;
                        bool above = _layerDropAbove;
                        if (!string.IsNullOrEmpty(target) && target != dragged) pending = () => DropLayer(dragged, target, above);
                        e.Use();
                    }
                    _layerDragActive = false;
                    _layerDragId = _layerDropId = null;
                    Repaint();
                    break;
                case EventType.KeyDown when _layerDragActive && GUIUtility.hotControl == id && e.keyCode == KeyCode.Escape:
                    GUIUtility.hotControl = 0;
                    _layerDragActive = false;
                    _layerDragId = _layerDropId = null;
                    e.Use();
                    Repaint();
                    break;
                case EventType.Repaint when _layerDragActive:
                    if (_layerDragId == l.id) EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.25f));
                    if (_layerDropId == l.id)
                        EditorGUI.DrawRect(new Rect(r.x, _layerDropAbove ? r.y - 1f : r.yMax - 1f, r.width, 2f), StudioGUI.InfoBlue);
                    break;
            }
        }

        void UpdateLayerDropTarget(float y)
        {
            string best = null;
            bool above = true;
            float minY = float.MaxValue, maxY = float.MinValue;
            string top = null, bottom = null;
            foreach (var layer in _recipe.layers)
            {
                if (layer == null || !_layerRowRects.TryGetValue(layer.id, out var rr)) continue;
                if (rr.y < minY) { minY = rr.y; top = layer.id; }
                if (rr.yMax > maxY) { maxY = rr.yMax; bottom = layer.id; }
                if (best == null && y >= rr.y && y < rr.yMax) { best = layer.id; above = y < rr.center.y; }
            }
            if (best == null && top != null)
            {
                best = y < minY ? top : bottom;
                above = y < minY;
            }
            _layerDropId = best;
            _layerDropAbove = above;
        }

        // Reuses MoveLayer so groups, clipping and the merge-layer rules stay in one place.
        void DropLayer(string dragged, string target, bool above)
        {
            var layers = _recipe?.layers;
            if (layers == null) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            int lastDir = 0;
            for (int guard = layers.Count * 2; guard > 0; guard--)
            {
                int i = layers.FindIndex(x => x != null && x.id == dragged);
                int t = layers.FindIndex(x => x != null && x.id == target);
                if (i < 0 || t < 0) break;
                int want = above ? t + 1 : t - 1;
                if (i == want) break;
                // Higher index is further up the list.
                int dir = above ? (i > t + 1 ? -1 : 1) : (i < t - 1 ? 1 : -1);
                if (lastDir != 0 && dir != lastDir) break;
                lastDir = dir;
                if (!CanMoveLayer(i, dir)) break;
                MoveLayer(i, dir);
                if (layers.FindIndex(x => x != null && x.id == dragged) == i) break;
            }
            Undo.SetCurrentGroupName("Move layer");
            Undo.CollapseUndoOperations(group);
            Repaint();
        }
    }
}

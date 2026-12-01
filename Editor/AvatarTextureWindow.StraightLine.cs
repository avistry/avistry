using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // Where the last brush stroke ended. Never serialised: a stale point after a reload is simply ignored.
        sealed class LineAnchor
        {
            public Vector2 uv;
            public float pressure;
            public int island;
            public MeshUV.SurfaceHit? hit;
            public TextureRecipe recipe;
            public MeshUV mesh;
            public Renderer renderer;
            public int slot;
            public string layerId;
            public int tool;
        }

        [NonSerialized] LineAnchor _lineAnchor;
        [NonSerialized] bool _spaceHeld;

        bool LineTool => CanvasPainting && !_brush.fillTool && !GradientToolActive;

        string LineLayerId => ActiveLayer?.id;

        bool LineAnchorUsable(bool needHit)
        {
            var a = _lineAnchor;
            if (a == null || !LineTool || _liveStroke != null || _recipe == null || _needsRebuild) return false;
            if (a.recipe != _recipe || a.mesh != _uv || a.renderer != _renderer || a.slot != _materialIndex) return false;
            if (a.tool != PaintToolIndex || a.layerId == null || a.layerId != LineLayerId) return false;
            return !needHit || a.hit.HasValue;
        }

        // Called just before a stroke ends, while _liveStroke still holds its last point.
        void RememberLineAnchor(MeshUV.SurfaceHit? hit)
        {
            var s = _liveStroke;
            var layer = (Layer)_liveMaskLayer ?? _liveLayer;
            if (s == null || s.isFill || s.points.Count == 0 || layer == null) { _lineAnchor = null; return; }
            var last = s.points[s.points.Count - 1];
            _lineAnchor = new LineAnchor
            {
                uv = new Vector2(last.x, last.y), pressure = last.z, island = hit?.island ?? -1, hit = hit,
                recipe = _recipe, mesh = _uv, renderer = _renderer, slot = _materialIndex,
                layerId = layer.id, tool = PaintToolIndex,
            };
        }


        // Starts at the end of the last stroke and joins it to the click. The brush renderer fills the gap at its spacing.
        bool TryStraightLineCanvas(Vector2 target, float pressure)
        {
            if (!LineAnchorUsable(false)) return false;
            var a = _lineAnchor;
            BeginStroke(a.uv, a.pressure, -1);
            if (_liveStroke == null) return true;
            AddStrokePoint(target, pressure, true, -1);
            RememberLineAnchor(null);
            EndStroke();
            return true;
        }

        // Reuses the Scene stroke trace between the anchor's screen position and the click, so the line follows the surface.
        bool TryStraightLineScene(SceneView sv, Vector2 mouse, float pressure)
        {
            if (!LineAnchorUsable(true) || !_sceneHitValid) return false;
            var a = _lineAnchor;
            var end = _sceneHit;
            var problem = BeginBrushStroke(a.uv, a.pressure, a.island, a.hit, fromScene: true);
            if (problem != null) sv.ShowNotification(new GUIContent(problem), 3.0);
            if (_liveStroke == null) return true;
            _lastStrokeIsland = a.island;
            _lastSceneStrokeMouse = HandleUtility.WorldToGUIPoint(a.hit.Value.point);
            // Chunked so a long line gets enough samples and a gap only drops its own chunk.
            var from = _lastSceneStrokeMouse;
            float chunk = SceneStrokeTraceStep * MaxSceneStrokeSegments;
            int chunks = Mathf.CeilToInt(Vector2.Distance(from, mouse) / chunk);
            float startPressure = a.pressure;
            for (int i = 1; i < chunks; i++)
            {
                float t = i / (float)chunks;
                var p = Vector2.Lerp(from, mouse, t);
                if (RaycastVisibleForStroke(HandleUtility.GUIPointToWorldRay(p), out var mid, out _, false))
                    ContinueSceneStroke(p, Mathf.Lerp(startPressure, pressure, t), mid, false, out _);
            }
            ContinueSceneStroke(mouse, pressure, end, false, out _);
            RememberLineAnchor(end);
            EndStroke();
            return true;
        }

        void DrawCanvasLinePreview(Vector2 mouse)
        {
            if (!Event.current.shift || !LineAnchorUsable(false)) return;
            var from = UVToCanvas(_lineAnchor.uv);
            Handles.color = new Color(0, 0, 0, 0.7f);
            Handles.DrawLine(new Vector3(from.x, from.y + 1f), new Vector3(mouse.x, mouse.y + 1f));
            Handles.color = Color.white;
            Handles.DrawLine(from, mouse);
        }

        void DrawSceneLinePreview()
        {
            if (!Event.current.shift || !LineAnchorUsable(true) || !_sceneHitValid) return;
            var a = _lineAnchor.hit.Value;
            using (new Handles.DrawingScope())
            {
                Handles.zTest = UnityEngine.Rendering.CompareFunction.Always;
                Handles.color = Color.white;
                Handles.DrawLine(a.point + a.normal * 0.001f, _sceneHit.point + _sceneHit.normal * 0.001f);
            }
        }

        // Space held with the mouse over the canvas pans like Alt-drag.
        bool TrackSpacePan(Event e, bool inside)
        {
            if (_spaceHeld && focusedWindow != this) _spaceHeld = false;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Space && inside && !EditorGUIUtility.editingTextField &&
                GUIUtility.keyboardControl == 0 && _liveStroke == null)
            {
                _spaceHeld = true;
                e.Use();
                return true;
            }
            if (e.type == EventType.KeyUp && e.keyCode == KeyCode.Space && _spaceHeld)
            {
                _spaceHeld = false;
                e.Use();
                return true;
            }
            return false;
        }
    }
}

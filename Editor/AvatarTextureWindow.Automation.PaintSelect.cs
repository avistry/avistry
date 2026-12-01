using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        internal string AutoStrokeTargetName => StrokeTargetName;
        internal bool AutoNextStrokeMakesLayer => NextStrokeMakesLayer;
        internal void AutoPickSceneLayer(string id) { PickSceneLayer(id); AutoSettle(); }
        internal void AutoAddSceneLayer(bool onSelection) { AddSceneLayer(onSelection); AutoSettle(); }

        // Same steps as a canvas drag, including the anchor a later Shift+click joins to.
        internal string AutoStrokeUVAnchored(IList<Vector2> uvs, float pressure)
        {
            if (uvs == null || uvs.Count == 0) return "No points.";
            if (_comp == null) return "Nothing to paint on: choose a target first.";
            if (_tool != Tool.Paint) SetTool(Tool.Paint);
            if (!CanPaint(out var why)) return why;
            BeginStroke(uvs[0], pressure, -1);
            if (_liveStroke == null) { AutoSettle(); return "The stroke didn't start."; }
            for (int i = 1; i < uvs.Count; i++) AddStrokePoint(uvs[i], pressure, true, -1);
            RememberLineAnchor(null);
            EndStroke();
            AutoSettle();
            return null;
        }

        internal bool AutoLineTo(Vector2 uv, float pressure)
        {
            bool done = TryStraightLineCanvas(uv, pressure);
            AutoSettle();
            return done;
        }

        internal bool AutoHasLineAnchor => LineAnchorUsable(false);

        internal List<int> AutoSelectByBone(Transform bone, bool includeChildren, float threshold)
        {
            ApplyBonePick(bone, includeChildren, threshold, false, false);
            return new List<int>(_selection);
        }

        internal int AutoAddMirrored() => AddMirroredSelection();

        // Signed distance of a piece's centre from the mirror plane, in world units.
        internal float AutoPieceSide(int island)
        {
            var map = CurrentSymmetry;
            if (map == null || _uv == null) return 0f;
            var world = _uv.PosedCombinedCached();
            Vector3 sum = Vector3.zero;
            int n = 0;
            for (int t = 0; t < _uv.triIsland.Length; t++)
            {
                if (_uv.triIsland[t] != island) continue;
                for (int c = 0; c < 3; c++) { sum += world[_uv.tris[t * 3 + c]]; n++; }
            }
            return n == 0 ? 0f : Vector3.Dot(map.normal, sum / n) - map.offset;
        }
    }
}

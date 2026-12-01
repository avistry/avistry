using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        bool CanMirrorSelection => _uv != null && !_needsRebuild && (HasFaceSelection || _selection.Exists(IsCurrentPiece));

        // Adds the pieces (or UV faces) that sit on the other side of the mirror plane. Returns how many were added.
        internal int AddMirroredSelection()
        {
            if (!CanMirrorSelection) return 0;
            if (!EnsureSymmetry() || CurrentSymmetry == null)
            {
                Toast(Loc.T("This part has no mirror plane to use, so nothing was added."), MessageType.Info, 4f);
                return 0;
            }
            var map = CurrentSymmetry;
            if (map.score < 0.8f)
            {
                Toast(Loc.T("This part is too uneven to mirror a selection. Nothing was added."), MessageType.Info, 4f);
                return 0;
            }

            int added = 0, missed = 0;
            if (HasFaceSelection)
            {
                var found = new HashSet<int>();
                var selected = new HashSet<int>(_selectedFaces);
                foreach (int tri in _selectedFaces)
                {
                    if (MirrorOfTriangle(map, tri, out int mirrored, out _) && !selected.Contains(mirrored)) found.Add(mirrored);
                    else if (mirrored < 0) missed++;
                }
                added = found.Count;
                if (added > 0) ApplyFaceSelection(found, SelectOp.Add);
            }
            else
            {
                var trianglesOf = new List<int>[_uv.islandCount];
                for (int t = 0; t < _uv.triIsland.Length; t++)
                    (trianglesOf[_uv.triIsland[t]] ??= new List<int>()).Add(t);
                var have = new HashSet<int>(_selection);
                var found = new List<int>();
                foreach (int island in _selection.Where(IsCurrentPiece).ToList())
                {
                    var list = trianglesOf[island];
                    if (list == null) continue;
                    var votes = new Dictionary<int, int>();
                    int step = Mathf.Max(1, list.Count / 12);
                    for (int k = 0; k < list.Count; k += step)
                        if (MirrorOfTriangle(map, list[k], out _, out int mirroredIsland) && mirroredIsland >= 0)
                            votes[mirroredIsland] = votes.TryGetValue(mirroredIsland, out int n) ? n + 1 : 1;
                    if (votes.Count == 0) { missed++; continue; }
                    int best = votes.OrderByDescending(v => v.Value).First().Key;
                    if (best != island && !have.Contains(best) && !found.Contains(best)) found.Add(best);
                }
                added = found.Count;
                if (added > 0) ApplySelection(found, true, false);
            }

            bool faces = HasFaceSelection;
            if (added == 0)
                Toast(missed > 0 ? Loc.T("Nothing on the other side matched the selection.") : Loc.T("The other side is already selected."),
                    MessageType.Info, 4f);
            else if (missed > 0)
                Toast(faces ? Loc.F("Added {0} face(s) from the other side. {1} had no match.", added, missed)
                    : Loc.F("Added {0} piece(s) from the other side. {1} had no match.", added, missed), MessageType.Info, 4f);
            else Toast(faces ? Loc.F("Added {0} face(s) from the other side.", added)
                : Loc.F("Added {0} piece(s) from the other side.", added), MessageType.Info, 3f);
            return added;
        }

        bool MirrorOfTriangle(SymmetryMap map, int tri, out int mirroredTri, out int mirroredIsland)
        {
            mirroredTri = -1; mirroredIsland = -1;
            var uv = _uv.uv;
            var tris = _uv.tris;
            if (tri < 0 || tri * 3 + 2 >= tris.Length) return false;
            var centre = (uv[tris[tri * 3]] + uv[tris[tri * 3 + 1]] + uv[tris[tri * 3 + 2]]) / 3f;
            var result = map.MirrorUV(centre, _uv.triIsland[tri], out _, out mirroredIsland, out _, out mirroredTri, out _);
            if (result == SymmetryMap.Result.None) { mirroredTri = -1; mirroredIsland = -1; return false; }
            return true;
        }
    }
}

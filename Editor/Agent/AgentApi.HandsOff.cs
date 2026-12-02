using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Hands off: pieces, layers and switches the person marked off limits. The helper can read them, not edit them.
    internal static partial class AgentApi
    {
        internal const string HandsOffPiece = "piece", HandsOffLayer = "layer", HandsOffSwitch = "switch";
        const int MaxHandsOffRows = 200;

        static readonly Dictionary<Transform, (AvistryHelperNotes notes, double until)> s_hoCache = new Dictionary<Transform, (AvistryHelperNotes, double)>();

        // Looked up at most once a second per avatar so row drawing never searches the project every frame.
        static AvistryHelperNotes HandsOffNotes(Transform root)
        {
            if (root == null) return null;
            double now = EditorApplication.timeSinceStartup;
            if (s_hoCache.TryGetValue(root, out var hit) && now < hit.until) return hit.notes;
            var notes = FindNotes(root);
            if (s_hoCache.Count > 16) s_hoCache.Clear();
            s_hoCache[root] = (notes, now + (notes != null ? 1.0 : 2.0));
            return notes;
        }

        // Textures marks belong to the avatar the Textures window edits; switch marks to the module's current avatar.
        static Transform TexturesRoot(AvatarTextureWindow w) => w != null && w.AutoAvatarRoot() != null ? w.AutoAvatarRoot() : CurrentRoot();

        // The texture a piece mark belongs to: the asset's GUID, or its name when it has no file yet.
        internal static string HandsOffTextureKey(Texture2D t, string assetPath = null)
        {
            string path = !string.IsNullOrEmpty(assetPath) ? assetPath : t != null ? AssetDatabase.GetAssetPath(t) : null;
            if (!string.IsNullOrEmpty(path)) return AssetDatabase.AssetPathToGUID(path);
            return t != null ? t.name : "";
        }

        static string WindowTextureKey(AvatarTextureWindow w)
        {
            var slot = w?.AutoCurrentSlot;
            return slot == null ? null : HandsOffTextureKey(slot.texture, slot.assetPath);
        }

        static AvistryHelperNotes.HandsOff FindMark(AvistryHelperNotes notes, string kind, string id, string texture)
        {
            if (notes == null) return null;
            foreach (var m in notes.handsOff)
                if (m != null && m.kind == kind && m.id == id && (kind != HandsOffPiece || (m.texture ?? "") == (texture ?? "")))
                    return m;
            return null;
        }

        internal static bool IsHandsOff(Transform root, string kind, string id, string texture = null) =>
            id != null && FindMark(HandsOffNotes(root), kind, id, texture) != null;

        // The person's own mark or unmark. It needs no allowance from the helper's side: only the person reaches this.
        internal static void SetHandsOff(Transform root, string kind, IList<string> ids, string label, string texture, bool on)
        {
            if (root == null || ids == null || ids.Count == 0) return;
            var notes = HandsOffNotes(root);
            if (notes == null)
            {
                if (!on) return;
                notes = CreateNotes(root);
                s_hoCache.Remove(root);
            }
            Undo.RecordObject(notes, "Hands off for AI");
            foreach (string id in ids)
            {
                var mark = FindMark(notes, kind, id, texture);
                if (on && mark == null)
                    notes.handsOff.Add(new AvistryHelperNotes.HandsOff { kind = kind, id = id, label = ids.Count == 1 ? label : label + " " + id, texture = kind == HandsOffPiece ? texture ?? "" : null });
                else if (!on && mark != null) notes.handsOff.Remove(mark);
            }
            EditorUtility.SetDirty(notes);
            AssetDatabase.SaveAssetIfDirty(notes);
            s_hoCache.Remove(root);
        }

        static HashSet<int> HandsOffPieces(Transform root, string texture)
        {
            var set = new HashSet<int>();
            var notes = HandsOffNotes(root);
            if (notes == null || texture == null) return set;
            foreach (var m in notes.handsOff)
                if (m != null && m.kind == HandsOffPiece && (m.texture ?? "") == texture && int.TryParse(m.id, out int i)) set.Add(i);
            return set;
        }

        static AgentResult HandsOffNo(string action, string what) =>
            Fail(action, AgentResult.Codes.ReadOnly, $"{what} is hands off. The person marked it hands off.",
                "Leave it alone, or ask the person to take the mark off. avistry_read hands_off lists what is marked.");

        // Refuses an edit that names or reaches something marked hands off; null lets it run.
        static AgentResult HandsOffRefuse(string action, AgentArgs a)
        {
            if (a == null) return null;
            var w = Window();
            var switchNotes = HandsOffNotes(CurrentRoot());
            if (switchNotes != null)
            {
                var switches = new List<string>();
                if (!string.IsNullOrEmpty(a.featureId)) switches.Add(a.featureId.Trim());
                if (a.featureIds != null) switches.AddRange(a.featureIds.Where(s => !string.IsNullOrEmpty(s)).Select(s => s.Trim()));
                foreach (string id in switches)
                {
                    var m = FindMark(switchNotes, HandsOffSwitch, id, null);
                    if (m != null) return HandsOffNo(action, $"Switch “{Scrub(m.label)}”");
                }
            }
            var root = TexturesRoot(w);
            var notes = HandsOffNotes(root);
            if (notes == null || notes.handsOff.Count == 0) return null;

            var layerIds = new List<string>();
            if (!string.IsNullOrEmpty(a.layerId)) layerIds.Add(a.layerId.Trim());
            if (w != null && OnActiveLayer(action))
            {
                if (action == "tint") { if (w.AutoCurrentPart != null) layerIds.Add(w.AutoCurrentPart.id); }
                else if (w.AutoActiveLayer != null) layerIds.Add(w.AutoActiveLayer.id);
            }
            if (action == "layer_menu" && a.item == "merge_down" && w?.AutoRecipe != null && FindLayer(w, a.layerId, out _, out int at) && at > 0)
            {
                var below = w.AutoRecipe.layers[at - 1];
                if (below != null) layerIds.Add(below.id);
            }
            foreach (string id in layerIds)
            {
                var m = FindMark(notes, HandsOffLayer, id, null);
                if (m != null) return HandsOffNo(action, $"Layer “{Scrub(m.label)}”");
            }

            if (!notes.handsOff.Any(m => m != null && m.kind == HandsOffPiece)) return null;
            string tex = WindowTextureKey(w);
            if (tex == null) return null;
            var pieces = HandsOffPieces(root, tex);
            if (pieces.Count == 0) return null;
            if (a.ids != null)
                foreach (int id in a.ids)
                    if (pieces.Contains(id)) return HandsOffNo(action, $"Piece {id}");
            if (a.onPiece.HasValue && pieces.Contains(a.onPiece.Value)) return HandsOffNo(action, $"Piece {a.onPiece.Value}");
            if ((action == "recolour" || action == "recolour_to") && !string.IsNullOrEmpty(a.part))
            {
                var inPart = PiecesOfPart(w, a.part);
                if (inPart.Count > 0 && inPart.All(pieces.Contains)) return HandsOffNo(action, $"Part “{Scrub(a.part)}”");
            }
            // Painting on an existing layer that reaches marked pieces is refused rather than trimming the person's layer.
            if (w != null && OnActiveLayer(action))
            {
                var target = action == "tint" ? w.AutoCurrentPart : w.AutoActiveLayer;
                if (target != null && pieces.Any(p => LayerReaches(target, p)))
                    return Fail(action, AgentResult.Codes.ReadOnly, "The active layer reaches pieces the person marked hands off.",
                        "Add a new layer first (add_layer): new layers are kept off the marked pieces automatically.");
            }
            return null;
        }

        static bool LayerReaches(Layer l, int piece)
        {
            switch (l.maskMode)
            {
                case MaskMode.WholeTexture: return true;
                case MaskMode.SelectedIslands: return l.invertMask ? !l.islands.Contains(piece) : l.islands.Contains(piece);
                default: return true;
            }
        }

        static HashSet<int> PiecesOfPart(AvatarTextureWindow w, string part)
        {
            var set = new HashSet<int>();
            var uv = w?.AutoMeshUV;
            if (uv == null) return set;
            foreach (var p in uv.parts)
            {
                if (p.renderer == null || !string.Equals(p.renderer.name, part, StringComparison.OrdinalIgnoreCase)) continue;
                for (int t = p.triStart; t < p.triStart + p.triCount && t < uv.triIsland.Length; t++) set.Add(uv.triIsland[t]);
            }
            return set;
        }

        // Runs inside the edit's Undo group after it succeeded. Layers this edit made, and a layer whose mask this edit
        // set, are kept off hands-off pieces. The person's other layers are never rewritten.
        static void HandsOffAfter(AvatarTextureWindow w, AgentResult res, RecipeEditReport report)
        {
            if (w == null || res == null || report == null || w.AutoRecipe == null) return;
            var pieces = HandsOffPieces(TexturesRoot(w), WindowTextureKey(w));
            if (pieces.Count == 0) return;
            foreach (var layer in report.added.Concat(report.remasked)) KeepOff(w, layer, pieces, res);
        }

        // Runs an edit and keeps hands-off pieces out of the layers it added or re-masked, whatever started it.
        static AgentResult RunKeepingOff(AvatarTextureWindow w, Func<AgentResult> body)
        {
            var scope = w?.AutoBeginEditReport();
            AgentResult res;
            RecipeEditReport report;
            try { res = body(); }
            finally { report = w?.AutoEndEditReport(scope); }
            if (res != null && res.ok && !res.pending) HandsOffAfter(w, res, report);
            return res;
        }

        static void KeepOff(AvatarTextureWindow w, Layer layer, HashSet<int> pieces, AgentResult res)
        {
            var uv = w.AutoMeshUV;
            if (uv == null || layer is MixedMergeLayer) return;
            if (layer.maskMode == MaskMode.SelectedFaces) return;
            bool whole = layer.maskMode == MaskMode.WholeTexture;
            var next = new List<int>(whole ? Enumerable.Range(0, uv.islandCount).Where(i => !pieces.Contains(i)) : layer.islands);
            if (!whole)
            {
                // An inverted mask shows everywhere except its list, so the pieces go into the list instead.
                if (layer.invertMask) { foreach (int p in pieces) if (!next.Contains(p)) next.Add(p); }
                else next.RemoveAll(pieces.Contains);
                if (next.SequenceEqual(layer.islands)) return;
            }
            w.AutoCommit("AI: Keep hands-off pieces out", () =>
            {
                layer.islands = next;
                layer.maskMode = MaskMode.SelectedIslands;
                layer.invertMask = false;
            });
            res.changed = (res.changed ?? Array.Empty<string>()).Concat(new[] { "Kept the layer off the pieces marked hands off" }).ToArray();
        }

        static AgentResult ReadHandsOff(AgentArgs a)
        {
            var w0 = Window();
            var root = TexturesRoot(w0);
            if (root == null) return NoAvatar(a.action);
            var notes = FindNotes(root);
            var marks = notes == null ? new List<AvistryHelperNotes.HandsOff>() : notes.handsOff.Where(m => m != null).ToList();
            var w = Window();
            string tex = WindowTextureKey(w);
            var uv = w?.AutoMeshUV;
            HashSet<string> layers = w?.AutoRecipe == null ? null : new HashSet<string>(w.AutoRecipe.layers.Where(l => l != null).Select(l => l.id));
            HashSet<string> switches = null;
            var desc = Vrc.DescriptorOn(root);
            if (desc != null)
            {
                var g = FeatureScanner.Get(desc);
                if (g != null && !g.failed) switches = new HashSet<string>(g.features.Select(f => f.id));
            }
            List<object> Rows(string kind, Func<AvistryHelperNotes.HandsOff, bool?> exists) =>
                marks.Where(m => m.kind == kind).Take(MaxHandsOffRows).Select(m => (object)D(
                    ("id", m.id), ("label", Scrub(m.label ?? "")), ("still_exists", exists(m)),
                    ("texture_open", kind == HandsOffPiece ? (bool?)(tex != null && (m.texture ?? "") == tex) : null))).ToList();
            var data = D(
                ("avatar", root.name),
                ("count", marks.Count),
                ("pieces", Rows(HandsOffPiece, m => tex == null || (m.texture ?? "") != tex || uv == null ? (bool?)null : int.TryParse(m.id, out int i) && i >= 0 && i < uv.islandCount)),
                ("layers", Rows(HandsOffLayer, m => layers == null ? (bool?)null : layers.Contains(m.id))),
                ("switches", Rows(HandsOffSwitch, m => switches == null ? (bool?)null : switches.Contains(m.id))),
                ("truncated", marks.GroupBy(m => m.kind).Any(g => g.Count() > MaxHandsOffRows)),
                ("note", "Hands off marks are set by the person. You cannot change them. still_exists is null when it cannot be told right now (for example the texture or window is not open)."));
            return AgentResult.Ok(a.action, data);
        }
    }
}

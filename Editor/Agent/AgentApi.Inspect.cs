using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Seeing and checking textures: regions, colour balance, masks, decals, shared textures, mask shaping and placing images.
    internal static partial class AgentApi
    {
        const int InspectGrid = 128;
        const int MaxGroupParts = 20;
        const int MaxEchoWords = 12;
        const int MaxSharedListed = 30;

        static readonly HashSet<string> s_stopWords = new HashSet<string>
        {
            "the", "a", "an", "of", "on", "in", "at", "to", "for", "with", "and", "or", "all", "my", "her", "his", "their", "its", "part", "parts",
            "piece", "pieces", "area", "areas", "region", "side", "please", "only", "just", "that", "this", "these", "those", "from", "by", "is", "are", "it",
        };

        static string PartNameOf(MeshUV uv, int part) => part >= 0 && part < uv.parts.Count && uv.parts[part].renderer != null ? uv.parts[part].renderer.name : null;

        static bool ResolveRegion(AvatarTextureWindow w, AgentArgs a, out List<int> ids, out string how, out AgentResult fail) =>
            ResolveRegionEcho(w, a, out ids, out how, out fail, out _);

        // One place that turns "which pieces" into ids, in this order: ids, part, bone, a UV box, then words.
        static bool ResolveRegionEcho(AvatarTextureWindow w, AgentArgs a, out List<int> ids, out string how, out AgentResult fail, out List<object> echo)
        {
            ids = null; how = null; fail = null; echo = null;
            var uv = w.AutoMeshUV;
            if (uv == null) { fail = NoTarget(a.action); return false; }

            if (a.ids != null)
            {
                if (!TryIds(w, a.ids, a.action, out ids, out fail)) return false;
                if (ids.Count == 0) { fail = Invalid(a.action, "ids is empty.", "Use avistry_read pieces for the ids."); return false; }
                how = "ids";
                return true;
            }

            if (!string.IsNullOrWhiteSpace(a.part))
            {
                var info = uv.PieceStats(null, 0);
                var hit = new HashSet<int>();
                for (int p = 0; p < uv.parts.Count; p++)
                    if (string.Equals(PartNameOf(uv, p), a.part.Trim(), StringComparison.OrdinalIgnoreCase)) hit.Add(p);
                if (hit.Count == 0)
                {
                    fail = Fail(a.action, AgentResult.Codes.NotFound, $"No part called “{Clip(a.part)}” uses this texture.", "Use avistry_read parts for the names.");
                    fail.nearest = Nearest(a.part, Enumerable.Range(0, uv.parts.Count).Select(p => PartNameOf(uv, p)).Distinct());
                    return false;
                }
                ids = info.Where(p => p.part >= 0 && hit.Contains(p.part)).Select(p => p.id).ToList();
                if (ids.Count == 0) { fail = Fail(a.action, AgentResult.Codes.NotFound, "That part has no pieces on this texture."); return false; }
                how = "part " + Clip(a.part.Trim());
                return true;
            }

            if (!string.IsNullOrWhiteSpace(a.bone))
            {
                var skin = uv.SkinBones();
                var bone = skin.FirstOrDefault(b => string.Equals(b.name, a.bone.Trim(), StringComparison.OrdinalIgnoreCase));
                if (bone == null)
                {
                    fail = Fail(a.action, AgentResult.Codes.NotFound, "No bone has that name.", skin.Count == 0 ? "This part has no skeleton." : "Use the nearest names.");
                    fail.nearest = Nearest(a.bone, skin.Select(b => b.name));
                    return false;
                }
                ids = w.PiecesOnBone(bone, true, 0.5f);
                if (ids.Count == 0) { fail = Fail(a.action, AgentResult.Codes.NotFound, "No piece sits mostly on that bone.", "Try its parent bone."); return false; }
                how = "bone " + Clip(bone.name);
                return true;
            }

            if (a.gradientFrom.HasValue || a.gradientTo.HasValue)
            {
                if (!a.gradientFrom.HasValue || !a.gradientTo.HasValue) { fail = Invalid(a.action, "A box needs both from_uv and to_uv, each [u, v]."); return false; }
                var p0 = a.gradientFrom.Value; var p1 = a.gradientTo.Value;
                if (!UvOk(p0) || !UvOk(p1)) { fail = Invalid(a.action, "from_uv and to_uv must have u and v between 0 and 1."); return false; }
                var box = Rect.MinMaxRect(Mathf.Min(p0.x, p1.x), Mathf.Min(p0.y, p1.y), Mathf.Max(p0.x, p1.x), Mathf.Max(p0.y, p1.y));
                ids = new List<int>();
                // A piece counts when at least half of its own bounding box lies inside the box.
                foreach (var p in uv.PieceStats(null, 0))
                {
                    if (p.part < 0 || p.bounds.width <= 0f || p.bounds.height <= 0f) continue;
                    float ox = Mathf.Min(box.xMax, p.bounds.xMax) - Mathf.Max(box.xMin, p.bounds.xMin);
                    float oy = Mathf.Min(box.yMax, p.bounds.yMax) - Mathf.Max(box.yMin, p.bounds.yMin);
                    if (ox > 0f && oy > 0f && ox * oy >= 0.5f * p.bounds.width * p.bounds.height) ids.Add(p.id);
                }
                if (ids.Count == 0) { fail = Fail(a.action, AgentResult.Codes.NotFound, "No piece lies mostly inside that box."); return false; }
                how = "box";
                return true;
            }

            string text = !string.IsNullOrWhiteSpace(a.text) ? a.text : a.query;
            if (!string.IsNullOrWhiteSpace(text)) return ResolveWords(w, a, text, out ids, out how, out fail, out echo);

            fail = Invalid(a.action, "Say which pieces: ids, part, bone, from_uv with to_uv, or text.", "Use avistry_read pieces to see ids, parts and bones.");
            return false;
        }

        static List<string> WordsOf(string name) =>
            Regex.Split(Regex.Replace(name ?? "", "([a-z0-9])([A-Z])", "$1 $2").ToLowerInvariant(), "[^a-z0-9]+").Where(s => s.Length > 0).ToList();

        // Words to pieces: the person's own names first, then part, bone and material names; left/right and upper/lower narrow it down.
        static bool ResolveWords(AvatarTextureWindow w, AgentArgs a, string text, out List<int> ids, out string how, out AgentResult fail, out List<object> echo)
        {
            ids = null; how = null; fail = null;
            echo = new List<object>();
            var uv = w.AutoMeshUV;
            var info = uv.PieceStats(null, 0);
            var bones = uv.IslandMainBones();
            var heights = uv.IslandHeights();
            int n = uv.islandCount;
            var partName = new string[n];
            var matName = new string[n];
            for (int i = 0; i < n; i++)
            {
                if (info[i].part < 0) continue;
                partName[i] = PartNameOf(uv, info[i].part);
                var part = uv.parts[info[i].part];
                var mats = part.renderer != null ? part.renderer.sharedMaterials : null;
                if (mats != null && part.materialSlot >= 0 && part.materialSlot < mats.Length && mats[part.materialSlot] != null) matName[i] = mats[part.materialSlot].name;
            }
            var valid = Enumerable.Range(0, n).Where(i => info[i].part >= 0).ToList();
            var cand = new HashSet<int>();

            var aliasTargets = new List<string>();
            var aliases = AliasesIn(text);
            var slot = w.AutoCurrentSlot;
            if (aliases != null)
                foreach (var (kind, target, texture) in aliases)
                {
                    if (string.IsNullOrEmpty(target)) continue;
                    if (!string.IsNullOrEmpty(texture) && slot != null && slot.texture != null &&
                        !string.Equals(texture, slot.texture.name, StringComparison.OrdinalIgnoreCase) && !string.Equals(texture, slot.assetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    List<int> hit;
                    if (kind == "part") hit = valid.Where(i => string.Equals(partName[i], target, StringComparison.OrdinalIgnoreCase)).ToList();
                    else if (kind == "bone") hit = valid.Where(i => string.Equals(bones[i], target, StringComparison.OrdinalIgnoreCase)).ToList();
                    else hit = Regex.Matches(target, "\\d+").Cast<Match>().Select(m => int.TryParse(m.Value, out int v) ? v : -1).Where(v => v >= 0 && v < n && info[v].part >= 0).ToList();
                    if (hit.Count == 0) continue;
                    foreach (int i in hit) cand.Add(i);
                    aliasTargets.Add(target.ToLowerInvariant());
                    if (echo.Count < MaxEchoWords) echo.Add(D(("word", "your own name"), ("matched", new List<object> { Clip(kind + " " + target) }), ("pieces", hit.Count)));
                }

            string side = null, height = null;
            var unmatched = new List<string>();
            var tokens = Regex.Split(text.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 0).Distinct().Take(24).ToList();
            foreach (var t in tokens)
            {
                if (t == "left" || t == "l") { side = "left"; AddEcho(echo, t, "side left"); continue; }
                if (t == "right" || t == "r") { side = "right"; AddEcho(echo, t, "side right"); continue; }
                if (t == "centre" || t == "center" || t == "middle") { side = "centre"; AddEcho(echo, t, "side centre"); continue; }
                if (t == "upper" || t == "top" || t == "high" || t == "higher") { height = "up"; AddEcho(echo, t, "upper half by height"); continue; }
                if (t == "lower" || t == "bottom" || t == "low") { height = "down"; AddEcho(echo, t, "lower half by height"); continue; }
                if (t.Length < 3 || s_stopWords.Contains(t) || aliasTargets.Any(x => x.Contains(t))) continue;

                var found = new List<object>();
                int count = 0;
                var seen = new HashSet<int>();
                void Take(IEnumerable<int> pieces, string label)
                {
                    var list = pieces.ToList();
                    if (list.Count == 0) return;
                    if (found.Count < 3) found.Add(Clip(label));
                    foreach (int i in list) if (seen.Add(i)) { cand.Add(i); count++; }
                }
                foreach (var name in valid.Select(i => partName[i]).Where(x => x != null).Distinct())
                    if (name.ToLowerInvariant().Contains(t)) Take(valid.Where(i => partName[i] == name), "part " + name);
                foreach (var name in valid.Select(i => bones[i]).Where(x => x != null).Distinct())
                    if (name.ToLowerInvariant().Contains(t)) Take(valid.Where(i => bones[i] == name), "bone " + name);
                foreach (var name in valid.Select(i => matName[i]).Where(x => x != null).Distinct())
                    if (name.ToLowerInvariant().Contains(t)) Take(valid.Where(i => matName[i] == name), "material " + name);
                if (found.Count == 0) { unmatched.Add(t); continue; }
                if (echo.Count < MaxEchoWords) echo.Add(D(("word", t), ("matched", found), ("pieces", count)));
            }

            bool modifiers = side != null || height != null;
            if (cand.Count == 0 && modifiers) foreach (int i in valid) cand.Add(i);
            if (cand.Count == 0)
            {
                var pool = valid.Select(i => partName[i]).Concat(valid.Select(i => bones[i])).Concat(valid.Select(i => matName[i])).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
                string first = unmatched.Count > 0 ? unmatched[0] : text.Trim();
                fail = Fail(a.action, AgentResult.Codes.NotFound, "No part, bone or material name matches those words.", "Use avistry_read pieces for the part and bone names, or give ids.");
                fail.nearest = Nearest(first, pool);
                if (fail.nearest != null)
                {
                    fail.tryCall = D(("action", a.action), ("text", fail.nearest[0]));
                    if (!string.IsNullOrEmpty(a.how)) fail.tryCall["how"] = a.how;
                }
                return false;
            }

            if (side != null)
            {
                int before = cand.Count;
                cand.RemoveWhere(i => SideOfBone(bones[i]) != side);
                if (cand.Count == 0)
                {
                    fail = Fail(a.action, AgentResult.Codes.NotFound, $"None of the {before} pieces is on the {side} side.",
                        bones.All(b => b == null) ? "This part has no skeleton, so left and right are not known." : "Try without the side word, or use ids.");
                    return false;
                }
            }
            if (height != null)
            {
                if (heights == null) AddEcho(echo, height == "up" ? "upper" : "lower", "ignored: heights are not known (no pose)");
                else
                {
                    float lo = cand.Min(i => heights[i]), hi = cand.Max(i => heights[i]);
                    if (hi - lo < 0.02f) AddEcho(echo, height == "up" ? "upper" : "lower", "ignored: all matches are at the same height");
                    else
                    {
                        float mid = (lo + hi) * 0.5f;
                        cand.RemoveWhere(i => height == "up" ? heights[i] < mid : heights[i] > mid);
                    }
                }
            }

            ids = cand.OrderBy(i => i).ToList();
            if (unmatched.Count > 0 && echo.Count < MaxEchoWords) echo.Add(D(("word", string.Join(" ", unmatched.Take(6))), ("matched", new List<object>()), ("pieces", 0)));
            how = Clip("words: " + string.Join("; ", echo.Select(e => (e as Dictionary<string, object>)?["word"] + " = " + string.Join("/", ((List<object>)((Dictionary<string, object>)e)["matched"]).Select(x => x.ToString())))));
            return true;
        }

        static void AddEcho(List<object> echo, string word, string meaning)
        {
            if (echo.Count < MaxEchoWords) echo.Add(D(("word", word), ("matched", new List<object> { meaning }), ("pieces", null)));
        }

        // The selection report, for any set of pieces; nothing is selected or changed.
        static AgentResult ReadRegion(AgentArgs a)
        {
            var w = Window();
            if (w == null) return NoWindow(a.action);
            if (w.AutoMeshUV == null) return NoTarget(a.action);
            if (!ResolveRegionEcho(w, a, out var ids, out string how, out var fail, out var echo)) return fail;
            var res = RegionReport(w, a.action, ids);
            if (res.ok && res.data is Dictionary<string, object> d)
            {
                d["region"] = how;
                if (echo != null) d["words"] = echo;
                d["selection_unchanged"] = true;
            }
            return res;
        }

        static float LumaOf(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        // "dark blue", "light grey": a hue word from the mean colour and a light or dark prefix.
        static string ColourFamily(Color c, out string baseName)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            float luma = LumaOf(c);
            if (v < 0.2f) { baseName = "black"; return baseName; }
            if (s < 0.12f)
            {
                if (luma > 0.85f) { baseName = "white"; return baseName; }
                baseName = "grey";
                return luma > 0.65f ? "light grey" : luma < 0.35f ? "dark grey" : "grey";
            }
            float deg = h * 360f;
            if (deg < 15f || deg >= 345f) baseName = s < 0.5f && v > 0.7f ? "pink" : "red";
            else if (deg < 45f) baseName = v < 0.6f ? "brown" : "orange";
            else if (deg < 70f) baseName = "yellow";
            else if (deg < 160f) baseName = "green";
            else if (deg < 200f) baseName = "cyan";
            else if (deg < 255f) baseName = "blue";
            else if (deg < 290f) baseName = "purple";
            else baseName = s < 0.5f ? "pink" : "magenta";
            if (baseName == "brown") return baseName;
            return luma > 0.72f && s < 0.6f ? "light " + baseName : luma < 0.28f ? "dark " + baseName : baseName;
        }

        static AgentResult ReadColourBalance(AgentArgs a)
        {
            var w = Window();
            if (w == null) return NoWindow(a.action);
            var uv = w.AutoMeshUV;
            if (uv == null) return NoTarget(a.action);
            if (!SmallPixels(w, out var px, out int pw, out int ph, out bool composed)) return NoTarget(a.action);
            var info = uv.PieceStats(null, 0);
            var raster = uv.RasterIslandIds(pw, ph, 0);
            var sum = new Dictionary<string, double[]>();
            int total = 0;
            for (int i = 0; i < px.Length && i < raster.Length; i++)
            {
                int id = raster[i] - 1;
                if (id < 0 || id >= info.Length || px[i].a < 25) continue;
                string name = PartNameOf(uv, info[id].part);
                if (name == null) continue;
                if (!sum.TryGetValue(name, out var s)) sum[name] = s = new double[4];
                s[0] += px[i].r; s[1] += px[i].g; s[2] += px[i].b; s[3]++;
                total++;
            }
            if (total == 0) return Fail(a.action, AgentResult.Codes.NotFound, "No piece has any visible pixels on this texture.");

            var rows = sum.Where(kv => kv.Value[3] >= 8).Select(kv =>
            {
                var s = kv.Value;
                var mean = new Color((float)(s[0] / s[3] / 255), (float)(s[1] / s[3] / 255), (float)(s[2] / s[3] / 255));
                string family = ColourFamily(mean, out string baseName);
                return (name: kv.Key, mean, family, baseName, share: (float)(s[3] / total), luma: LumaOf(mean));
            }).OrderByDescending(r => r.share).ToList();

            var parts = rows.Take(60).Select(r => (object)D(("part", r.name), ("colour", Hex(r.mean)), ("family", r.family), ("share", R3(r.share)))).ToList();
            var groups = rows.GroupBy(r => r.family).OrderByDescending(g => g.Sum(r => r.share)).Take(12).Select(g => (object)D(
                ("family", g.Key), ("share", R3(g.Sum(r => r.share))), ("parts", g.Take(MaxGroupParts).Select(r => (object)r.name).ToList()), ("truncated", g.Count() > MaxGroupParts))).ToList();

            var outliers = new List<object>();
            string dominant = null;
            if (rows.Count >= 3)
            {
                var byBase = rows.GroupBy(r => r.baseName).OrderByDescending(g => g.Count()).First();
                bool majority = byBase.Count() * 2 > rows.Count;
                if (majority) dominant = byBase.Key;
                var lumas = rows.Select(r => r.luma).OrderBy(x => x).ToList();
                float median = lumas[lumas.Count / 2];
                foreach (var r in rows)
                {
                    if (outliers.Count >= 20) break;
                    string reason = null;
                    if (majority && r.baseName != byBase.Key && rows.Count(x => x.baseName == r.baseName) == 1 && rows.Count >= 4)
                        reason = $"the only {r.baseName} part; {byBase.Count()} of {rows.Count} parts are {byBase.Key}";
                    else if (Mathf.Abs(r.luma - median) > 0.35f)
                        reason = $"much {(r.luma > median ? "lighter" : "darker")} than most parts (brightness {R3(r.luma)} against a middle of {R3(median)})";
                    if (reason != null) outliers.Add(D(("part", r.name), ("family", r.family), ("colour", Hex(r.mean)), ("reason", reason)));
                }
            }
            return AgentResult.Ok(a.action, D(
                ("source", composed ? "the current result" : "the original texture"), ("part_count", rows.Count), ("parts", parts),
                ("groups", groups), ("dominant_family", dominant), ("outliers", outliers),
                ("note", "Each colour is the average over the part's visible pixels, so bigger pieces count for more.")));
        }

        static AgentResult ReadMask(AgentArgs a)
        {
            var w = Window();
            if (w == null) return NoWindow(a.action);
            if (!FindLayer(w, a.layerId, out var layer, out _)) return LayerNotFound(a.action, a.layerId);
            var uv = w.AutoMeshUV;
            string mode = (int)layer.maskMode >= 0 && (int)layer.maskMode < MaskWords.Length ? MaskWords[(int)layer.maskMode] : "other";
            var d = D(("layer_id", layer.id), ("mask_mode", mode), ("inverted", layer.invertMask && layer.maskMode != MaskMode.WholeTexture));
            var note = new List<object>();
            float share;
            List<object> map;
            if (layer.maskMode == MaskMode.WholeTexture || uv == null)
            {
                share = 1f;
                map = Enumerable.Range(0, MapCells).Select(_ => (object)new string('#', MapCells)).ToList();
                if (uv == null && layer.maskMode != MaskMode.WholeTexture) note.Add("No part is picked, so the pieces are not known; the map is not drawn.");
            }
            else if (layer.maskMode == MaskMode.SelectedFaces)
            {
                byte[] bytes = null;
                if (layer.faceLayout == uv.FaceLayout && layer.faces != null) bytes = uv.RasterFaceMask(InspectGrid, InspectGrid, new HashSet<int>(layer.faces));
                else note.Add("The face selection was made on another mesh layout, so it covers nothing here.");
                bool inv = layer.invertMask;
                map = CoverageMap(uv, (pixel, id) => bytes != null ? (bytes[pixel] != 0) != inv : inv, out share);
                d["face_count"] = layer.faces?.Count ?? 0;
            }
            else
            {
                var set = new HashSet<int>(layer.islands ?? new List<int>());
                bool inv = layer.invertMask;
                map = CoverageMap(uv, (pixel, id) => set.Contains(id) != inv, out share);
                d["piece_count"] = set.Count;
                d["ids"] = set.OrderBy(i => i).Take(SelectionIdCap).Cast<object>().ToList();
                d["truncated"] = set.Count > SelectionIdCap;
            }
            d["coverage"] = R3(share);
            d["map"] = map;
            d["map_note"] = "32 rows of 32 cells over the whole texture. Row 0 is the top (v = 1), the last row the bottom (v = 0); column 0 is the left (u = 0). '#' means the layer reaches that cell.";
            d["paint_mask"] = D(("present", layer.hasPaintMask), ("strokes", layer.maskStrokes?.Count ?? 0), ("included_in_map", false));
            if (layer.hasPaintMask) note.Add("A painted mask also trims this layer; it is not drawn in the map.");
            if (note.Count > 0) d["notes"] = note;
            return AgentResult.Ok(a.action, d);
        }

        // image rectangle in UV space as the layer shader sees it: (u - position) rotated, divided by size, centred.
        static bool InsideImage(ImageLayer l, float u, float v)
        {
            float dx = u - l.position.x, dy = v - l.position.y;
            float rad = l.rotation * Mathf.Deg2Rad;
            float cs = Mathf.Cos(rad), sn = Mathf.Sin(rad);
            float rx = dx * cs - dy * sn, ry = dx * sn + dy * cs;
            float sx = Mathf.Max(Mathf.Abs(l.size.x), 1e-5f), sy = Mathf.Max(Mathf.Abs(l.size.y), 1e-5f);
            return Mathf.Abs(rx) <= sx * 0.5f && Mathf.Abs(ry) <= sy * 0.5f;
        }

        static AgentResult ReadDecalCheck(AgentArgs a)
        {
            var w = Window();
            if (w == null) return NoWindow(a.action);
            var recipe = w.AutoRecipe;
            if (recipe == null) return NoTarget(a.action);
            List<ImageLayer> images;
            if (!string.IsNullOrEmpty(a.layerId))
            {
                if (!FindLayer(w, a.layerId, out var one, out _)) return LayerNotFound(a.action, a.layerId);
                if (!(one is ImageLayer img)) return Invalid(a.action, "That layer is not an image layer.", "Use avistry_read layers; image layers have kind image.");
                images = new List<ImageLayer> { img };
            }
            else images = recipe.layers.OfType<ImageLayer>().ToList();
            var uv = w.AutoMeshUV;
            var slot = w.AutoCurrentSlot;
            float texW = slot?.texture != null ? slot.texture.width : 1f, texH = slot?.texture != null ? slot.texture.height : 1f;
            var info = uv?.PieceStats(null, 0);
            var raster = uv?.RasterIslandIds(InspectGrid, InspectGrid, 0);

            var list = new List<object>();
            foreach (var l in images.Take(20))
            {
                var flags = new List<object>();
                var d = D(("layer_id", l.id), ("name", l.name), ("enabled", l.enabled),
                    ("position", Pair(l.position.x, l.position.y)), ("size_uv", Pair(l.size.x, l.size.y)), ("rotation", l.rotation));
                if (l.image == null) flags.Add("The picture file is missing.");
                else
                {
                    float imageAspect = (float)l.image.width / Mathf.Max(1, l.image.height);
                    float placed = Mathf.Abs(l.size.x) * texW / Mathf.Max(Mathf.Abs(l.size.y) * texH, 1e-5f);
                    float ratio = placed / imageAspect;
                    d["stretch"] = D(("image_aspect", R3(imageAspect)), ("placed_aspect", R3(placed)), ("ratio", R3(ratio)));
                    if (ratio > 1.1f || ratio < 0.9f)
                        flags.Add($"The picture is stretched: placed {(ratio > 1 ? "wider" : "taller")} than its own shape by {R3(ratio > 1 ? ratio : 1f / ratio)} times.");
                }
                float hx = (Mathf.Abs(l.size.x * Mathf.Cos(l.rotation * Mathf.Deg2Rad)) + Mathf.Abs(l.size.y * Mathf.Sin(l.rotation * Mathf.Deg2Rad))) * 0.5f;
                float hy = (Mathf.Abs(l.size.x * Mathf.Sin(l.rotation * Mathf.Deg2Rad)) + Mathf.Abs(l.size.y * Mathf.Cos(l.rotation * Mathf.Deg2Rad))) * 0.5f;
                if (!l.tiled && (l.position.x - hx < -0.001f || l.position.x + hx > 1.001f || l.position.y - hy < -0.001f || l.position.y + hy > 1.001f))
                    flags.Add("Part of the picture lies past the texture edge.");
                if (l.copy != ImageCopy.None) flags.Add("It is also copied onto the other half of the texture (" + l.copy + ").");

                if (l.tiled) flags.Add("It is tiled across the whole texture, so piece checks are skipped.");
                else if (info != null && raster != null)
                {
                    var hits = new Dictionary<int, int>();
                    int inside = 0, withPiece = 0, hidden = 0;
                    bool maskIslands = l.maskMode == MaskMode.SelectedIslands;
                    var maskSet = maskIslands ? new HashSet<int>(l.islands ?? new List<int>()) : null;
                    for (int y = 0; y < InspectGrid; y++)
                        for (int x = 0; x < InspectGrid; x++)
                        {
                            if (!InsideImage(l, (x + 0.5f) / InspectGrid, (y + 0.5f) / InspectGrid)) continue;
                            inside++;
                            int id = raster[y * InspectGrid + x] - 1;
                            if (id < 0) continue;
                            withPiece++;
                            hits[id] = hits.TryGetValue(id, out int c) ? c + 1 : 1;
                            if (maskIslands && maskSet.Contains(id) == l.invertMask) hidden++;
                        }
                    if (inside == 0) flags.Add("The picture covers less than a pixel of the preview grid, or none of the texture.");
                    else
                    {
                        var top = hits.OrderByDescending(kv => kv.Value).Take(6).Select(kv => (object)D(
                            ("id", kv.Key), ("part", PartNameOf(uv, info[kv.Key].part)), ("share", R3((float)kv.Value / inside)))).ToList();
                        d["pieces"] = top;
                        d["piece_count"] = hits.Count;
                        if (hits.Count == 0) flags.Add("It covers no piece of this part, so nothing shows on the avatar.");
                        else
                        {
                            int mainId = hits.OrderByDescending(kv => kv.Value).First().Key;
                            float outside = 1f - (float)hits[mainId] / inside;
                            d["main_piece"] = mainId;
                            d["outside_main_piece"] = R3(outside);
                            if (outside > 0.15f)
                                flags.Add($"It crosses the edge of its main piece: {Mathf.RoundToInt(outside * 100)}% of the picture lies outside piece {mainId}.");
                        }
                        if (maskIslands && withPiece > 0 && hidden > 0.1f * withPiece)
                            flags.Add($"{Mathf.RoundToInt(100f * hidden / withPiece)}% of the picture is hidden by the layer's piece mask.");
                    }
                }
                d["flags"] = flags;
                list.Add(d);
            }
            return AgentResult.Ok(a.action, D(("image_layers", list), ("truncated", images.Count > 20),
                ("note", "Pieces are measured on a 128 by 128 grid. A picture with clear parts is only counted by its placed rectangle.")));
        }

        // Pieces on the avatar and objects in the scene that use the same texture asset as the current target.
        static void ScanShared(AvatarTextureWindow w, Texture2D tex, out List<object> onAvatar, out List<object> elsewhere, out int total)
        {
            onAvatar = new List<object>(); elsewhere = new List<object>(); total = 0;
            var root = w.AutoAvatarRoot();
            var seenMats = new HashSet<Material>();
            string[] Props(Material m)
            {
                if (m == null || m.shader == null) return new string[0];
                return m.GetTexturePropertyNames().Where(n => m.GetTexture(n) == tex).ToArray();
            }
            if (root != null)
                foreach (var r in PartsUnder(root))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        if (mats[i] == null || (r == w.AutoRenderer && i == w.AutoMaterialIndex)) continue;
                        var props = Props(mats[i]);
                        if (props.Length == 0) continue;
                        total++;
                        if (onAvatar.Count < MaxSharedListed)
                            onAvatar.Add(D(("part", r.name), ("material_slot", i), ("material", mats[i].name), ("properties", props.Take(4).Cast<object>().ToList()),
                                ("same_material", mats[i] == w.AutoMaterial)));
                    }
                }
            var scanned = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !IsMeshRenderer(r) || !r.gameObject.scene.IsValid() || (root != null && r.transform.IsChildOf(root))) continue;
                if (++scanned > 5000) break;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !seenMats.Add(m) || Props(m).Length == 0) continue;
                    total++;
                    if (elsewhere.Count < 20) elsewhere.Add(D(("object", r.name), ("material", m.name)));
                }
            }
        }

        // For set_target's answer: how many other places use this texture, and the first few names.
        internal static Dictionary<string, object> SharedWith(AvatarTextureWindow w)
        {
            var slot = w?.AutoCurrentSlot;
            if (slot == null || slot.texture == null) return null;
            ScanShared(w, slot.texture, out var onAvatar, out var elsewhere, out int total);
            var names = onAvatar.Concat(elsewhere).Take(5).Select(o => (object)(((Dictionary<string, object>)o).TryGetValue("part", out var p) ? p : ((Dictionary<string, object>)o)["object"])).ToList();
            return D(("count", total), ("names", names));
        }

        static AgentResult ReadSharedTexture(AgentArgs a)
        {
            var w = Window();
            if (w == null) return NoWindow(a.action);
            var slot = w.AutoCurrentSlot;
            if (slot == null || slot.texture == null) return NoTarget(a.action);
            ScanShared(w, slot.texture, out var onAvatar, out var elsewhere, out int total);
            string asset = slot.assetPath;
            if (asset != null && !asset.StartsWith("Assets/", StringComparison.Ordinal) && !asset.StartsWith("Packages/", StringComparison.Ordinal)) asset = null;
            return AgentResult.Ok(a.action, D(
                ("texture", slot.texture.name), ("asset", asset), ("shared", total > 0), ("count", total),
                ("on_avatar", onAvatar), ("elsewhere_in_scene", elsewhere), ("truncated", total > onAvatar.Count + elsewhere.Count),
                ("note", total > 0 ? "Editing this texture changes all of these too, unless you save a new copy and point only this part at it." : "Only this part uses this texture.")));
        }

        static AgentResult EditLayerMask(AvatarTextureWindow w, AgentArgs a)
        {
            if (!FindLayer(w, a.layerId, out var layer, out _)) return LayerNotFound(a.action, a.layerId);
            var uv = w.AutoMeshUV;
            if (uv == null) return NoTarget(a.action);
            string op = (a.op ?? "").Trim().ToLowerInvariant();
            if (op == "soften")
                return Fail(a.action, AgentResult.Codes.Unsupported, "A layer's piece mask has no softness setting, so soften is not available.", "Use op set, add, subtract or invert.");
            if (op != "set" && op != "add" && op != "subtract" && op != "invert") return Invalid(a.action, "op is one of: set, add, subtract, invert.");
            if (layer is MixedMergeLayer) return Invalid(a.action, "A merged layer has no mask to shape.");
            if (layer.maskMode == MaskMode.SelectedFaces && op != "set")
                return Invalid(a.action, "This layer is limited to faces, so only op set can replace it with pieces.", "Use op set with a region.");

            var info = uv.PieceStats(null, 0);
            var all = info.Where(p => p.part >= 0).Select(p => p.id).ToList();
            List<int> region = null;
            string how = null;
            if (op != "invert")
            {
                if (!ResolveRegion(w, a, out region, out how, out var fail)) return fail;
            }
            else if (a.ids != null || !string.IsNullOrWhiteSpace(a.part) || !string.IsNullOrWhiteSpace(a.bone) || a.gradientFrom.HasValue || !string.IsNullOrWhiteSpace(a.text))
                return Invalid(a.action, "invert takes no region; it flips which pieces the layer reaches.");

            HashSet<int> now;
            if (layer.maskMode == MaskMode.WholeTexture) now = new HashSet<int>(all);
            else if (layer.maskMode == MaskMode.SelectedIslands)
            {
                var stored = new HashSet<int>(layer.islands ?? new List<int>());
                now = layer.invertMask ? new HashSet<int>(all.Where(i => !stored.Contains(i))) : new HashSet<int>(stored.Where(i => i >= 0 && i < info.Length && info[i].part >= 0));
            }
            else now = new HashSet<int>();

            HashSet<int> result;
            switch (op)
            {
                case "set": result = new HashSet<int>(region); break;
                case "add": result = new HashSet<int>(now.Concat(region)); break;
                case "subtract": result = new HashSet<int>(now.Where(i => !region.Contains(i))); break;
                default: result = new HashSet<int>(all.Where(i => !now.Contains(i))); break;
            }
            string layerName = layer.name;
            var ordered = result.OrderBy(i => i).ToList();
            string limitProblem = w.AutoLayerLimitProblem(layer, MaskMode.SelectedIslands, false, ordered, new List<int>(), null);
            if (limitProblem != null) return Invalid(a.action, PlacedGradientRefusal, limitProblem);
            return InScope(w, "Shape layer mask", EditAnswers(null), () =>
            {
                w.AutoCommit("AI: Shape layer mask", () => layer.SetLimit(MaskMode.SelectedIslands, false, ordered, new List<int>(), null), layer);
                var data = D(("layer_id", layer.id), ("op", op), ("region", how), ("piece_count", result.Count), ("was_piece_count", now.Count),
                    ("ids", layer.islands.Take(SelectionIdCap).Cast<object>().ToList()), ("truncated", layer.islands.Count > SelectionIdCap));
                if (result.Count == 0) data["note"] = "The layer now reaches no piece, so it shows nothing.";
                else if (result.Count == all.Count) data["note"] = "The layer now reaches every piece of this part.";
                AgentLive.Touch("layer", layer.id, "Changed the pieces of " + Clip(layerName));
                AgentLive.Show(AvistryContext.Textures, "Layers", null);
                return Done(a.action, data, $"Reshaped the mask of layer “{Clip(layerName)}” ({op})");
            });
        }

        static AgentResult EditPlaceImage(AvatarTextureWindow w, AgentArgs a)
        {
            var uv = w.AutoMeshUV;
            var slot = w.AutoCurrentSlot;
            if (uv == null || slot == null || slot.texture == null || w.AutoRecipe == null) return NoTarget(a.action);
            string path = (a.image ?? "").Trim().Replace('\\', '/');
            if (path.Length == 0) return Invalid(a.action, "Give image: the Assets/ path of a PNG, like Assets/Art/logo.png.");
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("..") || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                return Invalid(a.action, "image must be a PNG inside the project, written like Assets/Art/logo.png.");
            var image = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (image == null || image.width < 1 || image.height < 1)
                return Fail(a.action, AgentResult.Codes.NotFound, "No picture was found at that path.", "Check the path, or ask the person to drag the PNG into the project.");
            if (a.onPiece.HasValue && a.ids != null) return Invalid(a.action, "Give on_piece or ids, not both.");
            if (!a.onPiece.HasValue && a.ids == null) return Invalid(a.action, "Give on_piece (one piece) or ids (several) to say where the picture goes.", "Use avistry_read pieces, or region, to find them.");
            if (!CheckRange(a.rotation, -180f, 180f)) return Invalid(a.action, "rotation is degrees from -180 to 180.");
            if (!CheckRange(a.margin, 0f, 0.4f)) return Invalid(a.action, "margin is a share of the piece, 0 to 0.4.");
            List<int> pieceIds;
            AgentResult failIds;
            if (a.onPiece.HasValue) { if (!TryIds(w, new[] { a.onPiece.Value }, a.action, out pieceIds, out failIds)) return failIds; }
            else if (!TryIds(w, a.ids, a.action, out pieceIds, out failIds)) return failIds;
            if (pieceIds.Count == 0) return Invalid(a.action, "ids is empty.");

            var info = uv.PieceStats(null, 0);
            Rect bounds = default;
            bool first = true;
            foreach (int id in pieceIds)
            {
                if (info[id].part < 0 || info[id].bounds.width <= 0f || info[id].bounds.height <= 0f) continue;
                var b = info[id].bounds;
                bounds = first ? b : Rect.MinMaxRect(Mathf.Min(bounds.xMin, b.xMin), Mathf.Min(bounds.yMin, b.yMin), Mathf.Max(bounds.xMax, b.xMax), Mathf.Max(bounds.yMax, b.yMax));
                first = false;
            }
            if (first) return Invalid(a.action, "Those pieces have no area on this texture.");

            float margin = a.margin ?? 0.05f;
            float availW = bounds.width * (1f - 2f * margin), availH = bounds.height * (1f - 2f * margin);
            float rotation = a.rotation ?? 0f;
            // Keep the picture's own shape in pixels, then shrink it until its turned outline fits inside the piece.
            float aspect = ((float)image.width / slot.texture.width) / ((float)image.height / slot.texture.height);
            float rad = rotation * Mathf.Deg2Rad, c = Mathf.Abs(Mathf.Cos(rad)), s = Mathf.Abs(Mathf.Sin(rad));
            float k = Mathf.Min(availW / (c + s / aspect), availH / (s + c / aspect));
            float sw = Mathf.Clamp(k, 0.01f, 4f), sh = Mathf.Clamp(k / aspect, 0.01f, 4f);
            bool mirror = a.mirror ?? false;
            string name = Clip(string.IsNullOrWhiteSpace(a.name) ? image.name : a.name);
            var layer = new ImageLayer { name = name, image = image, position = bounds.center, size = new Vector2(mirror ? -sw : sw, sh), rotation = rotation };

            return InScope(w, "Place a picture", EditAnswers(null), () =>
            {
                w.AutoInsertLayer(layer);
                w.AutoCommit("AI: Place a picture", () => layer.SetLimit(MaskMode.SelectedIslands, layer.invertMask, new List<int>(pieceIds), new List<int>(), null));
                AgentLive.Touch("layer", layer.id, "Placed " + Clip(image.name));
                AgentLive.Show(AvistryContext.Textures, "Layers");
                var data = D(("layer_id", layer.id), ("image", path),
                    ("placed", D(("position", Pair(layer.position.x, layer.position.y)), ("size_uv", Pair(layer.size.x, layer.size.y)), ("rotation", layer.rotation),
                        ("mirror", mirror), ("margin", margin), ("pieces", pieceIds.Count), ("mask_mode", "selected_pieces"))));
                var res = Done(a.action, data, $"Placed “{Clip(image.name)}” as layer “{name}”");
                res.message = "The picture is your own file and is only referenced; it was not copied or changed. The layer is limited to the piece, so the picture will not spill onto its neighbours.";
                return res;
            });
        }
    }
}

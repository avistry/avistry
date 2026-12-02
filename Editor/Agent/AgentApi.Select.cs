using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const int SelectionIdCap = 512;
        const int LookSize = 128;
        const int MapCells = 32;
        const int MaxLookSnapshots = 8;

        static readonly Dictionary<int, LookSnapshot> s_looks = new Dictionary<int, LookSnapshot>();

        sealed class LookSnapshot
        {
            public Color32[] pixels;
            public int width, height;
            public Color mean;
        }

        static float R3(float v) => Mathf.Round(v * 1000f) / 1000f;

        static bool UvOk(Vector2 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f;

        // Left/right from the bone's own name; a bone with no side word counts as centre.
        internal static string SideOfBone(string bone)
        {
            if (string.IsNullOrEmpty(bone)) return null;
            var spaced = Regex.Replace(bone, "([a-z0-9])([A-Z])", "$1 $2").ToLowerInvariant();
            bool left = false, right = false;
            foreach (var t in Regex.Split(spaced, "[^a-z]+"))
            {
                if (t.Length == 0) continue;
                if (t == "l" || t == "left" || (t.Length > 4 && t.StartsWith("left", StringComparison.Ordinal))) left = true;
                else if (t == "r" || t == "right" || (t.Length > 5 && t.StartsWith("right", StringComparison.Ordinal))) right = true;
            }
            return left == right ? "centre" : left ? "left" : "right";
        }

        static Dictionary<string, object> SelectionEcho(AvatarTextureWindow w)
        {
            var sel = w.AutoSelection;
            var (coverage, bounds) = SelectionExtent(w.AutoMeshUV, sel);
            return D(("selection_count", sel.Count), ("coverage", coverage), ("uv_bounds", bounds));
        }

        static (float coverage, List<object> bounds) SelectionExtent(MeshUV uv, List<int> sel)
        {
            if (uv == null || sel.Count == 0) return (0f, null);
            var info = uv.PieceStats(null, 0);
            float area = 0f, x0 = 1f, y0 = 1f, x1 = 0f, y1 = 0f;
            foreach (int i in sel)
            {
                if (i < 0 || i >= info.Length || info[i].part < 0) continue;
                var b = info[i].bounds;
                area += info[i].area;
                x0 = Mathf.Min(x0, b.xMin); y0 = Mathf.Min(y0, b.yMin);
                x1 = Mathf.Max(x1, b.xMax); y1 = Mathf.Max(y1, b.yMax);
            }
            if (x1 < x0) return (0f, null);
            return (R3(Mathf.Clamp01(area)), new List<object> { R3(x0), R3(y0), R3(x1 - x0), R3(y1 - y0) });
        }

        static AgentResult EditSelectMore(AvatarTextureWindow w, AgentArgs a)
        {
            var uv = w.AutoMeshUV;
            if (uv == null || w.AutoCompositor == null) return NoTarget(a.action);
            string how = (a.how ?? "").ToLowerInvariant();
            string mode = string.IsNullOrEmpty(a.mode) ? "set" : a.mode.ToLowerInvariant();
            if (mode != "set" && mode != "add" && mode != "remove") return Invalid(a.action, "mode is one of: set, add, remove.");
            int op = mode == "set" ? 0 : mode == "add" ? 1 : 2;
            if (!CheckRange(a.tolerance, 0f, 1f)) return Invalid(a.action, "tolerance is 0 to 1.");
            float tolerance = a.tolerance ?? 0.15f;

            Func<List<int>> run = null;
            string text = null;
            List<object> wordsEcho = null;
            switch (how)
            {
                case "wand":
                {
                    if (!a.u.HasValue || !a.v.HasValue || !UvOk(new Vector2(a.u.Value, a.v.Value))) return Invalid(a.action, "wand needs u and v, each 0 to 1.");
                    var at = new Vector2(a.u.Value, a.v.Value);
                    bool contiguous = a.contiguous ?? true;
                    run = () => w.AutoWandUV(at, tolerance, contiguous, op);
                    text = "Used the wand";
                    break;
                }
                case "lasso":
                {
                    if (a.points == null || a.points.Length < 3 || a.points.Length > AgentArgs.MaxLassoPoints)
                        return Invalid(a.action, $"lasso needs 3 to {AgentArgs.MaxLassoPoints} points, each [u, v].");
                    if (a.points.Any(p => !UvOk(p))) return Invalid(a.action, "Every lasso point must have u and v between 0 and 1.");
                    var poly = a.points.ToList();
                    run = () => w.AutoLassoUV(poly, op);
                    text = "Drew a lasso";
                    break;
                }
                case "box":
                {
                    if (!a.gradientFrom.HasValue || !a.gradientTo.HasValue) return Invalid(a.action, "box needs from_uv and to_uv, each [u, v].");
                    var p0 = a.gradientFrom.Value; var p1 = a.gradientTo.Value;
                    if (!UvOk(p0) || !UvOk(p1)) return Invalid(a.action, "from_uv and to_uv must have u and v between 0 and 1.");
                    run = () => w.AutoBoxUV(p0, p1, op);
                    text = "Drew a box";
                    break;
                }
                case "grow":
                case "shrink":
                    if (w.AutoSelection.Count == 0) return Invalid(a.action, "Nothing is selected yet.", "Select some pieces first.");
                    run = () => w.AutoGrow(how == "grow" ? 1 : -1);
                    text = how == "grow" ? "Grew the selection" : "Shrank the selection";
                    break;
                case "mirror":
                    if (w.AutoSelection.Count == 0) return Invalid(a.action, "Nothing is selected yet.", "Select some pieces first.");
                    run = () => { w.AutoAddMirrored(); return w.AutoSelection; };
                    text = "Added the mirrored pieces";
                    break;
                case "bone":
                {
                    if (string.IsNullOrWhiteSpace(a.name)) return Invalid(a.action, "bone needs name, the bone's name.");
                    var skin = uv.SkinBones();
                    var bone = skin.FirstOrDefault(b => string.Equals(b.name, a.name.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (bone == null)
                    {
                        string q = a.name.Trim().ToLowerInvariant();
                        var close = skin.Select(b => b.name).Distinct().Where(n => n.ToLowerInvariant().Contains(q) || q.Contains(n.ToLowerInvariant())).Take(10).ToList();
                        if (close.Count == 0) close = skin.Select(b => b.name).Distinct().Take(10).ToList();
                        return Fail(a.action, AgentResult.Codes.NotFound, "No bone has that name.", close.Count == 0 ? "This part has no skeleton." : "Some bone names: " + string.Join(", ", close) + ".");
                    }
                    var pieces = w.PiecesOnBone(bone, true, 0.5f);
                    if (pieces.Count == 0) return Fail(a.action, AgentResult.Codes.NotFound, "No piece sits mostly on that bone.", "Try its parent bone.");
                    run = () => { w.AutoSelectIslands(pieces, op == 1, op == 2); return w.AutoSelection; };
                    text = "Selected the pieces on " + Clip(bone.name);
                    break;
                }
                case "part":
                {
                    if (!TryIds(w, a.ids, a.action, out var ids, out var fail)) return fail;
                    if (ids.Count == 0) return Invalid(a.action, "Give ids of pieces; every piece of their part is selected.");
                    run = () => { w.SelectPartOf(ids, (SelectOp)op); return w.AutoSelection; };
                    text = "Selected whole parts";
                    break;
                }
                case "colour":
                {
                    if (!TryColour(a.colour, out var want)) return Invalid(a.action, "colour is a colour like #RRGGBB.");
                    var slot = w.AutoCurrentSlot;
                    if (slot == null || slot.texture == null) return NoTarget(a.action);
                    var pixels = Recolour.SampleTexture(slot.texture, PieceSampleSize, Color.white);
                    var info = uv.PieceStats(pixels, PieceSampleSize);
                    var hits = new List<int>();
                    foreach (var p in info)
                    {
                        if (p.part < 0 || p.meanColour.a < 0.5f) continue;
                        var d = new Vector3(p.meanColour.r - want.r, p.meanColour.g - want.g, p.meanColour.b - want.b);
                        if (d.magnitude / 1.7320508f <= tolerance) hits.Add(p.id);
                    }
                    if (hits.Count == 0 && op != 0) return Fail(a.action, AgentResult.Codes.NotFound, "No piece has that colour.", "Raise tolerance, or use avistry_read pieces for the colours.");
                    run = () => { w.AutoSelectIslands(hits, op == 1, op == 2); return w.AutoSelection; };
                    text = "Selected pieces by colour";
                    break;
                }
                case "words":
                {
                    string words = !string.IsNullOrWhiteSpace(a.text) ? a.text : a.query;
                    if (string.IsNullOrWhiteSpace(words)) return Invalid(a.action, "words needs text, for example \"left arm\".");
                    if (!ResolveWords(w, a, words, out var hits, out _, out var failWords, out wordsEcho)) return failWords;
                    run = () => { w.AutoSelectIslands(hits, op == 1, op == 2); return w.AutoSelection; };
                    text = "Selected pieces by words";
                    break;
                }
                default:
                    return Invalid(a.action, "how is one of: wand, lasso, box, grow, shrink, mirror, bone, part, colour, words.");
            }

            return InScope(w, "Select pieces", EditAnswers(null), () =>
            {
                Undo.RecordObject(w, "AI: Select pieces");
                int before = w.AutoSelection.Count;
                run();
                var echo = SelectionEcho(w);
                int n = (int)echo["selection_count"];
                if (n == before && (how == "grow" || how == "shrink" || how == "mirror"))
                    echo["note"] = how == "mirror" ? "Nothing was added; the part may have no mirror map, or the mirrored pieces were already selected." : "The selection did not change.";
                else if (n == 0 && mode != "remove") echo["note"] = "Nothing was selected there.";
                if (wordsEcho != null) echo["matched_words"] = wordsEcho;
                AgentLive.Touch("selection", null, text);
                AgentLive.Show(AvistryContext.Textures, "Select", null);
                return Done(a.action, echo, n == 1 ? "Selected 1 piece" : $"Selected {n} pieces");
            });
        }

        // Pixels of the current result at a small size, or the plain source texture when composing is not possible.
        static bool SmallPixels(AvatarTextureWindow w, out Color32[] px, out int pw, out int ph, out bool composed)
        {
            px = null; pw = ph = 0; composed = false;
            var slot = w.AutoCurrentSlot;
            if (slot == null || slot.texture == null) return false;
            try
            {
                if (w.AutoRecipe != null)
                    using (Learn.Suppress())
                    using (var comp = new Compositor(slot, LookSize))
                    {
                        comp.Compose(w.AutoRecipe.layers, w.AutoMeshUV);
                        var tex = comp.ReadResult(false);
                        px = tex.GetPixels32(); pw = tex.width; ph = tex.height;
                        UnityEngine.Object.DestroyImmediate(tex);
                        composed = true;
                        return true;
                    }
            }
            catch (Exception) { px = null; }
            var src = Recolour.SampleTexture(slot.texture, PieceSampleSize, Color.white);
            if (src == null) return false;
            px = src.Select(c => (Color32)c).ToArray(); pw = ph = PieceSampleSize;
            return true;
        }

        sealed class PixelStats
        {
            public List<object> palette = new List<object>();
            public List<object> brightness = new List<object>();
            public Color mean;
            public int count;
        }

        static float Luma(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) / 255f;

        static PixelStats Analyse(Color32[] px, Func<int, bool> use)
        {
            var stats = new PixelStats();
            var n = new int[4096];
            var sr = new double[4096]; var sg = new double[4096]; var sb = new double[4096];
            var bins = new int[8];
            double mr = 0, mg = 0, mb = 0;
            for (int i = 0; i < px.Length; i++)
            {
                if (!use(i) || px[i].a < 25) continue;
                var c = px[i];
                int key = ((c.r >> 4) << 8) | ((c.g >> 4) << 4) | (c.b >> 4);
                n[key]++; sr[key] += c.r; sg[key] += c.g; sb[key] += c.b;
                bins[Mathf.Min(7, (int)(Luma(c) * 8f))]++;
                mr += c.r; mg += c.g; mb += c.b;
                stats.count++;
            }
            if (stats.count == 0) return stats;
            stats.mean = new Color((float)(mr / stats.count / 255), (float)(mg / stats.count / 255), (float)(mb / stats.count / 255), 1f);
            foreach (int b in bins) stats.brightness.Add(R3((float)b / stats.count));
            Vector3 Centre(int k) => new Vector3((float)(sr[k] / n[k] / 255), (float)(sg[k] / n[k] / 255), (float)(sb[k] / n[k] / 255));
            var order = Enumerable.Range(0, 4096).Where(k => n[k] > 0).OrderByDescending(k => n[k]).ToList();
            var chosen = new List<int>();
            foreach (int k in order)
            {
                if (chosen.Count >= 5) break;
                if (chosen.All(c => (Centre(c) - Centre(k)).magnitude / 1.7320508f > 0.12f)) chosen.Add(k);
            }
            var share = new int[chosen.Count];
            foreach (int k in order)
            {
                int best = 0; float bd = float.MaxValue;
                for (int j = 0; j < chosen.Count; j++)
                {
                    float d = (Centre(chosen[j]) - Centre(k)).sqrMagnitude;
                    if (d < bd) { bd = d; best = j; }
                }
                share[best] += n[k];
            }
            foreach (int j in Enumerable.Range(0, chosen.Count).OrderByDescending(j => share[j]))
            {
                var c = Centre(chosen[j]);
                stats.palette.Add(D(("colour", Hex(new Color(c.x, c.y, c.z))), ("share", R3((float)share[j] / stats.count))));
            }
            return stats;
        }

        static AgentResult ReadSelection(AvatarTextureWindow w, AgentArgs a)
        {
            var uv = w.AutoMeshUV;
            if (uv == null) return NoTarget(a.action);
            return RegionReport(w, a.action, w.AutoSelection);
        }

        // The report for any set of pieces (the selection, or a region); it never touches the selection.
        static AgentResult RegionReport(AvatarTextureWindow w, string action, List<int> pieces)
        {
            var uv = w.AutoMeshUV;
            var sel = pieces.Where(i => i >= 0 && i < uv.islandCount).ToList();
            var (coverage, bounds) = SelectionExtent(uv, sel);
            var info = uv.PieceStats(null, 0);
            var parts = new Dictionary<string, object>();
            foreach (int i in sel)
            {
                var r = info[i].part >= 0 ? uv.parts[info[i].part].renderer : null;
                string name = r != null ? r.name : "unknown";
                parts[name] = parts.TryGetValue(name, out var c) ? (int)c + 1 : 1;
            }
            var boneNames = uv.IslandMainBones();
            var boneList = sel.Where(i => boneNames[i] != null).GroupBy(i => boneNames[i])
                .OrderByDescending(g => g.Count()).Take(5).Select(g => (object)D(("bone", g.Key), ("count", g.Count()))).ToList();

            var d = D(("count", sel.Count), ("ids", sel.Take(SelectionIdCap).Cast<object>().ToList()),
                ("truncated", sel.Count > SelectionIdCap), ("coverage", coverage), ("uv_bounds", bounds),
                ("parts", parts), ("bones", boneList));

            var selected = new bool[uv.islandCount];
            foreach (int i in sel) selected[i] = true;
            if (sel.Count > 0 && SmallPixels(w, out var px, out int pw, out int ph, out bool composed))
            {
                var ids = uv.RasterIslandIds(pw, ph, 0);
                var stats = Analyse(px, i => { int id = ids[i] - 1; return id >= 0 && id < selected.Length && selected[id]; });
                d["palette"] = stats.palette;
                d["brightness"] = stats.brightness;
                d["palette_source"] = composed ? "the current result" : "the original texture";
            }
            else
            {
                d["palette"] = new List<object>();
                d["brightness"] = new List<object>();
            }

            d["map"] = CoverageMap(uv, (pixel, id) => id < selected.Length && selected[id], out _);
            d["map_note"] = "32 rows of 32 cells over the whole texture. Row 0 is the top (v = 1), the last row the bottom (v = 0); column 0 is the left (u = 0). '#' means selected pieces cover that cell.";
            return AgentResult.Ok(action, d);
        }

        // A 32 by 32 text map: '#' where on(pixel, pieceId) holds for the cell's piece pixels. share is the on-pixels over the whole grid.
        static List<object> CoverageMap(MeshUV uv, Func<int, int, bool> on, out float share)
        {
            const int grid = 128;
            var map = new List<object>();
            var raster = uv.RasterIslandIds(grid, grid, 0);
            int cell = grid / MapCells;
            int onTotal = 0;
            for (int row = 0; row < MapCells; row++)
            {
                var line = new StringBuilder(MapCells);
                int cy = MapCells - 1 - row;
                for (int cx = 0; cx < MapCells; cx++)
                {
                    int hit = 0, used = 0;
                    for (int y = cy * cell; y < (cy + 1) * cell; y++)
                        for (int x = cx * cell; x < (cx + 1) * cell; x++)
                        {
                            int id = raster[y * grid + x] - 1;
                            if (id < 0) continue;
                            used++;
                            if (on(y * grid + x, id)) { hit++; onTotal++; }
                        }
                    line.Append(hit > 0 && (hit >= 4 || hit * 2 >= used) ? '#' : '.');
                }
                map.Add(line.ToString());
            }
            share = (float)onTotal / (grid * grid);
            return map;
        }

        static readonly Dictionary<string, string> s_menuItems = new Dictionary<string, string>
        {
            { "merge_down", "mergeDown" }, { "group", "group" }, { "clear_paint", "clearPaint" },
            { "mask_show", "maskShow" }, { "mask_hide", "maskHide" }, { "select_pieces", "selectPieces" }, { "solo", "solo" },
        };

        static AgentResult EditLayerMenu(AvatarTextureWindow w, AgentArgs a)
        {
            if (!FindLayer(w, a.layerId, out var layer, out _)) return LayerNotFound(a.action, a.layerId);
            string item = (a.item ?? "").ToLowerInvariant();
            if (!s_menuItems.TryGetValue(item, out string menuId))
                return Invalid(a.action, "item is one of: " + string.Join(", ", s_menuItems.Keys) + ".");
            if (menuId != "solo")
            {
                var open = w.AutoLayerMenuIds(layer.id);
                if (!open.Contains(menuId))
                {
                    var available = s_menuItems.Where(kv => open.Contains(kv.Value)).Select(kv => kv.Key);
                    return Fail(a.action, AgentResult.Codes.Unsupported, "That menu entry is not available for this layer right now.",
                        "Available here: " + string.Join(", ", available.DefaultIfEmpty("none")) + ".");
                }
            }
            string name = layer.name;
            return InScope(w, "Layer menu", EditAnswers(null), () =>
            {
                string problem = null;
                if (menuId == "solo") w.AutoToggleSolo(layer.id);
                else problem = w.AutoLayerMenu(layer.id, menuId, null);
                if (problem != null) return Fail(a.action, AgentResult.Codes.Unsupported, problem);
                var recipe = w.AutoRecipe;
                var ids = recipe.layers.Where(l => l != null).Select(l => (object)l.id).Take(40).ToList();
                AgentLive.Touch("layer", layer.id, "Used the layer menu on " + Clip(name));
                AgentLive.Show(AvistryContext.Textures, "Layers", null);
                var data = D(("layer_id", layer.id), ("layer_count", recipe.layers.Count), ("layer_ids", ids));
                if (menuId == "solo") data["solo"] = w.AutoSoloActive;
                return Done(a.action, data, "Used “" + item.Replace('_', ' ') + "” on layer “" + Clip(name) + "”");
            });
        }

        const int MaxNamedLooks = 10;

        // Named looks live in memory only, oldest first.
        static readonly List<(string name, NamedLook look)> s_namedLooks = new List<(string, NamedLook)>();

        sealed class NamedLook
        {
            public LookSnapshot snap;
            public int texture;
            public string textureName;
            public List<object> palette;
        }

        // Share of covered pixels that moved by more than a small amount, and where; mean colours are added by the caller.
        static void DiffLook(Dictionary<string, object> d, Color32[] px, int pw, int ph, Func<int, bool> covered, LookSnapshot before)
        {
            int changed = 0, total = 0, x0 = pw, y0 = ph, x1 = -1, y1 = -1;
            for (int i = 0; i < px.Length; i++)
            {
                if (!covered(i)) continue;
                total++;
                var p = px[i]; var q = before.pixels[i];
                float dr = (p.r - q.r) / 255f, dg = (p.g - q.g) / 255f, db = (p.b - q.b) / 255f;
                if (Mathf.Sqrt(dr * dr + dg * dg + db * db) / 1.7320508f <= 0.04f) continue;
                changed++;
                int x = i % pw, y = i / pw;
                x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x); y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            }
            d["changed"] = total == 0 ? 0f : R3((float)changed / total);
            d["changed_uv_bounds"] = x1 < 0 ? null : new List<object> { R3((float)x0 / pw), R3((float)y0 / ph), R3((float)(x1 - x0 + 1) / pw), R3((float)(y1 - y0 + 1) / ph) };
        }

        static AgentResult ReadLook(AvatarTextureWindow w, AgentArgs a)
        {
            var uv = w.AutoMeshUV;
            var slot = w.AutoCurrentSlot;
            if (uv == null || slot == null || slot.texture == null || w.AutoRecipe == null) return NoTarget(a.action);
            int key = slot.texture.GetInstanceID();

            string saveAs = null;
            if (a.snapshot != null)
            {
                saveAs = Clip(a.snapshot.Trim());
                if (saveAs.Length == 0) return Invalid(a.action, "snapshot is the name to save this look under.");
            }
            NamedLook against = null;
            if (a.compare != null)
            {
                string want = a.compare.Trim();
                foreach (var (n, l) in s_namedLooks) if (string.Equals(n, want, StringComparison.OrdinalIgnoreCase)) against = l;
                if (against == null)
                {
                    var f = Fail(a.action, AgentResult.Codes.NotFound, s_namedLooks.Count == 0 ? "No look has been saved under a name yet." : "No saved look has that name.",
                        "Save one first with look and snapshot set to a name.");
                    f.nearest = Nearest(want, s_namedLooks.Select(x => x.name));
                    return f;
                }
                if (against.texture != key)
                    return Invalid(a.action, "That look was taken of another texture (" + Clip(against.textureName ?? "unknown") + ").", "Pick that part again, or save a new look.");
            }

            if (!SmallPixels(w, out var px, out int pw, out int ph, out _)) return NoTarget(a.action);
            var ids = uv.RasterIslandIds(pw, ph, 0);
            Func<int, bool> covered = i => ids[i] > 0;
            var stats = Analyse(px, covered);
            var d = D(("palette", stats.palette), ("brightness", stats.brightness), ("mean_colour", Hex(stats.mean)));

            s_looks.TryGetValue(key, out var before);
            if (before == null || before.width != pw || before.height != ph)
            {
                d["changed"] = null;
                d["note"] = "This is the first look at this texture, so there is nothing to compare with yet.";
            }
            else
            {
                DiffLook(d, px, pw, ph, covered, before);
                d["mean_before"] = Hex(before.mean);
                d["mean_after"] = Hex(stats.mean);
            }
            if (s_looks.Count >= MaxLookSnapshots && !s_looks.ContainsKey(key)) s_looks.Clear();
            var snapshot = new LookSnapshot { pixels = px, width = pw, height = ph, mean = stats.mean };
            s_looks[key] = snapshot;

            if (against != null)
            {
                if (against.snap.width != pw || against.snap.height != ph)
                    d["compare"] = D(("name", a.compare.Trim()), ("changed", null), ("note", "That look was taken at another size, so it can't be compared."));
                else
                {
                    var c = D(("name", a.compare.Trim()));
                    DiffLook(c, px, pw, ph, covered, against.snap);
                    c["mean_before"] = Hex(against.snap.mean);
                    c["mean_after"] = Hex(stats.mean);
                    c["palette_before"] = against.palette;
                    c["palette_after"] = stats.palette;
                    d["compare"] = c;
                }
            }
            if (saveAs != null)
            {
                int at = s_namedLooks.FindIndex(x => string.Equals(x.name, saveAs, StringComparison.OrdinalIgnoreCase));
                string dropped = null;
                if (at >= 0) s_namedLooks.RemoveAt(at);
                else if (s_namedLooks.Count >= MaxNamedLooks) { dropped = s_namedLooks[0].name; s_namedLooks.RemoveAt(0); }
                s_namedLooks.Add((saveAs, new NamedLook { snap = snapshot, texture = key, textureName = slot.texture.name, palette = stats.palette }));
                var saved = D(("name", saveAs), ("names", s_namedLooks.Select(x => (object)x.name).ToList()),
                    ("note", "Kept in memory only; it is gone when Unity restarts or scripts reload."));
                if (dropped != null) saved["dropped_oldest"] = dropped;
                d["snapshot"] = saved;
            }
            return AgentResult.Ok(a.action, d);
        }
    }
}

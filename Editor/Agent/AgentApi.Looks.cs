using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Ready-made looks: built-in recipes and restyles (adjustment layers in one batch), saved macros, and matching one part to another.
    internal static partial class AgentApi
    {
        const int MaxMacros = 50;
        const int MaxMacroJson = 60000;
        const int MaxMacroSummary = 120;
        const string HabitsPath = "Assets/Avistry/avistry_helper_habits.asset";

        sealed class LookLayer
        {
            public string kind, name, blend, colour;
            public float opacity = 1f;
            public Dictionary<string, object> fields;
        }

        sealed class Look
        {
            public string name, does;
            public Func<float, List<LookLayer>> build;
        }

        static float LookNum(float v, float min, float max) => (float)Math.Round(Mathf.Clamp(v, min, max), 3);

        static LookLayer Hsl(string name, float sat, float light) => new LookLayer
        {
            kind = "hsl", name = name,
            fields = new Dictionary<string, object> { { "saturation", LookNum(sat, -1, 1) }, { "lightness", LookNum(light, -1, 1) } },
        };

        static LookLayer Wash(string name, string colour, string blend, float opacity) => new LookLayer
        {
            kind = "solid_colour", name = name, blend = blend, opacity = LookNum(opacity, 0, 1),
            fields = new Dictionary<string, object> { { "colour", colour } },
        };

        // k is 1 at the default amount of 0.5 and doubles at 1.
        static Look[] s_recipeSet, s_styleSet;

        static Look[] Looks => s_recipeSet ??= new[]
        {
            new Look { name = "soft_shadow_tint", does = "A cool blue tint multiplied over the texture, so shadows feel soft and cool.",
                build = k => new List<LookLayer> { Wash("Soft shadow tint", "#7A86C0", "Multiply", 0.30f * k) } },
            new Look { name = "warm_highlight", does = "A warm glow laid over the texture with soft light, so lit areas feel sunny.",
                build = k => new List<LookLayer> { Wash("Warm highlight", "#FFC48A", "SoftLight", 0.60f * k) } },
            new Look { name = "pastel", does = "Lighter and less saturated, like a soft pastel version.",
                build = k => new List<LookLayer> { Hsl("Pastel", -0.35f * k, 0.12f * k) } },
            new Look { name = "darker", does = "Darker overall, keeping the colours.",
                build = k => new List<LookLayer> { Hsl("Darker", 0, -0.22f * k) } },
            new Look { name = "deeper_colour", does = "Richer, more saturated colours with a little more depth.",
                build = k => new List<LookLayer> { Hsl("Deeper colour", 0.35f * k, -0.08f * k) } },
            new Look { name = "muted", does = "Calmer colours with less saturation.",
                build = k => new List<LookLayer> { Hsl("Muted", -0.40f * k, 0) } },
            new Look { name = "vintage", does = "Faded colours, a warm paper tone and softer contrast.",
                build = k => new List<LookLayer>
                {
                    Hsl("Vintage fade", -0.25f * k, 0),
                    Wash("Vintage tone", "#D8B48A", "Multiply", 0.30f * k),
                    new LookLayer { kind = "brightness_contrast", name = "Vintage contrast",
                        fields = new Dictionary<string, object> { { "contrast", LookNum(-0.12f * k, -1, 1) } } },
                } },
            new Look { name = "cool_night", does = "Darker with a deep blue night tint and a faint moonlit glow.",
                build = k => new List<LookLayer>
                {
                    Hsl("Night dim", -0.12f * k, -0.18f * k),
                    Wash("Night tint", "#2F45A0", "Multiply", 0.40f * k),
                    Wash("Moon glow", "#6F8FE0", "SoftLight", 0.30f * k),
                } },
        };

        static Look[] Styles => s_styleSet ??= new[]
        {
            new Look { name = "pastel", does = "Lighter and less saturated.", build = k => new List<LookLayer> { Hsl("Pastel", -0.35f * k, 0.12f * k) } },
            new Look { name = "darker", does = "Darker, keeping the colours.", build = k => new List<LookLayer> { Hsl("Darker", 0, -0.22f * k) } },
            new Look { name = "lighter", does = "Lighter, keeping the colours.", build = k => new List<LookLayer> { Hsl("Lighter", -0.05f * k, 0.20f * k) } },
            new Look { name = "warmer", does = "A warm orange glow with soft light, so the shading stays.",
                build = k => new List<LookLayer> { Wash("Warmer", "#FF9A4D", "SoftLight", 0.35f * k) } },
            new Look { name = "cooler", does = "A cool blue glow with soft light, so the shading stays.",
                build = k => new List<LookLayer> { Wash("Cooler", "#4D8CFF", "SoftLight", 0.35f * k) } },
            new Look { name = "muted", does = "Less saturated, calmer colours.", build = k => new List<LookLayer> { Hsl("Muted", -0.40f * k, 0) } },
            new Look { name = "vivid", does = "More saturated, livelier colours.", build = k => new List<LookLayer> { Hsl("Vivid", 0.40f * k, 0) } },
        };

        static string LookKey(string s) => (s ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

        static AgentResult ReadRecipes(AgentArgs a)
        {
            List<object> Describe(Look[] looks) => looks.Select(l =>
            {
                var layers = l.build(1f);
                return (object)D(("name", l.name), ("does", l.does), ("layers", layers.Select(x => (object)x.kind).ToList()));
            }).ToList();
            return AgentResult.Ok(a.action, D(
                ("recipes", Describe(Looks)),
                ("styles", Describe(Styles)),
                ("how", "avistry_edit recipe with recipe, amount (0 to 1, default 0.5) and ids, parts or the current selection; restyle works the same with style. With none of those the whole texture is used.")));
        }

        // Pieces of the named parts on the current texture, and how many each part has.
        static bool PiecesOfParts(AvatarTextureWindow w, string action, IEnumerable<string> names, out List<int> ids, out List<object> echo, out AgentResult fail)
        {
            ids = new List<int>(); echo = new List<object>(); fail = null;
            var uv = w.AutoMeshUV;
            if (uv == null) { fail = NoTarget(action); return false; }
            var all = new HashSet<int>();
            var wanted = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(AgentArgs.MaxNameList).ToList();
            foreach (var raw in wanted)
            {
                var set = new HashSet<int>();
                string actual = null;
                foreach (var p in uv.parts)
                {
                    if (p.renderer == null || !string.Equals(p.renderer.name, raw, StringComparison.OrdinalIgnoreCase)) continue;
                    actual ??= p.renderer.name;
                    for (int t = p.triStart; t < p.triStart + p.triCount && t < uv.triIsland.Length; t++)
                        if (uv.triIsland[t] >= 0) set.Add(uv.triIsland[t]);
                }
                if (actual == null)
                {
                    fail = Fail(action, AgentResult.Codes.NotFound, $"No part called “{Clip(raw)}” uses this texture.", "Use avistry_read parts for the names.");
                    fail.nearest = Nearest(raw, uv.parts.Where(p => p.renderer != null).Select(p => p.renderer.name));
                    return false;
                }
                echo.Add(D(("part", actual), ("pieces", set.Count)));
                all.UnionWith(set);
            }
            ids = all.OrderBy(i => i).ToList();
            return true;
        }

        // ids, then parts, then (when asked) the current selection. A null list means the whole texture.
        static bool LookTarget(AvatarTextureWindow w, AgentArgs a, bool useSelection, out List<int> ids, out Dictionary<string, object> info, out AgentResult fail)
        {
            ids = null; fail = null;
            info = new Dictionary<string, object>();
            var names = new List<string>();
            if (a.parts != null) names.AddRange(a.parts);
            if (!string.IsNullOrWhiteSpace(a.part)) names.Add(a.part);
            if (a.ids != null)
            {
                if (!TryIds(w, a.ids, a.action, out ids, out fail)) return false;
                info["target"] = "ids";
            }
            else if (names.Count > 0)
            {
                if (!PiecesOfParts(w, a.action, names, out ids, out var echo, out fail)) return false;
                info["target"] = "parts";
                info["parts"] = echo;
            }
            else if (useSelection && w.AutoSelection.Count > 0)
            {
                ids = w.AutoSelection.Where(i => i >= 0).Distinct().ToList();
                info["target"] = "selection";
            }
            else info["target"] = "whole_texture";
            if (ids != null)
            {
                if (ids.Count == 0) { fail = Invalid(a.action, "Those parts have no pieces on this texture."); return false; }
                if (ids.Count > AgentArgs.MaxIds)
                {
                    fail = Fail(a.action, AgentResult.Codes.TooLarge, $"That is {ids.Count} pieces; at most {AgentArgs.MaxIds} fit in one look.", "Name fewer parts, or leave them out for the whole texture.");
                    return false;
                }
                info["pieces"] = ids.Count;
            }
            return true;
        }

        static List<AgentArgs> LookSteps(List<LookLayer> layers, string prefix, List<int> ids)
        {
            var steps = new List<AgentArgs>();
            foreach (var l in layers)
            {
                int add = steps.Count;
                steps.Add(new AgentArgs { action = "add_layer", kind = l.kind, name = prefix + l.name });
                steps.Add(new AgentArgs
                {
                    action = "set_layer", layerId = "$" + add + ".layer_id",
                    blend = l.blend, opacity = l.opacity < 1f ? l.opacity : (float?)null,
                    fields = l.fields, ids = ids?.ToArray(),
                });
            }
            return steps;
        }

        // Runs the steps as one batch and puts the look's own facts next to each step's result.
        static AgentResult RunLook(AgentArgs a, string label, List<AgentArgs> steps, Dictionary<string, object> info)
        {
            var res = EditBatch(new AgentArgs { action = "batch", name = label, steps = steps.ToArray(), dryRun = a.dryRun });
            res.action = a.action;
            if (res.data is Dictionary<string, object> data)
            {
                foreach (var kv in info) data[kv.Key] = kv.Value;
                if (res.ok && !(a.dryRun ?? false) && data.TryGetValue("steps", out var raw) && raw is List<object> list)
                {
                    var ids = new List<object>();
                    foreach (var o in list)
                        if (o is Dictionary<string, object> s && (s["action"] as string) == "add_layer" &&
                            s.TryGetValue("data", out var d) && d is Dictionary<string, object> dd && dd.TryGetValue("layer_id", out var id))
                            ids.Add(id);
                    data["layer_ids"] = ids;
                }
            }
            if (res.ok && !(a.dryRun ?? false)) AgentLive.Show(AvistryContext.Textures, "Layers", null);
            return res;
        }

        static AgentResult EditLook(AvatarTextureWindow w, AgentArgs a, string given, Look[] set, string param, string prefix, string noun)
        {
            if (w == null) return NoWindow(a.action);
            if (w.AutoCompositor == null) return NoTarget(a.action);
            string key = LookKey(given);
            if (key.Length == 0)
                return Invalid(a.action, $"Give {param}: one of {string.Join(", ", set.Select(l => l.name))}.", "Use avistry_read recipes for what each does.");
            var look = set.FirstOrDefault(l => l.name == key);
            if (look == null)
            {
                var f = Fail(a.action, AgentResult.Codes.NotFound, $"No {noun} called “{Clip(given)}”.", "Use avistry_read recipes for the names.");
                f.nearest = Nearest(key, set.Select(l => l.name), 3);
                if (f.nearest != null) f.tryCall = D(("action", a.action), (param, f.nearest[0]));
                return f;
            }
            float amount = a.amount ?? 0.5f;
            if (float.IsNaN(amount) || amount <= 0f || amount > 1f) return Invalid(a.action, "amount is a number above 0 up to 1. The default is 0.5.");
            if (!LookTarget(w, a, true, out var ids, out var info, out var fail)) return fail;
            info[param] = look.name;
            info["amount"] = amount;
            var steps = LookSteps(look.build(amount / 0.5f), prefix, ids);
            return RunLook(a, prefix + look.name, steps, info);
        }

        static AgentResult EditRecipe(AvatarTextureWindow w, AgentArgs a) => EditLook(w, a, a.recipe, Looks, "recipe", "Look: ", "look");

        static AgentResult EditRestyle(AvatarTextureWindow w, AgentArgs a) => EditLook(w, a, a.style, Styles, "style", "Restyle: ", "style");

        static AgentResult EditMatchPart(AvatarTextureWindow w, AgentArgs a)
        {
            if (w.AutoMeshUV == null || w.AutoCompositor == null) return NoTarget(a.action);
            if (string.IsNullOrWhiteSpace(a.like))
                return Invalid(a.action, "Give like: the name of the part whose colours to copy.", "Use avistry_read parts for the names.");
            if (!PiecesOfParts(w, a.action, new[] { a.like }, out var source, out var sourceEcho, out var fail)) return fail;
            List<int> target;
            if (a.ids != null) { if (!TryIds(w, a.ids, a.action, out target, out fail)) return fail; }
            else if (!string.IsNullOrWhiteSpace(a.part)) { if (!PiecesOfParts(w, a.action, new[] { a.part }, out target, out _, out fail)) return fail; }
            else target = w.AutoSelection.Where(i => i >= 0).Distinct().ToList();
            if (target.Count == 0) return Invalid(a.action, "Give part or ids for what to change, or select pieces first.");
            target.RemoveAll(source.Contains);
            if (target.Count == 0) return Invalid(a.action, "The part to change and the part to copy are the same pieces.");
            if (!SmallPixels(w, out var px, out int pw, out int ph, out _)) return NoTarget(a.action);
            var onSource = new HashSet<int>(source);
            var rasterIds = w.AutoMeshUV.RasterIslandIds(pw, ph, 0);
            var stats = Analyse(px, i => { int id = rasterIds[i] - 1; return id >= 0 && onSource.Contains(id); });
            if (stats.count == 0) return Fail(a.action, AgentResult.Codes.NotFound, $"“{Clip(a.like)}” has no visible pixels on this texture to take a colour from.");
            string hex = Hex(stats.mean);

            var recolour = new AgentArgs
            {
                action = a.action, ids = target.ToArray(), colour = hex, matchBrightness = a.matchBrightness ?? true,
                name = string.IsNullOrWhiteSpace(a.name) ? "Match " + Clip(a.like) : a.name,
            };
            var res = EditRecolour(w, recolour, true);
            if (res.ok && res.data is Dictionary<string, object> data)
            {
                data["like"] = ((sourceEcho[0] as Dictionary<string, object>)?["part"]);
                data["source_colour"] = hex;
                data["source_pieces"] = source.Count;
                data["target_pieces"] = target.Count;
                AgentLive.Show(AvistryContext.Textures, "Layers", null);
            }
            return res;
        }

        static AvistryHelperHabits s_habits;

        static AvistryHelperHabits FindHabits()
        {
            if (s_habits != null) return s_habits;
            foreach (var guid in AssetDatabase.FindAssets("t:AvistryHelperHabits"))
            {
                var h = AssetDatabase.LoadAssetAtPath<AvistryHelperHabits>(AssetDatabase.GUIDToAssetPath(guid));
                if (h != null) { s_habits = h; return h; }
            }
            return null;
        }

        static AvistryHelperHabits CreateHabits()
        {
            ToggleWriterOwn.EnsureFolder("Assets/Avistry");
            var h = ScriptableObject.CreateInstance<AvistryHelperHabits>();
            AssetDatabase.CreateAsset(h, AssetDatabase.GenerateUniqueAssetPath(HabitsPath));
            s_habits = h;
            return h;
        }

        static AvistryHelperHabits.Macro FindMacro(AvistryHelperHabits h, string name) =>
            h?.macros.FirstOrDefault(m => m != null && string.Equals(m.name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        // Counts the objects of a JSON array without parsing it, so reading macros needs no MCP for Unity.
        static int CountSteps(string json)
        {
            int depth = 0, n = 0;
            bool inText = false, escaped = false;
            foreach (char c in json ?? "")
            {
                if (inText)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inText = false;
                    continue;
                }
                if (c == '"') inText = true;
                else if (c == '{') { if (depth == 1) n++; depth++; }
                else if (c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            return n;
        }

        static AgentResult CheckMacroSteps(string action, AgentArgs[] steps)
        {
            if (steps == null || steps.Length == 0) return Invalid(action, "Give steps: a list of edit actions, each like {\"action\": \"add_layer\", \"kind\": \"hsl\"}.");
            if (steps.Length > AgentArgs.MaxBatchSteps) return Fail(action, AgentResult.Codes.TooLarge, $"At most {AgentArgs.MaxBatchSteps} steps in one macro.", "Split it into several macros.");
            var edits = ListedNames(Kind.Edit).ToList();
            for (int i = 0; i < steps.Length; i++)
            {
                string s = (steps[i]?.action ?? "").Trim();
                if (s.Length == 0) return Invalid(action, $"Step {i} has no action.");
                if (NotAStep(s)) return Invalid(action, $"Step {i}: {s} can't be part of a macro.");
                if (!edits.Contains(s))
                {
                    var f = Invalid(action, $"Step {i}: “{Clip(s)}” is not an edit action.", "Use avistry_read actions for the edit actions.");
                    f.nearest = Nearest(s, edits);
                    return f;
                }
            }
            return null;
        }

        static AgentResult ReadMacros(AgentArgs a)
        {
            var h = FindHabits();
            var macros = h == null ? new List<AvistryHelperHabits.Macro>() : h.macros.Where(m => m != null && !string.IsNullOrEmpty(m.name)).ToList();
            var list = macros.Take(MaxMacros).Select(m => (object)D(
                ("name", m.name), ("summary", Scrub(m.summary)), ("steps", CountSteps(m.steps)), ("updated", m.updated))).ToList();
            var data = D(("count", macros.Count), ("macros", list), ("truncated", macros.Count > list.Count));
            if (!string.IsNullOrWhiteSpace(a.macro))
            {
                var m = FindMacro(h, a.macro);
                if (m == null)
                {
                    var f = Fail(a.action, AgentResult.Codes.NotFound, $"No macro called “{Clip(a.macro)}”.", "Use avistry_read macros for the names.");
                    f.nearest = Nearest(a.macro, macros.Select(x => x.name), 3);
                    return f;
                }
                data["steps_json"] = m.steps != null && m.steps.Length > 8000 ? m.steps.Substring(0, 8000) : m.steps;
            }
            return AgentResult.Ok(a.action, data);
        }

        static AgentResult EditSaveMacro(AvatarTextureWindow w, AgentArgs a)
        {
            string name = Clip((a.name ?? "").Trim());
            if (name.Length == 0) return Invalid(a.action, "Give name: a short name for the macro, like \"soft blush\".");
            var bad = CheckMacroSteps(a.action, a.steps);
            if (bad != null) return bad;
            if (string.IsNullOrEmpty(a.stepsJson)) return Fail(a.action, AgentResult.Codes.Unsupported, "Saving steps needs MCP for Unity.", "Ask the person to connect the AI helper first.");
            if (a.stepsJson.Length > MaxMacroJson) return Fail(a.action, AgentResult.Codes.TooLarge, "These steps are too long to save.", "Save fewer steps.");
            var habits = FindHabits();
            if (habits == null)
            {
                var root = CurrentRoot();
                if (root == null) return NoAvatar(a.action);
                var needs = NeedsFiles(a.action, root);
                if (needs != null) return needs;
            }
            else if (FindMacro(habits, name) == null && habits.macros.Count(m => m != null) >= MaxMacros)
                return Fail(a.action, AgentResult.Codes.TooLarge, $"There are already {MaxMacros} macros.", "Use forget_macro to remove old ones first.");
            string summary = Scrub(string.IsNullOrWhiteSpace(a.text)
                ? $"{a.steps.Length} steps: " + string.Join(", ", a.steps.Select(s => s.action.Trim()).Distinct())
                : a.text.Trim());
            if (summary.Length > MaxMacroSummary) summary = summary.Substring(0, MaxMacroSummary);
            return InScope(w, "Save a macro", EditAnswers(null), () =>
            {
                var h = habits ?? CreateHabits();
                Undo.RecordObject(h, "AI: Save a macro");
                var macro = FindMacro(h, name);
                bool replaced = macro != null;
                if (!replaced) { macro = new AvistryHelperHabits.Macro(); h.macros.Add(macro); }
                macro.name = name;
                macro.summary = summary;
                macro.steps = a.stepsJson;
                macro.updated = Today();
                EditorUtility.SetDirty(h);
                AssetDatabase.SaveAssetIfDirty(h);
                AgentLive.Touch("note", name, "Saved the macro " + name);
                return Done(a.action, D(("macro", name), ("steps", a.steps.Length), ("replaced", replaced)), (replaced ? "Replaced the macro " : "Saved the macro ") + name);
            });
        }

        static AgentResult EditForgetMacro(AvatarTextureWindow w, AgentArgs a)
        {
            if (string.IsNullOrWhiteSpace(a.macro)) return Invalid(a.action, "Give macro: the name to remove.", "Use avistry_read macros for the names.");
            var h = FindHabits();
            var macro = FindMacro(h, a.macro);
            if (macro == null)
            {
                var f = Fail(a.action, AgentResult.Codes.NotFound, $"No macro called “{Clip(a.macro)}”.", "Use avistry_read macros for the names.");
                f.nearest = Nearest(a.macro, h?.macros.Where(m => m != null).Select(m => m.name), 3);
                if (f.nearest != null) f.tryCall = D(("action", a.action), ("macro", f.nearest[0]));
                return f;
            }
            return InScope(w, "Forget a macro", EditAnswers(null), () =>
            {
                Undo.RecordObject(h, "AI: Forget a macro");
                h.macros.Remove(macro);
                EditorUtility.SetDirty(h);
                AssetDatabase.SaveAssetIfDirty(h);
                AgentLive.Touch("note", macro.name, "Forgot the macro " + macro.name);
                return Done(a.action, D(("macro", macro.name), ("count", h.macros.Count)), "Forgot the macro " + macro.name);
            });
        }

        static AgentResult EditRunMacro(AvatarTextureWindow w, AgentArgs a)
        {
            if (string.IsNullOrWhiteSpace(a.macro)) return Invalid(a.action, "Give macro: the name to run.", "Use avistry_read macros for the names.");
            var h = FindHabits();
            var macro = FindMacro(h, a.macro);
            if (macro == null)
            {
                var f = Fail(a.action, AgentResult.Codes.NotFound, $"No macro called “{Clip(a.macro)}”.", "Use avistry_read macros for the names.");
                f.nearest = Nearest(a.macro, h?.macros.Where(m => m != null).Select(m => m.name), 3);
                if (f.nearest != null) f.tryCall = D(("action", a.action), ("macro", f.nearest[0]));
                return f;
            }
            if (AgentArgs.StepsParser == null) return Fail(a.action, AgentResult.Codes.Unsupported, "Running a macro needs MCP for Unity.", "Ask the person to connect the AI helper first.");
            AgentArgs[] steps;
            try { steps = AgentArgs.StepsParser(macro.steps); }
            catch (Exception ex) { return Invalid(a.action, "This macro's steps could not be read: " + Scrub(ex.Message), "Save it again with save_macro."); }
            var bad = CheckMacroSteps(a.action, steps);
            if (bad != null) return bad;

            var info = new Dictionary<string, object> { { "macro", macro.name } };
            bool wantsTarget = a.ids != null || a.parts != null && a.parts.Length > 0 || !string.IsNullOrWhiteSpace(a.part);
            if (wantsTarget)
            {
                if (w == null) return NoWindow(a.action);
                if (!LookTarget(w, a, false, out var ids, out var target, out var fail)) return fail;
                foreach (var kv in target) info[kv.Key] = kv.Value;
                int filled = 0;
                foreach (var s in steps)
                {
                    string act = s.action.Trim();
                    bool takes = s.ids == null && s.idsFrom == null && string.IsNullOrEmpty(s.part) &&
                        (act == "recolour" || act == "recolour_to" || act == "set_layer" ||
                         act == "select" && (s.mode == "set" || s.mode == "add" || s.mode == "remove"));
                    if (!takes) continue;
                    s.ids = ids.ToArray();
                    filled++;
                }
                info["steps_given_pieces"] = filled;
            }
            var res = EditBatch(new AgentArgs { action = "batch", name = macro.name, steps = steps, dryRun = a.dryRun });
            res.action = a.action;
            if (res.data is Dictionary<string, object> data) foreach (var kv in info) data[kv.Key] = kv.Value;
            if (res.ok && info.TryGetValue("steps_given_pieces", out var n) && (int)n == 0)
                res.warning = "None of this macro's steps take pieces, so the parts were not used.";
            return res;
        }
    }
}

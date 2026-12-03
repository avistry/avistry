using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Fewer round trips: several reads in one call, "unchanged" answers, step references in batches, fix-it errors
    // and the short before/after check on edits.
    internal static partial class AgentApi
    {
        const int MaxReadsAtOnce = 8;

        static AgentResult ReadMany(AgentArgs a)
        {
            const string action = "many";
            var reads = a.reads;
            if (reads == null || reads.Length == 0) return Invalid(action, "Give reads: a list of read actions, for example [\"layers\", \"selection\", \"findings\"].");
            if (reads.Length > MaxReadsAtOnce) return Fail(action, AgentResult.Codes.TooLarge, $"At most {MaxReadsAtOnce} reads at once.");
            var outData = new Dictionary<string, object>();
            foreach (var raw in reads)
            {
                string r = (raw ?? "").Trim();
                if (r.Length == 0 || outData.ContainsKey(r)) continue;
                if (Find(Kind.Read, r)?.Has(Rule.NotInMany) ?? false) { outData[r] = D(("ok", false), ("code", AgentResult.Codes.InvalidParam), ("message", r + " can't be read inside many.")); continue; }
                var sub = new AgentArgs();
                CopyArgs(a, sub);
                sub.action = r;
                sub.since = null;
                var res = Clean(Read(r, sub));
                var d = D(("ok", res.ok));
                if (res.ok) { d["data"] = res.data; if (res.rev != null) d["rev"] = res.rev; }
                else { d["code"] = res.code; d["message"] = res.message; if (res.hint != null) d["hint"] = res.hint; if (res.nearest != null) d["nearest"] = res.nearest; }
                outData[r] = d;
            }
            return AgentResult.Ok(action, outData);
        }

        static void CopyArgs(AgentArgs from, AgentArgs to)
        {
            foreach (var f in typeof(AgentArgs).GetFields(BindingFlags.Instance | BindingFlags.Public)) f.SetValue(to, f.GetValue(from));
        }

        // A short fingerprint of a read's answer, so asking again with since = rev can say "unchanged" in a few bytes.
        static string Rev(object data)
        {
            var sb = new StringBuilder();
            Fingerprint(data, sb, 0);
            ulong h = 1469598103934665603UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16").Substring(0, 12);
        }

        static void Fingerprint(object o, StringBuilder sb, int depth)
        {
            if (depth > 12) return;
            switch (o)
            {
                case null: sb.Append('~'); return;
                case string s: sb.Append('"').Append(s).Append('"'); return;
                case float f: sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); return;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); return;
                case IDictionary dict:
                    sb.Append('{');
                    foreach (var k in dict.Keys.Cast<object>().Select(k => k.ToString()).OrderBy(k => k, StringComparer.Ordinal))
                    {
                        sb.Append(k).Append(':');
                        Fingerprint(dict[k], sb, depth + 1);
                        sb.Append(',');
                    }
                    sb.Append('}');
                    return;
                case IEnumerable list:
                    sb.Append('[');
                    foreach (var x in list) { Fingerprint(x, sb, depth + 1); sb.Append(','); }
                    sb.Append(']');
                    return;
                default: sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); return;
            }
        }

        static AgentResult WithRev(AgentResult res, AgentArgs a)
        {
            if (res == null || !res.ok || res.pending) return res;
            res.rev = Rev(res.data);
            if (!string.IsNullOrEmpty(a.since) && a.since == res.rev) res.data = D(("unchanged", true));
            return res;
        }

        // Batch step references: "$name.key" (or "$0.key") in a text parameter takes that value from an earlier step's
        // result; ids_from does the same for a list of piece ids.
        static AgentResult ResolveRefs(int i, AgentArgs step, Dictionary<string, Dictionary<string, object>> named)
        {
            foreach (var f in typeof(AgentArgs).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (f.FieldType == typeof(string))
                {
                    var s = (string)f.GetValue(step);
                    if (!IsRef(s) || f.Name == "stepAs" || f.Name == "idsFrom") continue;
                    var fail = Lookup(i, step.action, s, named, out var v);
                    if (fail != null) return fail;
                    f.SetValue(step, v is IList ? null : Convert.ToString(v, CultureInfo.InvariantCulture));
                }
                else if (f.FieldType == typeof(string[]))
                {
                    var arr = (string[])f.GetValue(step);
                    if (arr == null) continue;
                    for (int k = 0; k < arr.Length; k++)
                    {
                        if (!IsRef(arr[k])) continue;
                        var fail = Lookup(i, step.action, arr[k], named, out var v);
                        if (fail != null) return fail;
                        arr[k] = Convert.ToString(v, CultureInfo.InvariantCulture);
                    }
                }
            }
            if (!string.IsNullOrEmpty(step.idsFrom))
            {
                var fail = Lookup(i, step.action, step.idsFrom, named, out var v);
                if (fail != null) return fail;
                if (!(v is IEnumerable list) || v is string) return Invalid(step.action, $"Step {i}: {step.idsFrom} is not a list of ids.");
                var ids = new List<int>();
                foreach (var x in list)
                {
                    try { ids.Add(Convert.ToInt32(x, CultureInfo.InvariantCulture)); }
                    catch (Exception) { return Invalid(step.action, $"Step {i}: {step.idsFrom} holds something that is not a piece id."); }
                }
                step.ids = ids.ToArray();
            }
            return null;
        }

        static readonly System.Text.RegularExpressions.Regex s_ref = new System.Text.RegularExpressions.Regex(@"^\$[A-Za-z0-9_\-]+\.[A-Za-z_][A-Za-z0-9_]*$");

        static bool IsRef(string s) => s != null && s_ref.IsMatch(s);

        static AgentResult Lookup(int i, string action, string reference, Dictionary<string, Dictionary<string, object>> named, out object value)
        {
            value = null;
            string body = reference.Substring(1);
            int dot = body.IndexOf('.');
            string stepName = dot < 0 ? body : body.Substring(0, dot);
            string key = dot < 0 ? null : body.Substring(dot + 1);
            if (!named.TryGetValue(stepName, out var data))
            {
                var f = Invalid(action, $"Step {i}: no earlier step is called “{stepName}”.");
                f.nearest = Nearest(stepName, named.Keys);
                f.hint = "Name a step with \"step_name\", then use \"$name.key\" in a later step.";
                return f;
            }
            if (key == null || data == null || !data.TryGetValue(key, out value) || value == null)
            {
                var f = Invalid(action, $"Step {i}: step “{stepName}” has no “{key}” in its result.");
                f.nearest = data != null ? Nearest(key ?? "", data.Keys) : null;
                return f;
            }
            return null;
        }

        // Closest words first: edit distance, with a bonus when one contains the other.
        static string[] Nearest(string given, IEnumerable<string> options, int count = 5)
        {
            if (options == null) return null;
            string g = (given ?? "").ToLowerInvariant();
            var list = options.Where(o => !string.IsNullOrEmpty(o)).Distinct()
                .Select(o => (o, score: Distance(g, o.ToLowerInvariant()) - (g.Length > 0 && o.ToLowerInvariant().Contains(g) ? 3 : 0)))
                .OrderBy(x => x.score).ThenBy(x => x.o.Length).Take(count).Select(x => x.o).ToArray();
            return list.Length == 0 ? null : list;
        }

        static int Distance(string a, string b)
        {
            if (a.Length > 64) a = a.Substring(0, 64);
            if (b.Length > 64) b = b.Substring(0, 64);
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }

        // Fix-it errors: the nearest valid words for what was wrong, and the call with the first of them filled in.
        static void Suggest(Kind kind, AgentArgs a, AgentResult res)
        {
            if (res == null || res.ok || res.nearest != null) return;
            string action = a.action;
            try
            {
                if (res.code == AgentResult.Codes.Unsupported && res.message == "This tool has no action called that.")
                {
                    Offer(res, "action", action, ListedNames(kind), null);
                    return;
                }
                if (res.code != AgentResult.Codes.NotFound && res.code != AgentResult.Codes.InvalidParam) return;
                var w = Window();
                if (!string.IsNullOrEmpty(a.layerId) && w != null && w.AutoRecipe != null && !w.AutoRecipe.layers.Any(l => l != null && l.id == a.layerId))
                    Offer(res, "layer_id", a.layerId, w.AutoRecipe.layers.Where(l => l != null).Select(l => l.id), action);
                else if (!string.IsNullOrEmpty(a.featureId))
                {
                    var root = CurrentRoot();
                    var scan = root != null ? FeatureScanner.ForRoot(root) : null;
                    if (scan != null && !scan.failed && !scan.features.Any(f => f.id == a.featureId))
                        Offer(res, "feature_id", a.featureId, scan.features.Select(f => f.id), action);
                }
                else if (!string.IsNullOrEmpty(a.part) && w != null && w.AutoAvatarRoot() != null)
                    Offer(res, "part", a.part, PartsUnder(w.AutoAvatarRoot()).Select(r => r.name), action);
            }
            catch (Exception) { }
        }

        static void Offer(AgentResult res, string param, string given, IEnumerable<string> options, string action)
        {
            var near = Nearest(given, options);
            if (near == null) return;
            res.nearest = near;
            res.tryCall = action == null ? D(("action", near[0])) : D(("action", action), (param, near[0]));
        }

        // Check as you go: what an edit changed in the window, and a warning when Unity recorded no change at all.
        static Dictionary<string, object> StateSummary(AvatarTextureWindow w)
        {
            if (w == null) return null;
            var layers = w.AutoRecipe != null ? w.AutoRecipe.layers : null;
            return D(
                ("layers", layers?.Count ?? 0),
                ("layers_on", layers?.Count(l => l != null && l.enabled) ?? 0),
                ("active_layer", w.AutoActiveLayer?.id),
                ("selected_pieces", w.AutoSelection?.Count ?? 0),
                ("part", w.AutoRenderer != null ? w.AutoRenderer.name : null));
        }

        static void AddCheck(AgentResult res, Dictionary<string, object> before, Dictionary<string, object> after, bool undoRecorded)
        {
            if (res == null || !res.ok || res.pending) return;
            if (before != null && after != null)
            {
                var b = new Dictionary<string, object>();
                var n = new Dictionary<string, object>();
                foreach (var k in after.Keys)
                {
                    before.TryGetValue(k, out var x);
                    if (Equals(x, after[k])) continue;
                    b[k] = x;
                    n[k] = after[k];
                }
                if (n.Count > 0) res.check = D(("before", b), ("after", n));
            }
            if (!undoRecorded && res.check == null)
                res.warning = "Nothing changed: Unity recorded no edit. Check the parameters, or use look to compare.";
        }
    }
}

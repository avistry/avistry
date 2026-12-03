using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Animations & Toggles, Performance and Before you upload for the helper. Reads call the scanners; edits call the
    // same FeatureActions and ToggleCreator code the Animations & Toggles window calls, inside one Undo step each.
    internal static partial class AgentApi
    {
        const int MaxFeatureRows = 300, MaxFindingRows = 200, MaxMenuPages = 100, MaxUploadRows = 100, MaxPerfRows = 40, MaxAdviceRows = 12;
        const int MaxFeatureIds = 64, MaxSwitchObjects = 64, MaxNoteRows = 10, MaxPlanChars = 4000;

        // Every dialog these actions can raise has the go-ahead as its first button, so 0 is "do it".
        static readonly Func<StudioDialog.Question, int> s_goAhead = q => 0;

        static string ModWord(Enum e) => Regex.Replace(e.ToString(), "(?<!^)([A-Z])", " $1").ToLowerInvariant();

        static string KindWord(FeatureKind k) =>
            k == FeatureKind.PickOne ? "pick one" : k == FeatureKind.PickOneOption ? "option" : ModWord(k);

        static string RankWord(PerfRank r) => PerfLimits.RankName(r).ToLowerInvariant();

        static string MetricKey(PerfMetric m) => Regex.Replace(m.ToString(), "(?<!^)([A-Z])", "_$1").ToLowerInvariant();

        static string ControlWord(int type)
        {
            switch (type)
            {
                case Vrc.Button: return "button";
                case Vrc.Toggle: return "toggle";
                case Vrc.SubMenu: return "sub menu";
                case Vrc.Radial: return "radial";
                case Vrc.TwoAxis: return "two axis";
                case Vrc.FourAxis: return "four axis";
                default: return "other";
            }
        }

        static double Num(float v) => Math.Round(v, 2);

        static List<string> NoteList(IEnumerable<string> lines) =>
            lines.Where(s => !string.IsNullOrEmpty(s)).Take(MaxNoteRows).Select(Scrub).ToList();

        static FeatureGraph FreshGraph(Component d)
        {
            FeatureScanner.Invalidate();
            return FeatureScanner.Get(d);
        }

        static AgentResult NoGraph(string action) =>
            Fail(action, AgentResult.Codes.Unsupported, "Avistry could not read this avatar's switches.", "Ask the person to open Animations & Toggles and look at the Console.");

        static AgentResult ReadFeatures(Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var rows = g.features.Take(MaxFeatureRows).Select(f => (object)D(
                ("feature_id", f.id), ("label", Clip(Vrc.Plain(f.label) ?? "")), ("kind", KindWord(f.kind)),
                ("owner", ModWord(f.owner)), ("owner_name", string.IsNullOrEmpty(f.ownerName) ? null : f.ownerName),
                ("parameter", f.primaryParam), ("menu_path", Scrub(f.MenuPath)), ("hidden", f.hidden),
                ("options", f.options.Count), ("bits", f.syncedBits), ("read_only", f.readOnly),
                ("built_at_upload", f.builtAtUpload))).ToList();
            var data = D(("features", rows), ("count", g.features.Count), ("truncated", g.features.Count > MaxFeatureRows),
                ("bits_used", g.syncedBits), ("bits_max", Vrc.MaxSyncedBits));
            if (g.coverage.Count > 0) data["not_read"] = NoteList(g.coverage);
            return AgentResult.Ok(a.action, data);
        }

        static AgentResult ReadFindings(Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var rows = new List<object>();
            foreach (var f in g.findings)
            {
                if (rows.Count >= MaxFindingRows) continue;
                rows.Add(D(("code", f.code), ("index", f.nth), ("address", f.Address), ("severity", ModWord(f.severity)), ("text", Scrub(f.text)),
                    ("feature_id", f.feature?.id), ("fix", f.fix != null && !string.IsNullOrEmpty(f.fixLabel) ? f.fixLabel : null)));
            }
            return AgentResult.Ok(a.action, D(("findings", rows), ("count", g.findings.Count), ("truncated", g.findings.Count > MaxFindingRows)));
        }

        static AgentResult ReadMenu(Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var pages = g.menus.Where(p => !p.repeat).ToList();
            var rows = pages.Take(MaxMenuPages).Select(p => (object)D(
                ("page", p.path), ("name", Clip(p.Name ?? "")),
                ("items", p.controls.Select((c, i) => (object)D(
                    ("index", i), ("name", Clip(Vrc.Plain(c.name) ?? "")), ("type", ControlWord(c.type)),
                    ("parameter", c.parameter.Length > 0 ? c.parameter : c.subParameters.Count > 0 ? c.subParameters[0] : ""))).ToList()))).ToList();
            return AgentResult.Ok(a.action, D(("pages", rows), ("truncated", pages.Count > MaxMenuPages),
                ("note", "page is the menu path; the top page is an empty string.")));
        }

        static int s_readDepth;
        static AvatarReadSnapshot s_readSnapshot;

        // Nested reads share a capture during one call. The next call sees any scene or asset edits.
        sealed class AvatarReadSnapshot
        {
            internal readonly Transform root;
            PerfReport _capture;
            PerfReport[] _reports;
            List<UploadItem> _upload;
            bool _notesRead;
            AvistryHelperNotes _notes;
            bool _thryRead;
            ThryTextureMemory.Reading? _thry;

            internal AvatarReadSnapshot(Transform root) { this.root = root; }

            PerfReport Capture() => _capture ??= PerfScan.Run(root);

            internal PerfReport Measure(PerfSettings settings)
            {
                _reports ??= new PerfReport[4];
                int index = (settings.swaps ? 1 : 0) | (settings.androidAdvice ? 2 : 0);
                if (_reports[index] != null) return _reports[index];
                var report = Capture().CopyForSettings();
                PerfMeasure.Reapply(report, settings);
                return _reports[index] = report;
            }

            internal List<UploadItem> Upload() =>
                _upload ??= UploadCheckView.CheckWithCapture(root, () => Capture().CopyForSettings());

            internal AvistryHelperNotes Notes()
            {
                if (!_notesRead)
                {
                    _notes = FindNotesAsset(root);
                    _notesRead = true;
                }
                return _notes;
            }

            internal ThryTextureMemory.Reading? Thry()
            {
                if (!_thryRead)
                {
                    if (ThryTextureMemory.TryMeasure(root, out var reading)) _thry = reading;
                    _thryRead = true;
                }
                return _thry;
            }
        }

        static AvatarReadSnapshot ReadSnapshot(Transform root)
        {
            if (s_readDepth == 0) return null;
            if (s_readSnapshot == null || s_readSnapshot.root != root)
                s_readSnapshot = new AvatarReadSnapshot(root);
            return s_readSnapshot;
        }

        static PerfReport PerfForRead(Transform root, PerfSettings settings) =>
            ReadSnapshot(root)?.Measure(settings) ?? PerfMeasure.Measure(root, settings);

        static PerfReport PerfOf(Transform root) => PerfForRead(root, PerfSettings.Saved());

        static List<UploadItem> UploadItems(Transform root) => ReadSnapshot(root)?.Upload() ?? UploadCheckView.Check(root);

        static ThryTextureMemory.Reading? ThryForRead(Transform root)
        {
            var snapshot = ReadSnapshot(root);
            if (snapshot != null) return snapshot.Thry();
            return ThryTextureMemory.TryMeasure(root, out var reading) ? reading : (ThryTextureMemory.Reading?)null;
        }

        static Dictionary<string, object> ThryData(ThryTextureMemory.Reading reading) =>
            D(("bytes", reading.bytes), ("build_target", reading.activeBuildTarget.ToString()),
                ("source", ThryTextureMemory.Source), ("version", CommunityTools.VersionOf(CommunityTools.ThryPerf)),
                ("scope", ThryTextureMemory.Scope));

        static List<(PerfMetric m, bool quest)> PerfMetrics()
        {
            var list = new List<(PerfMetric, bool)>();
            for (int i = 0; i < PerfLimits.MetricCount; i++) list.Add(((PerfMetric)i, PerfLimits.RemovedOnAndroid((PerfMetric)i)));
            return list;
        }

        static Dictionary<string, object> PerfRow(PerfReport rep, PerfMetric m)
        {
            bool noQuest = PerfLimits.RemovedOnAndroid(m);
            return D(("metric", MetricKey(m)), ("label", PerfLimits.Name(m)),
                ("pc", Num(rep.Value(m, false))), ("pc_rank", RankWord(rep.RankOf(m, false))),
                ("quest", noQuest ? null : (object)Num(rep.Value(m, true))), ("quest_rank", noQuest ? null : RankWord(rep.RankOf(m, true))));
        }

        static string AdviceSeverity(int s) => s >= 3 ? "fix first" : s == 2 ? "worth fixing" : s == 1 ? "nice to have" : "good to know";

        static AgentResult ReadPerformance(Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (a.cap.HasValue && (a.cap.Value < 32 || a.cap.Value > 16384)) return Invalid(a.action, "cap is a texture Max Size from 32 to 16384.");
            var rep = PerfOf(root);
            var rows = Enumerable.Range(0, PerfLimits.MetricCount).Take(MaxPerfRows).Select(i => (object)PerfRow(rep, (PerfMetric)i)).ToList();
            var advice = rep.advice.Take(MaxAdviceRows).Select(x => (object)D(("title", Scrub(x.title)), ("severity", AdviceSeverity(x.severity)))).ToList();
            var data = D(("pc_rank", RankWord(rep.pcWorst)), ("quest_rank", RankWord(rep.mobileWorst)), ("goal", RankWord(PerfLimits.Goal)),
                ("pc_reason", Scrub(PerfLimits.RankReasons(rep, false))), ("quest_reason", Scrub(PerfLimits.RankReasons(rep, true))),
                ("rows", rows), ("advice", advice), ("advice_truncated", rep.advice.Count > MaxAdviceRows));
            if (rep.coverage.Count > 0) data["not_counted"] = NoteList(rep.coverage);
            if (ThryForRead(root) is ThryTextureMemory.Reading thry)
                data["thry_texture_memory"] = ThryData(thry);
            if (a.cap.HasValue)
            {
                var w = PerfTextures.Simulate(rep.textures, rep.includeSwaps, a.cap.Value);
                data["texture_what_if"] = D(("cap", a.cap.Value), ("pc_mb_before", Num(w.pcBefore)), ("pc_mb_after", Num(w.pcAfter)),
                    ("quest_mb_before", Num(w.mobileBefore)), ("quest_mb_after", Num(w.mobileAfter)), ("textures_changed", w.changed));
            }
            return AgentResult.Ok(a.action, data);
        }

        static AgentResult ReadUploadCheck(Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            var items = UploadItems(root);
            var rows = items.Take(MaxUploadRows).Select(i => (object)D(("code", i.code), ("group", ModWord(i.group)), ("text", Scrub(i.text)))).ToList();
            return AgentResult.Ok(a.action, D(("rows", rows), ("count", items.Count), ("truncated", items.Count > MaxUploadRows)));
        }

        static object FeatureSummary(Transform root)
        {
            var d = Vrc.DescriptorOn(root);
            if (d == null) return null;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return null;
            return D(("total", g.features.Count), ("hidden", g.features.Count(f => f.hidden)), ("read_only", g.features.Count(f => f.readOnly)),
                ("bits_used", g.syncedBits), ("bits_max", Vrc.MaxSyncedBits),
                ("findings", D(("problem", g.findings.Count(f => f.severity == FindingSeverity.Problem)),
                    ("warning", g.findings.Count(f => f.severity == FindingSeverity.Warning)),
                    ("note", g.findings.Count(f => f.severity == FindingSeverity.Note)))));
        }

        static object PerfSummary(Transform root)
        {
            if (Vrc.DescriptorOn(root) == null) return null;
            var rep = PerfOf(root);
            var worst = Enumerable.Range(0, PerfLimits.MetricCount).Select(i => (PerfMetric)i)
                .OrderByDescending(m => (int)(PerfLimits.RemovedOnAndroid(m) ? rep.RankOf(m, false) : (PerfRank)Math.Max((int)rep.RankOf(m, false), (int)rep.RankOf(m, true))))
                .Take(3).Select(m => (object)PerfRow(rep, m)).ToList();
            return D(("pc_rank", RankWord(rep.pcWorst)), ("quest_rank", RankWord(rep.mobileWorst)), ("worst", worst));
        }

        static object UploadSummary(Transform root)
        {
            if (Vrc.DescriptorOn(root) == null) return null;
            var items = UploadItems(root);
            return D(("count", items.Count), ("first", items.Take(5).Select(i => (object)D(("code", i.code), ("text", Scrub(i.text)))).ToList()));
        }

        static AgentResult ModFailure(string action, FeatureActions.Result r) =>
            r.cancelled ? Fail(action, AgentResult.Codes.Unsupported, "The action was cancelled, so nothing changed.")
                : Fail(action, AgentResult.Codes.InvalidParam, string.IsNullOrEmpty(r.message) ? "It could not be done." : r.message);

        // After a successful action: the scan is stale, the person's window follows, and the touched switches glow.
        static AgentResult ModSuccess(string action, FeatureActions.Result r, IEnumerable<Feature> touched, string page)
        {
            FeatureScanner.Invalidate();
            string text = string.IsNullOrEmpty(r.message) ? action : r.message;
            if (touched != null) foreach (var f in touched) AgentLive.Touch("switch", f.id, text);
            AgentLive.Show(AvistryContext.Features, page);
            return Done(action, D(("message", Scrub(r.message)), ("notes", NoteList(r.notes)), ("problems", NoteList(r.problems))), text);
        }

        static bool ModIds(AgentArgs a, out List<string> ids, out AgentResult fail)
        {
            fail = null;
            ids = new List<string>();
            if (a.featureIds != null) ids.AddRange(a.featureIds);
            if (!string.IsNullOrEmpty(a.featureId)) ids.Add(a.featureId);
            ids = ids.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToList();
            if (ids.Count == 0) fail = Invalid(a.action, "Give feature_ids (or feature_id).", "Use avistry_read features for the ids.");
            else if (ids.Count > MaxFeatureIds) fail = Fail(a.action, AgentResult.Codes.TooLarge, $"At most {MaxFeatureIds} switches at once.", "Split it into several calls.");
            return fail == null;
        }

        static bool ModFeatures(string action, FeatureGraph g, List<string> ids, out List<Feature> items, out AgentResult fail)
        {
            fail = null;
            items = new List<Feature>();
            var missing = new List<string>();
            foreach (string id in ids)
            {
                var f = g.FindById(id);
                if (f == null) missing.Add(id); else items.Add(f);
            }
            if (missing.Count > 0)
                fail = Fail(action, AgentResult.Codes.NotFound, "No switch has the id " + string.Join(", ", missing.Take(5).Select(Clip)) + ".", "Use avistry_read features for the ids.");
            return fail == null;
        }

        static string ModLabel(string verb, List<Feature> items) =>
            items.Count == 1 ? verb + " " + Clip(Vrc.Plain(items[0].label) ?? "switch") : verb + " " + items.Count + " switches";

        static Vrc.MenuControl ModItem(string action, FeatureGraph g, string pagePath, int? index, out AgentResult fail)
        {
            fail = null;
            if (!index.HasValue) { fail = Invalid(action, "Give index, the item's position on its menu page.", "Use avistry_read menu."); return null; }
            string path = pagePath ?? "";
            var page = g.menus.FirstOrDefault(p => !p.repeat && p.path == path);
            if (page == null) { fail = Fail(action, AgentResult.Codes.NotFound, "No menu page has that path.", "Use avistry_read menu for the paths; the top page is an empty string."); return null; }
            if (index.Value < 0 || index.Value >= page.controls.Count) { fail = Fail(action, AgentResult.Codes.NotFound, "That page has no item at that index.", "Use avistry_read menu."); return null; }
            return page.controls[index.Value];
        }

        static AgentResult EditHideSwitch(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (!ModIds(a, out var ids, out fail)) return fail;
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            if (!ModFeatures(a.action, g, ids, out var items, out fail)) return fail;
            return InScope(open, ModLabel("hide", items), s_goAhead, () =>
            {
                var r = FeatureActions.HideMany(g, items);
                return r.ok ? ModSuccess(a.action, r, items, null) : ModFailure(a.action, r);
            });
        }

        static AgentResult EditBringBack(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (!ModIds(a, out var ids, out fail)) return fail;
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            if (!ModFeatures(a.action, g, ids, out var items, out fail)) return fail;
            return InScope(open, ModLabel("bring back", items), s_goAhead, () =>
            {
                var r = FeatureActions.BringBackMany(g, items);
                return r.ok ? ModSuccess(a.action, r, items, null) : ModFailure(a.action, r);
            });
        }

        static AgentResult EditRemoveSwitch(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (string.IsNullOrWhiteSpace(a.featureId)) return Invalid(a.action, "Give feature_id.", "Use avistry_read features for the ids.");
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var f = g.FindById(a.featureId.Trim());
            if (f == null) return Fail(a.action, AgentResult.Codes.NotFound, "No switch has that feature_id.", "Use avistry_read features for the ids.");
            if (!FeatureActions.CanRemove(f, out string why)) return Invalid(a.action, why, "Hide it instead with hide_switch.");
            if (a.planOnly ?? false)
            {
                // Cancel on the dialog: the plan is its text and nothing changes.
                string plan = "";
                var shown = InScope(open, null, q => { plan = q.message ?? ""; return 1; }, () =>
                {
                    var r = FeatureActions.Remove(g, f);
                    return r.ok ? Done(a.action, null, null) : r.cancelled ? Done(a.action, null, null) : ModFailure(a.action, r);
                });
                if (!shown.ok) return shown;
                if (plan.Length > MaxPlanChars) plan = plan.Substring(0, MaxPlanChars);
                return AgentResult.Ok(a.action, D(("plan", Scrub(plan)), ("feature_id", f.id), ("plan_only", true)));
            }
            return InScope(open, "remove " + Clip(Vrc.Plain(f.label) ?? "switch"), s_goAhead, () =>
            {
                var r = FeatureActions.Remove(g, f);
                return r.ok ? ModSuccess(a.action, r, new[] { f }, null) : ModFailure(a.action, r);
            });
        }

        static AgentResult EditSwitchSettings(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            fail = ReadSettingsEdit(a, out var edit);
            if (fail != null) return fail;
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var f = g.FindById(a.featureId.Trim());
            if (f == null) return Fail(a.action, AgentResult.Codes.NotFound, "No switch has that feature_id.", "Use avistry_read features for the ids.");
            return InScope(open, "change " + Clip(Vrc.Plain(f.label) ?? "switch"), s_goAhead, () =>
            {
                var r = FeatureActions.EditSettings(g, f, edit);
                return r.ok ? ModSuccess(a.action, r, new[] { f }, null) : ModFailure(a.action, r);
            });
        }

        static AgentResult ReadSettingsEdit(AgentArgs a, out FeatureActions.SettingsEdit edit)
        {
            edit = default;
            if (string.IsNullOrWhiteSpace(a.featureId)) return Invalid(a.action, "Give feature_id.", "Use avistry_read features for the ids.");
            if (!a.defaultValue.HasValue && !a.saved.HasValue && a.menuName == null)
                return Invalid(a.action, "Give at least one of default_value, saved or menu_name.");
            if (a.defaultValue.HasValue && (float.IsNaN(a.defaultValue.Value) || float.IsInfinity(a.defaultValue.Value) || a.defaultValue.Value < 0 || a.defaultValue.Value > 255))
                return Invalid(a.action, "default_value is a number from 0 to 1 (a switch or slider) or the option number (a pick-one set).");
            if (a.menuName != null && a.menuName.Trim().Length == 0) return Invalid(a.action, "menu_name can't be empty.");
            edit = new FeatureActions.SettingsEdit
            {
                setDefault = a.defaultValue.HasValue, defaultValue = a.defaultValue ?? 0,
                setSaved = a.saved.HasValue, saved = a.saved ?? false,
                setName = a.menuName != null, menuName = a.menuName != null ? Clip(a.menuName.Trim()) : null,
            };
            return null;
        }

        // A menu item belongs to the switches that use it; a hands off mark on one of them (or its parent) protects it.
        static AgentResult MenuItemHandsOff(string action, Transform root, IEnumerable<Feature> owner)
        {
            foreach (var f in owner)
                for (var p = f; p != null; p = p.parent)
                    if (IsHandsOff(root, HandsOffSwitch, p.id)) return HandsOffNo(action, $"Switch “{Scrub(Vrc.Plain(p.label) ?? p.label)}”");
            return null;
        }

        static AgentResult EditRenameMenuItem(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (string.IsNullOrWhiteSpace(a.name)) return Invalid(a.action, "Give name, the new menu name.");
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var c = ModItem(a.action, g, a.page, a.index, out fail);
            if (c == null) return fail;
            string name = Clip(a.name.Trim());
            var owner = g.features.Where(f => f.controls.Contains(c)).ToList();
            if ((fail = MenuItemHandsOff(a.action, root, owner)) != null) return fail;
            return InScope(open, "rename menu item", s_goAhead, () =>
            {
                var r = FeatureActions.RenameMenuItem(g, c, name);
                return r.ok ? ModSuccess(a.action, r, owner, "Menu") : ModFailure(a.action, r);
            });
        }

        static AgentResult EditMoveMenuItem(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var c = ModItem(a.action, g, a.page, a.index, out fail);
            if (c == null) return fail;
            string from = a.page ?? "", to = a.toPage ?? from;
            if (to == from && !a.toIndex.HasValue) return Invalid(a.action, "Give to_index, or to_page to move it to another page.");
            if (a.toIndex.HasValue && a.toIndex.Value < 0) return Invalid(a.action, "to_index can't be negative.");
            Vrc.MenuPage target = null;
            if (to != from)
            {
                target = g.menus.FirstOrDefault(p => !p.repeat && p.path == to);
                if (target == null) return Fail(a.action, AgentResult.Codes.NotFound, "No menu page has the to_page path.", "Use avistry_read menu for the paths; the top page is an empty string.");
            }
            int at = a.toIndex ?? 1000;
            var owner = g.features.Where(f => f.controls.Contains(c)).ToList();
            if ((fail = MenuItemHandsOff(a.action, root, owner)) != null) return fail;
            return InScope(open, "move menu item", s_goAhead, () =>
            {
                var r = target == null ? FeatureActions.MoveMenuItem(g, c, at - c.index) : FeatureActions.MoveMenuItemToPage(g, c, target, at);
                return r.ok ? ModSuccess(a.action, r, owner, "Menu") : ModFailure(a.action, r);
            });
        }

        static AgentResult EditFixFinding(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (string.IsNullOrWhiteSpace(a.code)) return Invalid(a.action, "Give code and index from avistry_read findings.");
            int index = a.index ?? 0;
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var finding = g.FindFinding(a.code.Trim(), index);
            if (finding == null) return Fail(a.action, AgentResult.Codes.NotFound, "No finding has that code and index.", "Use avistry_read findings.");
            if (finding.fix == null) return Invalid(a.action, "This finding has no one-click fix.", "Use avistry_read findings: fix is null for these.");
            for (var f = finding.feature; f != null; f = f.parent)
                if (IsHandsOff(root, HandsOffSwitch, f.id)) return HandsOffNo(a.action, $"Switch “{Scrub(Vrc.Plain(f.label) ?? f.label)}”");
            return InScope(open, "fix " + Clip(finding.code), s_goAhead, () =>
            {
                var r = finding.Primary.run(g);
                return r.ok ? ModSuccess(a.action, r, finding.feature != null ? new[] { finding.feature } : null, "Checks") : ModFailure(a.action, r);
            });
        }

        // A Hierarchy path as avistry_read parts gives it (starting with the avatar's name) or relative to the avatar.
        static GameObject ResolveUnder(Transform root, string path, out bool isRoot)
        {
            isRoot = false;
            if (string.IsNullOrWhiteSpace(path)) return null;
            string p = path.Trim().Replace('\\', '/').Trim('/');
            if (p == root.name) { isRoot = true; return null; }
            string rel = p.StartsWith(root.name + "/", StringComparison.Ordinal) ? p.Substring(root.name.Length + 1) : p;
            var t = root.Find(rel);
            if (t == null && rel != p) t = root.Find(p);
            return t != null ? t.gameObject : null;
        }

        static string ToggleKindWord(string kind)
        {
            string k = (kind ?? "").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
            return k == "switch" ? "switch" : k == "slider" ? "slider" : k == "pick_one" || k == "pickone" ? "pickone" : null;
        }

        static AgentResult EditCreateSwitch(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            string kind = ToggleKindWord(a.kind);
            if (kind == null) return Invalid(a.action, "kind is switch, slider or pick_one.");
            string name = (a.name ?? "").Trim();
            if (name.Length == 0) return Invalid(a.action, "Give name, the switch's menu name.");
            if (name.Length > MaxNameChars) return Invalid(a.action, $"name is at most {MaxNameChars} characters.");
            if (a.objects == null || a.objects.Length == 0) return Invalid(a.action, "Give objects: Hierarchy paths under the avatar.", "Use avistry_read parts for the paths.");
            if (a.objects.Length > MaxSwitchObjects) return Fail(a.action, AgentResult.Codes.TooLarge, $"At most {MaxSwitchObjects} objects.");
            var gos = new List<GameObject>();
            foreach (string path in a.objects)
            {
                var go = ResolveUnder(root, path, out bool isRoot);
                if (isRoot) return Invalid(a.action, "A switch can't change the whole avatar. Pick objects inside it.");
                if (go == null) return Fail(a.action, AgentResult.Codes.NotFound, "No object under the avatar has the path " + Clip(path ?? "") + ".", "Use avistry_read parts for the paths.");
                if (!gos.Contains(go)) gos.Add(go);
            }
            var spec = (ToggleSpec)FeatureAutomation.AutoNewSpec(kind, name, gos.ToArray(), a.synced ?? true);
            if (a.planOnly ?? false)
            {
                var b = ToggleCreator.Plan(d, spec);
                var data = D(("can_create", b.Ok), ("errors", NoteList(b.errors)), ("warnings", NoteList(b.warnings)),
                    ("bit_cost", ToggleCreator.BitCost(spec)), ("bits_used", ToggleCreator.UsedBits(d)), ("bits_max", Vrc.MaxSyncedBits),
                    ("menu_has_room", ToggleCreator.HasRoom(d)), ("plan_only", true));
                ToggleCreator.Discard(b);
                return AgentResult.Ok(a.action, data);
            }
            return InScope(open, "add switch " + Clip(name), s_goAhead, () =>
            {
                var r = ToggleCreator.Create(d, spec);
                FeatureScanner.Invalidate();
                if (!r.ok) return Fail(a.action, AgentResult.Codes.InvalidParam, string.IsNullOrEmpty(r.message) ? "The switch could not be made." : r.message);
                var made = FeaturesView.CreatedFeature(FeatureScanner.Get(d), name);
                if (made != null) AgentLive.Touch("switch", made.id, r.message);
                AgentLive.Show(AvistryContext.Features, null);
                return Done(a.action, D(("feature_id", made?.id), ("message", Scrub(r.message)), ("notes", NoteList(r.details))), r.message);
            });
        }

        static AgentResult EditTrySwitch(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            var d = DescriptorOrFail(a.action, root, out var fail);
            if (d == null) return fail;
            if (string.IsNullOrWhiteSpace(a.featureId)) return Invalid(a.action, "Give feature_id.", "Use avistry_read features for the ids.");
            if (!CheckRange(a.value, 0, 1)) return Invalid(a.action, "value is a number from 0 to 1.");
            if (a.option.HasValue && a.option.Value < 0) return Invalid(a.action, "option can't be negative.");
            var g = FreshGraph(d);
            if (g == null || g.failed) return NoGraph(a.action);
            var f = g.FindById(a.featureId.Trim());
            if (f == null) return Fail(a.action, AgentResult.Codes.NotFound, "No switch has that feature_id.", "Use avistry_read features for the ids.");
            string why = TogglePreview.CannotTry(f);
            if (why != null) return Invalid(a.action, why);
            why = TogglePreview.BeginFeature(root, f);
            if (why != null) return Fail(a.action, AgentResult.Codes.Busy, why);
            float value = a.value ?? 1f;
            int option = a.option ?? 0;
            TogglePreview.SetFeature(value, option);
            AgentLive.Touch("switch", f.id, "Trying " + Vrc.Plain(f.label));
            AgentLive.Show(AvistryContext.Features, null);
            return AgentResult.Ok(a.action, D(("feature_id", f.id), ("value", Num(value)), ("option", option),
                ("note", "This is a preview in the scene. Use stop_try to end it; nothing is saved.")), null, null, "Trying " + Clip(Vrc.Plain(f.label) ?? "switch"));
        }

        static AgentResult EditStopTry(AvatarTextureWindow open, AgentArgs a)
        {
            bool was = TogglePreview.Trying;
            ToggleCreatorGUI.StopAll();
            return AgentResult.Ok(a.action, D(("was_trying", was)));
        }
    }
}

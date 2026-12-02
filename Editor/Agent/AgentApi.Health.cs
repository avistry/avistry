using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Avatar health for the helper: the whole-avatar audit, fix plan, rank path, Quest readiness, parameter budget, switch conflicts and the upload checklist. Reads only.
    internal static partial class AgentApi
    {
        const int MaxAuditItems = 60, MaxPlanSteps = 30, MaxConflictPairs = 40, MaxSharedShown = 5, MaxPlanned = 32;
        const int MaxUploadShown = 30, MaxHealthText = 240, MaxPairWork = 4000, MaxHealthNames = 8;

        static readonly string[] s_healthSeverity = { "blocker", "high", "medium", "low" };

        // The last upload checklist this Unity session, per avatar, so the next call can say what changed.
        static readonly Dictionary<string, HashSet<string>> s_uploadSeen = new Dictionary<string, HashSet<string>>();

        sealed class HealthItem
        {
            internal string source, severity, title, why, fixChanges, code;
            internal Dictionary<string, object> fix;
            internal bool undoable = true;
            internal bool setsRank;
            internal PerfMetric? metric;
            internal bool quest, readWrite;
            internal int seq;
            internal bool HasAction => fix != null && fix.ContainsKey("action");
        }

        static string HealthText(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            s = Scrub(s);
            return s.Length <= MaxHealthText ? s : s.Substring(0, MaxHealthText);
        }

        static int HealthSevRank(string s) => Math.Max(0, Array.IndexOf(s_healthSeverity, s));

        static bool HealthPlatform(AgentArgs a, out bool pc, out bool quest, out AgentResult fail)
        {
            pc = quest = true;
            fail = null;
            string p = a.platform?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(p) || p == "both") return true;
            if (p == "pc") { quest = false; return true; }
            if (p == "quest" || p == "android") { pc = false; return true; }
            fail = Invalid(a.action, "platform is pc, quest or both.");
            fail.nearest = Nearest(p, new[] { "pc", "quest", "both" });
            if (fail.nearest != null) fail.tryCall = D(("action", a.action), ("platform", fail.nearest[0]));
            return false;
        }

        static string HealthPlatformWord(bool pc, bool quest) => pc && quest ? "both" : pc ? "pc" : "quest";

        // Always with the Android advice, so Quest rows have their text whatever the person's window shows.
        static PerfReport HealthPerf(Transform root) => PerfMeasure.Measure(root, new PerfSettings(PerfSettings.Saved().swaps, true));

        static string HealthModuleName(string id)
        {
            switch (id)
            {
                case AvistryContext.Textures: return "Textures";
                case AvistryContext.Features: return "Animations & Toggles";
                case AvistryContext.Performance: return "Performance";
                case AvistryContext.UploadCheck: return "Before you upload";
                case AvistryContext.Modules: return "Modules";
                default: return "Avistry";
            }
        }

        static List<object> HealthTools(string[] ids)
        {
            var list = new List<object>();
            if (ids == null) return list;
            foreach (string id in ids.Take(MaxHealthNames))
                list.Add(D(("name", CommunityTools.NameOf(id)), ("page", CommunityTools.PageOf(id))));
            return list;
        }

        static Dictionary<string, object> HealthItemData(HealthItem i) => D(
            ("source", i.source), ("severity", i.severity), ("title", HealthText(i.title)),
            ("fix", i.fix), ("why", i.why), ("fix_changes", i.fixChanges), ("undoable", i.undoable));

        // Plain beginner sentences per kind of problem.
        static string HealthWhyMetric(PerfMetric m, bool quest)
        {
            string s;
            switch (m)
            {
                case PerfMetric.Triangles: s = "Every triangle is drawn for everyone who sees you, so a heavy model slows down their game."; break;
                case PerfMetric.TextureMemory: s = "Textures sit in video memory; a lot of big ones can overload weaker computers and phones."; break;
                case PerfMetric.SkinnedMeshes:
                case PerfMetric.Meshes: s = "Every separate mesh is another job for the graphics card on every frame."; break;
                case PerfMetric.MaterialSlots: s = "Every material slot is a separate draw call, and they add up fast."; break;
                case PerfMetric.Bones: s = "Every bone is worked out on every frame, so lots of bones slow the animation down."; break;
                case PerfMetric.PhysBones:
                case PerfMetric.PhysBoneTransforms:
                case PerfMetric.PhysBoneColliders:
                case PerfMetric.PhysBoneChecks: s = "PhysBones make hair and clothes swing, and every player's computer has to calculate each one."; break;
                case PerfMetric.Contacts: s = "Contacts are checked against everything nearby, so many of them cost time."; break;
                case PerfMetric.Constraints: s = "Constraints are updated on every frame, so unused ones are wasted work."; break;
                case PerfMetric.Animators: s = "Extra Animator components are updated on every frame for nothing; only the avatar root needs one."; break;
                case PerfMetric.Lights: s = "Lights make the graphics card draw things again, which is very costly."; break;
                case PerfMetric.BoundsSize: s = "VRChat uses the avatar's box to decide when to draw it; a huge box also counts against the rank."; break;
                case PerfMetric.ParticleSystems:
                case PerfMetric.MaxParticles:
                case PerfMetric.MeshParticlePolys:
                case PerfMetric.ParticleTrails:
                case PerfMetric.ParticleCollision: s = "Particles are drawn and moved for everyone who sees you, so they add up quickly."; break;
                default: s = "This count is above VRChat's Good limit, and the avatar's rank is the worst of all its rows."; break;
            }
            return quest ? s + " Quest phones have much smaller limits." : s;
        }

        static bool HealthNeedsModelWork(PerfMetric m) =>
            m == PerfMetric.Triangles || m == PerfMetric.Bones || m == PerfMetric.SkinnedMeshes || m == PerfMetric.Meshes || m == PerfMetric.MaterialSlots;

        static string HealthChangesMetric(PerfMetric m)
        {
            if (m == PerfMetric.TextureMemory)
                return "Avistry does not do this for you. Lowering a texture's Max Size changes its import settings (the image file stays); Ctrl+Z does not undo import settings, so set the size back by hand to undo.";
            if (HealthNeedsModelWork(m))
                return "Avistry does not do this for you. It needs model work (Blender, or an optimiser such as Avatar Optimizer that runs at upload and leaves your project as it is).";
            return "Avistry does not do this for you. Removing a component or object in Unity is undone with Ctrl+Z.";
        }

        static string HealthWhyUpload(string code)
        {
            switch (code)
            {
                case "textures.unsaved": return "Edits made in Avistry live only in the editor until you save a new texture, so the uploaded avatar would still look like the old one.";
                case "scripts.missing": return "A script on the avatar is missing, usually because its package was removed. The VRChat SDK refuses to upload an avatar like this.";
                case "sdk.none":
                case "descriptor.none": return "Avistry can only check the menu and switches when the VRChat SDK and an avatar descriptor are there.";
                case "perf.failed": return "The rank could not be measured, so a missing row here is not a pass.";
                default: return code.EndsWith(".off", StringComparison.Ordinal)
                    ? "That part of Avistry is switched off, so its checks were skipped. A skipped check is not a pass."
                    : "The upload checklist found something to look at before you upload.";
            }
        }

        static string HealthChangesUpload(string code)
        {
            switch (code)
            {
                case "textures.unsaved": return "Saving makes a new PNG and a copy of the material; your originals are not touched. Ctrl+Z does not delete the new files.";
                case "scripts.missing": return "Removing the empty script component is undone with Ctrl+Z.";
                default: return "Nothing changes until the person acts; this item has no one-click fix.";
            }
        }

        static void HealthChecks(Transform root, List<HealthItem> list, ref int seq)
        {
            var d = Vrc.DescriptorOn(root);
            if (d == null) return;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return;
            foreach (var f in g.findings)
            {
                bool hasFix = f.fix != null && !string.IsNullOrEmpty(f.fixLabel);
                var item = new HealthItem
                {
                    source = "checks", code = f.code, seq = seq++,
                    severity = f.code == "bits.over" ? "blocker" : f.severity == FindingSeverity.Problem ? "high" : f.severity == FindingSeverity.Warning ? "medium" : "low",
                    title = f.text, why = FindingMeaning.Why(f.code),
                };
                if (hasFix)
                {
                    item.fix = D(("tool", "avistry_edit"), ("action", "fix_finding"), ("code", f.code), ("index", f.nth), ("address", f.Address), ("label", HealthText(f.fixLabel)));
                    item.fixChanges = f.Primary.changes ?? "Edits Avistry's own copies of the animation or menu files (" + HealthText(f.fixLabel) + "); your original files stay as they are. One Ctrl+Z undoes it.";
                }
                else
                {
                    item.fix = D(("open", "Animations & Toggles › Checks"), ("focus", f.Address));
                    item.fixChanges = "No automatic fix. The person changes it by hand in the menu or parameter asset; Inspector edits are undone with Ctrl+Z.";
                }
                list.Add(item);
            }
        }

        static void HealthPerfItems(PerfReport rep, bool pc, bool quest, List<HealthItem> list, ref int seq)
        {
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                for (int p = 0; p < 2; p++)
                {
                    bool q = p == 1;
                    if (q ? !quest : !pc) continue;
                    if (q && PerfLimits.RemovedOnAndroid(m)) continue;
                    var rank = rep.RankOf(m, q);
                    if (rank <= PerfRank.Good) continue;
                    var adv = rep.advice.FirstOrDefault(x => x.metric == i && x.mobile == q);
                    string sev = adv != null ? (adv.Priority == StudioGUI.Priority.FixFirst ? "high" : adv.Priority == StudioGUI.Priority.WorthFixing ? "medium" : "low") : rank == PerfRank.VeryPoor ? "high" : rank == PerfRank.Poor ? "medium" : "low";
                    float v = rep.Value(m, q);
                    string title = adv?.title ?? PerfLimits.Name(m) + ": " + PerfLimits.RankName(rank) + " (" + PerfLimits.Format(m, v) + ")";
                    var fix = D(("open", "Performance"), ("advice", HealthText(adv?.detail)), ("tools", HealthTools(adv?.tools)));
                    if (m == PerfMetric.TextureMemory) fix["try"] = D(("tool", "avistry_read"), ("action", "performance"), ("cap", 1024));
                    list.Add(new HealthItem
                    {
                        source = q ? "performance_quest" : "performance_pc", severity = sev, title = title, code = MetricKey(m), seq = seq++,
                        why = HealthWhyMetric(m, q), fix = fix, fixChanges = HealthChangesMetric(m),
                        undoable = !(m == PerfMetric.TextureMemory || HealthNeedsModelWork(m)),
                        metric = m, quest = q, setsRank = rank == (q ? rep.mobileWorst : rep.pcWorst),
                    });
                }
            }
            bool androidProject = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            foreach (var adv in rep.advice)
            {
                if (adv.metric >= 0 || adv.linkModule != null || adv.severity < 1) continue;
                if (adv.questShaders)
                {
                    if (!quest) continue;
                    list.Add(new HealthItem
                    {
                        source = "performance_quest", severity = androidProject ? "high" : "medium", title = adv.title, code = "quest_shaders", seq = seq++,
                        why = "Quest and other Android devices only draw VRChat/Mobile shaders; other shaders are replaced by a fallback look.",
                        fix = D(("open", "Performance"), ("advice", HealthText(adv.detail)), ("tools", HealthTools(adv.tools))),
                        fixChanges = "Avistry does not do this for you. A tool such as VRCQuestTools makes a separate Quest copy of the avatar and leaves your original as it is.",
                        undoable = false, quest = true,
                    });
                }
                else if (adv.selectModels)
                {
                    list.Add(new HealthItem
                    {
                        source = "performance_pc", severity = "high", title = adv.title, code = "read_write", seq = seq++,
                        why = "VRChat cannot read a mesh whose Read/Write is off, so it rates the whole avatar Very Poor on every platform.",
                        fix = D(("open", "Performance"), ("advice", HealthText(adv.detail))),
                        fixChanges = "Avistry does not do this for you. Read/Write is an import setting of the model file; Ctrl+Z does not undo import settings, so switch it back by hand to undo.",
                        undoable = false, readWrite = true, setsRank = true,
                    });
                }
                else if (pc)
                {
                    list.Add(new HealthItem
                    {
                        source = "performance_pc", severity = adv.severity >= 2 ? "medium" : "low", title = adv.title, code = "animator", seq = seq++,
                        why = "The animator costs time on every frame, and messy settings can make switches misbehave.",
                        fix = D(("open", "Performance"), ("advice", HealthText(adv.detail)), ("tools", HealthTools(adv.tools))),
                        fixChanges = "Avistry does not do this for you. Changes to the animator are made in its asset or by a clean-up tool, and the person should check them before saving.",
                        undoable = true,
                    });
                }
            }
        }

        static void HealthUploadItems(Transform root, List<HealthItem> list, ref int seq)
        {
            foreach (var it in UploadCheckView.Check(root))
            {
                // Checks and Performance rows are already in the list with their own detail.
                if (it.code.StartsWith("features.", StringComparison.Ordinal) || it.code == "perf.pc" || it.code == "perf.android" || it.code == "perf.quest" || it.code == "perf.quest.tools") continue;
                string sev = it.code == "scripts.missing" ? "blocker" : it.group == StudioGUI.Priority.FixFirst ? "high" : it.group == StudioGUI.Priority.WorthFixing ? "medium" : "low";
                var item = new HealthItem
                {
                    source = "upload", severity = sev, title = it.text, code = it.code, seq = seq++,
                    why = HealthWhyUpload(it.code), fixChanges = HealthChangesUpload(it.code), undoable = it.code != "textures.unsaved",
                };
                if (it.code == "textures.unsaved") item.fix = D(("tool", "avistry_request"), ("action", "save_png"));
                else if (it.code == "scripts.missing") item.fix = D(("open", "Before you upload"), ("how", "Use its Select button, then remove the empty script component from those objects."));
                else item.fix = D(("open", HealthModuleName(it.module)), ("page", it.page));
                list.Add(item);
            }
        }

        static List<HealthItem> HealthItems(Transform root, bool pc, bool quest, out PerfReport rep, List<object> notes)
        {
            var list = new List<HealthItem>();
            int seq = 0;
            rep = null;
            try { HealthChecks(root, list, ref seq); }
            catch (Exception) { notes.Add("The switches and menu could not be checked."); }
            try { rep = HealthPerf(root); HealthPerfItems(rep, pc, quest, list, ref seq); }
            catch (Exception) { rep = null; notes.Add("Performance could not be measured."); }
            try { HealthUploadItems(root, list, ref seq); }
            catch (Exception) { notes.Add("The upload checklist could not be read."); }
            return list.OrderBy(i => HealthSevRank(i.severity)).ThenBy(i => i.setsRank ? 0 : 1).ThenBy(i => i.HasAction ? 0 : 1).ThenBy(i => i.seq).ToList();
        }

        static Dictionary<string, object> HealthRanks(PerfReport rep, bool pc, bool quest)
        {
            var d = new Dictionary<string, object>();
            if (rep == null) return d;
            if (pc) d["pc_rank"] = RankWord(rep.pcWorst);
            if (quest) d["quest_rank"] = RankWord(rep.mobileWorst);
            return d;
        }

        static AgentResult ReadAudit(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if (!HealthPlatform(a, out bool pc, out bool quest, out fail)) return fail;
            var notes = new List<object>();
            var all = HealthItems(root, pc, quest, out var rep, notes);
            var shown = all.Take(MaxAuditItems).Select(i => (object)HealthItemData(i)).ToList();
            var counts = new Dictionary<string, object>();
            foreach (string s in s_healthSeverity) counts[s] = all.Count(i => i.severity == s);
            var data = D(("platform", HealthPlatformWord(pc, quest)), ("items", shown), ("count", all.Count), ("truncated", all.Count > MaxAuditItems), ("by_severity", counts));
            foreach (var kv in HealthRanks(rep, pc, quest)) data[kv.Key] = kv.Value;
            if (all.Count == 0 && notes.Count == 0) data["note"] = "Nothing worse than Good, no Checks problems and no upload problems were found.";
            if (notes.Count > 0) data["not_checked"] = notes;
            return AgentResult.Ok(a.action, data);
        }

        static float HealthLimit(PerfReport rep, PerfMetric m, bool q, int rank, out float value)
        {
            value = rep.Value(m, q);
            return m == PerfMetric.BoundsSize ? PerfLimits.BoundsLimit(rep.boundsSize, rank, out value) : PerfLimits.Of(m, q)[rank];
        }

        static AgentResult ReadFixPlan(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if (!HealthPlatform(a, out bool pc, out bool quest, out fail)) return fail;
            var notes = new List<object>();
            var all = HealthItems(root, pc, quest, out var rep, notes);
            var sim = new[] { rep?.pc?.ToArray(), rep?.mobile?.ToArray() };
            var rwOff = new[] { true, true };
            var steps = new List<object>();
            int n = 0;
            foreach (var i in all.Take(MaxPlanSteps))
            {
                n++;
                string rankAfter = null, estimate;
                int plat = i.quest ? 1 : 0;
                if (i.readWrite && rep != null)
                {
                    // Computed for both platforms at once, as the one change touches the whole avatar.
                    rwOff[0] = rwOff[1] = false;
                    var pcAfter = rep.RankIf(false, sim[0], false);
                    var qAfter = rep.RankIf(true, sim[1], false);
                    rankAfter = (pc ? "pc " + RankWord(pcAfter) : "") + (pc && quest ? ", " : "") + (quest ? "quest " + RankWord(qAfter) : "");
                    estimate = "Computed assuming every listed model file is made readable and no other row changes.";
                }
                else if (i.metric == PerfMetric.TextureMemory && rep != null)
                {
                    bool reaches = rep.MaxSizeReaching(i.quest, PerfRank.Good, out int cap, out float before, out float after);
                    sim[plat][(int)PerfMetric.TextureMemory] = after;
                    var r = rep.RankIf(i.quest, sim[plat], rwOff[plat]);
                    rankAfter = (i.quest ? "quest " : "pc ") + RankWord(r);
                    estimate = $"Texture memory {Num(before)} → {Num(after)} MB with every Max Size at most {cap}" + (reaches ? " (Good limit reached)." : "; that is still over the Good limit.") +
                        " The rank counts only changes computed in this plan; other rows keep their current numbers.";
                }
                else if (i.metric.HasValue && rep != null)
                {
                    float limit = HealthLimit(rep, i.metric.Value, i.quest, (int)PerfRank.Good, out float v);
                    estimate = $"{PerfLimits.Name(i.metric.Value)}: {PerfLimits.Format(i.metric.Value, v)} → {PerfLimits.Format(i.metric.Value, limit)} to reach Good. Avistry cannot compute the rank this gives; use rank_path for the targets.";
                }
                else estimate = i.source == "performance_pc" || i.source == "performance_quest" ? "Avistry cannot compute the rank this gives." : "Does not change the performance rank.";
                steps.Add(D(("step", n), ("source", i.source), ("severity", i.severity), ("title", HealthText(i.title)), ("fix", i.fix),
                    ("undoable", i.undoable), ("fix_changes", i.fixChanges), ("rank_after", rankAfter), ("estimate", estimate)));
            }
            var data = D(("platform", HealthPlatformWord(pc, quest)), ("steps", steps), ("count", all.Count), ("truncated", all.Count > MaxPlanSteps),
                ("order", "Blockers first, then rows that set the rank, one-click fixes before manual ones."));
            foreach (var kv in HealthRanks(rep, pc, quest)) data[kv.Key.Replace("_rank", "_rank_now")] = kv.Value;
            if (notes.Count > 0) data["not_checked"] = notes;
            return AgentResult.Ok(a.action, data);
        }

        static string HealthHow(PerfMetric m)
        {
            if (m == PerfMetric.TextureMemory) return "In Unity: lower the Max Size of the biggest textures, or use fewer textures.";
            if (HealthNeedsModelWork(m)) return "Outside Avistry: needs model work in Blender, or an optimiser such as Avatar Optimizer at upload.";
            if (m == PerfMetric.BoundsSize) return "In Unity: find the part or bone far from the body, or set Anchor Override and Bounds.";
            return "In Unity: remove or trim these components.";
        }

        static AgentResult ReadRankPath(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if (!HealthPlatform(a, out bool pc, out bool quest, out fail)) return fail;
            PerfRank goal = PerfLimits.Goal;
            if (!string.IsNullOrWhiteSpace(a.goal))
            {
                string g = a.goal.Trim().ToLowerInvariant();
                var names = new[] { "excellent", "good", "medium", "poor" };
                int at = Array.IndexOf(names, g);
                if (at < 0)
                {
                    var bad = Invalid(a.action, "goal is excellent, good, medium or poor.");
                    bad.nearest = Nearest(g, names);
                    if (bad.nearest != null) bad.tryCall = D(("action", a.action), ("goal", bad.nearest[0]));
                    return bad;
                }
                goal = (PerfRank)at;
            }
            PerfReport rep;
            try { rep = HealthPerf(root); }
            catch (Exception) { return Fail(a.action, AgentResult.Codes.Unsupported, "Performance could not be measured.", "Ask the person to open Performance and look at the Console."); }

            var sections = new List<object>();
            foreach (bool q in new[] { false, true })
            {
                if (q ? !quest : !pc) continue;
                var worst = q ? rep.mobileWorst : rep.pcWorst;
                var rows = new List<(float ratio, object row)>();
                var outside = new List<object>();
                if (rep.noReadWrite.Count > 0)
                {
                    rows.Add((float.MaxValue, D(("metric", "read_write"), ("label", "Read/Write"), ("text", $"Read/Write: off on {rep.noReadWrite.Count} → on for every model file"),
                        ("how", "In Unity: tick Read/Write on each model file's Model tab and press Apply (Performance selects the files)."))));
                }
                for (int i = 0; i < PerfLimits.MetricCount; i++)
                {
                    var m = (PerfMetric)i;
                    if (q && PerfLimits.RemovedOnAndroid(m)) continue;
                    if (rep.RankOf(m, q) <= goal) continue;
                    float limit = HealthLimit(rep, m, q, (int)goal, out float v);
                    var row = D(("metric", MetricKey(m)), ("label", PerfLimits.Name(m)), ("current", Num(v)), ("limit", Num(limit)),
                        ("must_drop", PerfLimits.IsFlag(m) ? (object)null : Num(Math.Max(0, v - limit))),
                        ("text", PerfLimits.Name(m) + ": " + PerfLimits.Format(m, v) + " → " + PerfLimits.Format(m, limit)), ("how", HealthHow(m)));
                    string handled = PerfAdvice.HandledBy(rep, m);
                    if (handled != null) row["handled_at_upload_by"] = handled;
                    if (m == PerfMetric.TextureMemory)
                    {
                        // Lower Max Size only: this is the one count Avistry can simulate.
                        int found = rep.MaxSizeReaching(q, goal, out int reachCap, out _, out _) ? reachCap : 0;
                        row["max_size_that_reaches_it"] = found > 0 ? (object)found : null;
                        if (found == 0) { row["how"] = "Outside Avistry: even Max Size 256 on every texture is not enough, so textures must be removed or merged."; outside.Add(PerfLimits.Name(m)); }
                    }
                    else if (HealthNeedsModelWork(m)) outside.Add(PerfLimits.Name(m));
                    float ratio = limit > 0 ? (v - limit) / limit : v;
                    rows.Add((ratio, row));
                }
                var ordered = rows.OrderByDescending(r => r.ratio).Select(r => r.row).ToList();
                var s = D(("platform", q ? "quest" : "pc"), ("current_rank", RankWord(worst)), ("goal_met", worst <= goal), ("changes", ordered));
                if (outside.Count > 0) s["needs_work_outside_avistry"] = outside;
                sections.Add(s);
            }
            return AgentResult.Ok(a.action, D(("goal", RankWord(goal)), ("platforms", sections),
                ("note", "Every row listed must come down, and none can stand in for another, so this is the smallest set. Avistry only measures these rows and runs what-ifs; it does not change them.")));
        }

        static bool HealthAllowedShader(Shader s) => s != null && s.name.StartsWith("VRChat/Mobile/", StringComparison.Ordinal);

        static AgentResult ReadQuestCheck(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            PerfReport rep;
            try { rep = HealthPerf(root); }
            catch (Exception) { return Fail(a.action, AgentResult.Codes.Unsupported, "Performance could not be measured.", "Ask the person to open Performance and look at the Console."); }

            int allowed = 0;
            var seen = new HashSet<Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || PerfAndroid.IsEditorOnly(r)) continue;
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.shader != null && seen.Add(m) && HealthAllowedShader(m.shader)) allowed++;
            }
            var android = rep.android;
            var groups = android.shaderGroups.Take(MaxHealthNames).Select(g => (object)D(("shader", HealthText(g.shader)), ("materials", g.materials.Count),
                ("names", g.materials.Where(m => m != null).Take(MaxSharedShown).Select(m => (object)HealthText(m.name)).ToList()))).ToList();
            var removed = D(("lights", android.removedLights), ("audio_sources", android.removedAudio), ("unity_constraints", android.removedUnityConstraints),
                ("cloth", android.removedCloth), ("colliders", android.removedColliders), ("rigidbodies", android.removedRigidbodies), ("total", android.RemovedTotal));

            var limits = new List<object>();
            bool within = true;
            foreach (var m in new[] { PerfMetric.Triangles, PerfMetric.Bones, PerfMetric.SkinnedMeshes, PerfMetric.Meshes, PerfMetric.MaterialSlots, PerfMetric.TextureMemory })
            {
                float v = rep.Value(m, true), good = PerfLimits.Of(m, true)[(int)PerfRank.Good];
                bool ok = rep.RankOf(m, true) <= PerfRank.Good;
                within &= ok;
                limits.Add(D(("metric", MetricKey(m)), ("label", PerfLimits.Name(m)), ("value", Num(v)), ("good_limit", Num(good)), ("rank", RankWord(rep.RankOf(m, true))), ("within_good", ok)));
            }
            var tex = new List<object>();
            foreach (int cap in new[] { 1024, 512 })
            {
                var w = PerfTextures.Simulate(rep.textures, rep.includeSwaps, cap);
                tex.Add(D(("cap", cap), ("quest_mb_before", Num(w.mobileBefore)), ("quest_mb_after", Num(w.mobileAfter)), ("textures_changed", w.changed)));
            }
            bool shadersOk = android.materialsNeedingQuestShader == 0;
            var data = D(("quest_rank", RankWord(rep.mobileWorst)), ("quest_reason", Scrub(PerfLimits.RankReasons(rep, true))),
                ("ready", shadersOk && within && rep.mobileWorst <= PerfRank.Good),
                ("shaders", D(("allowed_materials", allowed), ("not_allowed_materials", android.materialsNeedingQuestShader), ("groups", groups),
                    ("rule", "Materials must use a VRChat/Mobile/* shader; other shaders are replaced by a fallback look."))),
                ("components_removed_on_quest", removed), ("limits", limits), ("texture_memory_what_if", tex));
            if (rep.coverage.Count > 0) data["not_counted"] = NoteList(rep.coverage);
            return AgentResult.Ok(a.action, data);
        }

        static int HealthFreeMenuSlots(Component d)
        {
            var menu = Vrc.GetMenu(d);
            if (menu == null) return 0;
            int free = 0;
            foreach (var p in Vrc.WalkMenu(menu)) if (!p.repeat) free += Math.Max(0, Vrc.MaxControlsPerPage - p.controls.Count);
            return free;
        }

        static AgentResult ReadParamBudget(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            var d = DescriptorOrFail(a.action, root, out fail);
            if (d == null) return fail;
            if (a.planned != null && a.planned.Length > MaxPlanned) return Fail(a.action, AgentResult.Codes.TooLarge, $"At most {MaxPlanned} planned items.");
            int used = ToggleCreator.UsedBits(d), left = Math.Max(0, Vrc.MaxSyncedBits - used);
            var rows = new List<object>();
            int total = 0, cheapest = 0;
            foreach (string raw in a.planned ?? new string[0])
            {
                string token = (raw ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
                int options = 0;
                int colon = token.IndexOf(':');
                if (colon >= 0)
                {
                    int.TryParse(token.Substring(colon + 1), out options);
                    token = token.Substring(0, colon);
                }
                if (token == "pickone") token = "pick_one";
                if (token != "switch" && token != "slider" && token != "pick_one")
                {
                    var bad = Invalid(a.action, "Each planned item is switch, slider or pick_one (optionally pick_one:3 for 3 options).");
                    bad.nearest = Nearest(token, new[] { "switch", "slider", "pick_one" });
                    return bad;
                }
                int cost = token == "switch" ? 1 : 8, best = cost;
                string how = token == "switch" ? "a Bool: 1 bit" : token == "slider" ? "a Float: 8 bits" : "an Int: 8 bits";
                string cheaper = null;
                if (token == "pick_one" && options > 0)
                {
                    if (options <= 2) { best = 1; cheaper = "Two options are just a switch: 1 bit."; }
                    else if (options < 8) { best = options; cheaper = $"{options} separate switches would cost {options} bits, but they are not exclusive (more than one can be on)."; }
                }
                total += cost;
                cheapest += best;
                var row = D(("kind", token), ("options", options > 0 ? (object)options : null), ("bits", cost), ("as", how), ("local_only_bits", 0));
                if (cheaper != null) row["cheaper"] = cheaper;
                rows.Add(row);
            }
            int menuFree = HealthFreeMenuSlots(d);
            var data = D(("bits_used", used), ("bits_left", left), ("bits_max", Vrc.MaxSyncedBits));
            if (rows.Count > 0)
            {
                data["planned"] = rows;
                data["planned_bits"] = total;
                data["fits"] = total <= left;
                data["bits_left_after"] = left - total;
                data["cheapest_bits"] = cheapest;
                data["cheapest_fits"] = cheapest <= left;
                data["menu_free_slots"] = menuFree;
                data["menu_has_room"] = rows.Count <= menuFree;
                var tips = new List<object>();
                if (total > left)
                    tips.Add("Make the least important items local only (not shared with other players): they cost 0 bits. create_switch takes synced=false.");
                if (cheapest < total) tips.Add("Use the cheaper form shown on the items marked 'cheaper'.");
                if (rows.Count > menuFree) tips.Add("The menu pages have too few free places; create_switch with plan_only shows whether a new page is needed.");
                if (tips.Count == 0) tips.Add("Everything fits as planned.");
                data["cheapest_way"] = tips;
            }
            try
            {
                var g = FeatureScanner.Get(d);
                if (g != null && !g.failed)
                {
                    int ints = g.findings.Count(f => f.code == "param.int");
                    int unused = 0;
                    foreach (var f in g.findings.Where(f => f.code == "param.unused"))
                    {
                        var p = string.IsNullOrEmpty(f.param) ? null : g.Param(f.param);
                        if (p != null && p.entry != null) unused += p.entry.Bits;
                    }
                    data["could_free"] = D(("numbers_that_could_be_on_off", ints), ("bits_from_that", ints * 7), ("bits_in_unused_parameters", unused),
                        ("note", "These come from Checks (findings with codes param.int and param.unused); fix_finding or the Checks page shows them."));
                }
            }
            catch (Exception) { }
            return AgentResult.Ok(a.action, data);
        }

        static string HealthLeaf(string path)
        {
            if (string.IsNullOrEmpty(path)) return "(avatar root)";
            int at = path.LastIndexOf('/');
            return at >= 0 ? path.Substring(at + 1) : path;
        }

        // What a binding drives, as a key two switches can share and a short plain phrase; null for kinds that do not clash this way.
        static string HealthBindingKey(Binding b, out string what)
        {
            what = null;
            string leaf = Clip(HealthLeaf(b.path));
            switch (b.kind)
            {
                case BindingKind.GameObjectActive:
                    what = "turns " + leaf + " on or off";
                    return "active|" + b.path;
                case BindingKind.Blendshape:
                    string shape = (b.property ?? "").StartsWith("blendShape.", StringComparison.Ordinal) ? b.property.Substring(11) : b.property;
                    what = "blendshape " + Clip(shape ?? "") + " on " + leaf;
                    return "shape|" + b.path + "|" + b.property;
                case BindingKind.MaterialProperty:
                    string prop = string.IsNullOrEmpty(b.baseProperty) ? b.property : b.baseProperty;
                    what = "material property " + Clip(prop ?? "") + " on " + leaf;
                    return "mat|" + b.path + "|" + prop;
                case BindingKind.MaterialSwap:
                    what = "swaps material slot " + b.swapSlot + " on " + leaf;
                    return "swap|" + b.path + "|" + b.swapSlot;
                default: return null;
            }
        }

        static AgentResult ReadSwitchConflicts(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            var d = DescriptorOrFail(a.action, root, out fail);
            if (d == null) return fail;
            var g = FeatureScanner.Get(d);
            if (g == null || g.failed) return NoGraph(a.action);

            var candidates = new List<Feature>();
            foreach (var f in g.features)
            {
                if (f.kind == FeatureKind.Internal || f.kind == FeatureKind.Group || f.hidden || f.IsSystem) continue;
                if (f.options.Count > 0) candidates.AddRange(f.options.Where(o => !o.hidden)); else candidates.Add(f);
            }
            var byKey = new Dictionary<string, (string what, List<Feature> who)>();
            foreach (var f in candidates)
                foreach (var b in f.bindings)
                {
                    string key = HealthBindingKey(b, out string what);
                    if (key == null) continue;
                    if (!byKey.TryGetValue(key, out var e)) byKey[key] = e = (what, new List<Feature>());
                    if (!e.who.Contains(f)) e.who.Add(f);
                }

            var pairs = new Dictionary<string, (Feature x, Feature y, List<string> shared)>();
            int work = 0;
            foreach (var e in byKey.Values)
            {
                for (int i = 0; i < e.who.Count && work < MaxPairWork; i++)
                    for (int j = i + 1; j < e.who.Count && work < MaxPairWork; j++)
                    {
                        work++;
                        var x = e.who[i];
                        var y = e.who[j];
                        // Options of one pick-one set exclude each other on purpose; two features on one parameter are one switch.
                        if (x.parent != null && x.parent == y.parent) continue;
                        if (x.parent == y || y.parent == x) continue;
                        if (!string.IsNullOrEmpty(x.primaryParam) && x.primaryParam == y.primaryParam) continue;
                        string id = string.CompareOrdinal(x.id, y.id) <= 0 ? x.id + "\n" + y.id : y.id + "\n" + x.id;
                        if (!pairs.TryGetValue(id, out var p)) pairs[id] = p = (x, y, new List<string>());
                        p.shared.Add(e.what);
                    }
            }
            var ordered = pairs.Values.OrderByDescending(p => p.shared.Count).ThenBy(p => p.x.id, StringComparer.Ordinal).ToList();
            var rows = ordered.Take(MaxConflictPairs).Select(p => (object)D(
                ("a", D(("feature_id", p.x.id), ("label", Clip(Vrc.Plain(p.x.label) ?? "")))),
                ("b", D(("feature_id", p.y.id), ("label", Clip(Vrc.Plain(p.y.label) ?? "")))),
                ("shared_count", p.shared.Count),
                ("shared", p.shared.Take(MaxSharedShown).Select(s => (object)HealthText(s)).ToList()))).ToList();
            var data = D(("conflicts", rows), ("count", ordered.Count), ("truncated", ordered.Count > MaxConflictPairs || work >= MaxPairWork),
                ("note", "Each pair drives the same thing. With both on at once they fight over it and the one the animator applies last wins. Options of one pick-one set and the avatar's built-in system layers are left out."));
            if (g.coverage.Count > 0) data["not_read"] = NoteList(g.coverage);
            return AgentResult.Ok(a.action, data);
        }

        static string HealthLineCode(string line)
        {
            string s = (line ?? "").Trim();
            int at = s.IndexOfAny(new[] { ':', '|' });
            return (at > 0 ? s.Substring(0, at) : s).Trim();
        }

        static AgentResult ReadUploadReady(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            var items = UploadCheckView.Check(root);
            bool androidProject = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;

            string Sev(UploadItem i) =>
                i.code == "scripts.missing" || i.code == "features.bits.over" || ((i.code == "perf.android" || i.code == "perf.quest") && i.group == StudioGUI.Priority.FixFirst) ? "blocker"
                : i.group == StudioGUI.Priority.FixFirst ? "high" : i.group == StudioGUI.Priority.WorthFixing ? "medium" : "low";

            bool featuresSkipped = items.Any(i => i.code == "features.off" || i.code == "sdk.none" || i.code == "descriptor.none");
            bool perfSkipped = items.Any(i => i.code == "perf.off" || i.code == "perf.failed");
            var checks = new (string key, string label, Func<UploadItem, bool> match, bool skipped)[]
            {
                ("textures.unsaved", "Texture edits are saved", i => i.code == "textures.unsaved", false),
                ("features", "Switches and menu have no problems or warnings", i => i.code.StartsWith("features.", StringComparison.Ordinal) && i.code != "features.off", featuresSkipped),
                ("perf.pc", "PC rank is not Very Poor", i => i.code == "perf.pc", perfSkipped),
                ("perf.android", "Android rank is not Very Poor", i => i.code == "perf.android", perfSkipped),
                ("perf.quest", "Every material has a Quest shader or VRCQuestTools converts it (only checked in an Android project)", i => i.code == "perf.quest", perfSkipped || !androidProject),
                ("scripts.missing", "No missing scripts", i => i.code == "scripts.missing", false),
            };
            var rows = new List<object>();
            var current = new HashSet<string>();
            foreach (var c in checks)
            {
                var hits = items.Where(c.match).ToList();
                string status = hits.Count > 0 ? "fail" : c.skipped ? "not_checked" : "pass";
                var row = D(("check", c.key), ("label", c.label), ("status", status));
                if (hits.Count > 0)
                {
                    row["severity"] = hits.Select(Sev).OrderBy(HealthSevRank).First();
                    row["count"] = hits.Count;
                    row["text"] = HealthText(hits[0].text);
                }
                rows.Add(row);
            }
            foreach (var i in items) current.Add(i.code + "|" + HealthText(i.text));
            var firstBlocker = items.FirstOrDefault(i => Sev(i) == "blocker");
            var firstFix = firstBlocker ?? items.FirstOrDefault(i => i.group == StudioGUI.Priority.FixFirst);
            var other = items.Where(i => !checks.Any(c => c.match(i))).Take(MaxUploadShown)
                .Select(i => (object)D(("code", i.code), ("text", HealthText(i.text)))).ToList();

            string keyOf = AvatarKeyOf(root) ?? root.name;
            var since = new Dictionary<string, object>();
            if (s_uploadSeen.TryGetValue(keyOf, out var before))
            {
                since["previous_call"] = D(
                    ("new", current.Where(x => !before.Contains(x)).Take(MaxUploadShown).Select(x => (object)HealthText(x.Replace("|", ": "))).ToList()),
                    ("fixed", before.Where(x => !current.Contains(x)).Take(MaxUploadShown).Select(x => (object)HealthText(x.Replace("|", ": "))).ToList()));
            }
            else since["previous_call"] = null;
            s_uploadSeen[keyOf] = current;

            var notes = FindNotes(root);
            if (notes == null) since["notes"] = null;
            else if (notes.uploadLast == null || notes.uploadLast.Count == 0) since["notes"] = D(("available", false), ("note", "The notes file has no earlier upload list yet."));
            else
            {
                var now = new HashSet<string>(items.Select(i => i.code));
                var old = new HashSet<string>(notes.uploadLast.Select(HealthLineCode).Where(s => s.Length > 0));
                since["notes"] = D(("available", true),
                    ("new", now.Where(x => !old.Contains(x)).Take(MaxUploadShown).Select(x => (object)x).ToList()),
                    ("fixed", old.Where(x => !now.Contains(x)).Take(MaxUploadShown).Select(x => (object)HealthText(x)).ToList()));
            }

            bool anyFail = rows.Cast<Dictionary<string, object>>().Any(r => (string)r["status"] == "fail" && HealthSevRank((string)r["severity"]) <= 1);
            bool anyUnchecked = rows.Cast<Dictionary<string, object>>().Any(r => (string)r["status"] == "not_checked");
            var data = D(("ready", !anyFail && !anyUnchecked), ("checks", rows), ("first_blocker", firstBlocker == null ? null : D(("code", firstBlocker.code), ("text", HealthText(firstBlocker.text)))),
                ("first_to_fix", firstFix == null ? null : D(("code", firstFix.code), ("text", HealthText(firstFix.text)), ("blocks_upload", firstBlocker != null))),
                ("since_last", since));
            if (other.Count > 0) data["other_notes"] = other;
            if (anyUnchecked) data["note"] = "Some checks were not run, so ready is false: a skipped check is not a pass.";
            return AgentResult.Ok(a.action, data);
        }
    }
}

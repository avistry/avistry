using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Trust and control: preview before apply, plan cards, the session change list and trial sessions.
    internal static partial class AgentApi
    {
        internal const string PreviewKind = "preview", PlanKind = "plan";
        const string HelperUndoPrefix = "AI: ";
        const int MaxChangesListed = 30, MaxTrialFiles = 8, TrialTailNames = 20;
        const string TrialKey = "Avistry.Agent.Trial";

        // What the banner shows for a preview or a plan: one row per step, ticks for a plan, and the numbers for a preview.
        internal sealed class TrustCard
        {
            public string[] rows;
            public bool[] ticks;
            public bool[] enabled;
            public string numbers;
        }

        internal static TrustCard OpenCard
        {
            get
            {
                var work = s_pending;
                return work != null && work.card != null && work.request == AgentAccess.OpenRequest ? work.card : null;
            }
        }

        static string s_lastLoggedUndo;

        // AgentAccess.Log asks for the Undo name of the step it is logging. Names carry a serial, so a name seen
        // before belongs to an older entry and this one (a picture, a file) has no Undo step of its own.
        internal static string TakeLoggedUndo()
        {
            string name = s_helperUndoName;
            if (name == null || name == s_lastLoggedUndo) return null;
            s_lastLoggedUndo = name;
            return name;
        }

        static int LastOwnEdit()
        {
            for (int k = s_appliedUndo.Count - 1; k >= 0; k--)
                if (!(s_appliedUndo[k] ?? "").StartsWith(HelperUndoPrefix, StringComparison.Ordinal)) return k;
            return -1;
        }

        // One read of Unity's Undo list answers "can it be taken back" for every entry (oldest first, like the log):
        // it must still be in the list, with only helper steps after it.
        internal static bool[] RevertMask(IReadOnlyList<AgentAccess.Activity> log, out bool known)
        {
            var mask = new bool[log.Count];
            known = ReadUndoTimeline();
            if (!known) return mask;
            int own = LastOwnEdit();
            for (int i = 0; i < log.Count; i++)
            {
                string name = log[i].undo;
                if (name == null) continue;
                int at = s_appliedUndo.LastIndexOf(name);
                mask[i] = at >= 0 && at > own;
            }
            return mask;
        }

        internal static bool[] RevertMask(IReadOnlyList<AgentAccess.Activity> log) => RevertMask(log, out _);

        // Null when the step can be taken back; steps is how many helper steps that is.
        static string RevertProblem(string undoName, out int steps)
        {
            steps = 0;
            if (undoName == null) return "That change has no Undo step of its own, so it can't be taken back this way.";
            if (!ReadUndoTimeline()) return "Unity's Undo list can't be read here.";
            int at = s_appliedUndo.LastIndexOf(undoName);
            if (at < 0) return "That change is no longer in Unity's Undo list: it was already taken back, or it is too old.";
            if (LastOwnEdit() > at) return "Your own edits came after it, so only Ctrl+Z can go back step by step.";
            steps = s_appliedUndo.Count - at;
            return null;
        }

        // Only ever takes back helper steps: each one is checked right before it is undone.
        static int UndoSteps(AvatarTextureWindow w, int steps)
        {
            int done = 0;
            Undo.FlushUndoRecordObjects();
            using (Learn.Suppress())
            {
                for (; done < steps; done++)
                {
                    if (!ReadUndoTimeline() || s_appliedUndo.Count == 0) break;
                    int before = s_appliedUndo.Count;
                    if (!(s_appliedUndo[before - 1] ?? "").StartsWith(HelperUndoPrefix, StringComparison.Ordinal)) break;
                    Undo.PerformUndo();
                    if (!ReadUndoTimeline() || s_appliedUndo.Count >= before) { done++; break; }
                }
                ClearHelperUndo();
                if (w != null) w.AutoSettle();
                FeatureScanner.Invalidate();
            }
            return done;
        }

        static Dictionary<string, object> TrialData()
        {
            TrialCheck(out int changes, out string problem);
            return D(("on", TrialOn), ("changes", changes), ("can_discard", TrialOn && problem == null));
        }

        static AgentResult ReadChanges(AgentArgs a)
        {
            var log = AgentAccess.Recent;
            int max = Mathf.Clamp(a.max ?? MaxChangesListed, 1, MaxChangesListed);
            var mask = RevertMask(log, out bool known);
            double now = EditorApplication.timeSinceStartup;
            var list = new List<object>();
            for (int i = log.Count - 1; i >= 0 && list.Count < max; i--)
            {
                var e = log[i];
                string state = e.undo == null ? "no_undo" : !known ? "unknown" : s_appliedUndo.LastIndexOf(e.undo) >= 0 ? "kept" : "taken_back";
                list.Add(D(("index", log.Count - 1 - i), ("label", Scrub(e.text)), ("seconds_ago", (int)Math.Max(0, now - e.time)),
                    ("undo", e.undo), ("can_revert", mask[i]), ("state", state)));
            }
            var data = D(("changes", list), ("count", log.Count), ("truncated", log.Count > list.Count), ("trial", TrialData()));
            return AgentResult.Ok(a.action, data);
        }

        static AgentResult EditRevertTo(AvatarTextureWindow w, AgentArgs a)
        {
            const string action = "revert_to";
            var log = AgentAccess.Recent;
            if (log.Count == 0) return Invalid(action, "The helper has not changed anything yet this session.");
            if (!a.index.HasValue) return Invalid(action, "Give index: the number of a change from changes (0 is the newest).", "Use avistry_read changes.");
            if (a.index.Value < 0 || a.index.Value >= log.Count)
                return Invalid(action, $"index is 0 to {log.Count - 1}.", "Use avistry_read changes to see the list.");
            var entry = log[log.Count - 1 - a.index.Value];
            string problem = RevertProblem(entry.undo, out int steps);
            if (problem != null)
                return Fail(action, AgentResult.Codes.Unsupported, problem, "Use avistry_read changes: can_revert says which steps can be taken back. The person can use Ctrl+Z.");
            int done = UndoSteps(w, steps);
            string text = "Went back to before: " + entry.text;
            AgentAccess.Log(text);
            Journal(text);
            AgentLive.Touch(null, null, text);
            var res = Done(action, D(("undone_steps", done), ("went_back_to", Scrub(entry.text))), text);
            if (done < steps) res.warning = $"Only {done} of {steps} steps could be taken back. Check Unity's Edit menu.";
            return res;
        }

        // The window's "Go back to here" button: the person confirms, then the helper steps are taken back.
        internal static void GoBack(string undoName, string label)
        {
            string problem = RevertProblem(undoName, out int steps);
            if (problem != null) { StudioDialog.Ask(Loc.T("Go back to here"), problem, Loc.T("OK")); return; }
            if (!StudioDialog.Ask(Loc.T("Go back to here"),
                    Loc.F("This goes back to just before “{1}” and takes back {0} of the helper's steps. Redo (Ctrl+Y) can bring them back.", steps, label),
                    Loc.T("Go back"), Loc.T("Cancel"))) return;
            problem = RevertProblem(undoName, out steps);
            if (problem != null) { StudioDialog.Ask(Loc.T("Go back to here"), problem, Loc.T("OK")); return; }
            UndoSteps(Window(), steps);
            AgentAccess.Log("Went back to before: " + label);
            Journal("Went back to before: " + label);
        }

        static int s_trialCount;
        static string[] s_trialTail;
        static long s_trialTicks;
        static bool s_trialOn, s_trialLoaded;
        static double s_trialCheckAt = -100;
        static int s_trialChanges;
        static string s_trialProblem;

        // The trial survives a script reload (Unity's Undo list does too), but not closing Unity.
        static void LoadTrial()
        {
            if (s_trialLoaded) return;
            s_trialLoaded = true;
            if (AgentAccess.Sandbox) return;
            var parts = SessionState.GetString(TrialKey, "").Split('\u0001');
            if (parts.Length < 3 || !long.TryParse(parts[0], out s_trialTicks) || !int.TryParse(parts[1], out s_trialCount)) return;
            if (parts.Length < 3 || !int.TryParse(parts[2], out int tail) || parts.Length != 3 + tail) return;
            s_trialTail = parts.Skip(3).ToArray();
            s_trialOn = true;
        }

        static void SaveTrial()
        {
            if (AgentAccess.Sandbox) return;
            SessionState.SetString(TrialKey, s_trialOn ? string.Join("\u0001", new[] { s_trialTicks.ToString(), s_trialCount.ToString(), s_trialTail.Length.ToString() }.Concat(s_trialTail)) : "");
        }

        internal static bool TrialOn
        {
            get { LoadTrial(); return s_trialOn; }
        }

        static AgentResult EditStartTrial(AvatarTextureWindow w, AgentArgs a)
        {
            const string action = "start_trial";
            if (TrialOn) return Done(action, D(("already_on", true), ("trial", TrialData())), null);
            Undo.FlushUndoRecordObjects();
            if (!ReadUndoTimeline())
                return Fail(action, AgentResult.Codes.Unsupported, "Unity's Undo list can't be read here, so a trial can't be started.", "Carry on without it: every helper step is still one Ctrl+Z step.");
            s_trialCount = s_appliedUndo.Count;
            s_trialTail = s_appliedUndo.Skip(Math.Max(0, s_trialCount - TrialTailNames)).Select(x => x ?? "").ToArray();
            s_trialTicks = DateTime.UtcNow.Ticks;
            s_trialOn = true;
            s_trialCheckAt = -100;
            SaveTrial();
            AgentAccess.Log("Started a trial");
            AgentLive.Repaint();
            return Done(action, D(("trial", TrialData())), "Started a trial");
        }

        static void ComputeTrial()
        {
            s_trialCheckAt = EditorApplication.timeSinceStartup + 0.5;
            s_trialChanges = 0;
            s_trialProblem = null;
            if (!TrialOn) return;
            if (!ReadUndoTimeline()) { s_trialProblem = "Unity's Undo list can't be read here."; return; }
            var list = s_appliedUndo;
            if (list.Count < s_trialCount) { s_trialProblem = "Some steps from before the trial were undone, so its start is gone."; return; }
            for (int k = 0; k < s_trialTail.Length; k++)
                if ((list[s_trialCount - s_trialTail.Length + k] ?? "") != s_trialTail[k]) { s_trialProblem = "Unity's Undo list changed before the trial's start."; return; }
            for (int i = s_trialCount; i < list.Count; i++)
            {
                if ((list[i] ?? "").StartsWith(HelperUndoPrefix, StringComparison.Ordinal)) s_trialChanges++;
                else s_trialProblem ??= "Your own edits are in between, so Discard can't take back only the helper's. Use Ctrl+Z.";
            }
        }

        // Cheap enough for every repaint: the Undo list is read at most twice a second.
        internal static void TrialCheck(out int changes, out string problem)
        {
            if (EditorApplication.timeSinceStartup >= s_trialCheckAt) ComputeTrial();
            changes = s_trialChanges;
            problem = s_trialProblem;
        }

        internal static void KeepTrial()
        {
            if (!TrialOn) return;
            s_trialOn = false;
            SaveTrial();
            AgentAccess.Log("Kept everything from the trial");
            AgentLive.Repaint();
        }

        // Files in the avatar folders that were written since the trial began. Undo can't remove them.
        static List<string> TrialFiles()
        {
            var list = new List<string>();
            const string root = "Assets/Avistry";
            try
            {
                if (!Directory.Exists(root)) return list;
                var since = new DateTime(s_trialTicks, DateTimeKind.Utc);
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    if (!f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(f) >= since) list.Add(f.Replace('\\', '/'));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return list;
        }

        internal static void DiscardTrialAsk()
        {
            if (!TrialOn) return;
            string title = Loc.T("Discard the trial");
            ComputeTrial();
            if (s_trialProblem != null) { StudioDialog.Ask(title, s_trialProblem, Loc.T("OK")); return; }
            if (s_trialChanges == 0) { KeepTrial(); return; }
            var message = new StringBuilder(Loc.F("This takes back the helper's {0} changes since the trial started. Redo (Ctrl+Y) can bring them back.", s_trialChanges));
            var files = TrialFiles();
            if (files.Count > 0)
            {
                message.Append("\n\n").Append(Loc.T("Files the helper made stay, because Undo can't remove them:"));
                foreach (var f in files.Take(MaxTrialFiles)) message.Append("\n").Append(f);
                if (files.Count > MaxTrialFiles) message.Append("\n").Append(Loc.F("…and {0} more", files.Count - MaxTrialFiles));
            }
            if (!StudioDialog.Ask(title, message.ToString(), Loc.T("Discard"), Loc.T("Cancel"))) return;
            ComputeTrial();
            if (s_trialProblem != null) { StudioDialog.Ask(title, s_trialProblem, Loc.T("OK")); return; }
            int done = UndoSteps(Window(), s_trialChanges);
            s_trialOn = false;
            SaveTrial();
            AgentAccess.Log(Loc.F("Discarded the trial: took back {0} changes", done));
            Journal(Loc.F("Discarded the trial: took back {0} changes", done));
            AgentLive.Repaint();
        }

        static Dictionary<string, object> LookNumbers(AvatarTextureWindow w)
        {
            if (w == null || w.AutoRecipe == null || w.AutoMeshUV == null) return null;
            try
            {
                if (!SmallPixels(w, out var px, out int pw, out int ph, out _)) return null;
                var ids = w.AutoMeshUV.RasterIslandIds(pw, ph, 0);
                var stats = Analyse(px, i => ids[i] > 0);
                if (stats.count == 0) return null;
                var c = stats.mean;
                return D(("mean_colour", Hex(c)), ("brightness", R3(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b)));
            }
            catch (Exception) { return null; }
        }

        static string Numbers(Dictionary<string, object> stateBefore, Dictionary<string, object> stateAfter, Dictionary<string, object> lookBefore, Dictionary<string, object> lookAfter)
        {
            var parts = new List<string>();
            void Pair(string label, Dictionary<string, object> b, Dictionary<string, object> a, string key)
            {
                if (b == null || a == null || !b.TryGetValue(key, out var x) || !a.TryGetValue(key, out var y) || Equals(x, y)) return;
                parts.Add(label + " " + Convert.ToString(x, CultureInfo.InvariantCulture) + " → " + Convert.ToString(y, CultureInfo.InvariantCulture));
            }
            Pair(Loc.T("Layers"), stateBefore, stateAfter, "layers");
            Pair(Loc.T("Layers on"), stateBefore, stateAfter, "layers_on");
            Pair(Loc.T("Pieces selected"), stateBefore, stateAfter, "selected_pieces");
            Pair(Loc.T("Colour"), lookBefore, lookAfter, "mean_colour");
            Pair(Loc.T("Brightness"), lookBefore, lookAfter, "brightness");
            return parts.Count == 0 ? Loc.T("No numbers changed.") : string.Join(" · ", parts);
        }

        static string SnakeWords(string name) => System.Text.RegularExpressions.Regex.Replace(name, "([a-z0-9])([A-Z])", "$1 $2").ToLowerInvariant();

        static string ParamText(object v)
        {
            switch (v)
            {
                case string s: return s.Length == 0 ? null : s.Length > 24 ? s.Substring(0, 24) + "…" : s;
                case bool b: return b ? "yes" : "no";
                case float f: return Math.Round(f, 2).ToString(CultureInfo.InvariantCulture);
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case Vector2 p: return Math.Round(p.x, 2).ToString(CultureInfo.InvariantCulture) + ", " + Math.Round(p.y, 2).ToString(CultureInfo.InvariantCulture);
                case Array arr: return arr.Length == 0 ? null : "(" + arr.Length + " items)";
                case Dictionary<string, object> d: return d.Count == 0 ? null : "(" + d.Count + " settings)";
                default: return null;
            }
        }

        // "1. add layer · kind hsl, name Warm": the action in plain words and its first few settings.
        static string StepWords(int i, AgentArgs step)
        {
            var parts = new List<string>();
            foreach (var f in typeof(AgentArgs).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (f.Name == "action" || f.Name == "stepAs" || f.Name == "steps") continue;
                string text = ParamText(f.GetValue(step));
                if (text == null) continue;
                parts.Add(SnakeWords(f.Name) + " " + text);
                if (parts.Count == 4) break;
            }
            string head = (i + 1) + ". " + (step.action ?? "").Trim().Replace('_', ' ');
            return parts.Count == 0 ? head : head + " · " + string.Join(", ", parts);
        }

        static AgentResult CheckSteps(string action, AgentArgs[] steps)
        {
            if (steps == null || steps.Length == 0) return Invalid(action, "Give steps: a list of edit actions, each like {\"action\": \"add_layer\", \"kind\": \"hsl\"}.");
            if (steps.Length > AgentArgs.MaxBatchSteps) return Fail(action, AgentResult.Codes.TooLarge, $"At most {AgentArgs.MaxBatchSteps} steps.", "Split it up.");
            for (int i = 0; i < steps.Length; i++)
            {
                string s = (steps[i]?.action ?? "").Trim();
                if (s.Length == 0) return Invalid(action, $"Step {i} has no action.");
                if (NotAStep(s))
                    return Invalid(action, $"Step {i}: {s} can't be one of the steps.");
            }
            return null;
        }

        // Applies the steps now, as one batch, so the person sees them live; Apply keeps them and Skip takes them back.
        static AgentResult RequestPreview(AgentArgs a)
        {
            const string action = PreviewKind;
            var bad = CheckSteps(action, a.steps) ?? OpenRequestFail(action);
            if (bad != null) return bad;
            var steps = a.steps;
            for (int i = 0; i < steps.Length; i++)
            {
                string s = steps[i].action.Trim();
                if (IsAvatarSceneEdit(s))
                    return Fail(action, AgentResult.Codes.NeedsApproval, "Avatar scene edits require a reviewed plan.",
                        "Send literal steps to avistry_request plan for an isolated preview.");
                // Undo can't take back new files, so Skip could not put things back as they were.
                if (KeepsFiles(s))
                    return Invalid(action, $"Step {i}: {s} makes files, so it can't be previewed.", "Use plan for steps that make files, or run them with edit batch after asking.");
            }
            var w = Window();
            string label = string.IsNullOrEmpty(a.name) ? Loc.F("{0} steps", steps.Length) : Clip(a.name);
            var stateBefore = StateSummary(w);
            var lookBefore = LookNumbers(w);
            var res = EditBatch(new AgentArgs { action = "batch", steps = steps, name = a.name });
            if (!res.ok) { res.action = action; return res; }
            var stateAfter = StateSummary(w);
            var lookAfter = LookNumbers(w);

            var rows = new string[steps.Length];
            for (int i = 0; i < steps.Length; i++) rows[i] = StepWords(i, steps[i]);
            var work = new PendingWork
            {
                kind = PreviewKind, label = label, undoName = res.undo,
                card = new TrustCard { rows = rows, numbers = Numbers(stateBefore, stateAfter, lookBefore, lookAfter) },
            };
            var data = D(("applied", true));
            if (res.data is Dictionary<string, object> batch) foreach (var kv in batch) data[kv.Key] = kv.Value;
            if (lookBefore != null && lookAfter != null) data["look"] = D(("before", lookBefore), ("after", lookAfter));
            work.kept = Done(action, data, "Kept the preview: " + label);
            work.kept.undo = res.undo;
            work.kept.check = res.check;
            var started = BeginRequest(work, Say("Your AI helper tried {0} so you can see it: {1}. Apply keeps it. Skip takes it back.", Loc.F("{0} steps", steps.Length), label), null,
                "The steps are applied so the person can see them. Waiting for them to choose Apply or Skip.", D(("undo", res.undo)));
            if (started.ok) return started;
            TakeBackPreview(Window(), work);
            return Fail(action, AgentResult.Codes.RequestOpen, "Another request is still waiting for the person.", "The preview was taken back. Wait for it, or use avistry_request cancel.");
        }

        // Null when the preview's steps were taken back; otherwise why they were left alone.
        static string TakeBackPreview(AvatarTextureWindow w, PendingWork work)
        {
            return TakeBackExact(w, work.undoName);
        }

        static string TakeBackExact(AvatarTextureWindow w, string undoName)
        {
            if (undoName == null) return "Unity did not record an Undo step for them.";
            Undo.FlushUndoRecordObjects();
            if (!IsTopUndo(undoName))
                return "Something else was changed after them.";
            return UndoSteps(w, 1) == 1 ? null : "Unity did not take them back.";
        }

        static bool IsTopUndo(string name) =>
            name != null && name.StartsWith(HelperUndoPrefix, StringComparison.Ordinal) &&
            ReadUndoTimeline() && s_appliedUndo.Count != 0 && s_appliedUndo[s_appliedUndo.Count - 1] == name;

        static void SkipPreview(AgentAccess.Request req, PendingWork work)
        {
            AgentResult res;
            try
            {
                string problem = TakeBackPreview(Window(), work);
                if (problem == null)
                {
                    AgentAccess.Log("Took back the preview: " + work.label);
                    Journal("Took back the preview: " + work.label);
                    res = Fail(PreviewKind, AgentResult.Codes.Denied, "The person chose Skip. The preview was taken back.", "Don't apply it again unless they say so.");
                }
                else
                    res = Fail(PreviewKind, AgentResult.Codes.Denied, "The person chose Skip, but the steps stayed in place: " + problem, "Ask the person to take them back with Ctrl+Z in Unity.");
                res.data = D(("applied", false), ("taken_back", problem == null));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Avistry] Taking back the preview failed: " + ex.GetType().Name + " " + Scrub(ex.Message));
                res = Fail(PreviewKind, AgentResult.Codes.Denied, "The person chose Skip, but taking the steps back failed.", "Ask the person to use Ctrl+Z in Unity.");
            }
            req.result = Clean(res);
        }

        // The steps wait on a card the person can edit: untick what they do not want, then Run or Cancel.
        static AgentResult RequestPlan(AgentArgs a)
        {
            const string action = PlanKind;
            var bad = CheckSteps(action, a.steps) ?? OpenRequestFail(action);
            if (bad != null) return bad;
            var steps = a.steps.Select(ClonePlanStep).ToArray();
            string label = string.IsNullOrEmpty(a.name) ? Loc.F("{0} steps", steps.Length) : Clip(a.name);
            var rows = new string[steps.Length];
            var ticks = new bool[steps.Length];
            for (int i = 0; i < steps.Length; i++) { rows[i] = StepWords(i, steps[i]); ticks[i] = true; }
            bad = MakeReviewedPlan(steps, out var review);
            if (bad != null) return bad;
            if (review != null)
                for (int i = 0; i < steps.Length; i++)
                {
                    rows[i] = string.Join(" · ", review.entries[i].Rows);
                    ticks[i] = review.entries[i].HasChange;
                }
            var work = new PendingWork
            {
                kind = PlanKind, label = label, steps = steps, name = a.name, review = review,
                card = new TrustCard { rows = rows, ticks = ticks, enabled = review == null ? null : (bool[])ticks.Clone() },
            };
            return BeginRequest(work, Say("Your AI helper suggests {0}: {1}. Untick any step you don't want, then Run.", Loc.F("{0} steps", steps.Length), label), null,
                "Waiting for the person to tick the steps and click Run in Unity.", D(("steps", steps.Length)));
        }

        // Numbered references ("$1.id") count steps in the batch that runs, so they follow the steps that stay.
        static string RemapRefs(int original, AgentArgs step, int[] map, AgentArgs[] all, bool[] ticks)
        {
            string problem = null;
            string Fix(string s)
            {
                if (!IsRef(s)) return s;
                string body = s.Substring(1);
                int dot = body.IndexOf('.');
                string token = dot < 0 ? body : body.Substring(0, dot);
                string rest = dot < 0 ? "" : body.Substring(dot);
                bool numeric = int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int k);
                if (!numeric)
                {
                    k = -1;
                    for (int j = 0; j < all.Length; j++) if (all[j]?.stepAs == token) { k = j; break; }
                }
                if (k < 0 || k >= all.Length) return s;
                if (!ticks[k])
                {
                    problem ??= $"Step {original + 1} uses the result of step {k + 1}, which is not ticked. Tick step {k + 1} too, or untick this one.";
                    return s;
                }
                return numeric ? "$" + map[k] + rest : s;
            }
            foreach (var f in typeof(AgentArgs).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (f.Name == "stepAs") continue;
                if (f.FieldType == typeof(string)) f.SetValue(step, Fix((string)f.GetValue(step)));
                else if (f.FieldType == typeof(string[]) && f.GetValue(step) is string[] arr)
                    for (int k = 0; k < arr.Length; k++) arr[k] = Fix(arr[k]);
            }
            return problem;
        }

        static AgentResult ExecutePlan(AvatarTextureWindow w, PendingWork work)
        {
            const string action = PlanKind;
            if (work.steps == null || work.card == null) return Fail(action, AgentResult.Codes.Expired, "The plan was dropped when Unity reloaded its scripts.", "Ask again.");
            var steps = work.steps;
            var ticks = work.card.ticks;
            if (work.card.enabled != null)
                ticks = ticks.Select((tick, i) => tick && work.card.enabled[i]).ToArray();
            var map = new int[steps.Length];
            var ran = new List<object>();
            var skipped = new List<object>();
            for (int i = 0; i < steps.Length; i++)
            {
                map[i] = ran.Count;
                if (ticks[i]) ran.Add(i); else skipped.Add(i);
            }
            var data = D(("ran", ran), ("skipped", skipped));
            if (ran.Count == 0)
            {
                var none = Done(action, data, null);
                none.message = "Nothing was ticked, so nothing ran.";
                return none;
            }
            var chosen = new List<AgentArgs>();
            var chosenReview = work.review == null ? null : new List<ReviewedStep>();
            if (work.review != null)
            {
                var invalid = ValidateReviewedPlan(work.review, steps, ticks);
                if (invalid != null) return invalid;
            }
            for (int i = 0; i < steps.Length; i++)
            {
                if (!ticks[i]) continue;
                var step = ClonePlanStep(steps[i]);
                string problem = RemapRefs(i, step, map, steps, ticks);
                if (problem != null)
                {
                    var f = Invalid(action, problem, "Nothing ran. Ask the person again with a plan where the steps do not depend on each other.");
                    f.data = data;
                    return f;
                }
                chosen.Add(step);
                chosenReview?.Add(work.review.entries[i]);
            }
            AgentResult res;
            s_personRuns = true;
            try
            {
                Func<int, AgentArgs, AgentResult> guard = chosenReview == null
                    ? null
                    : (i, step) => CheckReviewedStep(work.review, chosenReview[i], step);
                res = EditBatch(new AgentArgs { action = "batch", steps = chosen.ToArray(), name = work.name }, guard);
            }
            finally
            {
                s_sceneEditApproval = default;
                s_personRuns = false;
            }
            if (res.data is Dictionary<string, object> batch)
            {
                // The batch numbers its steps from 0 again; give them back their place in the person's list.
                if (batch.TryGetValue("steps", out var list) && list is List<object> results)
                    foreach (var item in results)
                        if (item is Dictionary<string, object> d && d.TryGetValue("step", out var n) && n is int at && at >= 0 && at < ran.Count) d["step"] = ran[at];
                data["batch"] = batch;
            }
            AgentResult outcome;
            if (res.ok)
            {
                if (chosenReview != null)
                    RememberReviewedPlan(work, chosenReview.ToArray(), ran.Cast<int>().Select(i => steps[i]).ToArray(), res.undo);
                outcome = Done(action, data, res.changed != null && res.changed.Length > 0 ? res.changed[0] : null);
                outcome.undo = res.undo;
                outcome.check = res.check;
                outcome.warning = res.warning;
            }
            else
            {
                outcome = Fail(action, res.code, res.message, res.hint);
                outcome.data = data;
                outcome.nearest = res.nearest;
                outcome.retryAfter = res.retryAfter;
            }
            return outcome;
        }
    }
}

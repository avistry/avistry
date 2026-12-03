using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The module side of the helper: the shared avatar, the avatar's file allowance, batch and overview.
    internal static partial class AgentApi
    {
        // The avatar module actions work on: the shared current avatar, or the Textures target's avatar.
        internal static Transform CurrentRoot()
        {
            var root = AvistryContext.CurrentAvatar;
            if (root != null) return root;
            var w = Window();
            return w != null ? w.AutoAvatarRoot() : null;
        }

        static bool RequireAvatar(string action, out Transform root, out AgentResult fail)
        {
            root = CurrentRoot();
            fail = root == null
                ? Fail(action, AgentResult.Codes.NoTarget, "No avatar is chosen yet.", "Use avistry_read avatars, then avistry_edit set_avatar.")
                : null;
            return root != null;
        }

        internal static string AvatarKeyOf(Transform root)
        {
            if (root == null) return null;
            var d = Vrc.DescriptorOn(root);
            return FeatureCopies.AvatarKey(d != null ? d : root);
        }

        static AgentResult NeedsFiles(string action, Transform root) =>
            AgentAccess.AvatarFilesAllowed(AvatarKeyOf(root)) ? null :
            Fail(action, AgentResult.Codes.NeedsApproval, $"The person has not allowed Avistry's own files for {root.name} yet.",
                "Use avistry_request allow_avatar_files once, then try again.");

        static Component DescriptorOrFail(string action, Transform root, out AgentResult fail)
        {
            var d = Vrc.DescriptorOn(root);
            fail = d == null
                ? Fail(action, AgentResult.Codes.Unsupported, $"{root.name} has no VRChat avatar descriptor, so it has no switches.", "Check that the VRChat SDK is installed and the avatar is set up.")
                : null;
            return d;
        }

        static string AvatarId(Transform t) => GlobalObjectId.GetGlobalObjectIdSlow(t.gameObject).ToString();

        static List<Transform> SceneAvatars()
        {
            var list = new List<Transform>();
            foreach (var d in Vrc.FindDescriptors())
                if (d != null && d.gameObject.scene.IsValid() && !list.Contains(d.transform)) list.Add(d.transform);
            return list;
        }

        static AgentResult ReadAvatars(AgentArgs a)
        {
            var current = CurrentRoot();
            var list = new List<object>();
            var avatars = SceneAvatars();
            foreach (var t in avatars)
                list.Add(D(("avatar", t.name), ("avatar_id", AvatarId(t)), ("current", t == current),
                    ("files_allowed", AgentAccess.AvatarFilesAllowed(AvatarKeyOf(t)))));
            if (current != null && !avatars.Contains(current))
                list.Add(D(("avatar", current.name), ("avatar_id", AvatarId(current)), ("current", true),
                    ("files_allowed", AgentAccess.AvatarFilesAllowed(AvatarKeyOf(current)))));
            return AgentResult.Ok(a.action, list);
        }

        static AgentResult EditSetAvatar(AvatarTextureWindow open, AgentArgs a)
        {
            var all = SceneAvatars();
            Transform pick;
            if (!string.IsNullOrEmpty(a.avatarId)) pick = all.FirstOrDefault(t => AvatarId(t) == a.avatarId);
            else if (!string.IsNullOrEmpty(a.avatar))
            {
                var named = all.Where(t => string.Equals(t.name, a.avatar, StringComparison.OrdinalIgnoreCase)).ToList();
                if (named.Count > 1) return Invalid(a.action, $"More than one avatar is called “{a.avatar}”.", "Use avatar_id from avistry_read avatars.");
                pick = named.FirstOrDefault();
            }
            else return Invalid(a.action, "Give avatar or avatar_id.", "Use avistry_read avatars for the names.");
            if (pick == null) return Fail(a.action, AgentResult.Codes.NotFound, "No avatar in the open scenes matches.", "Use avistry_read avatars for the names.");
            if (pick == AvistryContext.CurrentAvatar) return Done(a.action, D(("avatar", pick.name)), null);
            return InScope(open, null, EditAnswers(null), () =>
            {
                AvistryContext.SetCurrentAvatar(pick);
                AgentAccess.Log("Chose the avatar " + pick.name);
                AgentLive.Touch("avatar", pick.name, "Chose the avatar " + pick.name);
                return Done(a.action, D(("avatar", pick.name)), "Chose the avatar " + pick.name);
            });
        }

        // One call for the start of a session: where things stand in every module, and the pinned notes.
        static AgentResult ReadOverview(AgentArgs a)
        {
            var w = Window();
            var root = CurrentRoot();
            var data = D();
            // The last session's handoff comes first: it says where to pick up.
            if (root != null && SafeSummary(() => HandoffData(root)) is Dictionary<string, object> handoff && !handoff.ContainsKey("error")) data["handoff"] = handoff;
            foreach (var kv in D(
                ("access", AccessWord()),
                ("avatar", root != null ? root.name : null),
                ("avatar_files_allowed", root != null && AgentAccess.AvatarFilesAllowed(AvatarKeyOf(root))),
                ("textures", w == null ? null : D(
                    ("window_open", true),
                    ("target", TargetData(w)),
                    ("layer_count", w.AutoRecipe != null ? w.AutoRecipe.layers.Count : 0),
                    ("selection_count", w.AutoSelection.Count),
                    ("unsaved", w.AutoUnsaved))))) data[kv.Key] = kv.Value;
            if (root != null)
            {
                data["avatar_id"] = SceneObjectId(root);
                data["switches"] = SafeSummary(() => FeatureSummary(root));
                data["performance"] = SafeSummary(() => PerfSummary(root));
                data["upload_check"] = SafeSummary(() => UploadSummary(root));
                data["notes"] = SafeSummary(() => NotesSummary(root, (a.query ?? "") + " " + (w?.AutoRenderer != null ? w.AutoRenderer.name : "")));
            }
            data["next"] = root == null ? "Choose an avatar: avistry_read avatars, then avistry_edit set_avatar."
                : "Use avistry_read avatar_inspect for scene objects and blend shapes, or actions for the full list. Read pinned notes before editing.";
            return AgentResult.Ok(a.action, data);
        }

        // One module failing to read must not hide the others.
        static object SafeSummary(Func<object> read)
        {
            try { return read(); }
            catch (Exception ex)
            {
                Debug.LogWarning("[Avistry] The AI helper overview could not read a module: " + ex.GetType().Name + " " + Scrub(ex.Message));
                return D(("error", "Could not read this part right now."));
            }
        }

        // Runs edit steps as one Undo step. Any failing step rolls back the steps before it; dry_run always rolls back.
        static AgentResult EditBatch(AgentArgs a, Func<int, AgentArgs, AgentResult> beforeStep = null)
        {
            const string action = "batch";
            if (s_batchDepth > 0) return Invalid(action, "A batch can't hold another batch.");
            var steps = a.steps;
            if (steps == null || steps.Length == 0) return Invalid(action, "Give steps: a list of edit actions, each like {\"action\": \"add_layer\", \"kind\": \"hsl\"}.");
            if (steps.Length > AgentArgs.MaxBatchSteps) return Fail(action, AgentResult.Codes.TooLarge, $"At most {AgentArgs.MaxBatchSteps} steps in one batch.", "Split it into several batches.");
            for (int i = 0; i < steps.Length; i++)
            {
                string s = (steps[i]?.action ?? "").Trim();
                if (s.Length == 0) return Invalid(action, $"Step {i} has no action.");
                if (NotAStep(s))
                    return Invalid(action, $"Step {i}: {s} can't run inside a batch.");
                if (beforeStep == null && (Find(Kind.Edit, s)?.Has(Rule.ReviewedPlanOnly) ?? false))
                    return Fail(action, AgentResult.Codes.NeedsApproval, "Avatar scene edits require a reviewed plan.",
                        "Send literal steps to avistry_request plan.");
                // Undo can't take back new files, so a dry run that makes them would leave them behind.
                if ((a.dryRun ?? false) && KeepsFiles(s))
                    return Invalid(action, $"Step {i}: {s} makes files, so it can't be part of a dry run.");
                string name = steps[i].stepAs;
                if (!string.IsNullOrEmpty(name) && (name.All(char.IsDigit) || steps.Take(i).Any(x => x?.stepAs == name)))
                    return Invalid(action, $"Step {i}: \"step_name\": \"{Clip(name)}\" must be a unique word that is not a number.");
            }
            var w = Window();
            // A plan the person ran with their own click is not held back by the helper's pause or rate limit.
            if (!s_personRuns)
            {
                var busy = BusyCheck(action, w);
                if (busy != null) return busy;
                if (!TakeWriteSlot()) return TooFast(action);
            }
            bool dry = a.dryRun ?? false;
            string label = string.IsNullOrEmpty(a.name) ? $"{steps.Length} steps" : Clip(a.name);
            var results = new List<object>();
            var named = new Dictionary<string, Dictionary<string, object>>();
            AgentResult failed = null;
            int failedAt = -1;
            s_quiet = dry;
            try
            {
            AgentResult res = InScope(w, label, EditAnswers(null), () =>
            {
                int group = s_scopeGroup;
                s_batchDepth++;
                AgentLive.BeginBatch(label, steps.Length);
                try
                {
                    for (int i = 0; i < steps.Length; i++)
                    {
                        var step = steps[i];
                        step.action = step.action.Trim();
                        AgentLive.Step(i);
                        AgentResult r;
                        try
                        {
                            r = ResolveRefs(i, step, named) ?? AgentAccess.Gate(step.action, true) ?? beforeStep?.Invoke(i, step)
                                ?? Invoke(Kind.Edit, step.action, step)
                                ?? Fail(step.action, AgentResult.Codes.Unsupported, "This tool has no action called that.", "Check the action word.");
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning("[Avistry] An AI helper batch step failed: " + ex.GetType().Name + " " + Scrub(ex.Message));
                            r = Fail(step.action, AgentResult.Codes.Unsupported, "Something went wrong while running this step.");
                        }
                        if (r.pending) r = Fail(step.action, AgentResult.Codes.Unsupported, "A step that asks the person can't run inside a batch.");
                        Suggest(Kind.Edit, step, r);
                        results.Add(StepData(i, r, step.stepAs));
                        if (!r.ok) { failedAt = i; failed = r; break; }
                        var stepData = r.data as Dictionary<string, object>;
                        named[i.ToString()] = stepData;
                        if (!string.IsNullOrEmpty(step.stepAs)) named[step.stepAs] = stepData;
                    }
                }
                finally
                {
                    s_batchDepth--;
                    AgentLive.EndBatch();
                }
                if (failedAt >= 0 || dry)
                {
                    Undo.FlushUndoRecordObjects();
                    Undo.RevertAllDownToGroup(group);
                    if (w != null) w.AutoSettle();
                    FeatureScanner.Invalidate();
                }
                var data = D(("steps", results), ("rolled_back", failedAt >= 0 || dry));
                if (failedAt >= 0)
                {
                    var f = Fail(action, failed.code, $"Step {failedAt} failed, so nothing was changed: {Scrub(failed.message)}", "Fix that step and send the batch again.");
                    f.data = data;
                    f.nearest = failed.nearest;
                    f.retryAfter = failed.retryAfter;
                    return f;
                }
                return Done(action, data, dry ? null : $"Ran {steps.Length} steps: {label}");
            });
            return res;
            }
            finally { s_quiet = false; }
        }

        static Dictionary<string, object> StepData(int i, AgentResult r, string stepAs)
        {
            var d = D(("step", i), ("action", r.action), ("ok", r.ok));
            if (!string.IsNullOrEmpty(stepAs)) d["step_name"] = stepAs;
            if (r.ok)
            {
                if (r.data != null) d["data"] = r.data;
                if (r.warning != null) d["warning"] = r.warning;
            }
            else
            {
                d["code"] = r.code; d["message"] = Scrub(r.message); d["hint"] = Scrub(r.hint);
                if (r.nearest != null) d["nearest"] = r.nearest;
                if (r.tryCall != null) d["try"] = r.tryCall;
            }
            return d;
        }
    }
}

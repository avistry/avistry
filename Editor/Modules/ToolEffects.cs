using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    /// <summary>
    /// What each installed community tool will do to one avatar at upload, in build order, plus the conflicts from
    /// ToolUsage. Read only. The order comes from each tool's VRChat build callback order as read in its source for the
    /// verified version; for another version, or where the source left it open, the step says the order is not known.
    /// </summary>
    internal static class ToolEffects
    {
        internal sealed class Step
        {
            internal string tool;          // CommunityTools id, or "vrchat" for the SDK's own last step
            internal string name;
            internal int? callbackOrder;   // VRChat build callback order; null when not known for the installed version
            internal int place;            // 1, 2, 3 ... in build order; 0 when the order is not known
            internal bool sharedPlace;     // another step has the same place and which of them runs first is not known
            internal bool atUpload;        // false for tools that never do anything at upload
            internal bool acts;            // ToolUsage.Acts: it will change this avatar's upload
            internal string sentence;
            internal string orderNote;     // why the order is not known or shared; null otherwise
            internal Component[] components = Array.Empty<Component>();
        }

        internal sealed class Report
        {
            internal ToolUsage usage;
            internal readonly List<Step> steps = new List<Step>();
            internal IReadOnlyList<ToolUsage.Conflict> Conflicts => usage.conflicts;
        }

        static ToolUsage s_lastUsage;
        static Report s_last;

        /// <summary>The upload steps for this avatar; cached with ToolUsage.Of, so it is cheap to call from OnGUI.</summary>
        internal static Report Of(Transform root)
        {
            var usage = ToolUsage.Of(root);
            if (s_last != null && ReferenceEquals(s_lastUsage, usage)) return s_last;
            var report = new Report { usage = usage };
            if (root != null)
                foreach (var t in CommunityTools.All)
                    if (t.Ready) report.steps.Add(StepFor(t, usage));
            if (root != null && usage.vrchatSdk) report.steps.Add(Strip(usage));
            Order(report.steps);
            s_lastUsage = usage;
            s_last = report;
            return report;
        }

        static Step StepFor(CommunityTools.Tool t, ToolUsage u)
        {
            var s = new Step { tool = t.Id, name = t.Name, atUpload = t.AtUpload, acts = t.Acts(u), sentence = Loc.T(t.Effect) };
            var on = u.On(t.Id);
            s.components = new Component[on.Count];
            for (int i = 0; i < on.Count; i++) s.components[i] = on[i];
            t.Shape(s, u, on);
            return s;
        }

        static Step Strip(ToolUsage u)
        {
            // Modular Avatar replaces the SDK's own clean-up with one that runs last; without it the SDK's order was not read.
            bool ma = CommunityTools.IsVerified(CommunityTools.ModularAvatar);
            return new Step
            {
                tool = "vrchat", name = "VRChat SDK", atUpload = true, acts = true, callbackOrder = ma ? int.MaxValue : (int?)null,
                sentence = Loc.T("At upload: removes the tools' editor-only components, so none of them is uploaded. Their results stay."),
            };
        }

        static void Order(List<Step> steps)
        {
            steps.Sort((a, b) =>
            {
                int k = Key(a).CompareTo(Key(b));
                return k != 0 ? k : Sub(a).CompareTo(Sub(b));
            });
            int place = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                if (!s.atUpload) { s.orderNote = Loc.T("Does nothing at upload."); continue; }
                if (s.callbackOrder == null) { s.orderNote = Loc.T("Order not known."); continue; }
                var prev = i > 0 ? steps[i - 1] : null;
                if (prev != null && prev.callbackOrder == s.callbackOrder && Sub(prev) == Sub(s))
                {
                    s.place = prev.place;
                    s.sharedPlace = prev.sharedPlace = true;
                    s.orderNote = prev.orderNote = Loc.T("Order not known: runs at the same point as another tool.");
                }
                else s.place = ++place;
            }
        }

        // Steps with a known order first, then the unknown ones, then the tools that do nothing at upload.
        static long Key(Step s) => !s.atUpload ? long.MaxValue : s.callbackOrder ?? long.MaxValue - 1;

        // Inside NDMF's first step VRCQuestTools runs before Modular Avatar (its own BeforePlugin), NDMF starts both.
        static int Sub(Step s) => CommunityTools.Find(s.tool)?.BuildRank ?? 3;
    }
}

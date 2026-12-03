using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The Before you upload rows about community tools. Reads only; every row appears only when it applies, so an
    // avatar without these tools gets no extra rows.
    internal static class UploadCheckTools
    {
        // Tools that are switched off for uploads, tools that fight each other, and a Quest setup in a PC project.
        internal static void Add(List<UploadItem> items, Transform root, FeatureGraph graph, bool androidProject)
        {
            ToolUsage u;
            try { u = ToolUsage.Of(root); }
            catch (Exception e)
            {
                Debug.LogWarning("[Avistry] The upload check could not read the community tools on this avatar: " + e.Message);
                return;
            }

            foreach (var c in u.conflicts)
            {
                // Check already says so in its "sdk.none" row.
                if (c.code == "no_vrchat_sdk") continue;
                var item = new UploadItem
                {
                    code = "tools." + c.code,
                    group = c.Priority,
                    text = c.Text(owner => Switches(graph, owner)),
                };
                var select = Alive(c.select);
                if (select.Length > 0)
                {
                    item.actLabel = Loc.T("Select");
                    item.act = () => Selection.objects = select;
                }
                items.Add(item);
            }

            if (!androidProject && u.Quest == ToolUsage.QuestState.Converts && !u.QuestTargetUnreadable)
                items.Add(new UploadItem
                {
                    code = "tools.quest_pc", group = StudioGUI.Priority.GoodToKnow,
                    text = Loc.T("VRCQuestTools is set up on this avatar. Switch the build target to Android to upload the Quest version."),
                });
        }

        // The Quest-shader row reads differently when VRCQuestTools converts the materials at upload.
        internal static UploadItem Quest(UploadItem row, Transform root, int quest)
        {
            if (!CommunityTools.IsReady(CommunityTools.QuestTools)) return row;
            ToolUsage u;
            try { u = ToolUsage.Of(root); } catch (Exception) { return row; }

            if (u.Quest == ToolUsage.QuestState.NotSetUp)
            {
                var avatar = root.gameObject;
                row.menuLabel = Loc.T("Set up in VRCQuestTools");
                row.menuAct = host => CommunityTools.OpenLater(CommunityTools.QuestTools, avatar, ok =>
                {
                    if (!ok) host?.NavShell?.Toast(Loc.T("VRCQuestTools did not open. Select the avatar, then use Tools > VRCQuestTools > Setup Avatar for Mobile."), MessageType.Warning);
                });
                return row;
            }
            // With Apply on Build off the converter does not run; the NDMF row already says so, so this one stays red.
            if (u.Quest == ToolUsage.QuestState.NdmfOff || u.QuestTargetUnreadable) return row;
            if (u.Quest == ToolUsage.QuestState.ForcedPc)
            {
                row.text += " " + Loc.T("VRCQuestTools is set to PC on this avatar (Platform Target Settings), so it does not convert them.");
                return row;
            }
            // A new code: a code prefixed "perf.quest" reads as an upload blocker.
            row.code = "perf.quest.tools";
            row.group = StudioGUI.Priority.GoodToKnow;
            row.text = quest == 1
                ? Loc.T("VRCQuestTools turns 1 material into a Quest material when you upload.")
                : Loc.F("VRCQuestTools turns {0} materials into Quest materials when you upload.", quest);
            return row;
        }

        // Tools whose package is here but whose code does not load. Their components then show as missing scripts.
        internal static List<CommunityTools.Tool> NotLoading()
        {
            var list = new List<CommunityTools.Tool>();
            try
            {
                foreach (var t in CommunityTools.All)
                    if (t.Found && !t.Compiled) list.Add(t);
            }
            catch (Exception) { }
            return list;
        }

        internal static string Problem(CommunityTools.Tool t) => Loc.F("{0}: {1}", t.Name, CommunityTools.Problem(t));

        // Added to the missing-scripts row; the link is likely, not proven, because a missing script has no type to check.
        internal static string MissingScriptsCause(List<CommunityTools.Tool> broken)
        {
            if (broken.Count == 0) return null;
            var parts = new List<string>();
            foreach (var t in broken) parts.Add(Problem(t));
            parts.Add(Loc.T("A tool that does not load often causes missing scripts."));
            return string.Join(" ", parts);
        }

        internal static void AddNotLoading(List<UploadItem> items, List<CommunityTools.Tool> broken)
        {
            foreach (var t in broken)
                items.Add(new UploadItem
                {
                    code = "tools.not_loading." + t.Id, group = StudioGUI.Priority.GoodToKnow, text = Problem(t),
                    goLabel = Loc.T("Show"), module = AvistryContext.Modules,
                });
        }

        // One line per tool that changes this avatar at upload, in build order, for the At upload card. Null when no
        // tool does. ndmf is true when NDMF runs here, so the card can offer its console.
        internal static List<string> AtUpload(Transform root, out bool ndmf)
        {
            ndmf = false;
            ToolEffects.Report report;
            try { report = ToolEffects.Of(root); }
            catch (Exception e)
            {
                Debug.LogWarning("[Avistry] The upload check could not read what the community tools do at upload: " + e.Message);
                return null;
            }
            var lines = new List<string>();
            bool any = false;
            int number = 0, lastPlace = 0;
            foreach (var s in report.steps)
            {
                if (!s.atUpload || !s.acts) continue;
                if (s.tool != "vrchat") any = true;
                if (s.tool == CommunityTools.Ndmf) ndmf = true;
                // Renumbered over the shown steps only; two steps at the same point keep one number.
                string head;
                if (s.place > 0)
                {
                    if (s.place != lastPlace) { number++; lastPlace = s.place; }
                    head = number + ". " + s.name;
                }
                else head = "• " + s.name;
                string line = Loc.F("{0}: {1}", head, s.sentence);
                if (!string.IsNullOrEmpty(s.orderNote)) line += " " + s.orderNote;
                lines.Add(line);
            }
            return any ? lines : null;
        }

        // Switches that tool builds at upload, from the scan Check already made; 0 when Animations & Toggles is off.
        static int Switches(FeatureGraph graph, string owner)
        {
            if (graph == null) return 0;
            int n = 0;
            foreach (var f in graph.features)
                if (f.builtAtUpload && f.ownerName == owner && (f.kind == FeatureKind.Switch || f.kind == FeatureKind.Slider || f.kind == FeatureKind.PickOne)) n++;
            return n;
        }

        static UnityEngine.Object[] Alive(UnityEngine.Object[] objects)
        {
            var list = new List<UnityEngine.Object>();
            if (objects != null) foreach (var o in objects) if (o != null) list.Add(o);
            return list.ToArray();
        }
    }
}

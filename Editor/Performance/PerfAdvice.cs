using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class PerfAdviceItem
    {
        internal int severity;   // 0 note, 1 nice to have, 2 worth fixing, 3 fix first
        internal string title, detail;
        internal string[] tools; // CommunityTools ids
        internal int metric = -1; // PerfMetric whose components the Select button picks, or -1
        // For a metric card: the platform, the measured value and the value that reaches the goal, so the header can show the numbers.
        internal bool mobile;
        internal float value, target;
        internal bool questShaders; // draw the list of materials that need a Quest shader
        internal bool selectModels; // draw Select model files (the Read/Write card)
        // An optional jump to another module's page, drawn as a button under the text.
        internal string linkModule, linkPage, linkFocus, linkLabel;
        // The optimiser Add puts on the avatar root (CommunityTools.Aao or CommunityTools.D4rk), or null when there is nothing to add.
        internal string setupTool;
        // The tool button's own label and tooltip when it sets the tool up rather than only opening it; null for Open.
        internal string toolLabel, toolTip;
        // Texture memory under Avatar Optimizer's Max Texture Size: the cap in pixels and the estimate after it; 0 without one.
        internal int uploadCap;
        internal float atUpload;
        // The Android count is what VRCQuestTools' converter keeps, so the header says so.
        internal bool afterQuestTools;

        internal StudioGUI.Priority Priority => (StudioGUI.Priority)Math.Max(0, Math.Min(3, severity));
    }

    internal enum PerfCardAction { None, AddOptimiser, OpenTool, ShowTextures, Select, SelectModels, Link }

    // Each problem says what to do and which community tool does it. Avistry changes the avatar here only when the
    // person confirms Add, which puts a tool's editor-only component on the avatar root.
    internal static class PerfAdvice
    {
        static readonly Lazy<MethodInfo> s_d4rkDefault = new Lazy<MethodInfo>(() =>
            Vrc.FindType("d4rkpl4y3r.AvatarOptimizer.AvatarOptimizerSettings")?.GetMethod("GetValue",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null));

        internal static List<PerfAdviceItem> Build(PerfReport rep, bool android)
        {
            var list = new List<PerfAdviceItem>();
            var usage = ToolUsage.ForPerformance(rep.root);
            int cap = usage.UploadCap;
            var projection = cap > 0 && (rep.RankOf(PerfMetric.TextureMemory, false) > PerfRank.Good
                || android && rep.RankOf(PerfMetric.TextureMemory, true) > PerfRank.Good)
                ? PerfTextures.SimulateUploadCap(rep.textures, rep.includeSwaps, cap) : null;

            if (rep.noReadWrite.Count > 0)
            {
                string names = string.Join(", ", rep.noReadWrite.Take(3).Select(m => m.name));
                list.Add(new PerfAdviceItem
                {
                    severity = 2,
                    title = rep.noReadWrite.Count == 1 ? Loc.T("Read/Write is off on 1 part: VRChat ranks this avatar Very Poor") : Loc.F("Read/Write is off on {0} parts: VRChat ranks this avatar Very Poor", rep.noReadWrite.Count),
                    detail = Loc.F("Select the model file, tick Read/Write on its Model tab and press Apply. Meshes: {0}", names),
                    selectModels = true,
                });
            }

            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                AddMetric(list, rep, m, false, usage, cap, projection);
                if (android) AddMetric(list, rep, m, true, usage, cap, projection);
            }

            if (android) AddAndroid(list, rep, usage);
            AddAnimator(list, rep.animator, usage);

            list.Sort((a, b) => b.severity.CompareTo(a.severity));
            return list;
        }

        // The card's leading button. Add and the tool button go on one card each, so a caller says whether they are free here
        // (addFree is item == AddCard(rep, advanced); the window's simple mode can still move Add to another card);
        // hasSelection says whether the metric has anything to select.
        internal static PerfCardAction MainAction(PerfAdviceItem item, bool addFree, bool toolFree, bool hasSelection)
        {
            if (item.setupTool != null && addFree) return PerfCardAction.AddOptimiser;
            // A card with its own tool action (Set up) keeps its button even after another card took the tool slot.
            if (item.tools != null && item.tools.Length > 0 && (toolFree || item.toolLabel != null)) return PerfCardAction.OpenTool;
            if (item.metric == (int)PerfMetric.TextureMemory) return PerfCardAction.ShowTextures;
            if (hasSelection) return PerfCardAction.Select;
            if (item.selectModels) return PerfCardAction.SelectModels;
            return !string.IsNullOrEmpty(item.linkModule) ? PerfCardAction.Link : PerfCardAction.None;
        }

        // The one card that gets Add: the first that has an optimiser to add and is worth showing.
        internal static PerfAdviceItem AddCard(PerfReport rep, bool advanced) =>
            rep.advice.Find(a => a.setupTool != null && (advanced || a.severity > 0));

        static void AddMetric(List<PerfAdviceItem> list, PerfReport rep, PerfMetric m, bool mobile, ToolUsage usage,
            int cap, PerfTextures.WhatIf projection)
        {
            var rank = rep.RankOf(m, mobile);
            if (rank <= PerfRank.Good) return;
            float v = rep.Value(m, mobile);
            var goal = PerfLimits.Goal;
            float target = PerfLimits.Of(m, mobile)[(int)goal];
            if (m == PerfMetric.BoundsSize) target = PerfLimits.BoundsLimit(rep.boundsSize, (int)goal, out v);
            bool afterQuest = mobile && PerfAndroid.KeptByQuestTools(rep, m);
            string platform = afterQuest ? Loc.T("Android after VRCQuestTools") : mobile ? Loc.T("Android") : Loc.T("PC");
            var (hint, tools) = Hint(m, mobile);
            // At or under the goal is only good to know; the rest keeps its usual weight.
            int severity = rank <= goal ? 0 : rank == PerfRank.VeryPoor ? 3 : rank == PerfRank.Poor ? 2 : 1;
            var job = JobOf(m);
            string handled = HandledBy(usage, job, out string off);
            float after = projection == null ? v : mobile ? projection.mobileAfter : projection.pcAfter;
            bool uploadCapApplies = job == Job.Textures && after < v - 0.0001f;
            if (uploadCapApplies) handled = Name(CommunityTools.Aao);
            if (handled != null)
            {
                severity = Math.Max(0, severity - 1);
                hint = Loc.F("{0} can reduce this count at upload. The current count is measured before it runs.", handled) + " " + hint;
            }
            else if (off != null) hint = off + " " + hint;
            var item = new PerfAdviceItem
            {
                severity = severity,
                title = Loc.F("{0}: {1} on {2} ({3}, {4} is {5})", PerfLimits.Name(m), PerfLimits.RankName(rank), platform, PerfLimits.Format(m, v), PerfLimits.RankName(goal), PerfLimits.Format(m, target)),
                detail = hint,
                tools = tools,
                metric = (int)m,
                mobile = mobile, value = v, target = target, afterQuestTools = afterQuest,
                setupTool = handled == null && off == null ? SetupFor(rep, usage, job) : null,
            };
            if (uploadCapApplies)
            {
                item.uploadCap = cap;
                item.atUpload = after;
                if (PerfLimits.RankOf(m, item.atUpload, mobile) <= goal) item.severity = 0;
            }
            list.Add(item);
        }

        // What an optimiser does at upload, so each count is checked against the switch that covers it.
        enum Job { None, Merge, StaticMeshes, Bones, PhysBones, Animator, Textures }

        static Job JobOf(PerfMetric m)
        {
            switch (m)
            {
                case PerfMetric.SkinnedMeshes:
                case PerfMetric.MaterialSlots: return Job.Merge;
                case PerfMetric.Meshes: return Job.StaticMeshes;
                case PerfMetric.Bones: return Job.Bones;
                case PerfMetric.PhysBones: return Job.PhysBones;
                case PerfMetric.TextureMemory: return Job.Textures;
                default: return Job.None;
            }
        }

        /// <summary>The tools on the avatar that will trim this count at upload, by name; null when none will.</summary>
        internal static string HandledBy(PerfReport rep, PerfMetric m) => HandledBy(rep, m, false);

        internal static string HandledBy(PerfReport rep, PerfMetric m, bool mobile)
        {
            var usage = ToolUsage.ForPerformance(rep?.root);
            if (m != PerfMetric.TextureMemory) return HandledBy(usage, JobOf(m), out _);
            int cap = usage.UploadCap;
            if (rep == null || cap <= 0) return null;
            var projection = PerfTextures.SimulateUploadCap(rep.textures, rep.includeSwaps, cap);
            float saved = mobile ? projection.mobileBefore - projection.mobileAfter : projection.pcBefore - projection.pcAfter;
            return saved > 0.0001f ? Name(CommunityTools.Aao) : null;
        }

        // A switch that cannot be read counts as on, as it did before switches were read; off then names the first
        // tool that is here but has the job's switch turned off.
        static string HandledBy(ToolUsage u, Job job, out string off)
        {
            off = null;
            if (job == Job.None || job == Job.Textures) return null;
            string names = null, offLine = null;
            void Add(string id) { names = names == null ? CommunityTools.NameOf(id) : names + ", " + CommunityTools.NameOf(id); }
            void Check(string id, bool? on, string switchName)
            {
                if (on != false) Add(id);
                else offLine ??= Loc.F("{0} is on this avatar, but its {1} switch is off.", CommunityTools.NameOf(id), switchName);
            }

            if (u.aaoTraceAndOptimize != null && u.Acts(CommunityTools.Aao))
                switch (job)
                {
                    case Job.Merge: Check(CommunityTools.Aao, u.aaoMergeSkinnedMesh, "Merge Skinned Mesh"); break;
                    case Job.Bones: Check(CommunityTools.Aao, u.aaoRemoveUnusedObjects, "Remove Unused Objects"); break;
                    case Job.PhysBones: Check(CommunityTools.Aao, u.aaoOptimizePhysBone, "Optimize PhysBone"); break;
                    case Job.Animator: Check(CommunityTools.Aao, u.aaoOptimizeAnimator, "Optimize Animator"); break;
                }
            if (u.Acts(CommunityTools.D4rk))
            {
                switch (job)
                {
                    case Job.Merge: CheckD4rk(D4rkSetting(u.d4rkMergeSkinnedMeshes, "MergeSkinnedMeshes"), "Merge Skinned Meshes"); break;
                    case Job.StaticMeshes:
                        var merge = D4rkSetting(u.d4rkMergeSkinnedMeshes, "MergeSkinnedMeshes");
                        if (merge == false) CheckD4rk(merge, "Merge Skinned Meshes");
                        else if (merge == true) CheckD4rk(D4rkSetting(u.d4rkMergeStaticMeshesAsSkinned, "MergeStaticMeshesAsSkinned"),
                            "Merge Static Meshes as Skinned");
                        break;
                    case Job.Animator: CheckD4rk(D4rkSetting(u.d4rkOptimizeFXLayer, "OptimizeFXLayer"), "Optimize FX Layer"); break;
                    case Job.Bones: CheckD4rk(D4rkSetting(u.d4rkDeleteUnusedGameObjects, "DeleteUnusedGameObjects"), "Delete Unused GameObjects"); break;
                }
            }

            if (job == Job.Bones && u.Acts(CommunityTools.ModularAvatar) && u.First(CommunityTools.ModularAvatar, "nadena.dev.modular_avatar.core.ModularAvatarMergeArmature") != null)
                Add(CommunityTools.ModularAvatar);
            if (names == null) off = offLine;
            return names;

            bool? D4rkSetting(bool? configured, string key)
            {
                if (u.d4rk != null) return configured;
                try { return s_d4rkDefault.Value?.Invoke(null, new object[] { key }) is int value ? value != 0 : (bool?)null; }
                catch (Exception) { return null; }
            }

            void CheckD4rk(bool? on, string option)
            {
                if (on == true) Add(CommunityTools.D4rk);
                else if (on == false && u.d4rk != null) Check(CommunityTools.D4rk, on, option);
            }
        }

        static string Name(string id) => CommunityTools.Find(id)?.Name ?? id;

        // Add is offered only where the tool it would add does this job, and where ToolSetup would not refuse.
        static string SetupFor(PerfReport rep, ToolUsage u, Job job)
        {
            if (job != Job.Merge && job != Job.Bones && job != Job.PhysBones) return null;
            if (!rep.hasDescriptor || u.root == null || HasOptimiser(u)) return null;
            if (CommunityTools.IsReady(CommunityTools.Aao)) return u.d4rkNoComponentDefault == true ? null : CommunityTools.Aao;
            return job == Job.Merge && CommunityTools.IsReady(CommunityTools.D4rk) ? CommunityTools.D4rk : null;
        }

        // Switched-off ones count too: ToolSetup refuses to add a second.
        static bool HasOptimiser(ToolUsage u)
        {
            if (u.aaoTraceAndOptimize != null || u.On(CommunityTools.D4rk).Count > 0 || u.Off(CommunityTools.D4rk).Count > 0) return true;
            var trace = PerfScan.TypeNamed(ToolUsage.TraceAndOptimizeType);
            if (trace == null) return false;
            foreach (var c in u.Off(CommunityTools.Aao)) if (trace.IsInstanceOfType(c)) return true;
            return false;
        }

        internal const string Cancelled = "cancelled";

        /// <summary>
        /// Add on a mesh, slot, bone or PhysBone card: asks through StudioDialog, then adds the optimiser as one Undo step.
        /// code is a ToolSetup code, or Cancelled when the person said no; message is the line to show.
        /// </summary>
        internal static Component AddOptimiser(GameObject root, out string code, out string message)
        {
            ToolSetup.AddOptimiser(root, true, out code, out message);
            if (code != "planned") return null;
            string body = message + "\n\n"
                + Loc.T("Merged parts can affect toggles that switch single parts on and off, so check your switches after the upload.") + "\n\n"
                + Loc.T("The component stays in your scene and is not uploaded. Ctrl+Z removes it.");
            if (!StudioDialog.Ask(Loc.T("Turn on upload optimisation?"), body, Loc.T("Add"), Loc.T("Cancel")))
            {
                code = Cancelled;
                message = null;
                return null;
            }
            return ToolSetup.AddOptimiser(root, false, out code, out message);
        }

        /// <summary>Cap at upload instead: asks through StudioDialog, then adds Max Texture Size with this cap as one Undo step.</summary>
        internal static Component CapTexturesAtUpload(GameObject root, int cap, out string code, out string message)
        {
            ToolSetup.AddMaxTextureSize(root, cap, true, out code, out message);
            if (code != "planned") return null;
            string body = message + "\n\n"
                + Loc.T("Your texture files and import settings are not changed, so other avatars that use them are not affected.") + "\n\n"
                + Loc.T("The component stays in your scene and is not uploaded. Ctrl+Z removes it.");
            if (!StudioDialog.Ask(Loc.T("Cap textures at upload?"), body, Loc.T("Add"), Loc.T("Cancel")))
            {
                code = Cancelled;
                message = null;
                return null;
            }
            return ToolSetup.AddMaxTextureSize(root, cap, false, out code, out message);
        }

        // Selection only: the model files behind the meshes that are not readable, each once, with the first pinged.
        internal static int SelectModelFiles(PerfReport rep)
        {
            var files = new List<UnityEngine.Object>();
            foreach (var mesh in rep.noReadWrite)
            {
                if (mesh == null) continue;
                var main = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GetAssetPath(mesh));
                if (main != null && !files.Contains(main)) files.Add(main);
            }
            if (files.Count == 0) return 0;
            Selection.objects = files.ToArray();
            EditorGUIUtility.PingObject(files[0]);
            return files.Count;
        }

        static void AddAndroid(List<PerfAdviceItem> list, PerfReport rep, ToolUsage usage)
        {
            var a = rep.android;
            if (a.materialsNeedingQuestShader > 0)
            {
                int n = a.materialsNeedingQuestShader;
                var item = new PerfAdviceItem
                {
                    severity = 2,
                    title = n == 1 ? Loc.T("1 material needs a Quest shader") : Loc.F("{0} materials need a Quest shader", n),
                    detail = PerfAndroid.HasSdkShaderList
                        ? Loc.T("The VRChat SDK lists the shaders Android avatars support. VRCQuestTools can convert other materials for Quest.")
                        : Loc.T("With the SDK unavailable, Avistry checks shader names for the VRChat/Mobile/ prefix."),
                    tools = new[] { CommunityTools.QuestTools },
                    questShaders = true,
                };
                if (CommunityTools.IsReady(CommunityTools.QuestTools)) QuestToolsAdvice(item, usage, n);
                list.Add(item);
            }
            if (a.RemovedTotal > 0)
                list.Add(new PerfAdviceItem
                {
                    severity = 0,
                    title = Loc.F("{0} components are removed on Android", a.RemovedTotal),
                    detail = Loc.F("Lights {0}, audio sources {1}, Unity constraints {2}, cloth {3}, colliders {4}, rigidbodies {5}. They do not count against the Android rank.", a.removedLights, a.removedAudio, a.removedUnityConstraints, a.removedCloth, a.removedColliders, a.removedRigidbodies),
                });
        }

        // VRCQuestTools' converter swaps the shaders at upload, but only for an Android build unless its Platform Target
        // Settings force one; NDMF's Apply on Build must be on for it to run at all.
        static void QuestToolsAdvice(PerfAdviceItem item, ToolUsage u, int n)
        {
            if (u.Quest == ToolUsage.QuestState.NotSetUp)
            {
                if (CommunityTools.MenuOf(CommunityTools.QuestTools) == null) return;
                item.toolLabel = Loc.T("Set up");
                item.toolTip = Loc.T("Set up in VRCQuestTools: selects the avatar root and opens Setup Avatar for Mobile. You finish there.");
                return;
            }
            if (u.Quest != ToolUsage.QuestState.Converts || u.QuestTargetUnreadable) return;
            if (u.QuestConvertsNow)
            {
                item.severity = 0;
                item.title = n == 1 ? Loc.T("VRCQuestTools turns 1 material into a Quest material when you upload")
                    : Loc.F("VRCQuestTools turns {0} materials into Quest materials when you upload", n);
                item.detail = Loc.T("These are the materials it converts. Check how they look in VRCQuestTools before you upload.");
                return;
            }
            item.severity = 0;
            item.title = Loc.T("VRCQuestTools is set up. Switch the build target to Android to upload the Quest version");
        }

        static (string, string[]) Hint(PerfMetric m, bool mobile)
        {
            var q = mobile ? new[] { CommunityTools.QuestTools, CommunityTools.Aao } : null;
            switch (m)
            {
                case PerfMetric.Triangles:
                    return (Loc.T("Remove parts nobody sees, or use a lower-poly version. Avatar Optimizer also removes unused blendshapes and bones at upload."), q ?? new[] { CommunityTools.Aao });
                case PerfMetric.TextureMemory:
                    return (Loc.T("Make the biggest pictures in the list below smaller: click one, then lower Max Size in the Inspector. Thry shows VRAM per texture; lilAvatarUtils and Avatar Optimizer can cap texture sizes at upload."), new[] { CommunityTools.ThryPerf, CommunityTools.LilAvatarUtils, CommunityTools.Aao });
                case PerfMetric.Meshes:
                    return (Loc.T("Merge static parts that always appear together. d4rk Avatar Optimizer can do this with Merge Static Meshes as Skinned enabled."), new[] { CommunityTools.D4rk });
                case PerfMetric.SkinnedMeshes:
                    return (Loc.T("Each separate part with a skeleton costs time on every frame. Merge parts you never switch on and off on their own. Avatar Optimizer does this for you when you upload, and your switches keep working."), new[] { CommunityTools.Aao, CommunityTools.D4rk });
                case PerfMetric.MaterialSlots:
                    return (Loc.T("Each material slot is one extra job for the graphics card. Fewer slots means a smoother avatar. Merge materials that share a shader and textures; the optimisers can do it at upload."), new[] { CommunityTools.Aao, CommunityTools.D4rk });
                case PerfMetric.Bones:
                    return (Loc.T("Remove bones that no mesh uses. Avatar Optimizer trims unused bones at upload."), new[] { CommunityTools.Aao });
                case PerfMetric.PhysBones:
                case PerfMetric.PhysBoneTransforms:
                case PerfMetric.PhysBoneColliders:
                case PerfMetric.PhysBoneChecks:
                    return (Loc.T("Use fewer, longer PhysBones and only the colliders you need. Avatar Optimizer merges PhysBones at upload."), q ?? new[] { CommunityTools.Aao });
                case PerfMetric.Contacts:
                    return (Loc.T("Remove contacts you do not use, or set receivers that only you need to Local Only (they are not counted)."), null);
                case PerfMetric.Constraints:
                    return (Loc.T("Remove constraints nobody uses. VRChat's own constraints are much cheaper than Unity's."), null);
                case PerfMetric.Animators:
                    return (Loc.T("Remove Animator components on props and clothes; only the avatar root needs one."), null);
                case PerfMetric.Lights:
                    return (Loc.T("Lights count against the rank. Remove them, or bake the glow into a texture."), null);
                case PerfMetric.ParticleSystems:
                    return (Loc.T("Remove particle systems you do not need, or keep fewer of them."), q);
                case PerfMetric.AudioSources:
                    return (Loc.T("Remove audio sources you do not need."), null);
                case PerfMetric.BoundsSize:
                    return (Loc.T("Your avatar's box is too big. Check for a part or bone far from the body, or set Anchor Override and Bounds on big parts."), null);
                case PerfMetric.MaxParticles:
                case PerfMetric.MeshParticlePolys:
                    return (Loc.T("Lower Max Particles on your particle systems, or use simpler meshes for mesh particles."), q);
                case PerfMetric.ParticleTrails:
                    return (Loc.T("Turn off Trails on your particle systems."), q);
                case PerfMetric.ParticleCollision:
                    return (Loc.T("Turn off Collision on your particle systems."), q);
                case PerfMetric.TrailRenderers:
                case PerfMetric.LineRenderers:
                    return (Loc.T("Remove trail and line renderers you do not need."), q);
                case PerfMetric.Cloths:
                case PerfMetric.ClothVertices:
                    return (Loc.T("Cloth is costly. Use PhysBones instead, or fewer cloth vertices."), null);
                default:
                    return (Loc.T("Remove physics colliders and rigidbodies you do not need. Use PhysBone colliders for body parts."), null);
            }
        }

        static void AddAnimator(List<PerfAdviceItem> list, PerfAnimatorReport a, ToolUsage u)
        {
            if (!a.found) return;
            if (a.WdMixed)
                list.Add(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.T("Your animations disagree about one setting (Write Defaults)"),
                    detail = Loc.F("{0} states have it on and {1} have it off.", a.wdOn, a.wdOff) + " " + Loc.T("VRChat advises one setting for the whole avatar. Mixed values can make toggles misbehave and cost time. Pick one (on is the usual choice) and set every state to it."),
                    tools = new[] { CommunityTools.ThryPerf },
                });
            if (a.toggleLayers >= 8)
                list.Add(Handled(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.F("{0} animator layers are plain on/off toggles", a.toggleLayers),
                    detail = Loc.T("One layer per toggle is the slowest way to build them. As one direct blend tree they cost roughly 75% less in the community benchmark. The optimisers can combine them at upload."),
                    tools = new[] { CommunityTools.D4rk, CommunityTools.Aao },
                }, u, Job.Animator));
            if (a.emptyStates > 0)
                list.Add(new PerfAdviceItem
                {
                    severity = a.emptyStates >= 10 ? 1 : 0,
                    title = Loc.F("{0} animator states have no animation", a.emptyStates),
                    detail = Loc.T("Empty states are often left over from generators. Clean-up tools can remove them."),
                    tools = new[] { CommunityTools.LilAvatarUtils, CommunityTools.ThryPerf },
                });
            if (a.anyStateTransitions > 65)
                list.Add(Handled(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.F("{0} Any State transitions", a.anyStateTransitions),
                    detail = Loc.T("Any State is checked every frame. Most avatars in our sample have 26 or fewer, and 9 in 10 have 65 or fewer."),
                    tools = new[] { CommunityTools.D4rk, CommunityTools.Aao },
                }, u, Job.Animator));
            if (a.hasExpressionParameters && a.syncedBits > 200)
                list.Add(new PerfAdviceItem
                {
                    severity = a.syncedBits > 256 ? 2 : 1,
                    title = Loc.F("Your menu uses {0} of 256 menu memory slots", a.syncedBits),
                    detail = Loc.T("On/off values use 1 slot, numbers and sliders use 8. Values only you need can stop being shared."),
                    linkModule = AvistryContext.Features, linkPage = "Checks", linkFocus = "slots", linkLabel = Loc.T("Show what uses them"),
                });
        }

        // As on the metric cards: one step lower and said so when an optimiser does the job, or the switch that is off.
        static PerfAdviceItem Handled(PerfAdviceItem item, ToolUsage u, Job job)
        {
            string handled = HandledBy(u, job, out string off);
            if (handled != null)
            {
                item.severity = Math.Max(0, item.severity - 1);
                item.detail = Loc.F("Handled at upload by {0}.", handled) + " " + item.detail;
            }
            else if (off != null) item.detail = off + " " + item.detail;
            return item;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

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
    }

    // Each problem says what to do and which community tool does it. Avistry itself never changes the avatar here.
    internal static class PerfAdvice
    {
        static readonly Dictionary<string, string> s_pages = new Dictionary<string, string>
        {
            { "aao", "https://vpm.anatawa12.com/avatar-optimizer/" },
            { "d4rk", "https://github.com/d4rkc0d3r/d4rkAvatarOptimizer" },
            { "thryperf", "https://github.com/Thryrallo/VRC-Avatar-Performance-Tools" },
            { "lilavatarutils", "https://github.com/lilxyzw/lilAvatarUtils" },
            { "questtools", "https://kurotu.github.io/VRCQuestTools" },
        };

        // Menu items of tools that have one (unverified paths are left out; the page button always works).
        static readonly Dictionary<string, string> s_menus = new Dictionary<string, string>
        {
            { "thryperf", "Thry/Avatar/VRAM" },
        };

        internal static string PageOf(string id) => s_pages.TryGetValue(id, out var u) ? u : null;

        internal static string MenuOf(string id) => s_menus.TryGetValue(id, out var m) ? m : null;

        internal static List<PerfAdviceItem> Build(PerfReport rep, bool android)
        {
            var list = new List<PerfAdviceItem>();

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
                AddMetric(list, rep, m, false);
                if (android) AddMetric(list, rep, m, true);
            }

            if (android) AddAndroid(list, rep);
            AddAnimator(list, rep.animator);

            list.Sort((a, b) => b.severity.CompareTo(a.severity));
            return list;
        }

        static void AddMetric(List<PerfAdviceItem> list, PerfReport rep, PerfMetric m, bool mobile)
        {
            var rank = rep.RankOf(m, mobile);
            if (rank <= PerfRank.Good) return;
            float v = rep.Value(m, mobile);
            var goal = PerfLimits.Goal;
            float target = PerfLimits.Of(m, mobile)[(int)goal];
            if (m == PerfMetric.BoundsSize) target = PerfLimits.BoundsLimit(rep.boundsSize, (int)goal, out v);
            string platform = mobile ? Loc.T("Android") : Loc.T("PC");
            var (hint, tools) = Hint(m, mobile);
            // At or under the goal is only good to know; the rest keeps its usual weight.
            int severity = rank <= goal ? 0 : rank == PerfRank.VeryPoor ? 3 : rank == PerfRank.Poor ? 2 : 1;
            string handled = HandledBy(rep, m);
            if (handled != null)
            {
                severity = Math.Max(0, severity - 1);
                hint = Loc.F("Handled at upload by {0}. These numbers are from before it runs, so the real ones will be lower.", handled) + " " + hint;
            }
            list.Add(new PerfAdviceItem
            {
                severity = severity,
                title = Loc.F("{0}: {1} on {2} ({3}, {4} is {5})", PerfLimits.Name(m), PerfLimits.RankName(rank), platform, PerfLimits.Format(m, v), PerfLimits.RankName(goal), PerfLimits.Format(m, target)),
                detail = hint,
                tools = tools,
                metric = (int)m,
                mobile = mobile, value = v, target = target,
            });
        }

        // The tools found on the avatar that trim this count at upload, by name; null when none does.
        internal static string HandledBy(PerfReport rep, PerfMetric m)
        {
            string names = null;
            foreach (var id in rep.optimisers)
            {
                bool trims;
                switch (id)
                {
                    case "aao": trims = m == PerfMetric.Meshes || m == PerfMetric.SkinnedMeshes || m == PerfMetric.MaterialSlots || m == PerfMetric.Bones || m == PerfMetric.PhysBones; break;
                    case "d4rk": trims = m == PerfMetric.Meshes || m == PerfMetric.SkinnedMeshes || m == PerfMetric.MaterialSlots || m == PerfMetric.Bones; break;
                    case "modularavatar": trims = m == PerfMetric.Bones; break;
                    default: trims = false; break;
                }
                if (!trims) continue;
                string name = CommunityTools.Find(id)?.Name ?? id;
                names = names == null ? name : names + ", " + name;
            }
            return names;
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

        static void AddAndroid(List<PerfAdviceItem> list, PerfReport rep)
        {
            var a = rep.android;
            if (a.materialsNeedingQuestShader > 0)
                list.Add(new PerfAdviceItem
                {
                    severity = 2,
                    title = a.materialsNeedingQuestShader == 1 ? Loc.T("1 material needs a Quest shader") : Loc.F("{0} materials need a Quest shader", a.materialsNeedingQuestShader),
                    detail = Loc.T("Per VRChat's published rules, an Android avatar uses VRChat/Mobile shaders. Other shaders are replaced by a fallback look. VRCQuestTools can make a Quest copy of your avatar."),
                    tools = new[] { "questtools" },
                    questShaders = true,
                });
            if (a.RemovedTotal > 0)
                list.Add(new PerfAdviceItem
                {
                    severity = 0,
                    title = Loc.F("{0} components are removed on Android", a.RemovedTotal),
                    detail = Loc.F("Lights {0}, audio sources {1}, Unity constraints {2}, cloth {3}, colliders {4}, rigidbodies {5}. They do not count against the Android rank.", a.removedLights, a.removedAudio, a.removedUnityConstraints, a.removedCloth, a.removedColliders, a.removedRigidbodies),
                });
        }

        static (string, string[]) Hint(PerfMetric m, bool mobile)
        {
            var q = mobile ? new[] { "questtools", "aao" } : null;
            switch (m)
            {
                case PerfMetric.Triangles:
                    return (Loc.T("Remove parts nobody sees, or use a lower-poly version. Avatar Optimizer also removes unused blendshapes and bones at upload."), q ?? new[] { "aao" });
                case PerfMetric.TextureMemory:
                    return (Loc.T("Make the biggest pictures in the list below smaller: click one, then lower Max Size in the Inspector. Thry shows VRAM per texture; lilAvatarUtils and Avatar Optimizer can cap texture sizes at upload."), new[] { "thryperf", "lilavatarutils", "aao" });
                case PerfMetric.SkinnedMeshes:
                case PerfMetric.Meshes:
                    return (Loc.T("Each separate part with a skeleton costs time on every frame. Merge parts you never switch on and off on their own. Avatar Optimizer does this for you when you upload, and your switches keep working."), new[] { "aao", "d4rk" });
                case PerfMetric.MaterialSlots:
                    return (Loc.T("Each material slot is one extra job for the graphics card. Fewer slots means a smoother avatar. Merge materials that share a shader and textures; the optimisers can do it at upload."), new[] { "aao", "d4rk" });
                case PerfMetric.Bones:
                    return (Loc.T("Remove bones that no mesh uses. Avatar Optimizer trims unused bones at upload."), new[] { "aao" });
                case PerfMetric.PhysBones:
                case PerfMetric.PhysBoneTransforms:
                case PerfMetric.PhysBoneColliders:
                case PerfMetric.PhysBoneChecks:
                    return (Loc.T("Use fewer, longer PhysBones and only the colliders you need. Avatar Optimizer merges PhysBones at upload."), q ?? new[] { "aao" });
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

        static void AddAnimator(List<PerfAdviceItem> list, PerfAnimatorReport a)
        {
            if (!a.found) return;
            if (a.WdMixed)
                list.Add(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.T("Your animations disagree about one setting (Write Defaults)"),
                    detail = Loc.F("{0} states have it on and {1} have it off.", a.wdOn, a.wdOff) + " " + Loc.T("VRChat advises one setting for the whole avatar. Mixed values can make toggles misbehave and cost time. Pick one (on is the usual choice) and set every state to it."),
                    tools = new[] { "thryperf" },
                });
            if (a.toggleLayers >= 8)
                list.Add(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.F("{0} animator layers are plain on/off toggles", a.toggleLayers),
                    detail = Loc.T("One layer per toggle is the slowest way to build them. As one direct blend tree they cost roughly 75% less in the community benchmark. The optimisers can combine them at upload."),
                    tools = new[] { "d4rk", "aao" },
                });
            if (a.emptyStates > 0)
                list.Add(new PerfAdviceItem
                {
                    severity = a.emptyStates >= 10 ? 1 : 0,
                    title = Loc.F("{0} animator states have no animation", a.emptyStates),
                    detail = Loc.T("Empty states are often left over from generators. Clean-up tools can remove them."),
                    tools = new[] { "lilavatarutils", "thryperf" },
                });
            if (a.anyStateTransitions > 65)
                list.Add(new PerfAdviceItem
                {
                    severity = 1,
                    title = Loc.F("{0} Any State transitions", a.anyStateTransitions),
                    detail = Loc.T("Any State is checked every frame. Most avatars in our sample have 26 or fewer, and 9 in 10 have 65 or fewer."),
                    tools = new[] { "d4rk", "aao" },
                });
            if (a.hasExpressionParameters && a.syncedBits > 200)
                list.Add(new PerfAdviceItem
                {
                    severity = a.syncedBits > 256 ? 2 : 1,
                    title = Loc.F("Your menu uses {0} of 256 menu memory slots", a.syncedBits),
                    detail = Loc.T("On/off values use 1 slot, numbers and sliders use 8. Values only you need can stop being shared."),
                    linkModule = AvistryContext.Features, linkPage = "Checks", linkFocus = "slots", linkLabel = Loc.T("Show what uses them"),
                });
        }
    }
}

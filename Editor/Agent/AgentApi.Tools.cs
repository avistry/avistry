using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Community tools for the helper: what is installed, what is on the avatar, a fixed list of components it may add
    // or change, and opening a tool's own window. Reads go through ToolUsage and writes through ToolSetup, so nothing
    // here runs a tool. Every edit changes what is uploaded, so it needs the person's allow_tool_setup for that tool.
    internal static partial class AgentApi
    {
        sealed class ToolComponent
        {
            public string key, tool, type, name, explain;
            // False: it goes on the object the helper names inside the avatar, not on the avatar root.
            public bool onRoot = true;
            // With onRoot false: the avatar root is allowed too, and is the default when no object is named.
            public bool rootToo;
            public string[] fields;
            // Components ToolSetup adds with their own arguments; addParams names them for tool_explain.
            public Func<ToolAdd, Component> add;
            public string addParams;
            // VRCFury: the feature class names one VRCFury component must hold to count as this key.
            public string[] feature;
        }

        const string D4rkPreset = "preset";
        const int MaxToolRows = 50;
        const int MaxToolSettings = 20;
        const int MaxSwitchWarnings = 20;
        const string ToolSetupKind = "allow_tool_setup", OpenToolKind = "open_tool";

        static readonly string[] s_d4rkPresets = { "Standard", "Shader Toggles", "Aggressive" };
        // d4rk stores these as 0 off, 1 on, 2 auto.
        static readonly HashSet<string> s_d4rkLevels = new HashSet<string>
        {
            "settings.MergeSkinnedMeshesWithShaderToggle", "settings.MergeSkinnedMeshesWithNaNimation",
        };

        // Field names come from each tool's source at the version CommunityTools records as Verified.
        static readonly ToolComponent[] s_toolComponents =
        {
            new ToolComponent
            {
                key = "aao.trace_and_optimize", tool = CommunityTools.Aao, type = ToolUsage.TraceAndOptimizeType, name = "AAO Trace and Optimize",
                explain = "Turns on Avatar Optimizer's automatic optimisation at upload. One per avatar, on the avatar root.",
                fields = new[] { "optimizeBlendShape", "removeUnusedObjects", "preserveEndBone", "removeZeroSizedPolygons", "optimizePhysBone",
                    "optimizeAnimator", "mergeSkinnedMesh", "allowShuffleMaterialSlots", "optimizeTexture", "mmdWorldCompatibility" },
            },
            new ToolComponent
            {
                key = "aao.max_texture_size", tool = CommunityTools.Aao, type = ToolUsage.MaxTextureSizeType, name = "AAO Max Texture Size",
                explain = "Makes textures larger than its size smaller at upload (2048 unless set). Your texture files stay as they are.",
                fields = new[] { "maxTextureSize" },
            },
            new ToolComponent
            {
                key = "d4rk.optimizer", tool = CommunityTools.D4rk, type = ToolUsage.D4rkType, name = "d4rk Avatar Optimizer",
                explain = "d4rk Avatar Optimizer's component. It optimises the upload with its preset (Standard unless set). Only one per avatar.",
                fields = new[] { D4rkPreset, "settings.ApplyOnUpload", "settings.MergeSkinnedMeshes", "settings.MergeSkinnedMeshesWithShaderToggle",
                    "settings.MergeSkinnedMeshesWithNaNimation", "settings.MergeStaticMeshesAsSkinned", "settings.MergeDifferentPropertyMaterials",
                    "settings.MergeSameDimensionTextures", "settings.OptimizeFXLayer", "settings.DeleteUnusedAnimatorParameters",
                    "settings.DisablePhysBonesWhenUnused", "settings.MergeSameRatioBlendShapes", "settings.MMDCompatibility",
                    "settings.DeleteUnusedComponents", "settings.DeleteUnusedGameObjects" },
            },
            new ToolComponent
            {
                key = "questtools.converter", tool = CommunityTools.QuestTools, type = ToolUsage.QuestConverterType, name = "VQT Avatar Converter Settings",
                explain = "Converts the avatar for Android (Quest) at upload: mobile shaders, no PhysBones or contacts, fewer material slots, smaller menu icons. PC uploads are not changed.",
                fields = new[] { "removeAvatarDynamics", "removeVertexColor", "removeExtraMaterialSlots", "resizeExpressionsMenuIcons",
                    "expressionsMenuIconResizeMode", "compressExpressionsMenuIcons", "assignNetworkIds", "ndmfPhase", "enableMaterialPreview" },
            },
            new ToolComponent
            {
                key = "questtools.platform_target", tool = CommunityTools.QuestTools, type = ToolUsage.QuestPlatformType, name = "VQT Platform Target Settings",
                explain = "Makes VRCQuestTools treat every upload as PC or Android. Auto follows Unity's build target.",
                fields = new[] { "buildTarget" },
            },
            new ToolComponent
            {
                key = "questtools.platform_gameobject_remover", tool = CommunityTools.QuestTools, type = "KRT.VRCQuestTools.Components.PlatformGameObjectRemover",
                name = "VQT Platform GameObject Remover", onRoot = false,
                explain = "Removes the object it is on from the PC or the Android upload, for example a part too heavy for Quest. Give object: its Hierarchy path inside the avatar.",
                fields = new[] { "removeOnPC", "removeOnAndroid" },
            },
            new ToolComponent
            {
                key = "questtools.menu_icon_resizer", tool = CommunityTools.QuestTools, type = "KRT.VRCQuestTools.Components.MenuIconResizer", name = "VQT Menu Icon Resizer",
                explain = "Resizes and compresses the expression menu icons at upload, separately for PC and Android.",
                fields = new[] { "resizeModePC", "resizeModeAndroid", "compressTextures", "mobileTextureFormat" },
            },
            new ToolComponent
            {
                key = "aao.remove_mesh_by_blendshape", tool = CommunityTools.Aao, type = ToolSetup.RemoveMeshByBlendShapeType, name = "AAO Remove Mesh By BlendShape",
                onRoot = false, add = AddRemoveMesh, addParams = "object (the part), shape_keys, settings.tolerance",
                explain = "At upload, on a copy, removes the polygons the named shape keys move, for example skin hidden under clothes. The part in your scene keeps them.",
                fields = new[] { "tolerance", "invertSelection" },
            },
            new ToolComponent
            {
                key = "aao.merge_skinned_mesh", tool = CommunityTools.Aao, type = ToolSetup.MergeSkinnedMeshType, name = "AAO Merge Skinned Mesh",
                add = AddMergeParts, addParams = "objects (at least two part paths), name (the new object, \"Merged parts\" unless given)",
                explain = "Adds a new object under the avatar root that merges the listed parts into one at upload, on a copy. Your parts stay as they are. Set and remove find it by its object.",
                fields = new[] { "removeEmptyRendererObject", "skipEnablementMismatchedRenderers", "copyEnablementAnimation" },
            },
            new ToolComponent
            {
                key = "ma.merge_armature", tool = CommunityTools.ModularAvatar, type = ToolSetup.MergeArmatureType, name = "MA Merge Armature",
                onRoot = false, add = AddOutfitArmature, addParams = "object (the outfit's armature), into (the avatar's armature; its hips' parent unless given)",
                explain = "Merges an outfit's armature into the avatar's at upload, on a copy, so the outfit follows the avatar's bones. Your scene keeps both armatures.",
                fields = new[] { "prefix", "suffix", "LockMode", "mangleNames" },
            },
            new ToolComponent
            {
                key = "ma.shape_changer", tool = CommunityTools.ModularAvatar, type = ToolSetup.ShapeChangerType, name = "MA Shape Changer",
                onRoot = false, add = AddShapeDelete, addParams = "object (the object whose switch it follows), part, shape_keys",
                explain = "Added set to Delete: while its object is switched on, the polygons the shape keys move on the part are removed at upload, on a copy.",
                fields = new[] { "m_inverted" },
            },
            new ToolComponent
            {
                key = "ma.bone_proxy", tool = CommunityTools.ModularAvatar, type = ToolSetup.BoneProxyType, name = "MA Bone Proxy",
                onRoot = false, add = AddBoneProxy, addParams = "object, bone (a humanoid bone such as Head or LeftHand), mode",
                explain = "At upload, on a copy, moves its object under a humanoid bone, for example an accessory onto the head. The scene keeps it where it is.",
                fields = new[] { "boneReference", "attachmentMode" },
            },
            new ToolComponent
            {
                key = "ma.parameters", tool = CommunityTools.ModularAvatar, type = ToolSetup.MaParametersType, name = "MA Parameters",
                onRoot = false, rootToo = true, add = AddParameters,
                addParams = "object (the avatar root unless given), parameters: [{name, sync_type (Bool, Int, Float or NotSynced), default, saved, local_only}]",
                explain = "Adds parameters to the avatar's parameter list at upload, on a copy. Synced ones use parameter memory: Bool 1 bit, Int and Float 8 bits; NotSynced uses none.",
                fields = Array.Empty<string>(),
            },
            new ToolComponent
            {
                key = "questtools.mesh_flipper", tool = CommunityTools.QuestTools, type = ToolSetup.MeshFlipperType, name = "VQT Mesh Flipper",
                onRoot = false, add = AddFlipper, addParams = "object (the part), settings",
                explain = "When VRCQuestTools builds for that platform, makes a part's polygons two-sided (BothSides) or flips them, on a copy. Android only unless set.",
                fields = new[] { "direction", "enabledOnPC", "enabledOnAndroid", "processingPhase" },
            },
            new ToolComponent
            {
                key = "questtools.material_swap", tool = CommunityTools.QuestTools, type = ToolSetup.MaterialSwapType, name = "VQT Material Swap",
                onRoot = false, rootToo = true, add = AddSwap,
                addParams = "object (the avatar root unless given), swaps: {\"original material\": \"replacement material\"} by name or Assets/ path",
                explain = "VRCQuestTools uses the replacement materials for the parts under its object when it converts the avatar for Android. Your materials stay as they are.",
                fields = Array.Empty<string>(),
            },
            new ToolComponent
            {
                key = "vrcfury.anchor_override_fix", tool = CommunityTools.VrcFury, type = ToolSetup.VrcfuryType, name = "VRCFury Anchor Override Fix",
                add = x => AddFury(x, ToolSetup.AnchorOverrideFix), addParams = "nothing", feature = new[] { "VF.Model.Feature.AnchorOverrideFix2", "VF.Model.Feature.AnchorOverrideFix" },
                explain = "At upload, on a copy, every part takes its lighting from the chest bone, so parts are not lit differently. Once per avatar.",
                fields = Array.Empty<string>(),
            },
            new ToolComponent
            {
                key = "vrcfury.show_in_first_person", tool = CommunityTools.VrcFury, type = ToolSetup.VrcfuryType, name = "VRCFury Show In First Person",
                onRoot = false, add = x => AddFury(x, ToolSetup.ShowInFirstPerson), addParams = "object", feature = new[] { "VF.Model.Feature.ShowInFirstPerson" },
                explain = "At upload, on a copy, moves its object under the head so you can see it in first person.",
                fields = Array.Empty<string>(),
            },
            new ToolComponent
            {
                key = "vrcfury.bounding_box_fix", tool = CommunityTools.VrcFury, type = ToolSetup.VrcfuryType, name = "VRCFury Bounding Box Fix",
                add = x => AddFury(x, ToolSetup.BoundingBoxFix), addParams = "nothing", feature = new[] { "VF.Model.Feature.BoundingBoxFix2", "VF.Model.Feature.BoundingBoxFix" },
                explain = "Not needed: VRCFury fixes bounding boxes on every avatar by itself, and this component no longer does anything. The helper never adds it.",
                fields = Array.Empty<string>(),
            },
        };

        static readonly Dictionary<string, string> s_settingWords = new Dictionary<string, string>
        {
            { "optimizeBlendShape", "Freezes shape keys that never move and removes unused ones." },
            { "removeUnusedObjects", "Removes objects and components nothing uses or animates." },
            { "preserveEndBone", "Keeps end bones that removing unused objects would delete." },
            { "removeZeroSizedPolygons", "Removes polygons that are always scaled to nothing." },
            { "optimizePhysBone", "Merges and trims PhysBones where it is safe." },
            { "optimizeAnimator", "Merges and simplifies animator layers." },
            { "mergeSkinnedMesh", "Merges parts that are never shown or hidden on their own." },
            { "allowShuffleMaterialSlots", "Lets material slots be reordered so more parts can merge." },
            { "optimizeTexture", "Packs textures more tightly where it is safe." },
            { "mmdWorldCompatibility", "Keeps the shape keys and layers MMD dance worlds use." },
            { "maxTextureSize", "The largest texture size at upload: 4096, 2048, 1024, 512, 256, 128 or 64 (or Max2048 and so on)." },
            { D4rkPreset, "Standard, Shader Toggles (PC only) or Aggressive. Setting a preset sets many settings at once." },
            { "settings.ApplyOnUpload", "Runs the optimiser when you upload. Off: the component does nothing." },
            { "settings.MergeSkinnedMeshes", "Merges parts into fewer meshes." },
            { "settings.MergeSkinnedMeshesWithShaderToggle", "0 off, 1 on, 2 auto: also merges parts that switches show or hide, by moving the switch into the shader. PC only." },
            { "settings.MergeSkinnedMeshesWithNaNimation", "0 off, 1 on, 2 auto: also merges parts that switches show or hide, by animating them away." },
            { "settings.MergeStaticMeshesAsSkinned", "Also merges static meshes into the skinned ones." },
            { "settings.MergeDifferentPropertyMaterials", "Merges materials with different settings by making new shader copies. PC only." },
            { "settings.MergeSameDimensionTextures", "Merges same-size textures into texture arrays. PC only." },
            { "settings.OptimizeFXLayer", "Merges and removes FX animator layers where it can." },
            { "settings.DeleteUnusedAnimatorParameters", "Deletes animator parameters nothing uses." },
            { "settings.DisablePhysBonesWhenUnused", "Switches PhysBones off while the part they move is hidden." },
            { "settings.MergeSameRatioBlendShapes", "Merges shape keys that always move together." },
            { "settings.MMDCompatibility", "Keeps what MMD dance worlds need." },
            { "settings.DeleteUnusedComponents", "Deletes components that do nothing." },
            { "settings.DeleteUnusedGameObjects", "Deletes objects nothing uses. Part of Aggressive." },
            { "removeAvatarDynamics", "On Android, removes PhysBones, colliders and contacts, except the ones listed to keep." },
            { "removeVertexColor", "On Android, removes vertex colours, which mobile shaders would show as tint." },
            { "removeExtraMaterialSlots", "On Android, removes material slots beyond the mesh's own sub-meshes." },
            { "resizeExpressionsMenuIcons", "On Android, makes menu icons smaller." },
            { "expressionsMenuIconResizeMode", "How small the Android menu icons become." },
            { "compressExpressionsMenuIcons", "On Android, compresses menu icons." },
            { "assignNetworkIds", "Gives PhysBones fixed network IDs so PC and Quest players stay in sync." },
            { "ndmfPhase", "When the conversion runs in NDMF: Auto, Transforming or Optimizing." },
            { "enableMaterialPreview", "Shows the converted materials in the Scene view while you work." },
            { "buildTarget", "Auto follows Unity's build target; PC or Android forces it." },
            { "removeOnPC", "Removes the object from PC uploads." },
            { "removeOnAndroid", "Removes the object from Android uploads." },
            { "resizeModePC", "Menu icon size on PC uploads." },
            { "resizeModeAndroid", "Menu icon size on Android uploads." },
            { "compressTextures", "Compresses the menu icons." },
            { "mobileTextureFormat", "The compression format for Android menu icons." },
            { "tolerance", "How far a shape key must move a vertex for its polygon to go, in mesh units (0.001 unless set)." },
            { "invertSelection", "Removes the polygons the shape keys do not move instead." },
            { "removeEmptyRendererObject", "Removes the merged parts' objects when nothing is left on them." },
            { "skipEnablementMismatchedRenderers", "Leaves out parts that start switched off while the merged part starts on, or the other way round." },
            { "copyEnablementAnimation", "Copies switch animations of the merged parts to the merged one." },
            { "prefix", "Text before the bone names in the outfit's armature, for example \"Outfit_\"." },
            { "suffix", "Text after the bone names in the outfit's armature, for example \".1\"." },
            { "LockMode", "How the two armatures follow each other while you work: BaseToMerge (outfit follows avatar), NotLocked or BidirectionalExact." },
            { "mangleNames", "Renames merged bones so they never clash with the avatar's." },
            { "m_inverted", "Acts while its object is switched off instead of on." },
            { "boneReference", "The humanoid bone it attaches to, for example Head." },
            { "attachmentMode", "AsChildKeepWorldPose keeps where it is; AsChildAtRoot snaps to the bone; AsChildKeepRotation and AsChildKeepPosition keep one of the two." },
            { "direction", "BothSides makes polygons two-sided; Flip turns them around." },
            { "enabledOnPC", "Flips on PC uploads." },
            { "enabledOnAndroid", "Flips on Android uploads." },
            { "processingPhase", "Before or after polygon reduction: BeforePolygonReduction or AfterPolygonReduction." },
        };

        static readonly Dictionary<string, string> s_presetWords = new Dictionary<string, string>
        {
            { "Standard", "Careful: merges parts and FX layers, keeps MMD support and anything a switch shows or hides." },
            { "Shader Toggles", "Also merges parts that switches show or hide, by making new shader copies. Only offered when Unity's build target is Windows (PC)." },
            { "Aggressive", "Also deletes unused objects, drops MMD support and merges more. It can break MMD worlds and animations a world or station drives." },
        };

        static string ToolState(CommunityTools.Tool t) => !t.Found ? "missing" : t.Compiled ? "installed" : "not_compiling";

        static List<object> ToolActions(CommunityTools.Tool t)
        {
            var list = new List<object> { "tool_explain" };
            if (!t.Ready) return list;
            list.Add("tool_status");
            if (CommunityTools.MenuOf(t.Id) != null) list.Add(OpenToolKind);
            if (s_toolComponents.Any(c => c.tool == t.Id)) { list.Add("add_tool_component"); list.Add("set_tool_component"); list.Add(ToolSetupKind); }
            if (t.AddsOptimiser) list.Add("optimize_setup");
            MoreToolActions(t.Id, list);
            return list;
        }

        // A tool by id, or a refusal with the nearest ids. ready: also refuse a tool that is missing or does not compile.
        static CommunityTools.Tool ToolOrFail(string action, string id, bool ready, out AgentResult fail)
        {
            fail = null;
            if (string.IsNullOrWhiteSpace(id))
            {
                fail = Invalid(action, "Give tool: a tool id from avistry_read tools, for example \"aao\".");
                return null;
            }
            var t = CommunityTools.Find(id.Trim().ToLowerInvariant());
            if (t == null)
            {
                fail = Fail(action, AgentResult.Codes.NotFound, "Avistry does not know a tool called that.", "Use avistry_read tools for the ids.");
                Offer(fail, "tool", id, CommunityTools.All.Select(x => x.Id), action);
                return null;
            }
            if (ready && !t.Ready) fail = NotReady(action, t);
            return fail == null ? t : null;
        }

        static AgentResult NotReady(string action, CommunityTools.Tool t) =>
            !t.Found ? NotInstalled(action, t.Name)
                : Fail(action, AgentResult.Codes.NotReady,
                    $"{t.Name} is installed but its code did not load. " + (CommunityTools.Problem(t) ?? ""),
                    "Ask the person to add the missing packages in VCC, or look at the Console.");

        static AgentResult NotInstalled(string action, string id) =>
            Fail(action, AgentResult.Codes.NotReady, $"{id} is not installed in this project.", "Ask the person whether they want it; it is added in VCC.");

        static AgentResult ReadToolList(AgentArgs a)
        {
            var root = CurrentRoot();
            var usage = ToolUsage.Of(root);
            var list = new List<object>();
            foreach (var t in CommunityTools.All)
            {
                var d = D(("id", t.Id), ("name", t.Name), ("state", ToolState(t)), ("version", t.Version), ("verified_version", t.Verified),
                    ("use", t.Use), ("page", CommunityTools.PageOf(t.Id)), ("actions", ToolActions(t)));
                if (t.Missing.Length > 0) d["missing"] = t.Missing.Select(p => (object)CommunityTools.NameOfPackage(p)).ToList();
                if (root != null && t.Ready)
                {
                    d["on_avatar"] = usage.Has(t.Id);
                    d["changes_upload"] = usage.Acts(t.Id);
                }
                list.Add(d);
            }
            return AgentResult.Ok(a.action, D(("avatar", root != null ? root.name : null), ("tools", list),
                ("note", "Pages are text for the person; the helper does not open them.")));
        }

        static AgentResult ReadToolStatus(AgentArgs a)
        {
            var t = ToolOrFail(a.action, a.tool, true, out var fail);
            if (t == null) return fail;
            var root = CurrentRoot();
            var usage = ToolUsage.Of(root);
            var data = D(("tool", t.Id), ("name", t.Name), ("version", t.Version), ("verified_version", t.Verified),
                ("avatar", root != null ? root.name : null));
            if (t.Version != null && t.Verified != null && t.Version != t.Verified)
                data["version_note"] = $"Avistry was checked with {t.Verified}; settings it does not find show as null.";

            var switches = D();
            if (usage.ndmfApplyOnBuild.HasValue && t.GatedByNdmf)
                switches["ndmf_apply_on_build"] = usage.ndmfApplyOnBuild.Value;
            if (t.Id == CommunityTools.VrcFury && usage.vrcfuryUseInUpload.HasValue) switches["vrcfury_use_in_upload"] = usage.vrcfuryUseInUpload.Value;
            if (t.Id == CommunityTools.D4rk && usage.d4rkNoComponentDefault.HasValue) switches["d4rk_optimise_without_component"] = usage.d4rkNoComponentDefault.Value;
            data["switches"] = switches;
            ToolStatusExtras(t.Id, root, usage, data);

            if (root == null)
            {
                data["note"] = "No avatar is chosen, so only the tool's own switches are shown.";
                return AgentResult.Ok(a.action, data);
            }
            data["changes_upload"] = usage.Acts(t.Id);
            data["allowed"] = AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), t.Id);
            var rows = new List<object>();
            foreach (var (c, on) in usage.On(t.Id).Select(x => (x, true)).Concat(usage.Off(t.Id).Select(x => (x, false))))
            {
                if (c == null) continue;
                if (rows.Count >= MaxToolRows) { data["more"] = true; break; }
                var spec = SpecOf(c);
                var row = D(("path", ObjectPath(c.transform, root)), ("type", c.GetType().Name), ("switched_on", on));
                if (spec != null)
                {
                    row["component"] = spec.key;
                    row["settings"] = ToolValues(c, spec, out var unknown);
                    if (unknown.Count > 0) row["unknown_in_this_version"] = unknown;
                }
                rows.Add(row);
            }
            data["components"] = rows;
            if (t.Id == CommunityTools.Aao && usage.aaoMaxTextureSizeValue.HasValue) data["max_texture_size_pixels"] = usage.aaoMaxTextureSizeValue.Value;
            if (t.Id == CommunityTools.QuestTools && usage.questBuildTarget != null) data["build_target"] = usage.questBuildTarget;
            if (t.Id == CommunityTools.Ndmf)
                data["runs_here"] = usage.NdmfRuns.Select(x => (object)x.Id).ToList();
            if (rows.Count == 0 && !t.ReadsAvatar)
                data["note"] = "Avistry does not read this tool's objects on the avatar yet.";

            var conflicts = new List<object>();
            foreach (var c in usage.conflicts)
                if (c.tools != null && Array.IndexOf(c.tools, t.Id) >= 0) conflicts.Add(ConflictRow(c, root));
            data["conflicts"] = conflicts;
            return AgentResult.Ok(a.action, data);
        }

        static AgentResult ReadToolExplain(AgentArgs a)
        {
            string topic = a.topic?.Trim();
            CommunityTools.Tool t = null;
            if (!string.IsNullOrWhiteSpace(a.tool))
            {
                t = ToolOrFail(a.action, a.tool, false, out var fail);
                if (t == null) return fail;
            }
            if (string.IsNullOrEmpty(topic))
            {
                if (t == null) return Invalid(a.action, "Give tool, topic or both.", "For example tool \"aao\", or topic \"aao.max_texture_size\".");
                return AgentResult.Ok(a.action, ToolWords(t));
            }

            var spec = s_toolComponents.FirstOrDefault(c => string.Equals(c.key, topic, StringComparison.OrdinalIgnoreCase));
            if (spec != null)
                return AgentResult.Ok(a.action, D(("topic", spec.key), ("tool", spec.tool), ("component", spec.name), ("explain", spec.explain),
                    ("goes_on", spec.onRoot ? "the avatar root" : spec.rootToo ? "the avatar root or an object inside it" : "an object inside the avatar"),
                    ("add_needs", spec.addParams),
                    ("stays_in_upload", StaysInUpload(spec.tool)), ("settings", spec.fields.ToDictionary(f => f, f => (object)SettingWords(f)))));
            string preset = s_d4rkPresets.FirstOrDefault(p => string.Equals(p, topic, StringComparison.OrdinalIgnoreCase));
            if (preset != null) return AgentResult.Ok(a.action, D(("topic", preset), ("tool", CommunityTools.D4rk), ("explain", s_presetWords[preset])));
            string setting = s_settingWords.Keys.FirstOrDefault(k => string.Equals(k, topic, StringComparison.OrdinalIgnoreCase)
                || string.Equals(k, "settings." + topic, StringComparison.OrdinalIgnoreCase));
            if (setting != null)
                return AgentResult.Ok(a.action, D(("topic", setting), ("explain", s_settingWords[setting]),
                    ("components", s_toolComponents.Where(c => c.fields.Contains(setting)).Select(c => (object)c.key).ToList())));
            if (t != null && string.Equals(topic, "upload", StringComparison.OrdinalIgnoreCase)) return AgentResult.Ok(a.action, ToolWords(t));

            var res = Fail(a.action, AgentResult.Codes.NotFound, "No explanation for that topic.", "Use a component key, a setting, a d4rk preset or upload.");
            Offer(res, "topic", topic, s_toolComponents.Select(c => c.key).Concat(s_d4rkPresets).Concat(s_settingWords.Keys), a.action);
            return res;
        }

        static Dictionary<string, object> ToolWords(CommunityTools.Tool t)
        {
            var w = t.AgentWords;
            return D(("tool", t.Id), ("name", t.Name), ("what", w.Length > 0 ? w[0] : null), ("at_upload", w.Length > 1 ? w[1] : null), ("stays_in_upload", w.Length > 2 ? w[2] : null), ("avistry", w.Length > 3 ? w[3] : null),
                ("components", s_toolComponents.Where(c => c.tool == t.Id).Select(c => (object)c.key).ToList()));
        }

        static string SettingWords(string field) => s_settingWords.TryGetValue(field, out var s) ? s : null;

        static string StaysInUpload(string tool) => tool == CommunityTools.D4rk
            ? "Nothing of the component: d4rk removes it at upload. Its result (merged parts and layers) is what is uploaded."
            : "Nothing of the component: it is removed at upload. Its result is what is uploaded.";

        static ToolComponent SpecOf(Component c) =>
            c == null ? null : s_toolComponents.FirstOrDefault(s => s.type == c.GetType().FullName && HoldsFeature(c, s));

        static string ObjectPath(Transform t, Transform root)
        {
            if (t == null) return null;
            if (root == null || t == root) return t.name;
            return t.IsChildOf(root) ? root.name + "/" + AnimationUtility.CalculateTransformPath(t, root) : t.name;
        }

        // The allowlisted settings as they are now. A path this version does not have is null and listed in unknown.
        static Dictionary<string, object> ToolValues(Component c, ToolComponent spec, out List<object> unknown)
        {
            var values = new Dictionary<string, object>();
            unknown = new List<object>();
            try
            {
                using (var so = new SerializedObject(c))
                    foreach (var f in spec.fields)
                    {
                        if (f == D4rkPreset) { values[f] = ActiveD4rkPreset(c); continue; }
                        var p = so.FindProperty(f);
                        if (p == null) { values[f] = null; unknown.Add(f); }
                        else values[f] = PropertyValue(p);
                    }
            }
            catch (Exception) { }
            return values;
        }

        static object PropertyValue(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: return p.boolValue;
                case SerializedPropertyType.Integer: return p.longValue;
                case SerializedPropertyType.Float: return Math.Round(p.doubleValue, 4);
                case SerializedPropertyType.String: return p.stringValue;
                case SerializedPropertyType.Enum:
                    int i = p.enumValueIndex;
                    return i >= 0 && i < p.enumNames.Length ? p.enumNames[i] : (object)p.intValue;
                default: return null;
            }
        }

        static string ActiveD4rkPreset(Component c)
        {
            try
            {
                var active = c.GetType().GetMethod("IsPresetActive", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string) }, null);
                if (active == null) return null;
                foreach (var p in s_d4rkPresets.Reverse())
                    if (active.Invoke(c, new object[] { p }) is bool on && on) return p;
            }
            catch (Exception) { }
            return null;
        }

        // Checks the component key, the tool and the settings before anything is asked or changed.
        static bool ToolEditArgs(AgentArgs a, bool needSettings, out ToolComponent spec, out Transform root, out Dictionary<string, object> fields,
            out string preset, out AgentResult fail)
        {
            spec = null; root = null; fields = null; preset = null;
            string key = a.component?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                fail = Invalid(a.action, "Give component: a key such as \"aao.trace_and_optimize\".", "Use avistry_read tool_explain with a tool for its keys.");
                return false;
            }
            spec = s_toolComponents.FirstOrDefault(c => string.Equals(c.key, key, StringComparison.OrdinalIgnoreCase));
            if (spec == null)
            {
                fail = Fail(a.action, AgentResult.Codes.Unsupported, "That component is not on the list the helper may add or change.",
                    "It may use: " + string.Join(", ", s_toolComponents.Select(c => c.key)) + ".");
                Offer(fail, "component", key, s_toolComponents.Select(c => c.key), a.action);
                return false;
            }
            if (ToolOrFail(a.action, spec.tool, true, out fail) == null) return false;
            if (!RequireAvatar(a.action, out root, out fail)) return false;
            if (!ToolSetup.IsAvatarRoot(root.gameObject))
            {
                fail = Fail(a.action, AgentResult.Codes.Unsupported, $"{root.name} has no VRChat avatar descriptor.", "Check that the VRChat SDK is installed and the avatar is set up.");
                return false;
            }
            fields = new Dictionary<string, object>();
            if (a.settings != null)
            {
                if (a.settings.Count > MaxToolSettings) { fail = Fail(a.action, AgentResult.Codes.TooLarge, $"At most {MaxToolSettings} settings at once."); return false; }
                foreach (var kv in a.settings)
                {
                    string name = (kv.Key ?? "").Trim();
                    string path = spec.fields.Contains(name) ? name : spec.fields.Contains("settings." + name) ? "settings." + name : null;
                    if (path == null)
                    {
                        fail = Invalid(a.action, $"{Clip(name)} is not a setting the helper may change on {spec.name}.",
                            "It may change: " + string.Join(", ", spec.fields) + ".");
                        Offer(fail, "settings", name, spec.fields, null);
                        fail.tryCall = null;
                        return false;
                    }
                    if (path == D4rkPreset)
                    {
                        preset = s_d4rkPresets.FirstOrDefault(p => string.Equals(p, kv.Value as string, StringComparison.OrdinalIgnoreCase));
                        if (preset == null) { fail = Invalid(a.action, "preset is Standard, Shader Toggles or Aggressive."); return false; }
                        continue;
                    }
                    long? level = kv.Value is long l ? l : kv.Value is int i ? i : (long?)null;
                    if (s_d4rkLevels.Contains(path) && !(level >= 0 && level <= 2))
                    {
                        fail = Invalid(a.action, $"{path} is 0 (off), 1 (on) or 2 (auto).");
                        return false;
                    }
                    fields[path] = kv.Value;
                }
            }
            if (needSettings && fields.Count == 0 && preset == null)
            {
                fail = Invalid(a.action, "Give settings: the fields to change and their new values.", "Use avistry_read tool_status for the current values.");
                return false;
            }
            fail = null;
            return true;
        }

        // The object the component goes on (add) or is on (set). Root components ignore an object that is the root.
        static bool ToolTarget(AgentArgs a, ToolComponent spec, Transform root, out GameObject target, out AgentResult fail)
        {
            target = null;
            fail = null;
            string path = a.objectPath?.Trim();
            if (string.IsNullOrEmpty(path))
            {
                if (spec.onRoot || spec.rootToo) { target = root.gameObject; return true; }
                fail = Invalid(a.action, $"Give object: the Hierarchy path of the object inside the avatar that {spec.name} goes on.", "Use avistry_read parts for the paths.");
                return false;
            }
            var go = ResolveUnder(root, path, out bool isRoot);
            if (isRoot) go = root.gameObject;
            if (go == null)
            {
                fail = Fail(a.action, AgentResult.Codes.NotFound, "No object under the avatar has the path " + Clip(path) + ".", "Use avistry_read parts for the paths.");
                return false;
            }
            if (spec.onRoot && !isRoot && a.action == "add_tool_component")
            {
                fail = Invalid(a.action, $"{spec.name} goes on the avatar root. Leave object out.");
                return false;
            }
            if (!spec.onRoot && !spec.rootToo && isRoot)
            {
                fail = Invalid(a.action, $"{spec.name} would remove the whole avatar. Pick an object inside it.");
                return false;
            }
            target = go;
            return true;
        }

        static AgentResult NeedsToolSetup(string action, Transform root, string tool)
        {
            if (AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), tool)) return null;
            string name = CommunityTools.Find(tool)?.Name ?? tool;
            return Fail(action, AgentResult.Codes.NeedsApproval, $"The person has not allowed the helper to set up {name} on {root.name} yet.",
                $"Use avistry_request allow_tool_setup with tool \"{tool}\" once, then try again.");
        }

        static AgentResult ToolGuard(string action) => Guard(action, Window());

        // ToolSetup's refusal codes, as the helper's codes. Conflicts and version problems keep their own word.
        static AgentResult SetupRefusal(string action, string code, string message)
        {
            switch (code)
            {
                case "not_root": case "bad_value": case "not_in_avatar": case "no_object": return Invalid(action, message);
                case "no_scene": return Fail(action, AgentResult.Codes.NotFound, message, "Ask the person to open a scene.");
                case "required": return Fail(action, code, message, "Remove the component that needs it first.");
                case "play_mode": return Fail(action, AgentResult.Codes.Busy, message, "Wait until the person leaves Play mode.");
                case "unsupported_type": return Fail(action, AgentResult.Codes.Unsupported, message);
                case "no_component": return Fail(action, AgentResult.Codes.NotFound, message, "Use avistry_read tool_status to see what is there.");
                case "unsupported_version":
                    return Fail(action, AgentResult.Codes.UnsupportedVersion, message, "Ask the person to set it up in the tool's own inspector.");
                case "already_present":
                    return Fail(action, AgentResult.Codes.AlreadyPresent, message, "Use set_tool_component to change the one that is there.");
                case "second_d4rk": case "aao_and_d4rk":
                    return Fail(action, code, message, "Keep one optimiser. Ask the person which one.");
                default: return Fail(action, string.IsNullOrEmpty(code) ? AgentResult.Codes.Unsupported : code, message ?? "The tool could not be set up.");
            }
        }

        static AgentResult EditAddToolComponent(AgentArgs a)
        {
            if (!ToolEditArgs(a, false, out var spec, out var root, out var fields, out var preset, out var fail)) return fail;
            if (!ToolTarget(a, spec, root, out var target, out fail)) return fail;
            if (spec.add != null) return EditAddSpecial(a, spec, root, target, fields);
            string code = null, message = null;
            var type = CommunityTools.TypeOf(spec.type);
            if (a.planOnly ?? false)
            {
                if (spec.onRoot)
                {
                    ToolSetup.AddComponentByType(root.gameObject, spec.type, null, true, out code, out message);
                    if (code != "planned") return SetupRefusal(a.action, code, message);
                    if (!ToolSetup.CheckFields(type, fields, out code, out message)) return SetupRefusal(a.action, code, message);
                }
                else
                {
                    if (type == null) return SetupRefusal(a.action, "unsupported_version", $"This version of {spec.tool} has no {spec.name}.");
                    if (target.GetComponent(type) != null) return SetupRefusal(a.action, "already_present", $"{spec.name} is already on {target.name}.");
                    if (!ToolSetup.CheckFields(type, fields, out code, out message)) return SetupRefusal(a.action, code, message);
                    message = $"Adds {spec.name} to {target.name}.";
                }
                return AgentResult.Ok(a.action, D(("plan_only", true), ("component", spec.key), ("object", ObjectPath(target.transform, root)),
                    ("plan", message), ("explain", spec.explain), ("settings", fields.Count > 0 || preset != null ? Given(fields, preset) : null),
                    ("stays_in_upload", StaysInUpload(spec.tool)), ("needs", ToolSetupKind),
                    ("allowed", AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), spec.tool))));
            }
            if ((fail = NeedsToolSetup(a.action, root, spec.tool) ?? ToolGuard(a.action)) != null) return fail;
            return InScope(Window(), "Add " + spec.name, s_goAhead, () =>
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Component c;
                if (spec.onRoot)
                {
                    bool d4rk = spec.tool == CommunityTools.D4rk;
                    c = ToolSetup.AddComponentByType(root.gameObject, spec.type, d4rk ? null : fields, false, out code, out message);
                    if (c == null) return SetupRefusal(a.action, code, message);
                    if (d4rk && !(SetD4rkPreset(c, preset ?? "Standard", out code, out message) && D4rkCanChange(c, fields.Keys, out code, out message)
                        && ToolSetup.SetFields(c, fields, out code, out message)))
                    {
                        Undo.RevertAllDownToGroup(group);
                        return SetupRefusal(a.action, code, message);
                    }
                }
                else
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return SetupRefusal(a.action, "play_mode", "Leave Play mode first.");
                    if (type == null || !typeof(Component).IsAssignableFrom(type))
                        return SetupRefusal(a.action, "unsupported_version", $"This version of {spec.tool} has no {spec.name}.");
                    if (target.GetComponent(type) != null) return SetupRefusal(a.action, "already_present", $"{spec.name} is already on {target.name}.");
                    c = Undo.AddComponent(target, type);
                    if (c == null || !ToolSetup.SetFields(c, fields, out code, out message))
                    {
                        Undo.RevertAllDownToGroup(group);
                        return c == null ? SetupRefusal(a.action, "unsupported_version", $"{spec.name} could not be added.") : SetupRefusal(a.action, code, message);
                    }
                }
                var data = D(("component", spec.key), ("object", ObjectPath(c.transform, root)), ("settings", ToolValues(c, spec, out _)),
                    ("stays_in_upload", StaysInUpload(spec.tool)));
                return Done(a.action, data, $"Added {spec.name} to {c.gameObject.name}");
            });
        }

        static Dictionary<string, object> Given(Dictionary<string, object> fields, string preset)
        {
            var d = new Dictionary<string, object>(fields);
            if (preset != null) d[D4rkPreset] = preset;
            return d;
        }

        static AgentResult EditSetToolComponent(AgentArgs a)
        {
            if (!ToolEditArgs(a, true, out var spec, out var root, out var fields, out var preset, out var fail)) return fail;
            var type = CommunityTools.TypeOf(spec.type);
            if (type == null) return SetupRefusal(a.action, "unsupported_version", $"This version of {spec.tool} has no {spec.name}.");
            Component c;
            // A component off the root can be on several objects; the person allowed the tool, not a guess at which one.
            if (!string.IsNullOrWhiteSpace(a.objectPath) || !spec.onRoot)
            {
                if (!ToolTarget(a, spec, root, out var target, out fail)) return fail;
                c = target.GetComponent(type);
            }
            else
            {
                c = LocateToolComponent(a, spec, root, out fail);
                if (c == null && fail != null && fail.code != AgentResult.Codes.NotFound) return fail;
            }
            if (c == null)
                return Fail(a.action, AgentResult.Codes.NotFound, $"{spec.name} is not on the avatar{(a.objectPath != null ? " at that object" : "")}.",
                    "Use add_tool_component, or avistry_read tool_status to see what is there.");
            if (spec.tool == CommunityTools.D4rk && preset == null && !D4rkCanChange(c, fields.Keys, out string code, out string message))
                return SetupRefusal(a.action, code, message);
            var before = ToolValues(c, spec, out _);
            if ((fail = NeedsToolSetup(a.action, root, spec.tool) ?? ToolGuard(a.action)) != null) return fail;
            return InScope(Window(), "Change " + spec.name, s_goAhead, () =>
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                string why = null, text = null;
                // After a preset the greyed-out rules follow the preset's values, so they are checked again here.
                bool ok = (preset == null || (SetD4rkPreset(c, preset, out why, out text) && D4rkCanChange(c, fields.Keys, out why, out text)))
                    && ToolSetup.SetFields(c, fields, out why, out text);
                if (!ok)
                {
                    Undo.RevertAllDownToGroup(group);
                    return SetupRefusal(a.action, why, text);
                }
                var after = ToolValues(c, spec, out _);
                var changes = new List<object>();
                foreach (var kv in Given(fields, preset))
                {
                    before.TryGetValue(kv.Key, out var old);
                    after.TryGetValue(kv.Key, out var now);
                    changes.Add(D(("field", kv.Key), ("old", old), ("new", kv.Value), ("effective", now)));
                }
                var data = D(("component", spec.key), ("object", ObjectPath(c.transform, root)), ("changes", changes), ("settings", after));
                return Done(a.action, data, $"Changed {spec.name} on {c.gameObject.name}");
            });
        }

        static AgentResult EditOptimizeSetup(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            bool aao = CommunityTools.IsReady(CommunityTools.Aao), d4rk = CommunityTools.IsReady(CommunityTools.D4rk);
            if (!aao && !d4rk)
                return Fail(a.action, AgentResult.Codes.NotReady, "Neither Avatar Optimizer nor d4rk Avatar Optimizer is ready in this project.",
                    "Use avistry_read tools to see why; the person adds them in VCC.");
            string tool = aao ? CommunityTools.Aao : CommunityTools.D4rk;
            var spec = s_toolComponents.First(c => c.key == (aao ? "aao.trace_and_optimize" : "d4rk.optimizer"));
            ToolSetup.AddOptimiser(root.gameObject, true, out string code, out string message);
            if (code != "planned") return SetupRefusal(a.action, code, message);
            var data = D(("tool", tool), ("component", spec.key), ("plan", message), ("stays_in_upload", StaysInUpload(tool)),
                ("switch_warnings", SwitchWarnings(root)), ("needs", ToolSetupKind), ("allowed", AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), tool)));
            if (aao && d4rk) data["other"] = "d4rk Avatar Optimizer is installed too. Only Avatar Optimizer is added: never use both on one avatar.";
            if (a.planOnly ?? false)
            {
                data["plan_only"] = true;
                return AgentResult.Ok(a.action, data);
            }
            if ((fail = NeedsToolSetup(a.action, root, tool) ?? ToolGuard(a.action)) != null) return fail;
            return InScope(Window(), "Turn on upload optimisation", s_goAhead, () =>
            {
                var c = ToolSetup.AddOptimiser(root.gameObject, false, out code, out message);
                if (c == null) return SetupRefusal(a.action, code, message);
                data.Remove("plan");
                data.Remove("needs");
                data.Remove("allowed");
                data["object"] = ObjectPath(c.transform, root);
                data["settings"] = ToolValues(c, spec, out _);
                return Done(a.action, data, $"Turned on upload optimisation with {spec.name}");
            });
        }

        // Switches that show or hide parts or animate their materials: a merge of those parts is worth a test afterwards.
        static List<object> SwitchWarnings(Transform root)
        {
            var list = new List<object>();
            try
            {
                var g = FeatureScanner.ForRoot(root);
                if (g == null || g.failed) return list;
                foreach (var f in g.features)
                {
                    if (f == null || !(f.touchesVisibility || f.touchesColour || f.swapsMaterials)) continue;
                    if (list.Count >= MaxSwitchWarnings) { list.Add("and more"); break; }
                    list.Add($"“{f.label}” {(f.touchesVisibility ? "shows or hides parts" : "changes materials")}: try it after the next upload or in Play mode.");
                }
            }
            catch (Exception) { }
            return list;
        }

        static bool SetD4rkPreset(Component c, string preset, out string code, out string message)
        {
            code = "ok";
            message = null;
            try
            {
                var t = c.GetType();
                var set = t.GetMethod("SetPreset", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string) }, null);
                if (set == null) { code = "unsupported_version"; message = "This version of d4rk Avatar Optimizer has no presets Avistry knows."; return false; }
                var names = t.GetMethod("GetPresetNames", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)?.Invoke(c, null) as IEnumerable<string>;
                if (names != null && !names.Contains(preset))
                {
                    code = "bad_value";
                    message = $"d4rk does not offer {preset} here." + (preset == "Shader Toggles" ? " It needs Unity's build target to be Windows (PC)." : "");
                    return false;
                }
                Undo.RecordObject(c, "Set d4rk preset");
                set.Invoke(c, new object[] { preset });
                PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                return true;
            }
            catch (Exception)
            {
                code = "unsupported_version";
                message = "d4rk Avatar Optimizer's preset could not be set in this version.";
                return false;
            }
        }

        // d4rk greys out settings that depend on another one; the helper respects the same rule.
        static bool D4rkCanChange(Component c, IEnumerable<string> paths, out string code, out string message)
        {
            code = "ok";
            message = null;
            MethodInfo can;
            try { can = c.GetType().GetMethod("CanChangeSetting", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string) }, null); }
            catch (Exception) { return true; }
            if (can == null) return true;
            foreach (var p in paths)
            {
                string field = p.StartsWith("settings.", StringComparison.Ordinal) ? p.Substring(9) : p;
                bool ok;
                try { ok = !(can.Invoke(c, new object[] { field }) is bool b) || b; }
                catch (Exception) { ok = true; }
                if (!ok)
                {
                    code = "bad_value";
                    message = $"d4rk keeps {p} greyed out with the current settings. Change the setting it depends on first.";
                    return false;
                }
            }
            return true;
        }

        static AgentResult RequestToolSetup(AgentArgs a)
        {
            string action = a.action;
            var t = ToolOrFail(action, a.tool, true, out var fail);
            if (t == null) return fail;
            if (!s_toolComponents.Any(c => c.tool == t.Id))
                return Fail(action, AgentResult.Codes.Unsupported, $"The helper sets up no {t.Name} components.",
                    "Tools it sets up: " + string.Join(", ", s_toolComponents.Select(c => c.tool).Distinct()) + ".");
            if (!RequireAvatar(action, out var root, out fail)) return fail;
            string key = AvatarKeyOf(root);
            if (AgentAccess.ToolSetupAllowed(key, t.Id)) return Done(action, D(("avatar", root.name), ("tool", t.Id)), null);
            var words = t.AgentWords;
            var work = new PendingWork { kind = ToolSetupKind, avatarKey = key, avatarName = root.name, toolId = t.Id };
            return BeginRequest(work,
                Say("Your AI helper asks to add and change {0} components on {1}. They change what is uploaded.", t.Name, root.name),
                Say("{0} At upload: {1} {2} Each change is one Ctrl+Z step and nothing is written to files. This lasts until Unity closes.",
                    words.Length > 0 ? words[0] : t.Name, words.Length > 1 ? words[1] : "", words.Length > 2 ? words[2] : ""));
        }

        // Opening a window changes nothing; the person still sees what opens and presses any button inside it.
        static AgentResult RequestOpenTool(AgentArgs a)
        {
            string action = a.action;
            var t = ToolOrFail(action, a.tool, true, out var fail);
            if (t == null) return fail;
            if (CommunityTools.MenuOf(t.Id) == null)
                return Fail(action, AgentResult.Codes.Unsupported, $"The helper does not open {t.Name}'s windows.",
                    "Tools it opens: " + string.Join(", ", CommunityTools.All.Where(x => CommunityTools.MenuOf(x.Id) != null).Select(x => x.Id)) + ".");
            if (EditorApplication.isPlayingOrWillChangePlaymode) return Fail(action, AgentResult.Codes.Busy, "Unity is in play mode.", "Wait a moment and try again.");
            var root = CurrentRoot();
            var work = new PendingWork { kind = OpenToolKind, toolId = t.Id, avatarName = root != null ? root.name : null, avatarRoot = root };
            var detail = Say("Opens {0} at {1}. Opening it changes nothing; any button inside it is yours to press.", t.Name, CommunityTools.MenuOf(t.Id));
            if (t.NeedsSelection && root != null) detail.Then(Say("{0} is selected first, because the tool needs it selected.", root.name));
            return BeginRequest(work, root != null ? Say("Your AI helper asks to open {0} for {1}.", t.Name, root.name) : Say("Your AI helper asks to open {0}.", t.Name), detail);
        }

        static AgentResult FinishToolSetup(PendingWork work)
        {
            string name = CommunityTools.Find(work.toolId)?.Name ?? work.toolId;
            AgentAccess.AllowToolSetup(work.avatarKey, work.toolId);
            AgentAccess.Log($"Allowed setting up {name} on {work.avatarName}");
            return Done(work.kind, D(("avatar", work.avatarName), ("tool", work.toolId)), $"Allowed setting up {name} on {work.avatarName}");
        }

        // Called once the person allowed it. open_tool answers later, when the window has opened.
        static AgentResult FinishOpenTool(AgentAccess.Request req, PendingWork work)
        {
            var t = CommunityTools.Find(work.toolId);
            if (t == null || !t.Ready) return t != null ? NotReady(work.kind, t) : NotInstalled(work.kind, work.toolId);
            CommunityTools.OpenLater(t.Id, work.avatarRoot != null ? work.avatarRoot.gameObject : null, ok =>
            {
                if (ok) AgentAccess.Log("Opened " + t.Name);
                req.result = Clean(ok
                    ? Done(work.kind, D(("tool", t.Id), ("opened", true), ("menu", CommunityTools.MenuOf(t.Id))), "Opened " + t.Name)
                    : Fail(work.kind, AgentResult.Codes.Unsupported, $"{t.Name}'s window did not open. Its menu may have moved in this version.",
                        $"Ask the person to open it from the menu bar: {CommunityTools.MenuOf(t.Id)}."));
            });
            return null;
        }
    }
}

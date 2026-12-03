using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // One adapter per community tool: the facts Avistry holds about it and the rules that are its own.
    internal static partial class CommunityTools
    {
        // Ready and the version Avistry's facts were read from; false for a tool that is missing.
        internal static bool IsVerified(string id) => Find(id)?.VerifiedHere == true;

        // Tools NDMF runs at upload: they act only while its Apply on Build switch is not off.
        abstract class NdmfChild : Tool
        {
            protected NdmfChild(string id, string name, string use, string effect, string package, string verified, params string[] types)
                : base(id, name, use, effect, package, verified, types) { }

            internal override bool RunsUnderNdmf => true;
            internal override bool Acts(ToolUsage u) => u.Has(Id) && u.ndmfApplyOnBuild != false;
        }

        // NDMF runs Resolving to Transforming at -11000 and Optimizing at -1025 (NDMF 1.6.2).
        const int NdmfEarly = -11000, NdmfOptimize = -1025, VrcfuryOrder = -10000, D4rkWithMa = -15, PoiyomiLock = 100;

        sealed class ModularAvatarTool : NdmfChild
        {
            internal ModularAvatarTool() : base(ModularAvatar, "Modular Avatar", "Avistry adds new switches as Modular Avatar components, so they merge cleanly at upload.",
                "At upload, on a copy: merges its components into the avatar's menu, animator and armature. Your avatar in the scene is not changed.",
                "nadena.dev.modular-avatar", "1.11.1", "nadena.dev.modular_avatar.core.ModularAvatarMenuItem", "nadena.dev.modular_avatar.core.AvatarTagComponent")
            {
                Menu = "Tools/Modular Avatar/Show Modular Avatar Information";
                SearchWords = "ma modular avatar outfit clothing merge armature menu toggle";
                AgentWords = new[] { "Merges outfits and accessories into the avatar and builds menus and switches from its components.",
                    "Merges armatures and adds menu items and animator layers, through NDMF, on the upload copy.",
                    "Its components are removed; the merged result is uploaded.", "Avistry's new switches are Modular Avatar components." };
                ComponentBase = "nadena.dev.modular_avatar.core.AvatarTagComponent";
                OwnerPrefixes = new[] { "nadena.dev.modular_avatar." };
                AtUpload = true; Recommended = true; ReadsAvatar = true;
                BuildRank = 2;
            }

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on)
            {
                s.callbackOrder = IsVerified(Ndmf) ? NdmfEarly : (int?)null;
                if (on.Count > 0)
                    s.sentence = Loc.F("At upload, on a copy: merges its {0} component(s) into the avatar's menu, animator and armature. Your avatar in the scene is not changed.", on.Count);
            }
        }

        sealed class NdmfTool : Tool
        {
            internal NdmfTool() : base(Ndmf, "NDMF", "The base that Modular Avatar and Avatar Optimizer build on. Avistry only checks that it is there.",
                "At upload, on a copy: runs Modular Avatar, Avatar Optimizer and the other tools built on it. With Apply on Build off, none of them run.",
                "nadena.dev.ndmf", "1.6.2", "nadena.dev.ndmf.BuildContext", "nadena.dev.ndmf.AvatarProcessor")
            {
                Menu = "Tools/NDM Framework/Show NDMF Console";
                DirectOpenType = "nadena.dev.ndmf.ui.ErrorReportWindow"; DirectOpenMethod = "ShowReport";
                SearchWords = "ndmf framework build console errors";
                AgentWords = new[] { "The framework that runs Modular Avatar, Avatar Optimizer and VRCQuestTools at upload, on a copy of the avatar.",
                    "Runs each tool's steps in order. Apply on Build (Tools > NDM Framework) must be on.", "Nothing of its own.", "Avistry only checks that it is there and that Apply on Build is on." };
                AtUpload = true;
                BuildRank = 0;
            }

            internal override bool GatedByNdmf => true;

            // It has no components of its own: it acts when a tool it runs is on the avatar.
            internal override bool OnAvatar(ToolUsage u) => u.AnyUnderNdmf;
            internal override bool Acts(ToolUsage u) => u.ndmfApplyOnBuild != false && OnAvatar(u);

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on) =>
                s.callbackOrder = IsVerified(Ndmf) ? NdmfEarly : (int?)null;
        }

        sealed class VrcFuryTool : Tool
        {
            internal VrcFuryTool() : base(VrcFury, "VRCFury", "Its switches are shown read-only: they are built at upload, so you edit them in VRCFury.",
                "At upload, on a copy: builds its switches, menus and parameters. Your avatar in the scene is not changed.",
                "com.vrcfury.vrcfury", "1.1151.0", "VF.Model.VRCFury", "VF.Component.VRCFuryHapticPlug")
            {
                SearchWords = "vrcfury fury toggle menu parameters compressor sps";
                AgentWords = new[] { "Builds switches, merged armatures and other features from VRCFury components.",
                    "Builds its features on the upload copy. Enable VRCFury for uploads (Tools > VRCFury) must be on.",
                    "Its components are removed; the built result is uploaded.", "Avistry shows VRCFury switches read-only; change them in VRCFury." };
                ComponentBase = "VF.Component.VRCFuryComponent";
                OwnerPrefixes = new[] { "VF." };
                AtUpload = true; ReadsAvatar = true;
            }

            internal override bool Acts(ToolUsage u) => u.Has(Id) && u.vrcfuryUseInUpload != false;

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on)
            {
                s.callbackOrder = VerifiedHere ? VrcfuryOrder : (int?)null;
                if (on.Count > 0)
                    s.sentence = Loc.F("At upload, on a copy: builds its {0} component(s) into switches, menus and parameters. Your avatar in the scene is not changed.", on.Count);
            }
        }

        sealed class PoiyomiTool : Tool
        {
            // Poiyomi ships as an Assets import, so its package id is a guess (?); the Thry types are what detect it, and
            // its shaders (".poiyomi/" names) also show it is installed.
            internal PoiyomiTool() : base(Poiyomi, "Poiyomi and Thry editor", "Avistry unlocks and re-locks Poiyomi materials around its edits.",
                "At upload: locks every material and writes new shader files next to them. Unlocked ones turn pink.",
                "com.poiyomi.toon", "9.0.61", "Thry.ShaderOptimizer", "Thry.ShaderEditor")
            {
                Menu = "Thry/Shader Optimizer/Materials List";
                ShaderName = "poiyomi";
                PackageNames = new[] { "com.poiyomi.toon", "com.poiyomi.pro" };
                SearchWords = "poiyomi poi thry shader lock locked material";
                AgentWords = new[] { "The Poiyomi Toon shader with the Thry material editor. Materials are locked (optimised) before upload.",
                    "Locks materials that are still unlocked when you upload.", "The locked shader copies are uploaded.", "Avistry unlocks and re-locks Poiyomi materials around its texture edits." };
                AtUpload = true; ReadsAvatar = true;
            }

            internal override bool Acts(ToolUsage u) => u.poiyomiUnlocked != null && u.poiyomiUnlocked.Count > 0;

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on)
            {
                s.callbackOrder = VerifiedHere ? PoiyomiLock : (int?)null;
                if (u.poiyomiUnlocked != null)
                    s.sentence = u.poiyomiUnlocked.Count > 0
                        ? Loc.F("At upload: locks {0} unlocked Poiyomi material(s), plus any your base animation layers swap in. The material files stay locked afterwards.", u.poiyomiUnlocked.Count)
                        : Loc.T("At upload: locks any unlocked Poiyomi material. Every one on this avatar is already locked.");
            }
        }

        sealed class LilToonTool : Tool
        {
            internal LilToonTool() : base(LilToon, "lilToon", "Avistry reads and writes lilToon texture and colour properties.",
                "At upload: rewrites the lilToon shader files for a moment to drop features no material uses, then puts them back.",
                "jp.lilxyzw.liltoon", "2.4.1", "lilToon.lilToonInspector", "lilToon.lilMaterialUtils")
            {
                SearchWords = "liltoon lil shader material";
                AgentWords = new[] { "The lilToon shader and its material editor.", "Strips shader features the materials do not use.",
                    "The materials and their textures.", "Avistry reads and writes lilToon textures and colours." };
                // Its upload step order was not read, so it has no callback order.
                AtUpload = true; ReadsAvatar = true;
            }

            internal override bool Acts(ToolUsage u) => u.liltoonMaterials != null && u.liltoonMaterials.Count > 0;
        }

        sealed class AaoTool : NdmfChild
        {
            internal AaoTool() : base(Aao, "Avatar Optimizer (AAO)", "Merges and trims meshes and animator layers at upload. Avistry only measures and suggests.",
                "At upload, on a copy: merges parts and material slots and removes unused bones and objects. Only when the avatar has one of its components.",
                "com.anatawa12.avatar-optimizer", "1.9.25", "Anatawa12.AvatarOptimizer.TraceAndOptimize", "Anatawa12.AvatarOptimizer.AvatarTagComponent")
            {
                Page = "https://vpm.anatawa12.com/avatar-optimizer/";
                SearchWords = "aao avatar optimizer optimiser anatawa trace merge mesh";
                AgentWords = new[] { "Avatar Optimizer: optimises a copy of the avatar at upload. Trace and Optimize does the automatic part.",
                    "With Trace and Optimize: freezes unused shape keys, removes unused objects, merges parts, and trims PhysBones, animator layers and textures. Max Texture Size caps texture sizes.",
                    "Its components are removed; only the optimised result is uploaded. Your files stay as they are.",
                    "Avistry's Performance page measures the same costs. d4rk Avatar Optimizer does the same job: use one, never both." };
                ComponentBase = "Anatawa12.AvatarOptimizer.AvatarTagComponent";
                OwnerPrefixes = new[] { "Anatawa12.AvatarOptimizer." };
                AtUpload = true; Recommended = true; AddsOptimiser = true; ReadsAvatar = true;
            }

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on) =>
                s.callbackOrder = IsVerified(Ndmf) && VerifiedHere ? NdmfOptimize : (int?)null;
        }

        sealed class D4rkTool : Tool
        {
            internal D4rkTool() : base(D4rk, "d4rk Avatar Optimizer", "Merges switch layers and meshes at upload. Avistry only reports what it would change.",
                "At upload, on a copy: merges parts and switch layers. Two of its components switched on stop the upload.",
                "d4rkpl4y3r.d4rkavataroptimizer", "4.7.5", "d4rkAvatarOptimizer", "d4rkpl4y3r.AvatarOptimizer.AvatarBuildHook")
            {
                Menu = "Tools/d4rkpl4y3r/Avatar Optimizer Settings";
                Page = "https://github.com/d4rkc0d3r/d4rkAvatarOptimizer";
                SearchWords = "d4rk dark avatar optimizer optimiser merge mesh layers";
                AgentWords = new[] { "d4rk Avatar Optimizer: merges parts, materials and animator layers at upload.",
                    "Runs when Apply on upload is on and exactly one of its components is switched on; two stop the upload.",
                    "The component removes itself; the optimised result is uploaded.", "Avatar Optimizer does the same job: use one, never both." };
                ComponentBase = "d4rkAvatarOptimizer";
                AtUpload = true; AddsOptimiser = true; ReadsAvatar = true;
            }

            // Its one component type is a bare name, so only that exact name is its own.
            internal override bool OwnsType(string typeName) => typeName == ToolUsage.D4rkType;

            internal override bool Acts(ToolUsage u)
            {
                int n = u.On(Id).Count;
                // Two switched-on components stop the upload with an error, so neither runs.
                return n == 1 ? u.d4rkApplyOnUpload != false : n == 0 && u.d4rkNoComponentDefault == true;
            }

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on)
            {
                // It runs late (-15) when Modular Avatar 1.6 or newer is installed, else at -1025.
                if (VerifiedHere) s.callbackOrder = MaAtLeast16() ? D4rkWithMa : NdmfOptimize;
                if (on.Count == 0 && u.d4rkNoComponentDefault == true)
                    s.sentence = Loc.T("At upload, on a copy: optimises this avatar with its default settings, because its setting to optimise every upload is on.");
            }

            static bool MaAtLeast16() => IsReady(ModularAvatar) && VersionDiffers(VersionOf(ModularAvatar), "1.6.0") >= 0;
        }

        sealed class LilAvatarUtilsTool : Tool
        {
            const string WindowType = "jp.lilxyzw.avatarutils.AvatarUtils";

            internal LilAvatarUtilsTool() : base(LilAvatarUtils, "lilAvatarUtils", "A texture, material and animator clean-up tool. Use it for clean-up; Avistry does not repeat it.",
                "Nothing at upload. Its window changes files only when you press a button, and that cannot be undone.",
                "jp.lilxyzw.avatar-utils", "2.1.2", WindowType, "jp.lilxyzw.avatarutils.MaterialCleaner")
            {
                Menu = "Tools/lilAvatarUtils";
                Page = "https://github.com/lilxyzw/lilAvatarUtils";
                SearchWords = "lil avatar utils utilities clean cleanup textures materials";
                AgentWords = new[] { "A window that lists the avatar's textures, materials and animators, with clean-up buttons.", "Nothing.",
                    "Nothing.", "Its clean-up buttons change files; the helper never presses them." };
            }

            internal override bool OpenOnAvatar(GameObject avatar)
            {
                var type = TypeOf(WindowType);
                var target = type?.GetField("gameObject", BindingFlags.Instance | BindingFlags.Public);
                var analysed = type?.GetField("isAnalyzed", BindingFlags.Instance | BindingFlags.NonPublic);
                if (type == null || !typeof(EditorWindow).IsAssignableFrom(type) ||
                    target?.FieldType != typeof(GameObject) || analysed?.FieldType != typeof(bool)) return false;

                EditorApplication.ExecuteMenuItem(Menu);
                var window = EditorWindow.GetWindow(type);
                // The window analyses a new target on its next draw, just as when it is picked in its object field.
                target.SetValue(window, avatar);
                analysed.SetValue(window, false);
                window.Repaint();
                return true;
            }
        }

        sealed class GestureManagerTool : Tool
        {
            internal GestureManagerTool() : base(GestureManager, "Gesture Manager", "Try your menu and switches in Play mode before you upload.",
                "Only in Play mode. Adds a scene object, never inside your avatar.",
                "vrchat.blackstartx.gesture-manager", "3.9.3", "BlackStartX.GestureManager.GestureManager")
            {
                SearchWords = "gesture manager emulator play test menu";
                AgentWords = new[] { "A Play mode tester for menus and gestures.", "Nothing.", "Its tester is a scene object, not part of the avatar.",
                    "Use it to try switches before you upload. The helper adds one to the scene or starts Play mode only after you click Allow." };
                TesterType = ToolUsage.GestureManagerType;
                ReadsAvatar = true;
            }
        }

        sealed class Av3EmulatorTool : Tool
        {
            internal Av3EmulatorTool() : base(Av3Emulator, "Av3Emulator", "Try your menu, parameters and animator in Play mode before you upload.",
                "Only in Play mode. Adds a scene object, never inside your avatar.",
                "lyuma.av3emulator", "3.4.6", "Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator")
            {
                Menu = "Tools/Avatars 3.0 Emulator/Settings";
                SearchWords = "av3 avatars 3.0 emulator play test menu parameters";
                AgentWords = new[] { "A Play mode tester for menus, parameters and the animator.", "Nothing.", "Its tester is a scene object, not part of the avatar.",
                    "Use it to try switches before you upload. The helper adds one to the scene or starts Play mode only after you click Allow." };
                TesterType = ToolUsage.Av3EmulatorType;
                ReadsAvatar = true;
            }
        }

        sealed class QuestToolsTool : NdmfChild
        {
            internal QuestToolsTool() : base(QuestTools, "VRCQuestTools", "Converts an avatar for Quest. Use it after you finish editing.",
                "At upload, on a copy: converts the avatar for Quest, only when building for Android.",
                "com.github.kurotu.vrc-quest-tools", "3.0.4", "KRT.VRCQuestTools.VRCQuestTools", "KRT.VRCQuestTools.Components.AvatarConverterSettings")
            {
                Menu = "Tools/VRCQuestTools/Setup Avatar for Mobile";
                NeedsSelection = true;
                Page = "https://kurotu.github.io/VRCQuestTools";
                SearchWords = "quest mobile android vrcquesttools convert";
                AgentWords = new[] { "VRCQuestTools: converts the avatar for Android (Quest) at upload.",
                    "With Avatar Converter Settings on the root and an Android upload: converts materials to mobile shaders, removes PhysBones, contacts, vertex colours and extra material slots, and resizes menu icons.",
                    "Its components are removed; the converted materials and textures are uploaded.", "Avistry's Quest check lists the same problems." };
                ComponentBase = "KRT.VRCQuestTools.Components.VRCQuestToolsEditorOnly";
                OwnerPrefixes = new[] { "KRT.VRCQuestTools." };
                AtUpload = true; ReadsAvatar = true;
                BuildRank = 1;
            }

            internal override void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on)
            {
                // Its first passes run before Modular Avatar; the conversion runs in the phase its converter names.
                s.callbackOrder = IsVerified(Ndmf) && VerifiedHere ? NdmfEarly : (int?)null;
                if (u.questNdmfPhase == "Optimizing")
                    s.sentence = Loc.T("At upload, on a copy, when building for Android: picks the platform first, then converts the avatar for Quest just before Avatar Optimizer runs.");
            }
        }

        sealed class ThryPerfTool : Tool
        {
            internal ThryPerfTool() : base(ThryPerf, "Thry Avatar Performance Tools", "A second opinion on texture memory and animator cost.",
                "Nothing at upload. Its windows only read your avatar.",
                "de.thryrallo.vrc.avatar-performance-tools", "1.3.2", "Thry.AvatarHelpers.AvatarEvaluator", "Thry.AvatarHelpers.TextureVRAM")
            {
                Menu = "Thry/Avatar/VRAM";
                DirectOpenType = "Thry.AvatarHelpers.TextureVRAM"; DirectOpenMethod = "Init";
                Page = "https://github.com/Thryrallo/VRC-Avatar-Performance-Tools";
                SearchWords = "thry performance vram memory texture evaluator";
                AgentWords = new[] { "Thry's texture memory (VRAM) and avatar evaluator windows.", "Nothing.", "Nothing.", "A second opinion on Avistry's texture memory numbers." };
                ReadsAvatar = true;
            }
        }

        sealed class AacTool : Tool
        {
            internal AacTool() : base(Aac, "Animator As Code", "A code library some avatars were built with. Avistry only notes that it is installed.",
                "Nothing at upload. It only runs inside other scripts that build animators.",
                "dev.hai-vr.animator-as-code.v1", "1.0.9930", "AnimatorAsCode.V1.AacV1", "AnimatorAsCode.V1.AacFlBase")
            {
                SearchWords = "aac animator as code library";
                AgentWords = new[] { "Animator As Code: a code library some avatars were built with.", "Nothing.", "Nothing.", "Avistry only notes that it is installed; the helper never runs it." };
            }
        }
    }
}

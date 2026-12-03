using System;
using System.Linq;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const string AvatarReferenceSite = "https://creators.vrchat.com/";

        static readonly (string id, string group, string title, string path, string summary, string tags)[] s_avatarReference =
        {
            ("overview", "setup", "Avatar authoring", "avatars/",
                "The Avatar Descriptor connects the rig, viewpoint, lip sync, eye setup, playable layers and expression assets. Build & Test lets you preview a local avatar.", "av3 descriptor viewpoint visemes local test"),
            ("quickstart", "setup", "Creator documentation quickstart", "getting-started",
                "Start from an avatar project with the VRChat SDK and a supported editor. The quickstart links the setup and avatar creation guides.", "creator companion vcc project"),
            ("first_avatar", "setup", "Creating your first avatar", "avatars/creating-your-first-avatar",
                "Import a model, configure its rig and materials, add a descriptor, set viewpoint and expressions, then check the avatar in the SDK Builder.", "fbx import descriptor prototype upload"),
            ("rig", "setup", "Rig requirements", "avatars/rig-requirements",
                "Check humanoid bone mappings, hierarchy, eye axes, hands and full-body tracking in the configured rig. The guide notes that some details are dated, so also check current SDK diagnostics.", "armature bones humanoid generic skeleton fingers eyes fbt"),
            ("impostors", "setup", "Impostors", "avatars/avatar-impostors",
                "An impostor is a lightweight representation that can be shown when the actual avatar is unavailable or hidden. Configure affected transforms and capture quality with VRCImpostorSettings.", "impostor representation visibility fallback"),
            ("scaling", "setup", "Avatar scaling", "avatars/avatar-scaling",
                "VRChat applies player scaling through the avatar root. The descriptor viewpoint influences eye height, and bounds and tracking need checking at the scales users will see.", "eye height root scale bounds height viewpoint"),
            ("quality", "setup", "Avatar quality guidelines", "avatars/avatar-quality-guidelines",
                "Check deformation, clipping, view position, speech and eye motion, expression controls, and consistency of textures and UVs before assessing the avatar in context.", "topology proportions outfit clipping secondary motion usability"),

            ("animator_parameters", "animation", "Animator and expression parameters", "avatars/animator-parameters/",
                "Built-in animator parameters are separate from custom expression parameters. VRChat documents a 256-bit synced budget and adjustable encoding for supported synced Int and Float entries. Reuse the Expression Parameters asset across PC and Quest because syncing depends on parameter order and type. Inspect the installed SDK and actual asset before estimating cost.", "bool int float network synced memory bit width signed unsigned cross platform index"),
            ("preview_mode", "animation", "Avatar menu preview mode", "avatars/animator-parameters/preview-mode",
                "Use the built-in Int parameter PreviewMode for a dedicated pose or animation while the avatar is previewed in the VRChat menu.", "previewmode pose animation avatar selector"),
            ("expressions", "animation", "Expressions Menu and controls", "avatars/expression-menu-and-controls",
                "Menus link controls to expression parameters. A menu has up to eight controls. Use submenus for grouping and choose a control type that matches the expected parameter behaviour.", "toggle button submenu puppet radial slider parameter"),
            ("playable_layers", "animation", "Playable Layers", "avatars/playable-layers",
                "The descriptor combines separate controllers for locomotion, additive motion, gestures, actions and effects as applicable. Inspect masks and property collisions. Material and shader property animation normally belongs in FX.", "base additive gesture action fx avatar mask material animation shader sitting pose"),
            ("write_defaults", "animation", "Write Defaults and reset values", "avatars/#write-defaults-on-states",
                "Inspect the existing controller's Write Defaults conventions. When authoring an Off layer, explicitly animate its affected properties in each state and avoid relying on empty states to reset them.", "wd write defaults on off neutral state material clip reset"),
            ("state_behaviors", "animation", "State Behaviors", "avatars/state-behaviors",
                "VRChat state behaviours can change animator and playable layer weights, locomotion, tracking, pose space and parameter values. Check where a subsequent state restores any setting you change.", "parameter driver tracking layer weight locomotion state machine behaviour"),
            ("face_tracking", "animation", "Face tracking, eye look and lip sync", "avatars/face-tracking/",
                "Map tracked expressions, visemes and eye motion in the Avatar Descriptor. Blendshape sets can combine contributions across meshes. Test interactions between eye tracking, eyelids, audio visemes and controller expressions.", "vrcft unified expressions viseme gaze blink mesh eyelid"),
            ("osc_face_tracking", "animation", "OSC face tracking", "avatars/face-tracking/osc",
                "External trackers can feed the documented Unified Expressions keys over OSC. Check the descriptor setup and the current message format. VRChat can synchronize native tracking data separately from custom synced parameters.", "osc tracker vrcft udp unified expressions network"),

            ("avatar_components", "components", "Avatar Components", "avatars/avatar-components/",
                "The SDK provides built-in components for secondary motion, contact detection, constraints, raycasts and first-person visibility. Check the component and target platform before relying on it.", "physbones contacts constraints raycast head chop"),
            ("debug_components", "components", "Debugging Avatar Components", "avatars/avatar-components/debugging-avatar-components",
                "Use the SDK editor visualizations and the in-client Avatar Overlay to inspect where avatar components act. Confirm user interaction permissions and client behaviour during testing.", "gizmos avatar overlay debug contacts physbones"),
            ("raycast", "components", "Avatar Raycast", "avatars/avatar-components/raycast",
                "VRCRaycast can position a target transform at a hit point and exposes documented output parameters. Inspect its version, ray settings and platform compatibility when wiring animation controls.", "vrcraycast ray hit distance colliders layer mask animator"),
            ("head_chop", "components", "Head Chop", "avatars/avatar-components/vrc-headchop",
                "VRCHeadChop controls which bones are scaled for first-person visibility. Inspect the affected transforms when hair, accessories or body parts clip into the camera or disappear unexpectedly.", "vrcheadchop first person fpv camera clipping bones"),
            ("component_allowlist", "platforms", "Allowed Avatar Components", "avatars/whitelisted-avatar-components/whitelisted-avatar-components",
                "VRChat restricts which components can ship on avatars. Consult its allowlist and the target's extra limits before depending on a component or custom script.", "allowlist whitelist runtime camera scripts compatibility finalik dynbone android"),
            ("common_components", "components", "Common Components", "common-components/",
                "PhysBones, Contacts and VRChat Constraints can be used on avatars and in worlds. Their avatar workflows differ from world scripting use.", "physbones contacts constraints"),
            ("physbones", "components", "PhysBones", "common-components/physbones",
                "PhysBones add secondary motion. Inspect the root, affected chain, limits, collision settings, interaction permissions and outputs. Measure their cost on the chosen platform.", "hair tail clothing spring motion stretch squish collider grab pose"),
            ("contacts", "components", "Contacts", "common-components/contacts/",
                "Contact Senders and Receivers use matching tags and configured shapes. Avatar receivers drive parameters. Check self and other filtering, interaction permissions and the receiver mode.", "trigger sender receiver collision tags parameter proximity touch"),
            ("contact_tags", "components", "Built-in Contact Tags", "common-components/contacts/built-in-contact-tags",
                "Use the documented standard contact tags when you want interoperability with other avatars. Custom tags can keep a specific interaction separate.", "body hands contact tags sender receiver built in"),
            ("constraints", "components", "VRChat Constraints", "common-components/constraints/",
                "VRChat Constraints transform a target using weighted sources. Review target, spaces, offsets, freeze behaviour, count and chain depth when replacing or tuning constraints.", "vrc constraints transform freeze world parenting optimization"),
            ("constraints_api", "components", "Constraints API", "common-components/constraints/constraints-api",
                "The API reference covers supported properties, sources and configuration updates for editor tooling and world scripting. Confirm the installed SDK exposes the required member.", "constraint api csharp sdk udon apply configuration"),
            ("aim_constraint", "components", "Aim Constraint", "common-components/constraints/vrc-aim-constraint",
                "Aim rotates a target toward weighted sources and lets you choose which axis points forward. Use the up and offset settings to control unwanted twist.", "vrcaimconstraint look direction axis"),
            ("look_at_constraint", "components", "Look At Constraint", "common-components/constraints/vrc-look-at-constraint",
                "Look At turns the target's positive Z axis toward its sources. Inspect the sources, up settings and offsets when the target faces the wrong direction.", "vrclookatconstraint positive z forward rotation"),
            ("parent_constraint", "components", "Parent Constraint", "common-components/constraints/vrc-parent-constraint",
                "Parent Constraint follows source position and rotation without reparenting the target. Sources, weights and offsets determine its effective frame.", "vrcparentconstraint parent weight follow"),
            ("position_constraint", "components", "Position Constraint", "common-components/constraints/vrc-position-constraint",
                "Position Constraint follows weighted source positions. Inspect axis masks and offsets to preserve the intended channels.", "vrcpositionconstraint translation xyz axis"),
            ("rotation_constraint", "components", "Rotation Constraint", "common-components/constraints/vrc-rotation-constraint",
                "Rotation Constraint follows weighted source rotations. Inspect axes, rest rotation and offsets to avoid unwanted roll.", "vrcrotationconstraint rotation xyz axis"),
            ("scale_constraint", "components", "Scale Constraint", "common-components/constraints/vrc-scale-constraint",
                "Scale Constraint follows weighted source scales. Check axes, rest scale and offsets before applying it to an object whose size matters.", "vrcscaleconstraint scale xyz axis"),

            ("performance_ranks", "performance", "Avatar Performance Ranks", "avatars/avatar-performance-ranking-system",
                "Performance Ranks compare avatar statistics against platform-specific limits. Check the measured triangles, textures, material slots, renderers, bones and components for the target.", "excellent poor triangle material texture vram rank bounds mobile quest android"),
            ("optimization", "performance", "Avatar optimization tips", "avatars/avatar-optimizing-tips",
                "Measure first. Common wins include fewer renderers and material slots, appropriate texture sizes and compression, and fewer shader passes. Confirm what is shared or animated before merging parts.", "reduce draw calls vram textures compression passes keywords tessellation"),
            ("bundle_size", "performance", "Avatar size limits", "avatars/avatar-size-limits",
                "Download size and uncompressed bundle size are separate, platform-specific limits. Check both in the SDK Builder and measure texture VRAM separately.", "bundle download uncompressed upload size limits vram compression"),
            ("shader_fallbacks", "materials", "Shader blocking and fallbacks", "avatars/shader-fallback-system",
                "VRChat can replace an avatar shader for viewers who block it. VRCFallback shader tags guide the replacement. Check the fallback appearance separately from the original shader and from mobile shader eligibility.", "vrchat shader blocked vrcfallback safety toon cutout poiyomi"),
            ("mobile_shaders", "materials", "Android avatar shader and component limits", "platforms/android/quest-content-limitations",
                "Android and Quest avatars use the SDK-supported mobile shader list. Plan supported replacement materials for Poiyomi meshes on mobile and verify against the active SDK allowlist.", "android quest ios mobile shader allowlist poi poiyomi material supported replacement"),
            ("mobile_optimization", "performance", "Android content optimization", "platforms/android/quest-content-optimization",
                "Budget Android avatar geometry, bones, material slots, imported textures and shader work for mobile hardware. Check avatar-specific limits separately from world optimization advice.", "quest android mobile gpu compression texture renderers bones best practices"),

            ("platforms", "platforms", "VRChat platforms", "platforms/",
                "The SDK targets Windows, Android and iOS. Check the requested build target before editing materials or deciding which restrictions apply.", "pc windows desktop quest android ios platform build target"),
            ("android", "platforms", "Android and Quest guides", "platforms/android/",
                "Android documentation covers project setup, mobile testing, cross-platform authoring and Android content limits. Use the avatar-specific sections for avatar decisions.", "quest android mobile docs setup"),
            ("android_setup", "platforms", "Android project setup", "platforms/android/setting-up-unity-for-creating-quest-content",
                "Install Android build support and switch the Unity target using the SDK workflow. Reimported textures and mobile materials need checking after the switch.", "quest unity android module import build"),
            ("android_test", "platforms", "Build and Test for Android", "platforms/android/build-test-mobile",
                "Configure Unity and the device connection, then use the SDK's Build and Test workflow to preview an avatar on Android without publishing.", "android quest build test adb device preview local"),
            ("mobile_best_practices", "platforms", "Mobile best practices", "platforms/android/android-best-practices",
                "This guide is geared toward mobile worlds. For avatar shader choices and upload constraints, use the avatar-specific mobile limitations and performance pages.", "mobile workflow world scope distinction"),
            ("cross_platform", "platforms", "Cross-platform Unity setup", "platforms/android/cross-platform-setup",
                "Choose a consistent workflow for switching targets, validating imported assets and building each platform. Check that the variants are linked to the intended avatar identity.", "cross platform switch unity android ios pc variant"),
            ("platform_overrides", "platforms", "Per-platform avatar overrides", "avatars/per-platform-avatar-overrides",
                "The SDK can publish different authored avatar variants to the same avatar ID. Use an appropriate mobile material set and check parameter compatibility across platform variants.", "per platform override quest android windows prefab variant mobile materials"),
            ("ios", "platforms", "iOS guides", "platforms/iOS/",
                "VRChat directs iOS avatar authors to its Android and Quest content restrictions and optimization guidance. Confirm the iOS build setup and device-specific testing workflow.", "apple iphone ipad ios mobile shader limitations"),
            ("ios_setup", "platforms", "iOS project setup", "platforms/iOS/setting-up-unity-for-creating-ios-content",
                "Install iOS build support, switch the target and use the SDK Builder for the iOS variant. Validate the variant's imported content for that target.", "apple iphone ios unity module build publish"),
            ("ios_test", "platforms", "Build and Test for iOS", "platforms/iOS/build-test-mobile",
                "Build and Test can transfer a local test avatar to the iOS client. The guide explains the local network pairing workflow and how to find the test avatar.", "ios iphone device local testing vtp network"),
            ("pc", "platforms", "PC authoring", "platforms/pc/",
                "PC authoring uses the supported Windows Unity target. Shader visibility still depends on VRChat's viewer and fallback settings.", "pc windows desktop steamvr shader fallback"),
            ("steamvr_hands", "platforms", "SteamVR skeletal hand tracking", "platforms/pc/steamvr-drivers",
                "This guide is for SteamVR skeletal input driver authors. Keep driver support distinct from the avatar's humanoid finger mapping.", "steamvr fingers tracking controllers hand input"),

            ("sdk_setup", "sdk", "SDK setup", "sdk/",
                "Use the Creator Companion's avatar project workflow. Check Unity and SDK versions before using newer features, and select the intended build target.", "vcc creator companion unity sdk setup version"),
            ("sdk_callbacks", "sdk", "SDK build callbacks", "sdk/build-pipeline-callbacks-and-interfaces",
                "SDK callbacks can affect avatar build outputs beyond the scene preview. Read the callback contract and use a controlled build to validate any effects from other authoring tools.", "preprocess callbacks build pipeline editor only ieditoronly"),
            ("sdk_detection", "sdk", "SDK detection", "sdk/detecting-vrcsdk",
                "SDK packages and version defines are the supported basis for detecting optional SDK capabilities. Treat a missing integration as unavailable and inspect installed types before relying on a version-specific member.", "assembly asmdef dependency sdk version define reflection compile"),
            ("example_central", "sdk", "SDK Example Central", "sdk/example-central",
                "Example Central is a reference for SDK examples. Check the available examples for the project type you are working in.", "learning sample example central"),
            ("sdk_api", "sdk", "Public SDK API", "sdk/public-sdk-api",
                "The installed SDK exposes public builder APIs and lifecycle events. Check the installed signatures and distinguish a local test build from publishing.", "public api sdk builder programmatic build callbacks"),
            ("sdk_troubleshooting", "sdk", "SDK troubleshooting", "sdk/sdk-troubleshooting",
                "Check Unity console errors and SDK package compatibility when the Builder or its windows are missing. Use the support links for issues that persist after local diagnosis.", "missing builder console compile errors window vrchat sdk"),
            ("update_sdk", "sdk", "Updating the SDK", "sdk/updating-the-sdk",
                "Back up or version the project, then use the supported Creator Companion update flow. Validate SDK dependencies and avatar behaviour again after updating.", "vcc update package backup migrate legacy sdk3"),
            ("manage_unity", "sdk", "Managing Unity versions", "sdk/upgrade/",
                "Choose a Unity version supported by the current VRChat SDK. Use the relevant migration guide when opening a project from a different editor version.", "unity editor version compatibility upgrade"),
            ("unity_version", "sdk", "Current supported Unity version", "sdk/upgrade/current-unity-version",
                "Check the supported Unity build and known issues before changing editors. Validate the project against the SDK package versions actually installed.", "unity 2022 editor supported security version"),
            ("minor_unity_upgrade", "sdk", "Minor Unity upgrades", "sdk/upgrade/migrating-to-a-newer-minor-unity-version",
                "Work from a copy when moving to a newer Unity patch. Check import warnings, installed editor modules and the resulting build before treating the migration as accepted.", "unity patch minor migrate version warning"),
            ("unity_2022_upgrade", "sdk", "Migrating older projects to Unity 2022", "sdk/upgrade/unity-2022",
                "Use the Unity 2022 migration workflow for older projects, starting from a backup. Revalidate imported assets, packages, render setup and SDK behaviour.", "2019 2022 migration creator companion packages"),
            ("new_project_2022", "sdk", "Creating a Unity 2022 project", "sdk/upgrade/worlds-and-avatars-in-2022",
                "Start new projects from a Creator Companion template for the supported editor version. Use the avatar template for avatar authoring.", "new project unity 2022 vcc template"),
            ("blueprint", "sdk", "VRCPipelineManager and blueprint ID", "sdk/vrcpipelinemanager",
                "The Blueprint ID identifies published content. Verify which avatar identity a project or platform variant is linked to before any publishing action.", "pipeline manager blueprint id avatar publish duplicate override"),
        };

        static AgentResult ReadAvatarReference(AgentArgs a)
        {
            string topic = a.topic?.Trim();
            var groups = s_avatarReference.Select(entry => entry.group).Distinct().ToArray();
            if (!string.IsNullOrEmpty(topic) && !s_avatarReference.Any(entry => AvatarReferenceMatch(entry.id, topic) || AvatarReferenceMatch(entry.group, topic)))
                return Invalid(a.action, "Choose an avatar reference topic or group, or use query to find one.");

            var words = (a.query ?? "").Split(new[] { ' ', '\t', '\r', '\n', ',', '?', '/', '-', '_' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(word => word.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
            var matches = s_avatarReference
                .Where(entry => string.IsNullOrEmpty(topic) || AvatarReferenceMatch(entry.id, topic) || AvatarReferenceMatch(entry.group, topic))
                .Select(entry => (entry, score: words.Sum(word => AvatarReferenceScore(entry.id, entry.title, entry.tags, entry.summary, word))))
                .Where(item => words.Length == 0 || item.score > 0)
                .OrderByDescending(item => item.score).Select(item => item.entry).ToArray();

            int offset = Math.Max(0, a.offset ?? 0);
            int limit = Math.Clamp(a.max ?? 12, 1, 30);
            var rows = matches.Skip(offset).Take(limit).Select(entry => (object)D(
                ("id", entry.id), ("group", entry.group), ("title", entry.title),
                ("summary", entry.summary), ("url", AvatarReferenceSite + entry.path))).ToList();
            int? next = offset < matches.Length && matches.Length - offset > rows.Count ? offset + rows.Count : (int?)null;

            return AgentResult.Ok(a.action, D(("source", "VRChat Creator Documentation"), ("reviewed", "2026-12-03"),
                ("groups", groups), ("offset", offset), ("total", matches.Length), ("next_offset", next), ("rows", rows),
                ("scope", "Offline documentation summaries. Check the installed shader, SDK and current avatar separately."),
                ("checks", "Use avatar_inspect, features and menu for authored setup. Use performance, quest_check and upload_check for current checks.")));
        }

        static bool AvatarReferenceMatch(string value, string filter) => string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);

        static int AvatarReferenceScore(string id, string title, string tags, string summary, string word)
        {
            if (AvatarReferenceMatch(id, word)) return 8;
            if (title.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return 4;
            if (tags.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) return 2;
            return summary.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0;
        }
    }
}

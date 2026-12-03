using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The rest of the community tools for the helper: what each tool does at upload, more components it may add,
    // removing one, and the heavier steps (VRCQuestTools for Android, Setup Outfit, Play testers, Play mode) that run
    // only after the person clicks Allow, with how to undo them in the banner.
    internal static partial class AgentApi
    {
        sealed class ToolAdd
        {
            public AgentArgs a;
            public Transform root;
            public GameObject target;
            public Dictionary<string, object> fields;
            public bool planOnly;
            public string code, message;
            // A refusal found while reading the helper's arguments, before ToolSetup is asked.
            public AgentResult fail;
        }

        const string QuestSetupKind = "quest_setup", ToolStepKind = "run_tool_step";
        const string StepSetupOutfit = "ma_setup_outfit", StepAddTester = "add_play_tester", StepPlayTest = "play_test";
        const string SetupOutfitType = "nadena.dev.modular_avatar.core.editor.SetupOutfit";
        const int MaxShapeKeyNames = 30;
        const double PlayWaitSeconds = 3;

        static readonly string[] s_toolSteps = { StepSetupOutfit, StepAddTester, StepPlayTest };
        static readonly string[] s_maParameterKeys = { "name", "sync_type", "default", "saved", "local_only" };

        // Steps the helper does not run, with the reason and what the person can do instead.
        static readonly Dictionary<string, string[]> s_stepsNotOffered = new Dictionary<string, string[]>
        {
            { "questtools_bake", new[] { "VRCQuestTools has no public way to convert an avatar by script, and its Convert button writes files and removes components that Ctrl+Z cannot bring back.",
                "Use avistry_request quest_setup to convert at upload instead, or open_tool with tool questtools so the person converts there." } },
            { "vrcfury_test_copy", new[] { "VRCFury's test copy runs every tool's upload step outside an upload, which can lock Poiyomi materials in their files, and it replaces an earlier test copy for good.",
                "Ask the person to use Tools > VRCFury > Build an Editor Test Copy, or use run_tool_step play_test." } },
            { "poiyomi_unlock", new[] { "Poiyomi's unlock deletes locked shader files that Ctrl+Z cannot bring back, and contacts Thry's website.",
                "Ask the person to use the Unlock button in the material's Poiyomi inspector." } },
            { "poiyomi_lock", new[] { "Poiyomi's lock writes shader files that Ctrl+Z cannot remove, and contacts Thry's website. Poiyomi locks unlocked materials at upload by itself.",
                "Ask the person to use the Lock button in the material's Poiyomi inspector if they want it now." } },
            { "liltoon_fix_lighting", new[] { "lilToon's Fix lighting can create or change lilToon's own project setting, and the anchor object it makes is not recorded for Ctrl+Z.",
                "Ask the person to use GameObject > lilToon > [GameObject] Fix lighting." } },
        };

        static void MoreToolActions(string id, List<object> list)
        {
            if (s_toolComponents.Any(c => c.tool == id)) list.Add("remove_tool_component");
            if (id == CommunityTools.QuestTools) list.Add(QuestSetupKind);
            if (id == CommunityTools.ModularAvatar || id == CommunityTools.GestureManager || id == CommunityTools.Av3Emulator) list.Add(ToolStepKind);
        }

        static Dictionary<string, object> ConflictRow(ToolUsage.Conflict c, Transform root)
        {
            var objects = new List<object>();
            var materials = new List<object>();
            foreach (var o in c.select)
            {
                if (o is GameObject go) objects.Add(ObjectPath(go.transform, root));
                else if (o is Component comp && comp != null) objects.Add(ObjectPath(comp.transform, root));
                else if (o is Material m && m != null) materials.Add(m.name);
            }
            var row = D(("code", c.code), ("severity", c.severity), ("tools", c.tools?.Select(x => (object)x).ToList()), ("message", c.message),
                ("objects", objects));
            if (materials.Count > 0) row["materials"] = materials;
            return row;
        }

        static AgentResult ReadUploadEffects(AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            var report = ToolEffects.Of(root);
            var steps = new List<object>();
            foreach (var s in report.steps)
            {
                var row = D(("tool", s.tool), ("name", s.name), ("place", s.place > 0 ? (object)s.place : null), ("shared_place", s.sharedPlace),
                    ("callback_order", s.callbackOrder), ("at_upload", s.atUpload), ("changes_this_avatar", s.acts), ("does", s.sentence));
                if (s.orderNote != null) row["order_note"] = s.orderNote;
                var comps = s.components.Where(c => c != null).ToList();
                if (comps.Count > 0)
                {
                    row["component_count"] = comps.Count;
                    row["components"] = comps.Take(MaxToolRows)
                        .Select(c => (object)D(("path", ObjectPath(c.transform, root)), ("type", c.GetType().Name))).ToList();
                }
                steps.Add(row);
            }
            return AgentResult.Ok(a.action, D(("avatar", root.name), ("steps", steps),
                ("conflicts", report.Conflicts.Select(c => (object)ConflictRow(c, root)).ToList()),
                ("note", "Steps are in build order by place. place is null where the order is not known, and steps that share a place may run either way round. " +
                         "It describes what is on the avatar now; the real result is known only after a build.")));
        }

        static void ToolStatusExtras(string id, Transform root, ToolUsage usage, Dictionary<string, object> data)
        {
            if (id == CommunityTools.GestureManager || id == CommunityTools.Av3Emulator)
            {
                data["play_testers"] = ToolUsage.SceneTesters().Select(x => (object)TesterRow(x.tester, x.id)).ToList();
                data["in_play_mode"] = EditorApplication.isPlaying;
                data["tester_note"] = "Play testers are scene objects outside the avatar and act only in Play mode; keep one in the open scenes. " +
                                      "avistry_request run_tool_step add_play_tester adds one and play_test enters Play mode, each after the person allows it.";
                return;
            }
            if (root == null) return;
            switch (id)
            {
                case CommunityTools.Poiyomi:
                    if (usage.poiyomiLocked == null) { data["materials_note"] = "Avistry could not read Thry's lock state in this version."; return; }
                    data["locked_count"] = usage.poiyomiLocked.Count;
                    data["unlocked"] = MaterialRows(usage.poiyomiUnlocked);
                    data["special_layer_only"] = usage.poiyomiSpecialOnly.Where(p => p.material != null).Take(MaxToolRows)
                        .Select(p => (object)D(("material", p.material.name), ("asset", AssetDatabase.GetAssetPath(p.material)), ("layer", p.layer))).ToList();
                    data["at_upload"] = "Poiyomi locks the unlocked materials on this avatar and the ones its base animation layers swap in; they stay locked in their files afterwards. " +
                                        "Materials swapped in only by the Sitting, T-Pose or IK Pose layers are not locked and show pink.";
                    return;
                case CommunityTools.LilToon:
                    if (usage.liltoonMaterials == null) { data["materials_note"] = "Avistry could not read lilToon's shader check in this version."; return; }
                    data["material_count"] = usage.liltoonMaterials.Count;
                    data["materials"] = MaterialRows(usage.liltoonMaterials);
                    return;
                case CommunityTools.ThryPerf:
                    if (!(ThryForRead(root) is ThryTextureMemory.Reading thry))
                    {
                        data["memory_note"] = "Thry's texture memory could not be read for this avatar.";
                        return;
                    }
                    string quality = ThryTextureMemory.TextureQuality(thry);
                    data["thry_texture_memory"] = ThryData(thry);
                    data["memory_mib"] = Math.Round(thry.bytes / 1048576.0, 1);
                    data["texture_rating"] = quality;
                    data["pc_texture_rating"] = BuildPipeline.GetBuildTargetGroup(thry.activeBuildTarget) == BuildTargetGroup.Standalone ? quality : null;
                    data["memory_note"] = ThryTextureMemory.Scope;
                    return;
            }
        }

        static List<object> MaterialRows(List<Material> list)
        {
            var rows = new List<object>();
            if (list == null) return rows;
            foreach (var m in list)
            {
                if (m == null) continue;
                if (rows.Count >= MaxToolRows) { rows.Add(D(("more", list.Count - MaxToolRows))); break; }
                rows.Add(D(("material", m.name), ("asset", AssetDatabase.GetAssetPath(m))));
            }
            return rows;
        }

        static Dictionary<string, object> TesterRow(Component c, string id)
        {
            var row = D(("tool", id), ("object", c.gameObject.name), ("scene", c.gameObject.scene.name),
                ("switched_on", ToolUsage.TesterSwitchedOn(c)));
            if (id != CommunityTools.GestureManager) return row;
            var options = D();
            try
            {
                using (var so = new SerializedObject(c))
                    foreach (var f in new[] { "isRemote", "vrMode", "isOnFriendsList", "loadStored" })
                    {
                        var p = so.FindProperty("settings." + f);
                        if (p != null) options[f] = PropertyValue(p);
                    }
            }
            catch (Exception) { }
            row["options"] = options;
            return row;
        }

        // VRCFury keeps one feature per component; a key with a feature only matches the component holding it.
        static bool HoldsFeature(Component c, ToolComponent spec)
        {
            if (spec.feature == null) return true;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            try
            {
                var features = new List<object> { c.GetType().GetField("content", flags)?.GetValue(c) };
                var config = c.GetType().GetField("config", flags)?.GetValue(c);
                if (config?.GetType().GetField("features", flags)?.GetValue(config) is System.Collections.IEnumerable list)
                    foreach (var f in list) features.Add(f);
                return features.Any(f => f != null && Array.IndexOf(spec.feature, f.GetType().FullName) >= 0);
            }
            catch (Exception) { return false; }
        }

        // The component a set or remove acts on: on the named object, or the one on the avatar root.
        static Component LocateToolComponent(AgentArgs a, ToolComponent spec, Transform root, out AgentResult fail)
        {
            fail = null;
            var type = CommunityTools.TypeOf(spec.type);
            if (type == null || !typeof(Component).IsAssignableFrom(type))
            {
                fail = SetupRefusal(a.action, "unsupported_version", $"This version of {spec.tool} has no {spec.name}.");
                return null;
            }
            IEnumerable<Component> pool;
            if (!string.IsNullOrWhiteSpace(a.objectPath) || (!spec.onRoot && !spec.rootToo))
            {
                if (!ToolTarget(a, spec, root, out var target, out fail)) return null;
                pool = target.GetComponents(type);
            }
            else
            {
                var usage = ToolUsage.Of(root);
                pool = root.GetComponents(type).Concat(usage.On(spec.tool)).Concat(usage.Off(spec.tool)).Where(type.IsInstanceOfType);
            }
            var matches = pool.Where(x => x != null && HoldsFeature(x, spec)).Distinct().ToList();
            // The person allowed the tool, not a guess: off the root, or with several, the helper must name the one.
            if (string.IsNullOrWhiteSpace(a.objectPath) && (matches.Count > 1 || (matches.Count == 1 && matches[0].transform != root)))
            {
                fail = Invalid(a.action, $"Give object: the path of the {spec.name} to act on.",
                    "It is on: " + string.Join(", ", matches.Take(MaxToolRows).Select(m => ObjectPath(m.transform, root))) + ".");
                return null;
            }
            var c = matches.FirstOrDefault();
            if (c == null)
                fail = Fail(a.action, AgentResult.Codes.NotFound, $"{spec.name} is not on the avatar{(a.objectPath != null ? " at that object" : "")}.",
                    "Use avistry_read tool_status to see what is there.");
            return c;
        }

        // A VRCFury component keeps a list of features and a single content feature. Returns the list indices of the
        // targeted feature, whether content is it, and how many other features there are; they must survive a remove.
        static bool FuryEntries(Component c, ToolComponent spec, out List<int> mine, out bool contentMine, out int others)
        {
            mine = new List<int>();
            contentMine = false;
            others = 0;
            if (spec.feature == null) return false;
            try
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
                var content = c.GetType().GetField("content", flags)?.GetValue(c);
                if (content != null)
                {
                    if (Array.IndexOf(spec.feature, content.GetType().FullName) >= 0) contentMine = true;
                    else others++;
                }
                var config = c.GetType().GetField("config", flags)?.GetValue(c);
                if (config?.GetType().GetField("features", flags)?.GetValue(config) is System.Collections.IList list)
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] != null && Array.IndexOf(spec.feature, list[i].GetType().FullName) >= 0) mine.Add(i);
                        else if (list[i] != null) others++;
                return (mine.Count > 0 || contentMine) && others > 0;
            }
            catch (Exception) { return false; }
        }

        static bool RemoveFuryEntries(Component c, List<int> indices, bool clearContent)
        {
            using (var so = new SerializedObject(c))
            {
                if (indices.Count > 0)
                {
                    var array = so.FindProperty("config.features");
                    if (array == null || !array.isArray) return false;
                    int before = array.arraySize;
                    for (int i = indices.Count - 1; i >= 0; i--) array.DeleteArrayElementAtIndex(indices[i]);
                    if (array.arraySize != before - indices.Count) return false;
                }
                if (clearContent)
                {
                    var content = so.FindProperty("content");
                    if (content == null || content.propertyType != SerializedPropertyType.ManagedReference) return false;
                    content.managedReferenceValue = null;
                }
                so.ApplyModifiedProperties();
            }
            PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            return true;
        }

        static AgentResult EditRemoveToolComponent(AgentArgs a)
        {
            if (!ToolEditArgs(a, false, out var spec, out var root, out var fields, out var preset, out var fail)) return fail;
            if (fields.Count > 0 || preset != null) return Invalid(a.action, "remove_tool_component takes no settings.");
            bool planOnly = a.planOnly ?? false;
            if (!planOnly && (fail = NeedsToolSetup(a.action, root, spec.tool)) != null) return fail;
            var c = LocateToolComponent(a, spec, root, out fail);
            if (c == null) return fail;
            string path = ObjectPath(c.transform, root);
            // Other VRCFury features on the same component are the person's; only the targeted one goes.
            bool partial = FuryEntries(c, spec, out var entries, out bool clearContent, out _);
            string code, message;
            if (partial)
            {
                if (EditorUtility.IsPersistent(c)) return SetupRefusal(a.action, "not_in_scene", "Avistry only removes components from objects in the scene, not from prefab files.");
                if (EditorApplication.isPlayingOrWillChangePlaymode) return SetupRefusal(a.action, "play_mode", "Leave Play mode first.");
                code = "planned";
                message = $"Removes {spec.name} from the VRCFury component on {c.gameObject.name}; its other features stay. Ctrl+Z puts it back.";
            }
            else if (!ToolSetup.RemoveComponent(c, true, out code, out message) || code != "planned") return SetupRefusal(a.action, code, message);
            var data = D(("component", spec.key), ("object", path));
            if (spec.key == "aao.merge_skinned_mesh")
                data["note"] = "The object it is on and its empty part stay; the person can delete that object in the Hierarchy.";
            if (planOnly)
            {
                data["plan_only"] = true;
                data["plan"] = message;
                data["needs"] = ToolSetupKind;
                data["allowed"] = AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), spec.tool);
                return AgentResult.Ok(a.action, data);
            }
            if ((fail = ToolGuard(a.action)) != null) return fail;
            return InScope(Window(), "Remove " + spec.name, s_goAhead, () =>
            {
                if (partial)
                {
                    Undo.RecordObject(c, "Remove " + spec.name);
                    if (!RemoveFuryEntries(c, entries, clearContent)) return SetupRefusal(a.action, "not_removed", $"Unity did not remove {spec.name} from {path}.");
                }
                else if (!ToolSetup.RemoveComponent(c, false, out code, out message)) return SetupRefusal(a.action, code, message);
                return Done(a.action, data, $"Removed {spec.name} from {path}");
            });
        }

        static AgentResult EditAddSpecial(AgentArgs a, ToolComponent spec, Transform root, GameObject target, Dictionary<string, object> fields)
        {
            var plan = new ToolAdd { a = a, root = root, target = target, fields = fields, planOnly = true };
            spec.add(plan);
            if (plan.fail != null) return plan.fail;
            if (plan.code != "planned") return SetupRefusal(a.action, plan.code, plan.message);
            if ((a.planOnly ?? false) && !ToolSetup.CheckFields(CommunityTools.TypeOf(spec.type), fields, out string badCode, out string badMessage))
                return SetupRefusal(a.action, badCode, badMessage);
            if (a.planOnly ?? false)
                return AgentResult.Ok(a.action, D(("plan_only", true), ("component", spec.key), ("object", ObjectPath(target.transform, root)),
                    ("plan", plan.message), ("explain", spec.explain), ("settings", fields.Count > 0 ? fields : null),
                    ("stays_in_upload", StaysInUpload(spec.tool)), ("needs", ToolSetupKind),
                    ("allowed", AgentAccess.ToolSetupAllowed(AvatarKeyOf(root), spec.tool))));
            AgentResult fail;
            if ((fail = NeedsToolSetup(a.action, root, spec.tool) ?? ToolGuard(a.action)) != null) return fail;
            return InScope(Window(), "Add " + spec.name, s_goAhead, () =>
            {
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                var run = new ToolAdd { a = a, root = root, target = target, fields = fields };
                var c = spec.add(run);
                if (run.fail != null || c == null)
                {
                    Undo.RevertAllDownToGroup(group);
                    return run.fail ?? SetupRefusal(a.action, run.code, run.message);
                }
                if (!ToolSetup.SetFields(c, fields, out string code, out string message))
                {
                    Undo.RevertAllDownToGroup(group);
                    return SetupRefusal(a.action, code, message);
                }
                var data = D(("component", spec.key), ("object", ObjectPath(c.transform, root)), ("settings", ToolValues(c, spec, out _)),
                    ("stays_in_upload", StaysInUpload(spec.tool)));
                return Done(a.action, data, $"Added {spec.name} to {c.gameObject.name}");
            });
        }

        static double? NumberOf(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.TryGetValue(key, out var v)) return null;
            switch (v)
            {
                case double x: return x;
                case long l: return l;
                case int i: return i;
                case float f: return f;
                default: return null;
            }
        }

        static bool? BoolOf(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) && v is bool b ? b : (bool?)null;

        // A part by its Hierarchy path inside the avatar, or by name.
        static Renderer PartUnder(Transform root, string part)
        {
            if (string.IsNullOrWhiteSpace(part)) return null;
            var go = ResolveUnder(root, part, out _);
            if (go != null) return go.GetComponent<Renderer>();
            string name = part.Trim();
            return root.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r != null && r.name == name);
        }

        static AgentResult ShapeKeysFail(string action, SkinnedMeshRenderer part, string[] keys)
        {
            var mesh = part.sharedMesh;
            var names = new List<string>();
            if (mesh != null) for (int i = 0; i < mesh.blendShapeCount; i++) names.Add(mesh.GetBlendShapeName(i));
            if (keys == null || keys.Length == 0)
                return Invalid(action, $"Give shape_keys: names of {part.name}'s shape keys.", names.Count == 0 ? $"{part.name} has no shape keys."
                    : "It has: " + string.Join(", ", names.Take(MaxShapeKeyNames)) + (names.Count > MaxShapeKeyNames ? " …" : "") + ".");
            string missing = keys.FirstOrDefault(k => !names.Contains(k));
            if (missing == null) return null;
            var res = Invalid(action, $"{part.name} has no shape key {Clip(missing ?? "")}.");
            Offer(res, "shape_keys", missing, names, null);
            res.tryCall = null;
            return res;
        }

        static Component AddRemoveMesh(ToolAdd x)
        {
            if (!(x.target.GetComponent<SkinnedMeshRenderer>() is SkinnedMeshRenderer part))
            {
                x.fail = Invalid(x.a.action, $"{x.target.name} is not a part with shape keys.", "Give object: the path of a part from avistry_read parts.");
                return null;
            }
            if ((x.fail = ShapeKeysFail(x.a.action, part, x.a.shapeKeys)) != null) return null;
            double tolerance = NumberOf(x.fields, "tolerance") ?? 0.001;
            return ToolSetup.AddRemoveMeshByBlendShape(part, x.a.shapeKeys, tolerance, x.planOnly, out x.code, out x.message);
        }

        static Component AddMergeParts(ToolAdd x)
        {
            var parts = new List<Renderer>();
            foreach (var path in x.a.objects ?? Array.Empty<string>())
            {
                var go = ResolveUnder(x.root, path, out _);
                var r = go != null ? go.GetComponent<Renderer>() : null;
                if (r == null)
                {
                    x.fail = Fail(x.a.action, AgentResult.Codes.NotFound, "No part under the avatar has the path " + Clip(path ?? "") + ".", "Use avistry_read parts for the paths.");
                    return null;
                }
                parts.Add(r);
            }
            return ToolSetup.AddMergeSkinnedMesh(x.root.gameObject, parts, x.a.name, x.planOnly, out x.code, out x.message);
        }

        static Component AddOutfitArmature(ToolAdd x)
        {
            GameObject into;
            if (!string.IsNullOrWhiteSpace(x.a.into))
            {
                into = ResolveUnder(x.root, x.a.into, out bool isRoot);
                if (isRoot) into = x.root.gameObject;
            }
            else
            {
                var animator = x.root.GetComponent<Animator>();
                Transform hips = null;
                if (animator != null && animator.isHuman)
                    try { hips = animator.GetBoneTransform(HumanBodyBones.Hips); } catch (Exception) { }
                into = hips != null && hips.parent != null ? hips.parent.gameObject : null;
            }
            if (into == null)
            {
                x.fail = Invalid(x.a.action, "Give into: the Hierarchy path of the avatar's armature.", "Use avistry_read parts for the paths.");
                return null;
            }
            return ToolSetup.AddMergeArmature(x.target, into, x.planOnly, out x.code, out x.message);
        }

        static Component AddShapeDelete(ToolAdd x)
        {
            if (!(PartUnder(x.root, x.a.part) is SkinnedMeshRenderer part))
            {
                x.fail = Invalid(x.a.action, "Give part: the Hierarchy path of the part whose shape keys mark what to remove.", "Use avistry_read parts for the paths.");
                return null;
            }
            if ((x.fail = ShapeKeysFail(x.a.action, part, x.a.shapeKeys)) != null) return null;
            return ToolSetup.AddShapeChangerDelete(x.target, part, x.a.shapeKeys, x.planOnly, out x.code, out x.message);
        }

        static Component AddBoneProxy(ToolAdd x)
        {
            var bones = Enum.GetNames(typeof(HumanBodyBones)).Where(n => n != nameof(HumanBodyBones.LastBone)).ToList();
            string given = x.a.bone?.Trim();
            if (string.IsNullOrEmpty(given) || !Enum.TryParse(given, true, out HumanBodyBones bone) || bone == HumanBodyBones.LastBone
                || !Enum.IsDefined(typeof(HumanBodyBones), bone))
            {
                x.fail = Invalid(x.a.action, "Give bone: a humanoid bone such as Head, Chest or LeftHand.");
                if (!string.IsNullOrEmpty(given)) { Offer(x.fail, "bone", given, bones, null); x.fail.tryCall = null; }
                return null;
            }
            string mode = string.IsNullOrWhiteSpace(x.a.mode) ? null
                : ToolSetup.BoneProxyModes.FirstOrDefault(m => string.Equals(m, x.a.mode.Trim(), StringComparison.OrdinalIgnoreCase)) ?? x.a.mode.Trim();
            return ToolSetup.AddBoneProxy(x.target, bone, mode, x.planOnly, out x.code, out x.message);
        }

        static Component AddParameters(ToolAdd x)
        {
            var list = x.a.maParameters;
            if (list == null || list.Count == 0)
            {
                x.fail = Invalid(x.a.action, "Give parameters: a list like [{\"name\": \"Hat\", \"sync_type\": \"Bool\", \"saved\": true}].");
                return null;
            }
            if (list.Count > AgentArgs.MaxNameList)
            {
                x.fail = Fail(x.a.action, AgentResult.Codes.TooLarge, $"At most {AgentArgs.MaxNameList} parameters at once.");
                return null;
            }
            var parameters = new List<ToolSetup.MaParameter>();
            foreach (var d in list)
            {
                string bad = d.Keys.FirstOrDefault(k => Array.IndexOf(s_maParameterKeys, k) < 0);
                if (bad != null)
                {
                    x.fail = Invalid(x.a.action, $"{Clip(bad)} is not a parameter setting.", "Use " + string.Join(", ", s_maParameterKeys) + ".");
                    return null;
                }
                string sync = d.TryGetValue("sync_type", out var s) ? s as string : "Bool";
                parameters.Add(new ToolSetup.MaParameter
                {
                    name = d.TryGetValue("name", out var n) ? n as string : null,
                    syncType = ToolSetup.MaSyncTypes.FirstOrDefault(t => string.Equals(t, sync, StringComparison.OrdinalIgnoreCase)) ?? sync,
                    defaultValue = (float?)NumberOf(d, "default"),
                    saved = BoolOf(d, "saved") ?? false,
                    localOnly = BoolOf(d, "local_only") ?? false,
                });
            }
            return ToolSetup.AddMaParameters(x.target, parameters, x.planOnly, out x.code, out x.message);
        }

        static Component AddFlipper(ToolAdd x)
        {
            var part = x.target.GetComponent<Renderer>();
            if (part == null)
            {
                x.fail = Invalid(x.a.action, $"{x.target.name} is not a part.", "Give object: the path of a part from avistry_read parts.");
                return null;
            }
            bool bothSides = !(x.fields.TryGetValue("direction", out var dir) && dir is string d && string.Equals(d, "Flip", StringComparison.OrdinalIgnoreCase));
            return ToolSetup.AddMeshFlipper(part, bothSides, BoolOf(x.fields, "enabledOnPC") ?? false, BoolOf(x.fields, "enabledOnAndroid") ?? true,
                x.planOnly, out x.code, out x.message);
        }

        // A material by its Assets/ or Packages/ path, or by the name of one the avatar uses.
        static Material MaterialFor(Transform root, string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            if (s.StartsWith("Assets/", StringComparison.Ordinal) || s.StartsWith("Packages/", StringComparison.Ordinal))
                return AssetDatabase.LoadAssetAtPath<Material>(s);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m != null && m.name == s) return m;
            return null;
        }

        static Component AddSwap(ToolAdd x)
        {
            if (x.a.swaps == null || x.a.swaps.Count == 0)
            {
                x.fail = Invalid(x.a.action, "Give swaps: {\"original material\": \"replacement material\"}.",
                    "Name a material the avatar uses, or give an Assets/ path to the .mat file.");
                return null;
            }
            var pairs = new List<KeyValuePair<Material, Material>>();
            foreach (var kv in x.a.swaps)
            {
                var from = MaterialFor(x.root, kv.Key);
                var to = MaterialFor(x.root, kv.Value as string);
                if (from == null || to == null)
                {
                    x.fail = Fail(x.a.action, AgentResult.Codes.NotFound, "No material called " + Clip(from == null ? kv.Key ?? "" : kv.Value as string ?? "") + " was found.",
                        "Name a material the avatar uses, or give an Assets/ path to the .mat file.");
                    return null;
                }
                pairs.Add(new KeyValuePair<Material, Material>(from, to));
            }
            return ToolSetup.AddMaterialSwap(x.target, pairs, x.planOnly, out x.code, out x.message);
        }

        static Component AddFury(ToolAdd x, string feature) => ToolSetup.AddVrcfuryFeature(x.target, feature, x.planOnly, out x.code, out x.message);

        // What VRCQuestTools' converter does on an Android upload with its default settings, with this avatar's counts.
        static List<string> AndroidChanges(Transform root)
        {
            int Count(params string[] types) { try { return PerfScan.All(root, types).Count; } catch (Exception) { return 0; } }
            var materials = new HashSet<Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials) if (m != null) materials.Add(m);
            return new List<string>
            {
                Loc.F("Converts its {0} material(s) to mobile Toon Standard materials with new textures up to 1024 pixels.", materials.Count),
                Loc.F("Removes {0} PhysBone(s), {1} PhysBone collider(s) and {2} contact(s).",
                    Count("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone"), Count("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider"),
                    Count("VRC.SDK3.Dynamics.Contact.Components.VRCContactSender", "VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver")),
                Loc.T("Removes vertex colours and the extra material slots that each part's mesh does not use."),
                Loc.T("Makes menu icons at most 128×128 and compresses them."),
                Loc.T("Gives PhysBones fixed network IDs, so PC and Android players stay in sync."),
            };
        }

        static AgentResult RequestQuestSetup(AgentArgs a)
        {
            string action = a.action;
            if (ToolOrFail(action, CommunityTools.QuestTools, true, out var fail) == null) return fail;
            if (!RequireAvatar(action, out var root, out fail)) return fail;
            if (!ToolSetup.IsAvatarRoot(root.gameObject))
                return Fail(action, AgentResult.Codes.Unsupported, $"{root.name} has no VRChat avatar descriptor.", "Check that the VRChat SDK is installed and the avatar is set up.");
            ToolSetup.AddComponentByType(root.gameObject, ToolUsage.QuestConverterType, null, true, out string code, out string message);
            if (code != "planned") return SetupRefusal(action, code, message);
            var changes = AndroidChanges(root);
            string when = ToolUsage.Of(root).QuestForcedPlatform is string target
                ? Loc.F("Its Platform Target Settings makes every upload count as {0}.", target)
                : Loc.T("It runs when Unity's build target is Android.");
            var work = new PendingWork { kind = QuestSetupKind, avatarKey = AvatarKeyOf(root), avatarName = root.name, avatarRoot = root };
            return BeginRequest(work, Say("Your AI helper asks to set up {0} for Android (Quest) uploads with VRCQuestTools.", root.name),
                Say("Adds VRCQuestTools' Avatar Converter Settings to {0}. On each Android upload, on a copy: {1} {2} PC uploads, your scene and your files stay as they are. Ctrl+Z removes the component.",
                    root.name, string.Join(" ", changes), when),
                data: D(("android_changes", changes.Select(x => (object)x).ToList()), ("when", when)));
        }

        static MethodInfo SetupOutfitMethod()
        {
            try
            {
                return CommunityTools.TypeOf(SetupOutfitType)?.GetMethod("SetupOutfitUI", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(GameObject) }, null);
            }
            catch (Exception) { return null; }
        }

        // The checks Modular Avatar makes before Setup Outfit, so its own error window never has to open.
        static string OutfitProblem(Transform root, GameObject outfit)
        {
            if (outfit == null) return "The outfit is gone.";
            if (!ToolSetup.IsAvatarRoot(root.gameObject)) return "The avatar needs a VRC Avatar Descriptor on its root.";
            if (outfit.transform == root || !outfit.transform.IsChildOf(root)) return "Give an outfit inside the avatar, not the avatar root.";
            foreach (var t in outfit.GetComponentsInChildren<Transform>(true))
                if (ToolSetup.IsAvatarRoot(t.gameObject)) return "The outfit has its own VRC Avatar Descriptor; Modular Avatar cannot set it up.";
            for (var p = outfit.transform.parent; p != null && p != root; p = p.parent)
                if (ToolSetup.IsAvatarRoot(p.gameObject)) return "The outfit sits inside another avatar.";
            var animator = root.GetComponent<Animator>();
            Transform hips = null;
            if (animator != null && animator.isHuman)
                try { hips = animator.GetBoneTransform(HumanBodyBones.Hips); } catch (Exception) { }
            if (hips == null) return "The avatar needs a humanoid Animator with hips.";
            if (hips.IsChildOf(outfit.transform)) return "That object holds the avatar's own armature. Give the outfit's object.";
            // Setup Outfit reuses an existing Merge Armature and fails silently, so a second run could not tell success from nothing.
            var mergeType = CommunityTools.TypeOf(ToolSetup.MergeArmatureType);
            if (mergeType != null && outfit.GetComponentsInChildren(mergeType, true).Length > 0)
                return "The outfit already has MA Merge Armature, so it is set up. Use set_tool_component to change it.";
            return null;
        }

        static AgentResult RequestToolStep(AgentArgs a)
        {
            string action = a.action;
            string step = a.step?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(step)) return Invalid(action, "Give step: " + string.Join(", ", s_toolSteps) + ".");
            if (s_stepsNotOffered.TryGetValue(step, out var not)) return Fail(action, AgentResult.Codes.Unsupported, not[0], not[1]);
            if (Array.IndexOf(s_toolSteps, step) < 0)
            {
                var res = Fail(action, AgentResult.Codes.NotFound, "No tool step is called that.", "Steps: " + string.Join(", ", s_toolSteps) + ".");
                Offer(res, "step", step, s_toolSteps, action);
                return res;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Fail(action, AgentResult.Codes.Busy, "Unity is in Play mode.", "Wait until the person leaves Play mode.");
            AgentResult fail;
            var work = new PendingWork { kind = ToolStepKind, name = step };
            BannerText ask, detail;
            var data = D(("step", step));
            switch (step)
            {
                case StepSetupOutfit:
                {
                    if (ToolOrFail(action, CommunityTools.ModularAvatar, true, out fail) == null) return fail;
                    if (!RequireAvatar(action, out var root, out fail)) return fail;
                    if (string.IsNullOrWhiteSpace(a.objectPath))
                        return Invalid(action, "Give object: the Hierarchy path of the outfit inside the avatar.", "Put the outfit under the avatar first; avistry_read parts gives the paths.");
                    var outfit = ResolveUnder(root, a.objectPath, out bool isRoot);
                    if (isRoot) return Invalid(action, "Give the outfit's object, not the avatar root.");
                    if (outfit == null)
                        return Fail(action, AgentResult.Codes.NotFound, "No object under the avatar has the path " + Clip(a.objectPath) + ".", "Use avistry_read parts for the paths.");
                    string problem = OutfitProblem(root, outfit);
                    if (problem != null) return Invalid(action, problem);
                    if (SetupOutfitMethod() == null)
                        return SetupRefusal(action, "unsupported_version", "This version of Modular Avatar has no Setup Outfit Avistry knows.");
                    work.avatarRoot = root;
                    work.avatarName = root.name;
                    work.target = outfit;
                    detail = Say("Runs Modular Avatar's Setup Outfit on {0}. It adds Merge Armature so the outfit follows {1}'s bones at upload, renames the outfit's bones to match the avatar's, may turn the outfit's arms to match the avatar's pose, and adds Mesh Settings so its lighting and bounds match. Ctrl+Z undoes it in one step.",
                        outfit.name, root.name);
                    ask = Say("Your AI helper asks to set up {0} as an outfit on {1} with Modular Avatar.", outfit.name, root.name);
                    data["object"] = ObjectPath(outfit.transform, root);
                    break;
                }
                case StepAddTester:
                {
                    string id = string.IsNullOrWhiteSpace(a.tool) ? (CommunityTools.IsReady(CommunityTools.Av3Emulator) ? CommunityTools.Av3Emulator : CommunityTools.GestureManager) : a.tool.Trim().ToLowerInvariant();
                    if (id != CommunityTools.Av3Emulator && id != CommunityTools.GestureManager) return Invalid(action, "tool is av3emulator or gesturemanager.");
                    var t = ToolOrFail(action, id, true, out fail);
                    if (t == null) return fail;
                    ToolSetup.AddPlayTester(id, true, out string code, out string message);
                    if (code != "planned") return SetupRefusal(action, code, message);
                    work.toolId = id;
                    detail = Say("{0}", message);
                    ask = Say("Your AI helper asks to add {0} to the scene, to try your avatar in Play mode.", t.Name);
                    data["tool"] = id;
                    break;
                }
                default:
                {
                    var testers = ToolUsage.SceneTesters();
                    if (testers.Count == 0)
                        return Fail(action, AgentResult.Codes.NotFound, "No Play tester (Av3Emulator or Gesture Manager) is in the open scenes.",
                            "Use avistry_request run_tool_step with step add_play_tester first.");
                    if (testers.Count > 1)
                        return Fail(action, "two_play_testers", "More than one Play tester is in the open scenes, and they get in each other's way.", "Ask the person to keep one.");
                    var root = CurrentRoot();
                    string tester = CommunityTools.Find(testers[0].id)?.Name ?? testers[0].id;
                    work.toolId = testers[0].id;
                    detail = Say("Unity enters Play mode with {0}, so you can try {1}'s menu and switches. Press Play again to leave. Changes to the scene made in Play mode are not kept.",
                        tester, root != null ? root.name : Loc.T("your avatar"));
                    ask = Say("Your AI helper asks to enter Play mode to test your avatar.");
                    data["tester"] = testers[0].id;
                    break;
                }
            }
            return BeginRequest(work, ask, detail, data: data);
        }

        // Called once the person allowed quest_setup or run_tool_step.
        static AgentResult FinishToolStep(AgentAccess.Request req, PendingWork work)
        {
            switch (work.name)
            {
                case StepSetupOutfit: return FinishSetupOutfit(work);
                case StepAddTester:
                    return InScope(Window(), "Add Play tester", s_goAhead, () =>
                    {
                        var go = ToolSetup.AddPlayTester(work.toolId, false, out string code, out string message);
                        if (go == null) return SetupRefusal(work.kind, code, message);
                        string name = CommunityTools.Find(work.toolId)?.Name ?? work.toolId;
                        return Done(work.kind, D(("step", work.name), ("tool", work.toolId), ("object", go.name), ("scene", go.scene.name), ("undo", "Ctrl+Z removes it.")),
                            $"Added {name} to the scene");
                    });
                case StepPlayTest:
                    var testers = ToolUsage.SceneTesters();
                    if (testers.Count != 1)
                        return Fail(work.kind, AgentResult.Codes.Expired, "The Play testers in the scene changed while the request waited.", "Ask again.");
                    AgentAccess.Log("Entered Play mode to test the avatar");
                    EnterPlayLater(req);
                    return Done(work.kind, D(("step", work.name), ("tester", testers[0].id), ("play_mode", "entering"),
                        ("note", "Unity may reload its scripts as Play mode starts; read avistry_read status again afterwards. The person presses Play to leave.")), null);
                default:
                    return Fail(work.kind, AgentResult.Codes.Expired, "The request was lost. Ask again.", "Ask again if it is still needed.");
            }
        }

        static AgentResult FinishQuestSetup(PendingWork work)
        {
            var root = work.avatarRoot;
            if (root == null) return Fail(work.kind, AgentResult.Codes.Expired, "The avatar is gone.", "Ask again if it is still needed.");
            var spec = s_toolComponents.First(x => x.key == "questtools.converter");
            return InScope(Window(), "Set up for Android", s_goAhead, () =>
            {
                var c = ToolSetup.AddComponentByType(root.gameObject, ToolUsage.QuestConverterType, null, false, out string code, out string message);
                if (c == null) return SetupRefusal(work.kind, code, message);
                return Done(work.kind, D(("component", spec.key), ("object", ObjectPath(c.transform, root)), ("settings", ToolValues(c, spec, out _)),
                    ("stays_in_upload", StaysInUpload(CommunityTools.QuestTools))), $"Set up {root.name} for Android uploads");
            });
        }

        static AgentResult FinishSetupOutfit(PendingWork work)
        {
            var root = work.avatarRoot;
            var outfit = work.target;
            if (root == null || outfit == null) return Fail(work.kind, AgentResult.Codes.Expired, "The avatar or the outfit is gone.", "Ask again if it is still needed.");
            string problem = OutfitProblem(root, outfit);
            if (problem != null) return Invalid(work.kind, problem);
            var setup = SetupOutfitMethod();
            if (setup == null) return SetupRefusal(work.kind, "unsupported_version", "This version of Modular Avatar has no Setup Outfit Avistry knows.");
            var mergeType = CommunityTools.TypeOf(ToolSetup.MergeArmatureType);
            return InScope(Window(), "Set up outfit", s_goAhead, () =>
            {
                int group = Undo.GetCurrentGroup();
                // Setup Outfit renames the outfit's armature without recording it; recording every object first keeps it in this Ctrl+Z step.
                Undo.RecordObjects(outfit.GetComponentsInChildren<Transform>(true).Select(t => (UnityEngine.Object)t.gameObject).ToArray(), "Set up outfit");
                try { setup.Invoke(null, new object[] { outfit }); }
                catch (Exception ex)
                {
                    Undo.RevertAllDownToGroup(group);
                    Debug.LogWarning("[Avistry] Modular Avatar's Setup Outfit failed: " + Scrub((ex.InnerException ?? ex).Message));
                    return Fail(work.kind, AgentResult.Codes.Unsupported, "Modular Avatar's Setup Outfit stopped with an error. Nothing was kept.", "Ask the person to look at the Console.");
                }
                var merges = mergeType != null ? outfit.GetComponentsInChildren(mergeType, true) : Array.Empty<Component>();
                if (merges.Length == 0)
                {
                    Undo.RevertAllDownToGroup(group);
                    return Fail(work.kind, AgentResult.Codes.NotFound, $"Modular Avatar found no armature in {outfit.name} that it could merge. Nothing was set up.",
                        "Check that the outfit has its own armature with hips.");
                }
                var added = ToolUsage.Of(root).On(CommunityTools.ModularAvatar).Concat(ToolUsage.Of(root).Off(CommunityTools.ModularAvatar))
                    .Where(c => c != null && c.transform.IsChildOf(outfit.transform)).Take(MaxToolRows)
                    .Select(c => (object)D(("path", ObjectPath(c.transform, root)), ("type", c.GetType().Name))).ToList();
                return Done(work.kind, D(("step", work.name), ("outfit", ObjectPath(outfit.transform, root)),
                    ("merge_armature", merges.Select(m => (object)ObjectPath(m.transform, root)).ToList()), ("components", added)),
                    $"Set up outfit {outfit.name}");
            });
        }

        // The helper reads the answer first: entering Play mode may reload scripts, which drops the open request.
        static void EnterPlayLater(AgentAccess.Request req)
        {
            double start = EditorApplication.timeSinceStartup;
            void Tick()
            {
                if (AgentAccess.OpenRequest == req && EditorApplication.timeSinceStartup - start < PlayWaitSeconds) return;
                EditorApplication.update -= Tick;
                if (!EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.EnterPlaymode();
            }
            EditorApplication.update += Tick;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Avistry.Textures
{
    /// <summary>
    /// Adds or changes community tool components on an avatar, each call one named Undo step. The components are
    /// editor-only and the tools remove them at upload. Nothing here runs a tool: d4rk's Optimize() is never called.
    /// Refusal codes: "not_root", "not_in_avatar", "no_object", "play_mode", "not_ready", "already_present", "second_d4rk",
    /// "aao_and_d4rk", "unsupported_type", "unsupported_version", "bad_value", "no_component", "not_in_scene",
    /// "required", "not_removed", "not_needed", "no_scene". Success: "ok", or "planned" for a plan.
    /// </summary>
    internal static class ToolSetup
    {
        // Texture caps Avatar Optimizer's Max Texture Size offers, largest first.
        internal static readonly int[] TextureCaps = { 4096, 2048, 1024, 512, 256, 128, 64 };

        internal const string RemoveMeshByBlendShapeType = "Anatawa12.AvatarOptimizer.RemoveMeshByBlendShape";
        internal const string MergeSkinnedMeshType = "Anatawa12.AvatarOptimizer.MergeSkinnedMesh";
        internal const string MergeArmatureType = "nadena.dev.modular_avatar.core.ModularAvatarMergeArmature";
        internal const string ShapeChangerType = "nadena.dev.modular_avatar.core.ModularAvatarShapeChanger";
        internal const string BoneProxyType = "nadena.dev.modular_avatar.core.ModularAvatarBoneProxy";
        internal const string MaParametersType = "nadena.dev.modular_avatar.core.ModularAvatarParameters";
        internal const string MeshFlipperType = "KRT.VRCQuestTools.Components.MeshFlipper";
        internal const string MaterialSwapType = "KRT.VRCQuestTools.Components.MaterialSwap";
        internal const string VrcfuryType = "VF.Model.VRCFury";

        // VRCFury feature keys for AddVrcfuryFeature.
        internal const string AnchorOverrideFix = "anchor_override_fix", ShowInFirstPerson = "show_in_first_person", BoundingBoxFix = "bounding_box_fix";

        // Modular Avatar Bone Proxy attachment modes Avistry offers ("Unset" is left to Modular Avatar's own inspector).
        internal static readonly string[] BoneProxyModes = { "AsChildKeepWorldPose", "AsChildAtRoot", "AsChildKeepRotation", "AsChildKeepPosition" };

        // Modular Avatar Parameters sync types: "NotSynced" is animator only and costs no synced bits.
        internal static readonly string[] MaSyncTypes = { "Bool", "Int", "Float", "NotSynced" };

        /// <summary>One entry for AddMaParameters.</summary>
        internal sealed class MaParameter
        {
            internal string name;
            internal string syncType = "Bool"; // one of MaSyncTypes
            internal float? defaultValue;      // null leaves the animator's own default
            internal bool saved, localOnly;
        }

        const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

        /// <summary>
        /// Adds Avatar Optimizer's Trace and Optimize when Avatar Optimizer is ready, else d4rk Avatar Optimizer with its
        /// Standard preset. With planOnly nothing changes and message says what would be added.
        /// </summary>
        internal static Component AddOptimiser(GameObject root, bool planOnly, out string code, out string message)
        {
            if (!CanEdit(root, out code, out message)) return null;
            if (Any(root, ToolUsage.TraceAndOptimizeType))
                return Refuse("already_present", Loc.F("{0} is already on this avatar.", CommunityTools.NameOf(CommunityTools.Aao)), out code, out message);
            if (Any(root, ToolUsage.D4rkType))
                return Refuse("already_present", Loc.F("{0} is already on this avatar.", CommunityTools.NameOf(CommunityTools.D4rk)), out code, out message);

            bool aao = CommunityTools.IsReady(CommunityTools.Aao);
            if (!aao && !CommunityTools.IsReady(CommunityTools.D4rk))
                return Refuse("not_ready", Loc.F("Neither {0} nor {1} is ready in this project.", CommunityTools.NameOf(CommunityTools.Aao), CommunityTools.NameOf(CommunityTools.D4rk)),
                    out code, out message);
            if (aao && ToolUsage.Of(root.transform).d4rkNoComponentDefault == true)
                return Refuse("aao_and_d4rk", Loc.F("{0} is set to optimise every upload, so adding {1} would run both.", CommunityTools.NameOf(CommunityTools.D4rk), CommunityTools.NameOf(CommunityTools.Aao)),
                    out code, out message);

            string id = aao ? CommunityTools.Aao : CommunityTools.D4rk;
            var type = CommunityTools.TypeOf(aao ? ToolUsage.TraceAndOptimizeType : ToolUsage.D4rkType);
            MethodInfo setPreset = null;
            if (!aao && type != null)
                try { setPreset = type.GetMethod("SetPreset", PublicInstance, null, new[] { typeof(string) }, null); }
                catch (Exception) { }
            if (type == null || !typeof(Component).IsAssignableFrom(type) || (!aao && setPreset == null))
                return Unsupported(id, out code, out message);

            if (planOnly)
            {
                code = "planned";
                message = aao
                    ? Loc.F("Adds {0}'s Trace and Optimize to {1}. It merges parts and trims unused objects at upload.", CommunityTools.NameOf(id), root.name)
                    : Loc.F("Adds {0} with its Standard preset to {1}. It merges parts and animator layers at upload.", CommunityTools.NameOf(id), root.name);
                return null;
            }

            int group = Begin("Turn on upload optimisation");
            var c = Undo.AddComponent(root, type);
            if (c == null) return Revert(group, Unsupported(id, out code, out message));
            if (setPreset != null)
            {
                Undo.RecordObject(c, "Turn on upload optimisation");
                try { setPreset.Invoke(c, new object[] { "Standard" }); }
                catch (Exception) { return Revert(group, Unsupported(id, out code, out message)); }
                PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            }
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Added {0} to {1}.", CommunityTools.NameOf(id), root.name);
            return c;
        }

        /// <summary>Adds Avatar Optimizer's Max Texture Size to the avatar root with cap (one of TextureCaps, in pixels).</summary>
        internal static Component AddMaxTextureSize(GameObject root, int cap, bool planOnly, out string code, out string message)
        {
            if (!CanEdit(root, out code, out message)) return null;
            if (Array.IndexOf(TextureCaps, cap) < 0)
                return Refuse("bad_value", Loc.F("{0} is not a size Max Texture Size offers.", cap), out code, out message);
            if (!CommunityTools.IsReady(CommunityTools.Aao))
                return Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(CommunityTools.Aao)), out code, out message);
            var type = CommunityTools.TypeOf(ToolUsage.MaxTextureSizeType);
            if (type == null || !typeof(Component).IsAssignableFrom(type)) return Unsupported(CommunityTools.Aao, out code, out message);
            if (root.GetComponent(type) != null)
                return Refuse("already_present", Loc.T("Max Texture Size is already on the avatar root."), out code, out message);

            if (planOnly)
            {
                code = "planned";
                message = Loc.F("Adds {0}'s Max Texture Size to {1}. At upload, textures larger than {2} are made {2}; your files stay as they are.",
                    CommunityTools.NameOf(CommunityTools.Aao), root.name, cap);
                return null;
            }

            int group = Begin("Cap textures at upload");
            var c = Undo.AddComponent(root, type);
            if (c == null) return Revert(group, Unsupported(CommunityTools.Aao, out code, out message));
            if (!Write(c, new Dictionary<string, object> { { "maxTextureSize", cap } }, out code, out message))
                return Revert(group, (Component)null);
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Added Max Texture Size ({0}) to {1}.", cap, root.name);
            return c;
        }

        /// <summary>
        /// Adds one component of a community tool to the avatar root and sets its fields (serialised paths, such as
        /// "settings.ApplyOnUpload"), as one Undo step. When a field cannot be set nothing is added.
        /// </summary>
        internal static Component AddComponentByType(GameObject root, string typeName, IDictionary<string, object> settings, bool planOnly,
            out string code, out string message)
        {
            if (!CanEdit(root, out code, out message)) return null;
            string id = OwnerOf(typeName);
            if (id == null)
                return Refuse("unsupported_type", Loc.F("{0} is not a component Avistry may add.", typeName), out code, out message);
            if (!CommunityTools.IsReady(id))
                return Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(id)), out code, out message);
            var type = CommunityTools.TypeOf(typeName);
            if (type == null) return Unsupported(id, out code, out message);
            if (!typeof(Component).IsAssignableFrom(type) || type.IsAbstract)
                return Refuse("unsupported_type", Loc.F("{0} is not a component Avistry may add.", typeName), out code, out message);

            bool isD4rk = typeName == ToolUsage.D4rkType, isTrace = typeName == ToolUsage.TraceAndOptimizeType;
            if (isD4rk && Any(root, ToolUsage.D4rkType))
                return Refuse("second_d4rk", Loc.F("{0} is already on this avatar. Two of them stop the upload.", CommunityTools.NameOf(CommunityTools.D4rk)),
                    out code, out message);
            if ((isD4rk && Any(root, ToolUsage.TraceAndOptimizeType))
                || (isTrace && (Any(root, ToolUsage.D4rkType) || ToolUsage.Of(root.transform).d4rkNoComponentDefault == true)))
                return Refuse("aao_and_d4rk", Loc.F("{0} and {1} do the same work at upload; use one.", CommunityTools.NameOf(CommunityTools.Aao), CommunityTools.NameOf(CommunityTools.D4rk)),
                    out code, out message);
            if (root.GetComponent(type) != null || (isTrace && Any(root, typeName)))
                return Refuse("already_present", Loc.F("{0} is already on this avatar.", type.Name), out code, out message);

            if (planOnly)
            {
                code = "planned";
                message = Loc.F("Adds {0} from {1} to {2}.", type.Name, CommunityTools.NameOf(id), root.name);
                return null;
            }

            int group = Begin("Add tool component");
            var c = Undo.AddComponent(root, type);
            if (c == null) return Revert(group, Unsupported(id, out code, out message));
            if (settings != null && settings.Count > 0 && !Write(c, settings, out code, out message))
                return Revert(group, (Component)null);
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Added {0} to {1}.", type.Name, root.name);
            return c;
        }

        /// <summary>
        /// Sets serialised fields on a community tool's component as one Undo step: all of them, or none when one path
        /// is missing (another version of the tool) or a value does not fit.
        /// </summary>
        internal static bool SetFields(Component component, IDictionary<string, object> fields, out string code, out string message)
        {
            if (component == null) { Refuse("no_component", Loc.T("The component is gone."), out code, out message); return false; }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Refuse("play_mode", Loc.T("Leave Play mode first."), out code, out message);
                return false;
            }
            string id = OwnerOf(component.GetType().FullName);
            if (id == null)
            {
                Refuse("unsupported_type", Loc.F("{0} is not a component Avistry may change.", component.GetType().Name), out code, out message);
                return false;
            }
            if (fields == null || fields.Count == 0) { code = "ok"; message = ""; return true; }

            int group = Begin("Change tool settings");
            if (!Write(component, fields, out code, out message)) { Undo.RevertAllDownToGroup(group); return false; }
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Changed {0} on {1}.", component.GetType().Name, component.gameObject.name);
            return true;
        }

        /// <summary>Plan-only check of the same settings SetFields would write, from the component's type alone, so a plan
        /// cannot promise an add that the real one refuses.</summary>
        internal static bool CheckFields(Type type, IDictionary<string, object> fields, out string code, out string message)
        {
            code = "ok";
            message = null;
            if (type == null || fields == null) return true;
            foreach (var f in fields)
            {
                var ft = FieldType(type, f.Key);
                if (ft == null)
                {
                    Refuse("unsupported_version", Loc.F("{0} has no setting {1} in this version.", type.Name, f.Key), out code, out message);
                    return false;
                }
                object v = f.Value;
                bool fits = ft == typeof(bool) ? v is bool
                    : ft == typeof(string) ? v is string
                    : ft == typeof(float) || ft == typeof(double) ? IsNumber(v)
                    : ft.IsEnum ? (v is string name
                        ? Enum.GetNames(ft).Any(en => en == name || ObjectNames.NicifyVariableName(en) == name
                            || ft.GetField(en)?.GetCustomAttribute<InspectorNameAttribute>()?.displayName == name)
                        : Whole(v, out long n) && Enum.IsDefined(ft, Enum.ToObject(ft, n)))
                    : ft == typeof(int) || ft == typeof(long) || ft == typeof(short) || ft == typeof(byte)
                        || ft == typeof(uint) || ft == typeof(ushort) || ft == typeof(ulong) || ft == typeof(sbyte) ? Whole(v, out _)
                    : false;
                if (!fits)
                {
                    Refuse("bad_value", Loc.F("{0} cannot be set to {1}.", f.Key, v ?? "null"), out code, out message);
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Adds Avatar Optimizer's Remove Mesh By BlendShape to a part. At upload, on a copy, it removes the polygons
        /// these shape keys move further than tolerance (mesh units; Avatar Optimizer's default is 0.001).
        /// </summary>
        internal static Component AddRemoveMeshByBlendShape(SkinnedMeshRenderer part, IList<string> shapeKeys, double tolerance, bool planOnly,
            out string code, out string message)
        {
            if (part == null) return Refuse("no_object", Loc.T("Pick a part with shape keys."), out code, out message);
            var keys = Distinct(shapeKeys);
            if (keys.Count == 0) return Refuse("bad_value", Loc.T("Name at least one shape key."), out code, out message);
            if (!HasShapeKeys(part, keys, out code, out message)) return null;
            if (!(tolerance > 0) || double.IsInfinity(tolerance))
                return Refuse("bad_value", Loc.F("{0} is not a tolerance Remove Mesh By BlendShape accepts.", tolerance), out code, out message);
            return AddInside(part.gameObject, CommunityTools.Aao, RemoveMeshByBlendShapeType, true, "Remove mesh by shape key", planOnly,
                Loc.F("Adds {0}'s Remove Mesh By BlendShape to {1}. At upload, on a copy, it removes the polygons that {2} move. The part in your scene keeps them.",
                    CommunityTools.NameOf(CommunityTools.Aao), part.name, string.Join(", ", keys)),
                f =>
                {
                    f.Texts("shapeKeysSet.mainSet", keys);
                    f.Number("tolerance", tolerance);
                }, null, Loc.F("Added Remove Mesh By BlendShape to {0}.", part.name), out code, out message);
        }

        /// <summary>
        /// Adds a new object under the avatar root holding an empty part and Avatar Optimizer's Merge Skinned Mesh, which
        /// merges these parts into it at upload, on a copy. Shape keys with the same name are kept apart, as Avatar
        /// Optimizer's own inspector sets it.
        /// </summary>
        internal static Component AddMergeSkinnedMesh(GameObject avatar, IList<Renderer> parts, string name, bool planOnly,
            out string code, out string message)
        {
            if (!CanEdit(avatar, out code, out message)) return null;
            if (!CommunityTools.IsReady(CommunityTools.Aao)) return Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(CommunityTools.Aao)), out code, out message);
            var type = CommunityTools.TypeOf(MergeSkinnedMeshType);
            if (type == null || !typeof(Component).IsAssignableFrom(type)) return Unsupported(CommunityTools.Aao, out code, out message);
            var skinned = new List<UnityEngine.Object>();
            var statics = new List<UnityEngine.Object>();
            foreach (var r in parts ?? Array.Empty<Renderer>())
            {
                if (r == null || AvatarOf(r.gameObject) != avatar)
                    return Refuse("bad_value", Loc.T("Every part to merge must be inside this avatar."), out code, out message);
                if (r is SkinnedMeshRenderer) { if (!skinned.Contains(r)) skinned.Add(r); }
                else if (r is MeshRenderer) { if (!statics.Contains(r)) statics.Add(r); }
                else return Refuse("bad_value", Loc.F("{0} is not a part Merge Skinned Mesh can merge.", r.name), out code, out message);
            }
            if (skinned.Count + statics.Count < 2) return Refuse("bad_value", Loc.T("Pick at least two parts to merge."), out code, out message);
            name = GameObjectUtility.GetUniqueNameForSibling(avatar.transform, string.IsNullOrWhiteSpace(name) ? "Merged parts" : name.Trim());

            if (planOnly)
            {
                code = "planned";
                message = Loc.F("Adds a new object {0} to {1} with {2}'s Merge Skinned Mesh. At upload, on a copy, it merges {3} parts into one. Your parts stay as they are.",
                    name, avatar.name, CommunityTools.NameOf(CommunityTools.Aao), skinned.Count + statics.Count);
                return null;
            }

            int group = Begin("Merge parts at upload");
            var go = new GameObject(name);
            go.transform.SetParent(avatar.transform, false);
            Undo.RegisterCreatedObjectUndo(go, "Merge parts at upload");
            // The merged mesh is built into this empty part; Avatar Optimizer warns when it already has a mesh.
            Undo.AddComponent<SkinnedMeshRenderer>(go);
            return Finish(group, Undo.AddComponent(go, type), CommunityTools.Aao, f =>
            {
                f.Refs("renderersSet.mainSet", skinned);
                f.Refs("staticRenderersSet.mainSet", statics);
                // Unity runs Reset on add in the editor, but the source does not show that for a script add, so set it.
                f.Choice("blendShapeMode", "RenameToAvoidConflict");
            }, null, Loc.F("Added {0} with Merge Skinned Mesh to {1}.", name, avatar.name), out code, out message);
        }

        /// <summary>
        /// Adds Modular Avatar's Merge Armature to an outfit's armature, merging it into the avatar's armature at upload,
        /// locked base-to-merge as Modular Avatar's Setup Outfit sets it. Bone name prefix and suffix are worked out by
        /// Modular Avatar's own InferPrefixSuffix when it has one.
        /// </summary>
        internal static Component AddMergeArmature(GameObject outfitArmature, GameObject avatarArmature, bool planOnly, out string code, out string message)
        {
            if (outfitArmature == null || avatarArmature == null)
                return Refuse("no_object", Loc.T("Pick the outfit's armature and the avatar's armature."), out code, out message);
            var root = AvatarOf(outfitArmature);
            if (root == null || AvatarOf(avatarArmature) != root)
                return Refuse("not_in_avatar", Loc.T("The outfit and the avatar's armature must be inside the same avatar."), out code, out message);
            Transform o = outfitArmature.transform, a = avatarArmature.transform;
            if (o == root.transform || a == root.transform || o == a || a.IsChildOf(o) || o.IsChildOf(a))
                return Refuse("bad_value", Loc.T("Pick the outfit's own armature, outside the avatar's armature."), out code, out message);
            return AddInside(outfitArmature, CommunityTools.ModularAvatar, MergeArmatureType, false, "Merge outfit armature", planOnly,
                Loc.F("Adds {0}'s Merge Armature to {1}. At upload, on a copy, its bones merge into {2}. Your scene keeps both armatures.",
                    CommunityTools.NameOf(CommunityTools.ModularAvatar), outfitArmature.name, avatarArmature.name),
                f =>
                {
                    f.AvatarRef("mergeTarget", avatarArmature, root.transform);
                    f.Choice("LockMode", "BaseToMerge");
                },
                c =>
                {
                    MethodInfo infer = null;
                    try { infer = c.GetType().GetMethod("InferPrefixSuffix", PublicInstance, null, Type.EmptyTypes, null); } catch (Exception) { }
                    if (infer == null) return;
                    // It writes the fields without recording Undo itself.
                    Undo.RecordObject(c, "Merge outfit armature");
                    try { infer.Invoke(c, null); } catch (Exception) { }
                }, Loc.F("Added Merge Armature to {0}.", outfitArmature.name), out code, out message);
        }

        /// <summary>
        /// Adds Modular Avatar's Shape Changer to host, set to Delete these shape keys of a part: while host is switched
        /// on, Modular Avatar removes the polygons they move at upload, on a copy.
        /// </summary>
        internal static Component AddShapeChangerDelete(GameObject host, SkinnedMeshRenderer part, IList<string> shapeKeys, bool planOnly,
            out string code, out string message)
        {
            if (host == null || part == null) return Refuse("no_object", Loc.T("Pick the object to hold it and the part with the shape keys."), out code, out message);
            var root = AvatarOf(host);
            if (root == null || AvatarOf(part.gameObject) != root)
                return Refuse("not_in_avatar", Loc.T("Both objects must be inside the same avatar."), out code, out message);
            var keys = Distinct(shapeKeys);
            if (keys.Count == 0) return Refuse("bad_value", Loc.T("Name at least one shape key."), out code, out message);
            if (!HasShapeKeys(part, keys, out code, out message)) return null;
            return AddInside(host, CommunityTools.ModularAvatar, ShapeChangerType, true, "Delete shape keys at upload", planOnly,
                Loc.F("Adds {0}'s Shape Changer to {1}. While {1} is switched on, the polygons that {2} move on {3} are removed at upload, on a copy.",
                    CommunityTools.NameOf(CommunityTools.ModularAvatar), host.name, string.Join(", ", keys), part.name),
                f =>
                {
                    var list = f.Resize("m_shapes", keys.Count);
                    for (int i = 0; list != null && i < keys.Count; i++)
                    {
                        var e = list.GetArrayElementAtIndex(i);
                        f.AvatarRef("Object", part.gameObject, root.transform, e);
                        f.Text("ShapeName", keys[i], e);
                        f.Choice("ChangeType", "Delete", e);
                    }
                }, null, Loc.F("Added Shape Changer to {0}.", host.name), out code, out message);
        }

        /// <summary>
        /// Adds Modular Avatar's Bone Proxy: at upload, on a copy, obj moves under the avatar's humanoid bone. mode is one
        /// of BoneProxyModes; null keeps the object where it is (AsChildKeepWorldPose).
        /// </summary>
        internal static Component AddBoneProxy(GameObject obj, HumanBodyBones bone, string mode, bool planOnly, out string code, out string message)
        {
            if (obj == null) return Refuse("no_object", Loc.T("Pick the object to attach."), out code, out message);
            var root = AvatarOf(obj);
            if (root == null) return NotInAvatar(out code, out message);
            mode = string.IsNullOrEmpty(mode) ? BoneProxyModes[0] : mode;
            if (Array.IndexOf(BoneProxyModes, mode) < 0)
                return Refuse("bad_value", Loc.F("{0} is not a Bone Proxy attachment mode.", mode), out code, out message);
            var animator = root.GetComponent<Animator>();
            Transform target = null;
            if (bone != HumanBodyBones.LastBone && animator != null && animator.isHuman)
                try { target = animator.GetBoneTransform(bone); } catch (Exception) { }
            if (target == null) return Refuse("bad_value", Loc.F("The avatar has no {0} bone.", bone), out code, out message);
            if (obj == root || target.IsChildOf(obj.transform))
                return Refuse("bad_value", Loc.T("Pick an object that is not the avatar root or part of its armature."), out code, out message);
            return AddInside(obj, CommunityTools.ModularAvatar, BoneProxyType, false, "Attach to bone at upload", planOnly,
                Loc.F("Adds {0}'s Bone Proxy to {1}. At upload, on a copy, it moves under the {2} bone. Your scene keeps it where it is.",
                    CommunityTools.NameOf(CommunityTools.ModularAvatar), obj.name, bone),
                f =>
                {
                    f.Choice("boneReference", bone.ToString());
                    f.Text("subPath", "");
                    f.Choice("attachmentMode", mode);
                }, null, Loc.F("Added Bone Proxy to {0}.", obj.name), out code, out message);
        }

        /// <summary>
        /// Adds VRCQuestTools' Mesh Flipper to a part: when VRCQuestTools builds for that platform, the part's polygons are
        /// flipped (bothSides false) or made two-sided (bothSides true), on a copy.
        /// </summary>
        internal static Component AddMeshFlipper(Renderer part, bool bothSides, bool onPC, bool onAndroid, bool planOnly, out string code, out string message)
        {
            if (part == null) return Refuse("no_object", Loc.T("Pick a part."), out code, out message);
            bool hasMesh = part is SkinnedMeshRenderer s ? s.sharedMesh != null
                : part is MeshRenderer && part.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null;
            if (!hasMesh) return Refuse("bad_value", Loc.F("{0} has no mesh to flip.", part.name), out code, out message);
            if (!onPC && !onAndroid) return Refuse("bad_value", Loc.T("Switch it on for PC, Android or both."), out code, out message);
            return AddInside(part.gameObject, CommunityTools.QuestTools, MeshFlipperType, false, "Flip part polygons", planOnly,
                Loc.F("Adds {0}'s Mesh Flipper to {1}. At upload, on a copy, its polygons are {2}. The part in your scene stays as it is.",
                    CommunityTools.NameOf(CommunityTools.QuestTools), part.name, bothSides ? Loc.T("made two-sided") : Loc.T("flipped")),
                f =>
                {
                    f.Choice("direction", bothSides ? "BothSides" : "Flip");
                    f.Bool("enabledOnPC", onPC);
                    f.Bool("enabledOnAndroid", onAndroid);
                }, null, Loc.F("Added Mesh Flipper to {0}.", part.name), out code, out message);
        }

        /// <summary>
        /// Adds VRCQuestTools' Material Swap to host with these original to replacement pairs; VRCQuestTools uses it for
        /// the parts under host when it converts the avatar for Quest.
        /// </summary>
        internal static Component AddMaterialSwap(GameObject host, IList<KeyValuePair<Material, Material>> swaps, bool planOnly, out string code, out string message)
        {
            if (host == null) return Refuse("no_object", Loc.T("Pick the object to hold it."), out code, out message);
            if (swaps == null || swaps.Count == 0) return Refuse("bad_value", Loc.T("Name at least one material to swap."), out code, out message);
            var originals = new HashSet<Material>();
            foreach (var p in swaps)
                if (p.Key == null || p.Value == null || p.Key == p.Value || !originals.Add(p.Key))
                    return Refuse("bad_value", Loc.T("Each swap needs two different materials, and each original only once."), out code, out message);
            return AddInside(host, CommunityTools.QuestTools, MaterialSwapType, false, "Swap materials for Quest", planOnly,
                Loc.F("Adds {0}'s Material Swap to {1} with {2} swap(s). VRCQuestTools uses it for the parts under {1} when it converts the avatar for Quest. Your materials stay as they are.",
                    CommunityTools.NameOf(CommunityTools.QuestTools), host.name, swaps.Count),
                f =>
                {
                    var list = f.Resize("materialMappings", swaps.Count);
                    for (int i = 0; list != null && i < swaps.Count; i++)
                    {
                        var e = list.GetArrayElementAtIndex(i);
                        f.Ref("originalMaterial", swaps[i].Key, e);
                        f.Ref("replacementMaterial", swaps[i].Value, e);
                    }
                }, null, Loc.F("Added Material Swap to {0}.", host.name), out code, out message);
        }

        /// <summary>
        /// Adds a VRCFury component with one feature: AnchorOverrideFix (avatar root, once per avatar) or ShowInFirstPerson
        /// (an object inside the avatar). BoundingBoxFix always refuses with "not_needed": VRCFury fixes bounding boxes by
        /// itself and that component does nothing.
        /// </summary>
        internal static Component AddVrcfuryFeature(GameObject obj, string feature, bool planOnly, out string code, out string message)
        {
            if (feature == BoundingBoxFix)
                return Refuse("not_needed", Loc.T("VRCFury already fixes bounding boxes on every avatar (Tools > VRCFury > Settings), and its Bounding Box Fix component no longer does anything."),
                    out code, out message);
            string featureType = feature == AnchorOverrideFix ? "VF.Model.Feature.AnchorOverrideFix2" : feature == ShowInFirstPerson ? "VF.Model.Feature.ShowInFirstPerson" : null;
            if (featureType == null) return Refuse("unsupported_type", Loc.F("{0} is not a VRCFury feature Avistry may add.", feature), out code, out message);
            if (obj == null) return Refuse("no_object", Loc.T("Pick an object."), out code, out message);
            var root = AvatarOf(obj);
            if (root == null) return NotInAvatar(out code, out message);
            bool anchor = feature == AnchorOverrideFix;
            if (anchor && obj != root)
                return Refuse("not_root", Loc.T("Pick the avatar root: the object with the VRC Avatar Descriptor."), out code, out message);
            if (!anchor && obj == root)
                return Refuse("bad_value", Loc.T("Pick the object to show in first person, not the avatar root."), out code, out message);
            if (!CommunityTools.IsReady(CommunityTools.VrcFury)) return Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(CommunityTools.VrcFury)), out code, out message);
            var modelType = CommunityTools.TypeOf(featureType);
            if (modelType == null) return Unsupported(CommunityTools.VrcFury, out code, out message);
            // The legacy model VRCFury migrates to the new one counts as the same feature.
            if (HasVrcfuryFeature(anchor ? root.transform : obj.transform, !anchor, featureType, anchor ? "VF.Model.Feature.AnchorOverrideFix" : null))
                return Refuse("already_present", Loc.F("VRCFury's {0} is already on {1}.", FeatureTitle(feature), anchor ? root.name : obj.name), out code, out message);
            object model;
            try { model = Activator.CreateInstance(modelType, true); } catch (Exception) { return Unsupported(CommunityTools.VrcFury, out code, out message); }
            string title = FeatureTitle(feature);
            return AddInside(obj, CommunityTools.VrcFury, VrcfuryType, true, "Add VRCFury feature", planOnly,
                anchor
                    ? Loc.F("Adds VRCFury's {0} to {1}. At upload, on a copy, every part takes its lighting from the chest bone.", title, obj.name)
                    : Loc.F("Adds VRCFury's {0} to {1}. At upload, on a copy, it moves under the head so you can see it in first person.", title, obj.name),
                f => f.NewReference("content", model), null, Loc.F("Added VRCFury's {0} to {1}.", title, obj.name), out code, out message);
        }

        /// <summary>Adds Modular Avatar's Parameters to host with these parameters (once per object).</summary>
        internal static Component AddMaParameters(GameObject host, IList<MaParameter> parameters, bool planOnly, out string code, out string message)
        {
            if (host == null) return Refuse("no_object", Loc.T("Pick the object to hold it."), out code, out message);
            if (parameters == null || parameters.Count == 0) return Refuse("bad_value", Loc.T("Name at least one parameter."), out code, out message);
            var names = new HashSet<string>();
            foreach (var p in parameters)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.name) || !names.Add(p.name))
                    return Refuse("bad_value", Loc.T("Each parameter needs its own name."), out code, out message);
                if (Array.IndexOf(MaSyncTypes, p.syncType) < 0)
                    return Refuse("bad_value", Loc.F("{0} is not a sync type: use Bool, Int, Float or NotSynced.", p.syncType ?? "null"), out code, out message);
            }
            return AddInside(host, CommunityTools.ModularAvatar, MaParametersType, false, "Add parameters", planOnly,
                Loc.F("Adds {0}'s Parameters to {1} with {2} parameter(s). At upload, on a copy, they are added to the avatar's parameter list.",
                    CommunityTools.NameOf(CommunityTools.ModularAvatar), host.name, parameters.Count),
                f =>
                {
                    var list = f.Resize("parameters", parameters.Count);
                    for (int i = 0; list != null && i < parameters.Count; i++)
                    {
                        var e = list.GetArrayElementAtIndex(i);
                        var p = parameters[i];
                        f.Text("nameOrPrefix", p.name.Trim(), e);
                        f.Text("remapTo", "", e);
                        f.Bool("internalParameter", false, e);
                        f.Bool("isPrefix", false, e);
                        f.Choice("syncType", p.syncType, e);
                        f.Bool("localOnly", p.localOnly, e);
                        f.Number("defaultValue", p.defaultValue ?? 0, e);
                        f.Bool("saved", p.saved, e);
                        f.Bool("hasExplicitDefaultValue", p.defaultValue.HasValue, e);
                    }
                }, null, Loc.F("Added Parameters to {0}.", host.name), out code, out message);
        }

        /// <summary>Removes one component of a tool Avistry may set up (Avatar Optimizer, d4rk, Modular Avatar, VRCFury,
        /// VRCQuestTools) as one Undo step. Nothing else on the object changes.</summary>
        internal static bool RemoveComponent(Component component, bool planOnly, out string code, out string message)
        {
            if (component == null) { Refuse("no_component", Loc.T("The component is gone."), out code, out message); return false; }
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Refuse("play_mode", Loc.T("Leave Play mode first."), out code, out message); return false; }
            if (EditorUtility.IsPersistent(component))
            {
                Refuse("not_in_scene", Loc.T("Avistry only removes components from objects in the scene, not from prefab files."), out code, out message);
                return false;
            }
            string typeName = component.GetType().Name, host = component.gameObject.name;
            if (OwnerOf(component.GetType().FullName) == null)
            {
                Refuse("unsupported_type", Loc.F("{0} is not a component Avistry may remove.", typeName), out code, out message);
                return false;
            }
            // Unity will not remove a component that another one on the same object requires.
            foreach (var other in component.GetComponents<Component>())
                if (other != null && other != component && Requires(other.GetType(), component.GetType()))
                {
                    Refuse("required", Loc.F("{0} needs {1} on {2}. Remove {0} first.", other.GetType().Name, typeName, host), out code, out message);
                    return false;
                }
            if (planOnly)
            {
                code = "planned";
                message = Loc.F("Removes {0} from {1}. Ctrl+Z puts it back.", typeName, host);
                return true;
            }
            int group = Begin("Remove tool component");
            try { Undo.DestroyObjectImmediate(component); } catch (Exception) { }
            if (component != null)
            {
                Undo.RevertAllDownToGroup(group);
                Refuse("not_removed", Loc.F("Unity did not remove {0} from {1}.", typeName, host), out code, out message);
                return false;
            }
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Removed {0} from {1}.", typeName, host);
            return true;
        }

        /// <summary>
        /// Adds a Play tester (id CommunityTools.GestureManager or CommunityTools.Av3Emulator) as a new root object of the active scene, outside any
        /// avatar, as one Undo step. Only one tester may be in the open scenes; their Enable and OSC menus are never used.
        /// </summary>
        internal static GameObject AddPlayTester(string id, bool planOnly, out string code, out string message)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Refuse("play_mode", Loc.T("Leave Play mode first."), out code, out message); return null; }
            bool gm = id == CommunityTools.GestureManager;
            var tool = CommunityTools.Find(id);
            if (tool?.TesterType == null) { Refuse("unsupported_type", Loc.F("{0} is not a Play tester.", id ?? "null"), out code, out message); return null; }
            if (!CommunityTools.IsReady(id)) { Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(id)), out code, out message); return null; }
            var type = CommunityTools.TypeOf(tool.TesterType);
            if (type == null || !typeof(Component).IsAssignableFrom(type)) { Unsupported(id, out code, out message); return null; }
            var present = ToolUsage.SceneTesters(false); // a loadable tester type counts even when its tool is not marked ready: keep one
            if (present.Count > 0)
            {
                var go = present[0].tester.gameObject;
                Refuse("already_present", Loc.F("{0} already has a Play tester: {1}. Keep one.", go.scene.name, go.name), out code, out message);
                return null;
            }
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) { Refuse("no_scene", Loc.T("Open a scene first."), out code, out message); return null; }
            string name = gm ? "GestureManager" : "Avatars 3.0 Emulator Control";
            if (planOnly)
            {
                code = "planned";
                message = Loc.F("Adds {0} as a new object {1} at the top of the scene {2}, outside your avatar. It only does something in Play mode. Ctrl+Z removes it.",
                    CommunityTools.NameOf(id), name, scene.name);
                return null;
            }

            int group = Begin("Add Play tester");
            GameObject made = null;
            if (gm)
            {
                // Gesture Manager's own menu places this prefab; a plain object with the component is its fallback.
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/vrchat.blackstartx.gesture-manager/GestureManager.prefab");
                if (prefab != null && prefab.GetComponent(type) != null)
                    try { made = PrefabUtility.InstantiatePrefab(prefab, scene) as GameObject; } catch (Exception) { made = null; }
            }
            if (made == null) made = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(made, "Add Play tester");
            if (made.GetComponent(type) == null && Undo.AddComponent(made, type) == null)
            {
                Undo.RevertAllDownToGroup(group);
                Unsupported(id, out code, out message);
                return null;
            }
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = Loc.F("Added {0} to the scene {1}. Press Play to try your avatar; Ctrl+Z removes it.", CommunityTools.NameOf(id), scene.name);
            return made;
        }

        /// <summary>The avatar root go is in (or go itself), or null.</summary>
        internal static GameObject AvatarOf(GameObject go)
        {
            if (go == null || EditorUtility.IsPersistent(go)) return null;
            for (var t = go.transform; t != null; t = t.parent)
                if (IsAvatarRoot(t.gameObject)) return t.gameObject;
            return null;
        }

        // Adds one component to host inside an avatar and fills it, as one Undo step.
        static Component AddInside(GameObject host, string id, string typeName, bool allowSecond, string undoName, bool planOnly, string plan,
            Action<Fill> fill, Action<Component> after, string done, out string code, out string message)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return Refuse("play_mode", Loc.T("Leave Play mode first."), out code, out message);
            if (AvatarOf(host) == null) return NotInAvatar(out code, out message);
            if (!CommunityTools.IsReady(id)) return Refuse("not_ready", Loc.F("{0} is not ready in this project.", CommunityTools.NameOf(id)), out code, out message);
            var type = CommunityTools.TypeOf(typeName);
            if (type == null || !typeof(Component).IsAssignableFrom(type) || type.IsAbstract) return Unsupported(id, out code, out message);
            if (!allowSecond && host.GetComponent(type) != null)
                return Refuse("already_present", Loc.F("{0} is already on {1}.", type.Name, host.name), out code, out message);
            if (planOnly)
            {
                code = "planned";
                message = plan;
                return null;
            }
            int group = Begin(undoName);
            return Finish(group, Undo.AddComponent(host, type), id, fill, after, done, out code, out message);
        }

        // Every path is checked before anything is applied, so a missing one reverts the whole step.
        static Component Finish(int group, Component c, string id, Action<Fill> fill, Action<Component> after, string done,
            out string code, out string message)
        {
            if (c == null) return Revert(group, Unsupported(id, out code, out message));
            try
            {
                using (var so = new SerializedObject(c))
                {
                    var f = new Fill(so);
                    fill?.Invoke(f);
                    if (f.missing != null)
                        return Revert(group, Refuse("unsupported_version", Loc.F("{0} has no setting {1} in this version.", c.GetType().Name, f.missing),
                            out code, out message));
                    so.ApplyModifiedProperties();
                }
                after?.Invoke(c);
                PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            }
            catch (Exception) { return Revert(group, Unsupported(id, out code, out message)); }
            Undo.CollapseUndoOperations(group);
            code = "ok";
            message = done;
            return c;
        }

        // Writes through one SerializedObject; the first path or enum value this version lacks is kept in missing.
        sealed class Fill
        {
            readonly SerializedObject _so;
            internal string missing;

            internal Fill(SerializedObject so) { _so = so; }

            SerializedProperty Find(string path, SerializedProperty under) => under != null ? under.FindPropertyRelative(path) : _so.FindProperty(path);

            SerializedProperty At(string path, SerializedPropertyType type, SerializedProperty under)
            {
                if (missing != null) return null;
                var p = Find(path, under);
                if (p != null && p.propertyType == type) return p;
                missing = under != null ? under.propertyPath + "." + path : path;
                return null;
            }

            internal void Bool(string path, bool v, SerializedProperty under = null)
            {
                var p = At(path, SerializedPropertyType.Boolean, under);
                if (p != null) p.boolValue = v;
            }

            internal void Text(string path, string v, SerializedProperty under = null)
            {
                var p = At(path, SerializedPropertyType.String, under);
                if (p != null) p.stringValue = v;
            }

            internal void Number(string path, double v, SerializedProperty under = null)
            {
                var p = At(path, SerializedPropertyType.Float, under);
                if (p != null) p.doubleValue = v;
            }

            internal void Ref(string path, UnityEngine.Object v, SerializedProperty under = null)
            {
                var p = At(path, SerializedPropertyType.ObjectReference, under);
                if (p != null) p.objectReferenceValue = v;
            }

            internal void Choice(string path, string name, SerializedProperty under = null)
            {
                var p = At(path, SerializedPropertyType.Enum, under);
                if (p == null) return;
                int i = Array.IndexOf(p.enumNames, name);
                if (i < 0) missing = p.propertyPath + " = " + name;
                else p.enumValueIndex = i;
            }

            internal void NewReference(string path, object value)
            {
                var p = At(path, SerializedPropertyType.ManagedReference, null);
                if (p != null) p.managedReferenceValue = value;
            }

            // An array or list field resized to size; its elements are then filled through the setters above.
            internal SerializedProperty Resize(string path, int size, SerializedProperty under = null)
            {
                if (missing != null) return null;
                var p = Find(path, under);
                if (p == null || !p.isArray || p.propertyType != SerializedPropertyType.Generic)
                {
                    missing = path;
                    return null;
                }
                p.arraySize = size;
                return p;
            }

            internal void Texts(string path, IList<string> values)
            {
                var list = Resize(path, values.Count);
                for (int i = 0; list != null && missing == null && i < values.Count; i++)
                {
                    var e = list.GetArrayElementAtIndex(i);
                    if (e.propertyType == SerializedPropertyType.String) e.stringValue = values[i];
                    else missing = e.propertyPath;
                }
            }

            internal void Refs(string path, IList<UnityEngine.Object> values)
            {
                var list = Resize(path, values.Count);
                for (int i = 0; list != null && missing == null && i < values.Count; i++)
                {
                    var e = list.GetArrayElementAtIndex(i);
                    if (e.propertyType == SerializedPropertyType.ObjectReference) e.objectReferenceValue = values[i];
                    else missing = e.propertyPath;
                }
            }

            // Modular Avatar's AvatarObjectReference keeps both the path from the avatar root and the object itself.
            internal void AvatarRef(string path, GameObject target, Transform avatar, SerializedProperty under = null)
            {
                if (missing != null) return;
                var p = Find(path, under);
                if (p == null) { missing = path; return; }
                Text("referencePath", target.transform == avatar ? "$$$AVATAR_ROOT$$$" : AnimationUtility.CalculateTransformPath(target.transform, avatar), p);
                Ref("targetObject", target, p);
            }
        }

        static List<string> Distinct(IList<string> values)
        {
            var list = new List<string>();
            if (values != null) foreach (var v in values) if (!string.IsNullOrEmpty(v) && !list.Contains(v)) list.Add(v);
            return list;
        }

        // True when the part's mesh has every shape key; otherwise false with the refusal filled in.
        static bool HasShapeKeys(SkinnedMeshRenderer part, List<string> keys, out string code, out string message)
        {
            var mesh = part.sharedMesh;
            foreach (var k in keys)
                if (mesh == null || mesh.GetBlendShapeIndex(k) < 0)
                {
                    Refuse("bad_value", Loc.F("{0} has no shape key {1}.", part.name, k), out code, out message);
                    return false;
                }
            code = message = null;
            return true;
        }

        static string FeatureTitle(string feature) => feature == AnchorOverrideFix ? "Anchor Override Fix" : "Show In First Person";

        // Reads each VRCFury component's one feature (content) and its legacy list (config.features) by reflection.
        static bool HasVrcfuryFeature(Transform scope, bool onlyThisObject, params string[] featureTypes)
        {
            List<Component> found;
            try { found = PerfScan.All(scope, VrcfuryType); } catch (Exception) { return false; }
            foreach (var c in found)
            {
                if (onlyThisObject && c.transform != scope) continue;
                var features = new List<object>();
                try
                {
                    features.Add(c.GetType().GetField("content", PublicInstance)?.GetValue(c));
                    var config = c.GetType().GetField("config", PublicInstance)?.GetValue(c);
                    if (config?.GetType().GetField("features", PublicInstance)?.GetValue(config) is System.Collections.IEnumerable list)
                        foreach (var f in list) features.Add(f);
                }
                catch (Exception) { }
                foreach (var f in features)
                    if (f != null && Array.IndexOf(featureTypes, f.GetType().FullName) >= 0) return true;
            }
            return false;
        }

        static bool Requires(Type holder, Type needed)
        {
            foreach (RequireComponent r in holder.GetCustomAttributes(typeof(RequireComponent), true))
                foreach (var t in new[] { r.m_Type0, r.m_Type1, r.m_Type2 })
                    if (t != null && t.IsAssignableFrom(needed)) return true;
            return false;
        }

        static Component NotInAvatar(out string code, out string message) =>
            Refuse("not_in_avatar", Loc.T("Pick an object inside an avatar: under the object with the VRC Avatar Descriptor."), out code, out message);

        internal static bool IsAvatarRoot(GameObject go)
        {
            if (go == null || EditorUtility.IsPersistent(go)) return false;
            foreach (var name in new[] { "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor", "VRC.SDKBase.VRC_AvatarDescriptor" })
            {
                var t = PerfScan.TypeNamed(name);
                if (t != null && go.GetComponent(t) != null) return true;
            }
            return false;
        }

        static bool CanEdit(GameObject root, out string code, out string message)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Refuse("play_mode", Loc.T("Leave Play mode first."), out code, out message);
                return false;
            }
            if (!IsAvatarRoot(root))
            {
                Refuse("not_root", Loc.T("Pick the avatar root: the object with the VRC Avatar Descriptor."), out code, out message);
                return false;
            }
            code = message = null;
            return true;
        }

        static string OwnerOf(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            return CommunityTools.OwnerOf(typeName)?.Id;
        }

        // Switched off or hidden components count too: switching one back on would make two.
        static bool Any(GameObject root, string typeName)
        {
            try { return PerfScan.All(root.transform, typeName).Count > 0; } catch (Exception) { return false; }
        }

        static int Begin(string name)
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(name);
            return Undo.GetCurrentGroup();
        }

        static Component Revert(int group, Component result)
        {
            Undo.RevertAllDownToGroup(group);
            return result;
        }

        static Component Refuse(string code, string message, out string outCode, out string outMessage)
        {
            outCode = code;
            outMessage = message;
            return null;
        }

        static Component Unsupported(string id, out string code, out string message) => Refuse("unsupported_version",
            Loc.F("This version of {0} is not one Avistry knows how to set up. Add it from its own menu.", CommunityTools.NameOf(id)), out code, out message);

        // Every path is checked before anything is written, so a missing one leaves the component as it was.
        static bool Write(Component c, IDictionary<string, object> fields, out string code, out string message)
        {
            try
            {
                using (var so = new SerializedObject(c))
                {
                    var props = new List<(SerializedProperty prop, object value, string path)>();
                    foreach (var f in fields)
                    {
                        var p = so.FindProperty(f.Key);
                        if (p == null)
                        {
                            Refuse("unsupported_version", Loc.F("{0} has no setting {1} in this version.", c.GetType().Name, f.Key),
                                out code, out message);
                            return false;
                        }
                        props.Add((p, f.Value, f.Key));
                    }
                    foreach (var (p, value, path) in props)
                        if (!Assign(c, p, path, value))
                        {
                            Refuse("bad_value", Loc.F("{0} cannot be set to {1}.", path, value ?? "null"), out code, out message);
                            return false;
                        }
                    so.ApplyModifiedProperties();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                }
            }
            catch (Exception)
            {
                Refuse("unsupported_version", Loc.F("{0} could not be changed in this version.", c.GetType().Name), out code, out message);
                return false;
            }
            code = "ok";
            message = null;
            return true;
        }

        static bool Assign(Component c, SerializedProperty p, string path, object value)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    if (!(value is bool b)) return false;
                    p.boolValue = b;
                    return true;
                case SerializedPropertyType.Integer:
                    if (!Whole(value, out long n)) return false;
                    p.longValue = n;
                    return true;
                case SerializedPropertyType.Float:
                    if (!IsNumber(value)) return false;
                    p.doubleValue = Convert.ToDouble(value);
                    return true;
                case SerializedPropertyType.String:
                    if (!(value is string s)) return false;
                    p.stringValue = s;
                    return true;
                case SerializedPropertyType.Enum:
                    if (value is string name)
                    {
                        int i = Array.IndexOf(p.enumNames, name);
                        if (i < 0) i = Array.IndexOf(p.enumDisplayNames, name);
                        if (i < 0) return false;
                        p.enumValueIndex = i;
                        return true;
                    }
                    // A number is the stored value (2048 for Max2048), allowed only when the enum defines it.
                    var enumType = FieldType(c.GetType(), path);
                    if (enumType == null || !enumType.IsEnum || !Whole(value, out long v)) return false;
                    if (!Enum.IsDefined(enumType, Enum.ToObject(enumType, v))) return false;
                    p.intValue = (int)v;
                    return true;
                default:
                    return false;
            }
        }

        static Type FieldType(Type type, string path)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var part in path.Split('.'))
            {
                FieldInfo f = null;
                for (var t = type; t != null && f == null; t = t.BaseType) f = t.GetField(part, flags);
                if (f == null) return null;
                type = f.FieldType;
            }
            return type;
        }

        static bool IsNumber(object v) => v is sbyte || v is byte || v is short || v is ushort || v is int || v is uint || v is long
            || v is ulong || v is float || v is double || v is decimal;

        static bool Whole(object v, out long n)
        {
            n = 0;
            if (!IsNumber(v)) return false;
            double d = Convert.ToDouble(v);
            if (Math.Abs(d - Math.Round(d)) > 1e-9 || d > long.MaxValue || d < long.MinValue) return false;
            n = Convert.ToInt64(v);
            return true;
        }
    }
}

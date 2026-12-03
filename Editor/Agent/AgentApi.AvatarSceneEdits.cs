using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const string PartActiveAction = "set_avatar_part_active";
        const string RendererEnabledAction = "set_avatar_renderer_enabled";
        const string ShapeWeightAction = "set_avatar_blend_shape";

        internal sealed class ScenePartChange
        {
            public string action, id, shape;
            public Transform root, part;
            public Renderer renderer;
            public Mesh mesh;
            public int shapeIndex;
            public object after;
            public Object Target => renderer ? renderer : (Object)part.gameObject;
        }

        static (AgentArgs args, ScenePartChange change) s_sceneEditApproval;

        static bool IsAvatarSceneEdit(string action) =>
            action == PartActiveAction || action == RendererEnabledAction || action == ShapeWeightAction;

        static AgentResult ReviewAvatarSceneEdit(Transform root, FeatureGraph graph, AgentArgs args, out ReviewedStep entry)
        {
            entry = null;
            string action = args.action.Trim();
            if (EditorApplication.isPlayingOrWillChangePlaymode || AnimationMode.InAnimationMode() ||
                TogglePreview.Active || ToggleRecorder.Active)
                return Fail(PlanKind, AgentResult.Codes.Busy,
                    "Stop animation preview and return to Edit mode before reviewing scene edits.");

            var change = new ScenePartChange { action = action, root = root };
            if (action == PartActiveAction)
            {
                if (!args.enabled.HasValue || string.IsNullOrEmpty(args.objectId))
                    return Invalid(PlanKind, "Give object_id and an enabled value.", "Use avistry_read avatar_inspect.");
                change.part = ResolveSceneObjectId(root, args.objectId);
                if (change.part == root) return Invalid(PlanKind, "Select a child part of the avatar.");
                change.id = SceneObjectId(change.part);
            }
            else
            {
                if (string.IsNullOrEmpty(args.partId))
                    return Invalid(PlanKind, "Give part_id, the renderer's ID.", "Use avistry_read avatar_inspect.");
                change.renderer = ResolveSceneRendererId(root, args.partId);
                change.id = SceneRendererId(change.renderer);
                if (change.renderer) change.part = change.renderer.transform;
            }
            if (!change.part || string.IsNullOrEmpty(change.id)) return Fail(PlanKind, AgentResult.Codes.NotFound,
                "The ID does not identify a part on this saved avatar.", "Use avistry_read avatar_inspect for the current IDs.");
            if (!ScenePartScopeAllowed(change))
                return Fail(PlanKind, AgentResult.Codes.ReadOnly, "This edit reaches an avatar root inside the selected hierarchy.");
            if ((change.Target.hideFlags & (HideFlags.NotEditable | HideFlags.DontSaveInEditor)) != 0 ||
                (change.part.gameObject.hideFlags & (HideFlags.NotEditable | HideFlags.DontSaveInEditor)) != 0)
                return Fail(PlanKind, AgentResult.Codes.ReadOnly, "Unity marks this part as read-only or temporary.");

            string field;
            object before;
            switch (action)
            {
                case PartActiveAction:
                    field = Loc.T("Object active");
                    before = change.part.gameObject.activeSelf;
                    change.after = args.enabled.Value;
                    break;
                case RendererEnabledAction:
                    if (!IsMeshRenderer(change.renderer) || !args.enabled.HasValue)
                        return Invalid(PlanKind, "Give a mesh renderer and an enabled value.");
                    change.mesh = TargetResolver.GetSharedMesh(change.renderer);
                    field = Loc.T("Renderer enabled");
                    before = change.renderer.enabled;
                    change.after = args.enabled.Value;
                    break;
                default:
                    if (!(change.renderer is SkinnedMeshRenderer skin) || !skin.sharedMesh)
                        return Invalid(PlanKind, "Choose a skinned part with blend shapes.");
                    if (string.IsNullOrEmpty(args.shape) || !args.value.HasValue || !CheckRange(args.value, 0f, 100f))
                        return Invalid(PlanKind, "Give a shape name exactly as listed and a weight from 0 to 100.");
                    change.mesh = skin.sharedMesh;
                    change.shape = args.shape;
                    change.shapeIndex = change.mesh.GetBlendShapeIndex(change.shape);
                    if (change.shapeIndex < 0 ||
                        !string.Equals(change.mesh.GetBlendShapeName(change.shapeIndex), change.shape, StringComparison.Ordinal))
                        return Fail(PlanKind, AgentResult.Codes.NotFound, "That renderer has no blend shape with the given name.");
                    field = Loc.F("{0} weight", change.shape);
                    before = skin.GetBlendShapeWeight(change.shapeIndex);
                    change.after = args.value.Value;
                    break;
            }

            var handsOff = SceneEditHandsOff(change, graph);
            if (handsOff != null) return handsOff;
            string path = AnimationUtility.CalculateTransformPath(change.part, root);
            string title = string.IsNullOrEmpty(path) ? root.name : root.name + "/" + path;
            if (change.renderer) title = Loc.F("{0} · {1}", title, ObjectNames.NicifyVariableName(change.renderer.GetType().Name));
            entry = new ReviewedStep
            {
                title = title,
                sceneChange = change,
                address = AvatarSceneEditAddress(change).ToArray(),
                targets = new[] { (change.id, change.shapeIndex, "scene:" + change.action + ":" + change.shape) },
                values = new[] { new PlanValue(field, before, change.after) }
            };
            return null;
        }

        static bool ScenePartScopeAllowed(ScenePartChange change)
        {
            if (!InsideSelectedAvatar(change.root, change.part)) return false;
            var type = Vrc.DescriptorType;
            return change.action != PartActiveAction || type == null || change.part.GetComponentInChildren(type, true) == null;
        }

        static IEnumerable<object> AvatarSceneEditAddress(ScenePartChange change)
        {
            yield return change.id;
            yield return change.Target;
            yield return change.mesh;
            yield return change.shapeIndex;
            yield return change.shape;
            for (var node = change.part; node != null; node = node.parent)
            {
                bool tracksActivation = node != change.part || change.action != PartActiveAction;
                yield return (node, node.name, tracksActivation && node.gameObject.activeSelf);
                if (node == change.root) break;
            }
            if (change.renderer) yield return change.renderer.forceRenderingOff;

            if (change.action == PartActiveAction)
                foreach (var part in change.part.GetComponentsInChildren<Transform>(true))
                {
                    if (part != change.part) yield return (part, part.parent, part.name, part.gameObject.activeSelf);
                    foreach (var component in part.GetComponents<Component>())
                        yield return component;
                }
        }

        static bool OverlappingSceneEdits(ScenePartChange first, ScenePartChange second)
        {
            if (first == null || second == null) return false;
            return (first.action == PartActiveAction && second.part.IsChildOf(first.part)) ||
                (second.action == PartActiveAction && first.part.IsChildOf(second.part));
        }

        static AgentResult SceneEditHandsOff(ScenePartChange change, FeatureGraph graph)
        {
            var notes = FindNotes(change.root);
            if (notes == null) return null;
            var protectedSwitches = notes.handsOff.Where(mark => mark != null && mark.kind == HandsOffSwitch).ToArray();
            if (protectedSwitches.Length != 0)
            {
                graph ??= FreshGraph(Vrc.DescriptorOn(change.root));
                if (graph == null || graph.failed)
                    return Fail(PlanKind, AgentResult.Codes.ReadOnly, "Could not check the marked Hands Off switches for this scene edit.");
                foreach (var mark in protectedSwitches)
                {
                    var feature = graph.FindById(mark.id);
                    if (feature == null) continue;
                    if (feature.bindings.Any(binding => TouchesSceneBinding(change, binding)))
                        return HandsOffNo(PlanKind, $"Switch “{Scrub(mark.label)}”");
                }
            }

            var protectedTextures = new HashSet<string>(notes.handsOff
                .Where(mark => mark != null && mark.kind == HandsOffPiece && !string.IsNullOrEmpty(mark.texture))
                .Select(mark => mark.texture),
                StringComparer.Ordinal);
            if (protectedTextures.Count == 0) return null;
            var renderers = change.renderer ? new[] { change.renderer } : change.part.GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            foreach (var material in renderer.sharedMaterials)
            {
                if (!material || !material.shader) continue;
                foreach (string property in material.GetTexturePropertyNames())
                    if (material.GetTexture(property) is Texture2D texture &&
                        protectedTextures.Contains(HandsOffTextureKey(texture)))
                        return HandsOffNo(PlanKind, "A piece on this part");
            }
            return null;
        }

        static bool TouchesSceneBinding(ScenePartChange change, Binding binding)
        {
            if (!binding.transform) return false;
            if (change.action == ShapeWeightAction)
                return binding.kind == BindingKind.Blendshape && binding.renderer == change.renderer &&
                    binding.property == "blendShape." + change.shape;
            if (binding.kind == BindingKind.GameObjectActive && change.part.IsChildOf(binding.transform)) return true;
            return change.action == PartActiveAction ? binding.transform.IsChildOf(change.part) : binding.target == change.renderer;
        }

        static AgentResult EditReviewedAvatarPart(Transform root, AgentArgs args)
        {
            var approval = s_sceneEditApproval;
            s_sceneEditApproval = default;
            if (!s_personRuns || !ReferenceEquals(approval.args, args) || approval.change?.root != root)
                return Fail(args.action, AgentResult.Codes.NeedsApproval, "This scene edit requires a reviewed plan.",
                    "Send it as a literal step in avistry_request plan.");
            var change = approval.change;
            if (!ScenePartScopeAllowed(change) || !change.Target) return StaleReviewedPlan();
            Undo.RecordObject(change.Target, Loc.T("Edit avatar part"));
            ApplyScenePartChange(change, change.part, change.renderer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(change.Target);
            EditorSceneManager.MarkSceneDirty(change.part.gameObject.scene);
            FeatureScanner.Invalidate();
            return Done(args.action, D(("target_id", change.id), ("value", change.after)), "Edited " + Scrub(change.part.name));
        }

        static void ApplyScenePartChange(ScenePartChange change, Transform target, Renderer renderer)
        {
            switch (change.action)
            {
                case PartActiveAction: target.gameObject.SetActive((bool)change.after); break;
                case RendererEnabledAction: renderer.enabled = (bool)change.after; break;
                case ShapeWeightAction: ((SkinnedMeshRenderer)renderer).SetBlendShapeWeight(change.shapeIndex, (float)change.after); break;
            }
        }

        internal static void ApplyScenePartPreview(ScenePartChange change, WorkbenchPreviewRig rig)
        {
            var target = rig.Find(change.part);
            if (!target) return;
            Renderer renderer = null;
            if (change.renderer)
                renderer = target.GetComponents<Renderer>().FirstOrDefault(candidate => candidate.GetType() == change.renderer.GetType());
            if (change.renderer && !renderer) return;
            ApplyScenePartChange(change, target, renderer);
        }
    }
}

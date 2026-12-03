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
        const int MaxAvatarInspectionRows = 100;
        const string AvatarLookupHint = "Read avatar_inspect for the current avatar's IDs. Save the scene to get IDs for new objects.";

        internal static string SceneObjectId(Transform transform) =>
            IsRegularSceneObject(transform) ? SavedSceneId(transform.gameObject) : null;

        internal static string SceneRendererId(Renderer renderer) =>
            renderer != null && IsRegularSceneObject(renderer.transform) ? SavedSceneId(renderer) : null;

        internal static Transform ResolveSceneObjectId(Transform root, string id)
        {
            var target = ResolveSavedSceneId<GameObject>(id);
            return target != null && IsRegularSceneObject(target.transform) && InsideSelectedAvatar(root, target.transform)
                ? target.transform : null;
        }

        internal static Renderer ResolveSceneRendererId(Transform root, string id)
        {
            var renderer = ResolveSavedSceneId<Renderer>(id);
            return renderer != null && IsRegularSceneObject(renderer.transform) && InsideSelectedAvatar(root, renderer.transform)
                ? renderer : null;
        }

        internal static bool InsideSelectedAvatar(Transform root, Transform candidate)
        {
            if (root == null || candidate == null || candidate.gameObject.scene != root.gameObject.scene) return false;
            for (var cursor = candidate; cursor != null; cursor = cursor.parent)
            {
                if (cursor == root) return true;
                if (Vrc.DescriptorOn(cursor) != null) return false;
            }
            return false;
        }

        static bool IsRegularSceneObject(Transform target) => target != null && !EditorUtility.IsPersistent(target)
            && target.gameObject.scene.IsValid() && target.gameObject.scene.isLoaded
            && !EditorSceneManager.IsPreviewScene(target.gameObject.scene)
            && PrefabStageUtility.GetPrefabStage(target.gameObject) == null;

        static string SavedSceneId(Object obj)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(obj);
            return id.identifierType == 2 && id.targetObjectId != 0 && id.assetGUID != default ? id.ToString() : null;
        }

        static T ResolveSavedSceneId<T>(string text) where T : Object
        {
            if (string.IsNullOrEmpty(text) || !GlobalObjectId.TryParse(text, out var id)
                || id.identifierType != 2 || id.targetObjectId == 0 || id.assetGUID == default) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as T;
        }

        static AgentResult ReadAvatarInspection(Transform root, AgentArgs args)
        {
            if (!IsRegularSceneObject(root))
                return Fail(args.action, AgentResult.Codes.NoTarget, "Choose an avatar in an open scene.", AvatarLookupHint);
            if (!string.IsNullOrEmpty(args.avatarId) && args.avatarId != SceneObjectId(root))
                return Fail(args.action, AgentResult.Codes.NoTarget, "The selected avatar has changed.", AvatarLookupHint);

            var scope = root;
            if (!string.IsNullOrEmpty(args.objectId))
            {
                scope = ResolveSceneObjectId(root, args.objectId);
                if (scope == null) return Fail(args.action, AgentResult.Codes.NotFound, "That object is unavailable on the selected avatar.", AvatarLookupHint);
            }
            Renderer selected = null;
            if (!string.IsNullOrEmpty(args.partId))
            {
                selected = ResolveSceneRendererId(root, args.partId);
                if (selected == null || !selected.transform.IsChildOf(scope))
                    return Fail(args.action, AgentResult.Codes.NotFound, "That renderer is unavailable in this selection.", AvatarLookupHint);
                scope = selected.transform;
            }

            string kind = string.IsNullOrWhiteSpace(args.kind) ? "objects" : args.kind.Trim();
            string query = args.query?.Trim();
            var objects = AvatarObjects(scope);
            switch (kind)
            {
                case "objects":
                    return InspectionPage(args, root, kind,
                        objects.Where(item => InspectionMatch(query, item.name, InspectionPath(root, item))), item => InspectObject(root, item));
                case "renderers":
                    return InspectionPage(args, root, kind,
                        AvatarRenderers(objects, selected).Where(item => InspectionMatch(query, InspectionPath(root, item.transform),
                            TargetResolver.GetSharedMesh(item)?.name)), item => InspectRenderer(root, item));
                case "shapes":
                    return InspectionPage(args, root, kind, InspectShapes(AvatarRenderers(objects, selected), query),
                        item => D(("path", InspectionPath(root, item.renderer.transform)), ("part_id", SceneRendererId(item.renderer)),
                            ("object_id", SceneObjectId(item.renderer.transform)), ("shape", item.name),
                            ("weight", item.renderer.GetBlendShapeWeight(item.index))));
                case "bindings":
                    return InspectionPage(args, root, kind, InspectBindings(root, scope, query), item =>
                        D(("controller", item.controller.name), ("clip", item.clip.name), ("animator_path", InspectionPath(root, item.animator)),
                            ("binding_path", item.binding.path), ("type", item.binding.type?.Name),
                            ("property", item.binding.propertyName), ("object_reference", item.reference),
                            ("matching_objects", item.matches)));
                default:
                    return Invalid(args.action, "Choose kind: objects, renderers, shapes or bindings.");
            }
        }

        static AgentResult InspectionPage<T>(AgentArgs args, Transform root, string kind, IEnumerable<T> found,
            Func<T, Dictionary<string, object>> row)
        {
            int offset = Math.Max(0, args.offset ?? 0);
            int limit = Math.Clamp(args.max ?? 40, 1, MaxAvatarInspectionRows);
            var rows = new List<object>();
            int count = 0;
            foreach (var item in found)
            {
                if (count >= offset && rows.Count < limit) rows.Add(row(item));
                count++;
            }
            int? next = offset < count && count - offset > rows.Count ? offset + rows.Count : (int?)null;
            var avatarId = SceneObjectId(root);
            var data = D(("avatar", root.name), ("avatar_id", avatarId), ("kind", kind),
                ("source", kind == "bindings" ? "authored_clip_bindings" : EditorApplication.isPlaying ? "play_mode" : "scene"),
                ("offset", offset), ("total", count), ("next_offset", next), ("rows", rows));
            if (avatarId == null) data["hint"] = AvatarLookupHint;
            return AgentResult.Ok(args.action, data);
        }

        static IEnumerable<Transform> AvatarObjects(Transform root)
        {
            var pending = new Stack<Transform>();
            pending.Push(root);
            while (pending.Count != 0)
            {
                var target = pending.Pop();
                if (target == null || (target != root && Vrc.DescriptorOn(target) != null)) continue;
                yield return target;
                for (int i = target.childCount - 1; i >= 0; i--) pending.Push(target.GetChild(i));
            }
        }

        static IEnumerable<Renderer> AvatarRenderers(IEnumerable<Transform> objects, Renderer selected) =>
            selected != null ? new[] { selected } : objects.SelectMany(item => item.GetComponents<Renderer>());

        static Dictionary<string, object> InspectObject(Transform root, Transform target) =>
            D(("object_id", SceneObjectId(target)), ("parent_id", target != root ? SceneObjectId(target.parent) : null),
                ("name", target.name), ("path", InspectionPath(root, target)), ("active_self", target.gameObject.activeSelf),
                ("active_in_hierarchy", target.gameObject.activeInHierarchy), ("children", target.childCount));

        static Dictionary<string, object> InspectRenderer(Transform root, Renderer renderer)
        {
            var mesh = TargetResolver.GetSharedMesh(renderer);
            var slots = renderer.sharedMaterials;
            var materials = new List<object>();
            for (int i = 0; i < slots.Length && i < 32; i++)
                materials.Add(D(("index", i), ("material", slots[i] != null ? slots[i].name : null),
                    ("shader", slots[i] != null && slots[i].shader != null ? slots[i].shader.name : null)));
            return D(("part_id", SceneRendererId(renderer)), ("object_id", SceneObjectId(renderer.transform)),
                ("path", InspectionPath(root, renderer.transform)), ("type", renderer.GetType().Name), ("enabled", renderer.enabled),
                ("active_in_hierarchy", renderer.gameObject.activeInHierarchy), ("force_rendering_off", renderer.forceRenderingOff),
                ("mesh", mesh != null ? mesh.name : null),
                ("blend_shapes", renderer is SkinnedMeshRenderer && mesh != null ? mesh.blendShapeCount : 0),
                ("material_slots", slots.Length), ("slots", materials));
        }

        static IEnumerable<(SkinnedMeshRenderer renderer, int index, string name)> InspectShapes(IEnumerable<Renderer> renderers,
            string query)
        {
            foreach (var renderer in renderers.OfType<SkinnedMeshRenderer>())
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i);
                    if (InspectionMatch(query, name, renderer.name)) yield return (renderer, i, name);
                }
            }
        }

        static IEnumerable<(Transform animator, RuntimeAnimatorController controller, AnimationClip clip,
            EditorCurveBinding binding, bool reference, int matches)> InspectBindings(Transform root, Transform scope, string query)
        {
            var controllers = AvatarObjects(root).SelectMany(node => node.GetComponents<Animator>())
                .Select(animator => (target: animator.transform, controller: animator.runtimeAnimatorController))
                .Concat(Vrc.ReadPlayables(Vrc.DescriptorOn(root)).Select(layer => (target: root, controller: layer.controller)))
                .Where(entry => entry.controller != null).Distinct();
            foreach (var source in controllers)
            {
                if (!scope.IsChildOf(source.target) && !source.target.IsChildOf(scope)) continue;
                string path = scope.IsChildOf(source.target) ? AnimationUtility.CalculateTransformPath(scope, source.target) : "";
                var matching = AvatarObjects(source.target)
                    .GroupBy(node => AnimationUtility.CalculateTransformPath(node, source.target), StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
                foreach (var clip in source.controller.animationClips.Where(clip => clip != null).Distinct())
                {
                    var curves = AnimationUtility.GetCurveBindings(clip).Select(item => (binding: item, reference: false))
                        .Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip).Select(item => (binding: item, reference: true)));
                    foreach (var item in curves)
                    {
                        var binding = item.binding;
                        if (path.Length > 0 && binding.path != path && !binding.path.StartsWith(path + "/", StringComparison.Ordinal)) continue;
                        if (!InspectionMatch(query, clip.name, binding.path, binding.propertyName)) continue;
                        if (!matching.TryGetValue(binding.path, out int matches))
                        {
                            var target = source.target.Find(binding.path);
                            if (target != null && !InsideSelectedAvatar(root, target)) continue;
                        }
                        yield return (source.target, source.controller, clip, binding, item.reference, matches);
                    }
                }
            }
        }

        static bool InspectionMatch(string query, params string[] labels) => string.IsNullOrEmpty(query) ||
            labels.Any(label => label != null && label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);

        static string InspectionPath(Transform root, Transform target) =>
            root == target ? "." : AnimationUtility.CalculateTransformPath(target, root);
    }
}

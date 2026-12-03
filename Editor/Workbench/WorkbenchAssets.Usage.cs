using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchAssets
    {
        internal sealed class Usage
        {
            internal Object source;
            internal string where;
            internal string detail;
        }

        Object _usageTarget;
        Transform _usageRoot;
        string _usageShape = "";
        List<Usage> _usageRows;
        int _usagePage;

        void DrawUsage(Transform root)
        {
            var target = EditorGUILayout.ObjectField(Loc.T("Asset or part"), _usageTarget, typeof(Object), true);
            string shape = EditorGUILayout.TextField(Loc.T("Blend shape name"), _usageShape).Trim();
            if (target != _usageTarget || shape != _usageShape || root != _usageRoot)
            {
                _usageTarget = target;
                _usageShape = shape;
                _usageRoot = root;
                _usageRows = null;
                _usagePage = 0;
            }

            var targetTransform = PartOf(target);
            bool valid = target is Material || target is Mesh || target is Texture || target is AnimationClip ||
                targetTransform != null && targetTransform.IsChildOf(root) || target == null && shape.Length > 0;
            using (new EditorGUI.DisabledScope(!valid))
                if (GUILayout.Button(Loc.T("Find uses in this avatar"), GUILayout.ExpandWidth(false)))
                {
                    _usageRows = FindUsage(root, target, shape);
                    _usagePage = 0;
                }
            if (_usageRows == null) return;
            if (_usageRows.Count == 0)
            {
                EditorGUILayout.HelpBox(Loc.T("No matching renderer slots or animation bindings were found on this avatar."), MessageType.Info);
                return;
            }

            EditorGUILayout.LabelField(Loc.F("{0} uses in renderer slots and assigned animation clips", _usageRows.Count));
            const int perPage = 20;
            foreach (var row in _usageRows.Skip(_usagePage * perPage).Take(perPage))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(new GUIContent(row.source.name, row.where), EditorStyles.miniButton, GUILayout.Width(138f)))
                        EditorGUIUtility.PingObject(row.source);
                    EditorGUILayout.SelectableLabel(row.where + " · " + row.detail, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_usagePage == 0))
                    if (GUILayout.Button(Loc.T("Previous"), EditorStyles.miniButton)) _usagePage--;
                using (new EditorGUI.DisabledScope((_usagePage + 1) * perPage >= _usageRows.Count))
                    if (GUILayout.Button(Loc.T("Next"), EditorStyles.miniButton)) _usagePage++;
            }
        }

        internal static List<Usage> FindUsage(Transform root, Object target, string shape)
        {
            var rows = new List<Usage>();
            if (root == null) return rows;
            var targetPart = PartOf(target);
            var targetMesh = target as Mesh;
            bool matchMesh = target is Mesh;
            string shapeProperty = string.IsNullOrEmpty(shape) ? null : "blendShape." + shape;
            bool matchAnyShape = target == null && shapeProperty != null;
            bool scanMaterials = target is Material || target is Texture;
            var meshParts = new HashSet<Transform>();
            var materialParts = new HashSet<Transform>();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var part = renderer.transform;
                if (matchAnyShape || matchMesh || targetPart != null && part.IsChildOf(targetPart))
                {
                    var mesh = renderer is SkinnedMeshRenderer skin ? skin.sharedMesh :
                        renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
                    if ((!matchMesh || mesh == targetMesh) && (shapeProperty == null || mesh != null && mesh.GetBlendShapeIndex(shape) >= 0))
                    {
                        meshParts.Add(part);
                        rows.Add(new Usage { source = renderer, where = RelativePath(part, root), detail = shapeProperty == null
                            ? Loc.T("Part uses this mesh") : Loc.F("Blend shape {0}", shape) });
                    }
                }
                if (!scanMaterials) continue;
                var materials = renderer.sharedMaterials;
                string path = null;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (material == null) continue;
                    if (target is Material && target == material)
                    {
                        materialParts.Add(part);
                        rows.Add(new Usage { source = renderer, where = path ??= RelativePath(part, root), detail = Loc.F("Material slot {0}", i + 1) });
                    }
                    if (!(target is Texture) || material.shader == null) continue;
                    foreach (string property in material.GetTexturePropertyNames())
                        if (material.GetTexture(property) == target)
                            rows.Add(new Usage { source = renderer, where = path ??= RelativePath(part, root), detail = Loc.F("Slot {0} · {1}", i + 1, property) });
                }
            }

            var controllers = root.GetComponentsInChildren<Animator>(true)
                .Select(animator => (scope: animator.transform, controller: animator.runtimeAnimatorController))
                .Concat(Vrc.ReadPlayables(Vrc.DescriptorOn(root)).Select(layer => (scope: root, controller: layer.controller)))
                .Where(entry => entry.controller != null);
            var clips = controllers.SelectMany(entry => entry.controller.animationClips
                .Where(clip => clip != null).Select(clip => (entry.scope, clip))).Distinct();

            bool matchPart = targetPart != null || meshParts.Count != 0;
            bool matchCurves = matchAnyShape || matchPart || materialParts.Count != 0;
            foreach (var (scope, clip) in clips)
            {
                if (target == clip)
                    rows.Add(new Usage { source = clip, where = RelativePath(scope, root), detail = Loc.T("Assigned animation clip") });
                if (matchCurves)
                    AddMatches(scope, clip, AnimationUtility.GetCurveBindings(clip), false);
                if (matchCurves || target != null)
                    AddMatches(scope, clip, AnimationUtility.GetObjectReferenceCurveBindings(clip), true);
            }
            return rows;

            void AddMatches(Transform scope, AnimationClip clip, EditorCurveBinding[] bindings, bool objectReferences)
            {
                foreach (var binding in bindings)
                {
                    bool shapeMatches = shapeProperty != null && binding.type == typeof(SkinnedMeshRenderer) && binding.propertyName == shapeProperty;
                    bool checkPart = matchPart && (shapeProperty == null || shapeMatches);
                    bool checkMaterial = materialParts.Count != 0 &&
                        binding.propertyName.StartsWith("material.", StringComparison.Ordinal);
                    bool matches = matchAnyShape && shapeMatches;
                    if (!matches && (checkPart || checkMaterial))
                    {
                        var part = string.IsNullOrEmpty(binding.path) ? scope : scope.Find(binding.path);
                        matches = part != null && (checkPart && (targetPart != null && part.IsChildOf(targetPart) || meshParts.Contains(part)) ||
                            checkMaterial && materialParts.Contains(part));
                    }
                    if (matches || objectReferences && target != null && ReferencesTarget(clip, binding))
                        rows.Add(new Usage { source = clip, where = scope.name + "/" + binding.path, detail = binding.propertyName });
                }
            }

            bool ReferencesTarget(AnimationClip clip, EditorCurveBinding binding)
            {
                foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                    if (key.value == target) return true;
                return false;
            }
        }

        static string RelativePath(Transform part, Transform root) =>
            part == root ? root.name : AnimationUtility.CalculateTransformPath(part, root);

        static Transform PartOf(Object obj) => obj is GameObject go ? go.transform : (obj as Component)?.transform;
    }
}

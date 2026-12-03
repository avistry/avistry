using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Avistry.Textures
{
    internal sealed class WorkbenchColourRoles : ScriptableObject
    {
        [Serializable]
        internal sealed class Role
        {
            public string id;
            public string label;
            public Color colour;
        }

        [Serializable]
        internal sealed class Slot
        {
            public string avatar;
            public string renderer;
            public int index;
            public string property;
            public string role;
            public bool useOverride;
            public Color colourOverride;
        }

        internal sealed class Change
        {
            internal Renderer renderer;
            internal int index;
            internal string property;
            internal Material material;
            internal Color before, after;
        }

        [SerializeField] internal List<Role> roles = new List<Role>();
        [SerializeField] internal List<Slot> slots = new List<Slot>();

        internal static string SceneId(UnityEngine.Object target)
        {
            var id = GlobalObjectId.GetGlobalObjectIdSlow(target);
            return id.targetObjectId != 0 && !string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(id.assetGUID))
                ? id.ToString() : null;
        }

        internal static string[] ColourProperties(Material material)
        {
            if (material == null || material.shader == null
                || MaterialWriter.IsSectionLocked(material) || MaterialWriter.IsPoiyomiLocked(material))
                return Array.Empty<string>();
            var shader = material.shader;
            return Enumerable.Range(0, shader.GetPropertyCount())
                .Where(i => shader.GetPropertyType(i) == ShaderPropertyType.Color &&
                    (shader.GetPropertyFlags(i) & ShaderPropertyFlags.HideInInspector) == 0)
                .Select(shader.GetPropertyName).ToArray();
        }

        internal List<Change> Plan(Transform root, out int stale)
        {
            stale = 0;
            var changes = new List<Change>();
            if (root == null) return changes;
            string owner = SceneId(root.gameObject);
            if (owner == null) return changes;

            foreach (var slot in slots.Where(slot => slot != null && slot.avatar == owner))
            {
                var renderer = !string.IsNullOrEmpty(slot.renderer) && GlobalObjectId.TryParse(slot.renderer, out var key)
                    ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key) as Renderer : null;
                var role = roles.Find(candidate => candidate.id == slot.role);
                if (renderer == null || !renderer.transform.IsChildOf(root) || role == null)
                {
                    stale++;
                    continue;
                }

                var materials = renderer.sharedMaterials;
                var material = slot.index >= 0 && slot.index < materials.Length ? materials[slot.index] : null;
                if (!ColourProperties(material).Contains(slot.property))
                {
                    stale++;
                    continue;
                }

                var before = material.GetColor(slot.property);
                var after = slot.useOverride ? slot.colourOverride : role.colour;
                if (before == after) continue;
                changes.Add(new Change
                {
                    renderer = renderer, index = slot.index, property = slot.property,
                    material = material, before = before, after = after
                });
            }

            return changes;
        }

        internal bool Apply(Transform root, IReadOnlyList<Change> reviewed)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || reviewed.Count == 0) return false;
            var current = Plan(root, out _);
            if (current.Count != reviewed.Count || current.Where((change, i) => !Same(change, reviewed[i])).Any()) return false;
            var made = new List<(string path, Material material)>();
            var assignments = new Dictionary<Renderer, Material[]>();
            string undo = Loc.T("Apply outfit colours");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undo);
            try
            {
                foreach (var slot in current.GroupBy(change => (change.renderer, change.index)))
                {
                    var first = slot.First();
                    string path = Exporter.FreeMaterialPath(first.material);
                    var copy = new Material(first.material);
                    made.Add((path, copy));
                    foreach (var change in slot) copy.SetColor(change.property, change.after);
                    AssetDatabase.CreateAsset(copy, path);
                    if (AssetDatabase.GetAssetPath(copy) != path)
                        throw new InvalidOperationException(Loc.T("Unity could not save a material copy."));
                    if (!assignments.TryGetValue(first.renderer, out var materials))
                    {
                        materials = first.renderer.sharedMaterials;
                        assignments.Add(first.renderer, materials);
                    }
                    materials[first.index] = copy;
                }

                foreach (var pair in assignments)
                {
                    Undo.RecordObject(pair.Key, undo);
                    pair.Key.sharedMaterials = pair.Value;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(pair.Key);
                }

                foreach (var entry in made) AssetDatabase.SaveAssetIfDirty(entry.material);
                Undo.CollapseUndoOperations(group);
                SceneView.RepaintAll();
                return true;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                foreach (var item in made)
                {
                    if (AssetDatabase.GetAssetPath(item.material) == item.path) AssetDatabase.DeleteAsset(item.path);
                    else if (item.material != null && !EditorUtility.IsPersistent(item.material)) DestroyImmediate(item.material);
                }
                throw;
            }
        }

        static bool Same(Change a, Change b) => a.renderer == b.renderer && a.index == b.index && a.property == b.property
            && a.material == b.material && a.before == b.before && a.after == b.after;
    }
}

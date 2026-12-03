using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchCheckpoints
    {
        static readonly string[] s_physicsFields =
        {
            "pull", "spring", "stiffness", "gravity", "gravityFalloff", "immobile", "limitType", "maxAngleX",
            "maxAngleZ", "radius", "stretchMotion", "maxStretch", "maxSquish",
        };

        internal sealed class Change
        {
            internal string Label, Before, Current, Key, Stamp;
            internal Object Target;
            internal Action<string> Restore;
            internal bool CanRestore => Restore != null;
        }

        internal static IReadOnlyList<Change> Compare(Transform root, GameObject prefab)
        {
            RequireRecord(root, prefab);
            var changes = new List<Change>();
            var current = Hierarchy(root);
            var saved = Hierarchy(prefab.transform);
            foreach (var item in saved)
            {
                if (!current.TryGetValue(item.Key, out var live))
                {
                    changes.Add(new Change { Label = Loc.F("Missing part: {0}", PartName(item.Value, prefab.transform)) });
                    continue;
                }
                CompareParts(item.Key, PartName(live, root), live, item.Value, changes);
            }
            foreach (var item in current)
                if (!saved.ContainsKey(item.Key)) changes.Add(new Change { Label = Loc.F("New part: {0}", PartName(item.Value, root)) });
            return changes;
        }

        /// <summary>Revalidates the reviewed row before applying a single Undoable setting.</summary>
        internal static void Apply(Transform root, GameObject prefab, Change reviewed)
        {
            RequireEditMode();
            if (reviewed == null || !reviewed.CanRestore) throw new InvalidOperationException(Loc.T("Restore this change from a new scene copy."));
            var current = Compare(root, prefab).FirstOrDefault(change => change.Key == reviewed.Key
                && change.Target == reviewed.Target && change.Stamp == reviewed.Stamp && change.CanRestore);
            if (current == null) throw new InvalidOperationException(Loc.T("That setting changed after review. Check changes again."));
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            string undoName = Loc.T("Restore checkpoint setting");
            Undo.SetCurrentGroupName(undoName);
            try
            {
                current.Restore(undoName);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                Version++;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        static Dictionary<string, Transform> Hierarchy(Transform root)
        {
            var result = new Dictionary<string, Transform>();
            Add(root, "");
            return result;

            void Add(Transform item, string path)
            {
                result.Add(path, item);
                var counts = new Dictionary<string, int>();
                foreach (Transform child in item)
                {
                    counts.TryGetValue(child.name, out int index);
                    counts[child.name] = index + 1;
                    Add(child, path + "/" + Uri.EscapeDataString(child.name) + ":" + index);
                }
            }
        }

        static string PartName(Transform item, Transform root) => item == root ? root.name : AnimationUtility.CalculateTransformPath(item, root);

        static void CompareParts(string path, string name, Transform live, Transform saved, List<Change> changes)
        {
            Group(path, name, live.gameObject, saved.gameObject).Value("active", Loc.T("Visibility"), live.gameObject.activeSelf, saved.gameObject.activeSelf,
                live.gameObject.SetActive, Visible);
            var transform = Group(path, name, live, saved);
            transform.Value("position", Loc.T("Local position"), live.localPosition, saved.localPosition, value => live.localPosition = value, value => value.ToString("G7"));
            transform.Value("rotation", Loc.T("Local rotation"), live.localRotation, saved.localRotation, value => live.localRotation = value, value => value.eulerAngles.ToString("G7"));
            transform.Value("scale", Loc.T("Local scale"), live.localScale, saved.localScale, value => live.localScale = value, value => value.ToString("G7"));

            var current = ComponentKeys(live);
            var before = ComponentKeys(saved);
            foreach (var item in before)
            {
                if (!current.TryGetValue(item.Key, out var target))
                {
                    changes.Add(new Change { Label = Loc.F("{0} · Missing component: {1}", name, item.Value.GetType().Name) });
                    continue;
                }
                var old = item.Value;
                var writer = Group(path + "/" + item.Key, name, target, old);
                if (target is Renderer renderer) CompareRenderer(writer, renderer, (Renderer)old);
                if (target is Animator) writer.Property("m_Controller", Loc.T("Animator controller"));
                if (target.GetType().Name == "VRCPhysBone")
                    foreach (string field in s_physicsFields) writer.Property(field);
                if (target.GetType().Name == "VRCAvatarDescriptor") CompareDescriptor(writer);
            }
            foreach (var item in current)
                if (!before.ContainsKey(item.Key)) changes.Add(new Change { Label = Loc.F("{0} · New component: {1}", name, item.Value.GetType().Name) });

            ReviewGroup Group(string key, string display, Object target, Object old) => new ReviewGroup(changes, key, display, target, old);
        }

        static Dictionary<string, Component> ComponentKeys(Transform node)
        {
            var keys = new Dictionary<string, Component>();
            var counts = new Dictionary<Type, int>();
            foreach (var component in node.GetComponents<Component>())
            {
                if (component == null || component is Transform) continue;
                var type = component.GetType();
                counts.TryGetValue(type, out int index);
                counts[type] = index + 1;
                keys.Add(type.FullName + ":" + index, component);
            }
            return keys;
        }

        static void CompareRenderer(ReviewGroup review, Renderer target, Renderer saved)
        {
            review.Value("enabled", Loc.T("Renderer visibility"), target.enabled, saved.enabled, value => target.enabled = value, Visible);
            review.Property("m_Materials", Loc.T("Material slots"), arraySizeOnly: true);
            var current = target.sharedMaterials;
            var before = saved.sharedMaterials;
            for (int i = 0; i < Mathf.Min(current.Length, before.Length); i++)
                review.Property($"m_Materials.Array.data[{i}]", Loc.F("Material slot {0}", i + 1));

            if (target is not SkinnedMeshRenderer skinned || saved is not SkinnedMeshRenderer old) return;
            review.Property("m_Mesh", Loc.T("Mesh"), reportOnly: true);
            if (skinned.sharedMesh == null || skinned.sharedMesh != old.sharedMesh) return;
            var mesh = skinned.sharedMesh;
            for (int i = 0; i < mesh.blendShapeCount; i++)
            {
                int index = i;
                review.Value("shape/" + mesh.GetInstanceID() + "/" + index, Loc.F("Shape {0}", mesh.GetBlendShapeName(index)),
                    skinned.GetBlendShapeWeight(index), old.GetBlendShapeWeight(index), weight => skinned.SetBlendShapeWeight(index, weight), Number);
            }
        }

        static void CompareDescriptor(ReviewGroup review)
        {
            review.Property("expressionsMenu", Loc.T("Expressions menu"));
            review.Property("expressionParameters", Loc.T("Expression parameters"));
            review.Property("customExpressions");
            review.Property("customizeAnimationLayers");
            review.Property("ViewPosition", Loc.T("View position"));
            review.Property("enableEyeLook", Loc.T("Eye Look"));
            foreach (var direction in new[]
            {
                ("eyesLookingStraight", Loc.T("Straight")), ("eyesLookingUp", Loc.T("Up")), ("eyesLookingDown", Loc.T("Down")),
                ("eyesLookingLeft", Loc.T("Left")), ("eyesLookingRight", Loc.T("Right")),
            })
            {
                review.Property("customEyeLookSettings." + direction.Item1 + ".left", Loc.F("Left eye · {0}", direction.Item2));
                review.Property("customEyeLookSettings." + direction.Item1 + ".right", Loc.F("Right eye · {0}", direction.Item2));
            }
            foreach (string layers in new[] { "baseAnimationLayers", "specialAnimationLayers" })
            {
                review.Property(layers, arraySizeOnly: true);
                for (int i = 0; i < review.CommonArraySize(layers); i++)
                {
                    string element = $"{layers}.Array.data[{i}]";
                    if (!review.SameProperty(element + ".type"))
                    {
                        review.Property(element + ".type", Loc.F("Animation layer {0} type", i + 1), reportOnly: true);
                        continue;
                    }
                    review.Property(element + ".animatorController", Loc.F("Animation layer {0} controller", i + 1));
                    review.Property(element + ".isDefault", Loc.F("Animation layer {0} uses default", i + 1));
                }
            }
        }

        static string Visible(bool visible) => visible ? Loc.T("Visible") : Loc.T("Hidden");
        static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        sealed class ReviewGroup
        {
            readonly List<Change> _changes;
            readonly string _key, _part;
            readonly Object _live, _saved;

            internal ReviewGroup(List<Change> changes, string key, string part, Object live, Object saved)
            {
                _changes = changes;
                _key = key;
                _part = part;
                _live = live;
                _saved = saved;
            }

            internal void Value<T>(string field, string label, T current, T before, Action<T> set, Func<T, string> format)
            {
                if (EqualityComparer<T>.Default.Equals(current, before)) return;
                string oldText = format(before);
                string newText = format(current);
                Add(field, label, oldText, newText, oldText + "\n" + newText, undo =>
                {
                    Undo.RecordObject(_live, undo);
                    set(before);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_live);
                });
            }

            internal int CommonArraySize(string field)
            {
                using var live = new SerializedObject(_live);
                using var saved = new SerializedObject(_saved);
                using var current = live.FindProperty(field);
                using var before = saved.FindProperty(field);
                return current == null || before == null || !current.isArray || !before.isArray ? 0 : Mathf.Min(current.arraySize, before.arraySize);
            }

            internal bool SameProperty(string field)
            {
                using var live = new SerializedObject(_live);
                using var saved = new SerializedObject(_saved);
                using var current = live.FindProperty(field);
                using var before = saved.FindProperty(field);
                return current != null && before != null && SerializedProperty.DataEquals(current, before);
            }

            internal void Property(string field, string label = null, bool arraySizeOnly = false, bool reportOnly = false)
            {
                using var live = new SerializedObject(_live);
                using var old = new SerializedObject(_saved);
                using var current = live.FindProperty(field);
                using var before = old.FindProperty(field);
                if (current == null || before == null || current.propertyType != before.propertyType) return;
                if (arraySizeOnly)
                {
                    if (current.isArray && before.isArray && current.arraySize != before.arraySize)
                        Add(field, label ?? current.displayName, before.arraySize.ToString(), current.arraySize.ToString(), "", null);
                    return;
                }

                bool isAsset = current.propertyType == SerializedPropertyType.ObjectReference;
                Object asset = isAsset ? before.objectReferenceValue : null;
                Object liveAsset = isAsset ? current.objectReferenceValue : null;
                if (isAsset ? CheckpointAssetCopies.Equivalent(liveAsset, asset) : SerializedProperty.DataEquals(current, before)) return;
                string oldText = PropertyLabel(before);
                string newText = PropertyLabel(current);
                string stamp = isAsset ? CheckpointAssetCopies.Stamp(liveAsset) + "\n" + CheckpointAssetCopies.Stamp(asset) : oldText + "\n" + newText;
                Add(field, label ?? current.displayName, oldText, newText, stamp,
                    reportOnly || !current.editable ? null : undo => RestoreProperty(field, asset, isAsset, undo));
            }

            void Add(string field, string label, string before, string current, string stamp, Action<string> restore) => _changes.Add(new Change
            {
                Label = Loc.F("{0} · {1}", _part, label), Before = before, Current = current,
                Key = _key + "/" + field, Target = _live, Stamp = stamp, Restore = restore,
            });

            void RestoreProperty(string field, Object asset, bool isAsset, string undo)
            {
                string directory = null;
                try
                {
                    if (CheckpointAssetCopies.IsEditableAsset(asset))
                    {
                        EnsureFolder(RestoredFolder);
                        directory = NewFolder(RestoredFolder, "Setting " + SafeName(asset.name));
                        asset = new CheckpointAssetCopies(directory).Copy(asset);
                    }
                    using var data = new SerializedObject(_live);
                    using var old = new SerializedObject(_saved);
                    using var source = old.FindProperty(field);
                    using var target = data.FindProperty(field);
                    Undo.RecordObject(_live, undo);
                    if (isAsset) target.objectReferenceValue = asset;
                    else data.CopyFromSerializedProperty(source);
                    data.ApplyModifiedProperties();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(_live);
                }
                catch
                {
                    if (directory != null) AssetDatabase.DeleteAsset(directory);
                    throw;
                }
            }

            static string PropertyLabel(SerializedProperty property)
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Boolean: return property.boolValue ? Loc.T("On") : Loc.T("Off");
                    case SerializedPropertyType.Integer: return property.longValue.ToString(CultureInfo.InvariantCulture);
                    case SerializedPropertyType.Enum:
                        int index = property.enumValueIndex;
                        return index >= 0 && index < property.enumDisplayNames.Length ? property.enumDisplayNames[index] : property.intValue.ToString();
                    case SerializedPropertyType.Float: return Number(property.floatValue);
                    case SerializedPropertyType.Vector3: return property.vector3Value.ToString("G7");
                    case SerializedPropertyType.Quaternion: return property.quaternionValue.eulerAngles.ToString("G7");
                    case SerializedPropertyType.ObjectReference:
                        Object asset = property.objectReferenceValue;
                        if (asset == null) return Loc.T("None");
                        if (asset is Material material)
                        {
                            string colour = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                            if (material.HasProperty(colour)) return Loc.F("{0} · #{1}", asset.name, ColorUtility.ToHtmlStringRGBA(material.GetColor(colour)));
                        }
                        return asset.name;
                    default: return property.displayName;
                }
            }
        }
    }
}

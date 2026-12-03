using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>Copies supported editable assets and remaps references inside the copy graph.</summary>
    internal sealed class CheckpointAssetCopies
    {
        readonly string _directory;
        readonly Dictionary<Object, Object> _copies = new Dictionary<Object, Object>();
        readonly HashSet<string> _copiedPaths = new HashSet<string>();

        internal CheckpointAssetCopies(string directory) => _directory = directory;

        internal static bool IsEditableAsset(Object asset) => asset != null && (asset is Material
            || asset is RuntimeAnimatorController || asset is AnimationClip || asset is AvatarMask
            || asset.GetType().Name == "VRCExpressionsMenu" || asset.GetType().Name == "VRCExpressionParameters");

        internal static bool Equivalent(Object current, Object saved) => Equivalent(current, saved, false, new HashSet<(Object, Object)>());

        static bool Equivalent(Object current, Object saved, bool isSubAsset, HashSet<(Object, Object)> visited)
        {
            if (current == saved) return true;
            if (current == null || saved == null || current.GetType() != saved.GetType() || (!isSubAsset && !IsEditableAsset(saved))) return false;
            if (!visited.Add((current, saved))) return true;
            string currentPath = AssetDatabase.GetAssetPath(current);
            string savedPath = AssetDatabase.GetAssetPath(saved);
            using var live = new SerializedObject(current);
            using var baseline = new SerializedObject(saved);
            using var left = live.GetIterator();
            using var right = baseline.GetIterator();
            bool leftValid = left.Next(true);
            bool rightValid = right.Next(true);
            for (; leftValid; leftValid = Next(left), rightValid = Next(right))
            {
                if (!rightValid || left.propertyPath != right.propertyPath || left.propertyType != right.propertyType) return false;
                if (left.isArray && right.isArray && left.arraySize != right.arraySize) return false;
                if (left.propertyType == SerializedPropertyType.Generic) continue;
                if (left.propertyType != SerializedPropertyType.ObjectReference)
                {
                    if (!SerializedProperty.DataEquals(left, right)) return false;
                    continue;
                }

                Object a = left.objectReferenceValue;
                Object b = right.objectReferenceValue;
                bool owned = a != null && b != null && !string.IsNullOrEmpty(currentPath) && !string.IsNullOrEmpty(savedPath)
                    && AssetDatabase.GetAssetPath(a) == currentPath && AssetDatabase.GetAssetPath(b) == savedPath;
                if (!Equivalent(a, b, owned, visited)) return false;
            }
            return !rightValid;
        }

        internal static string Stamp(Object asset)
        {
            if (asset == null) return "";
            if (!IsEditableAsset(asset)) return asset.GetInstanceID().ToString();
            var data = new StringBuilder();
            var queue = new Queue<Object>();
            var seen = new HashSet<Object>();
            queue.Enqueue(asset);
            while (queue.TryDequeue(out var target))
            {
                if (!seen.Add(target)) continue;
                data.Append(target.GetInstanceID()).Append(EditorJsonUtility.ToJson(target));
                string path = AssetDatabase.GetAssetPath(target);
                foreach (var reference in References(target))
                    if (IsEditableAsset(reference) || (!string.IsNullOrEmpty(path) && AssetDatabase.GetAssetPath(reference) == path)) queue.Enqueue(reference);
            }
            return Hash128.Compute(data.ToString()).ToString();
        }

        internal Object Copy(Object asset)
        {
            if (!IsEditableAsset(asset)) return asset;
            Collect(new[] { asset });
            RemapCopies();
            return _copies[asset];
        }

        internal void CopyAndRemap(IEnumerable<Component> components)
        {
            var targets = components.Where(component => component != null).ToArray();
            Collect(targets.SelectMany(References));
            RemapCopies();
            foreach (var target in targets) Remap(target);
        }

        void Collect(IEnumerable<Object> first)
        {
            var queue = new Queue<Object>(first.Where(IsEditableAsset));
            while (queue.TryDequeue(out var source))
            {
                if (_copies.ContainsKey(source)) continue;
                string path = AssetDatabase.GetAssetPath(source);
                var main = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadMainAssetAtPath(path);
                var added = !string.IsNullOrEmpty(path) && IsEditableAsset(main) && _copiedPaths.Add(path)
                    ? CopyFile(path, main)
                    : Array.Empty<Object>();
                if (!_copies.ContainsKey(source))
                {
                    _copies.Add(source, CopySingle(source));
                    added = added.Append(source).ToArray();
                }
                foreach (var reference in added.SelectMany(References))
                    if (IsEditableAsset(reference) && !_copies.ContainsKey(reference)) queue.Enqueue(reference);
            }
        }

        Object[] CopyFile(string path, Object main)
        {
            string output = AssetDatabase.GenerateUniqueAssetPath(_directory + "/" + Path.GetFileName(path));
            if (!AssetDatabase.CopyAsset(path, output)) throw CopyError(main);
            var destination = AssetDatabase.LoadAllAssetsAtPath(output);
            var ids = new Dictionary<long, Object>();
            foreach (var item in destination)
                if (item != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out _, out long id)) ids[id] = item;
            var originals = AssetDatabase.LoadAllAssetsAtPath(path).Where(item => item != null).ToArray();
            foreach (var item in originals)
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(item, out _, out long id)
                    || !ids.TryGetValue(id, out var copy) || item.GetType() != copy.GetType()) throw CopyError(item);
                EditorUtility.CopySerialized(item, copy);
                _copies.Add(item, copy);
            }
            return originals;
        }

        Object CopySingle(Object source)
        {
            if (source is AnimatorController) throw CopyError(source);
            string extension = source switch
            {
                Material => ".mat",
                AnimationClip => ".anim",
                AnimatorOverrideController => ".overrideController",
                AvatarMask => ".mask",
                _ => ".asset",
            };
            var copy = Object.Instantiate(source);
            copy.hideFlags = HideFlags.None;
            copy.name = source.name;
            string file = "Copy " + WorkbenchCheckpoints.SafeName(source.name);
            string output = AssetDatabase.GenerateUniqueAssetPath(_directory + "/" + file + extension);
            AssetDatabase.CreateAsset(copy, output);
            return copy;
        }

        void RemapCopies()
        {
            foreach (var copy in _copies.Values)
            {
                Remap(copy);
                EditorUtility.SetDirty(copy);
                AssetDatabase.SaveAssetIfDirty(copy);
            }
        }

        void Remap(Object target)
        {
            using var data = new SerializedObject(target);
            using var property = data.GetIterator();
            bool changed = false;
            for (bool valid = property.Next(true); valid; valid = Next(property))
            {
                if (!TryReference(property, out var source) || !_copies.TryGetValue(source, out var copy) || source == copy) continue;
                if (!property.editable) throw CopyError(source);
                property.objectReferenceValue = copy;
                changed = true;
            }
            if (changed) data.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static IEnumerable<Object> References(Object target)
        {
            using var data = new SerializedObject(target);
            using var property = data.GetIterator();
            for (bool valid = property.Next(true); valid; valid = Next(property))
                if (TryReference(property, out var reference)) yield return reference;
        }

        internal static bool Next(SerializedProperty property) => property.Next(property.propertyType == SerializedPropertyType.Generic);

        static bool TryReference(SerializedProperty property, out Object reference)
        {
            reference = property.propertyType == SerializedPropertyType.ObjectReference ? property.objectReferenceValue : null;
            return reference != null;
        }

        static Exception CopyError(Object asset) => new IOException(Loc.F("Unity could not make an independent copy of {0}.", asset.name));
    }
}

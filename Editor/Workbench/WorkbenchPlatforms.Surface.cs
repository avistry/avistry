using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPlatforms
    {
        sealed class SurfaceState
        {
            readonly Transform _root;
            readonly Dictionary<GameObject, bool> _active = new Dictionary<GameObject, bool>();
            readonly Dictionary<Renderer, bool> _visible = new Dictionary<Renderer, bool>();
            readonly Dictionary<Behaviour, bool> _behaviours = new Dictionary<Behaviour, bool>();
            readonly Dictionary<Renderer, Material[]> _materials = new Dictionary<Renderer, Material[]>();
            readonly Dictionary<(SkinnedMeshRenderer part, int shape), float> _weights =
                new Dictionary<(SkinnedMeshRenderer, int), float>();

            internal SurfaceState(Transform root, IEnumerable<TogglePreview.ClipAt> samples)
            {
                _root = root;
                foreach (var sample in samples) Read(sample);
            }

            internal bool Shows(Renderer part) =>
                !part.forceRenderingOff && (_visible.TryGetValue(part, out bool shown) ? shown : part.enabled) && IsActive(part.transform);

            internal bool Enables(Component component) => IsActive(component.transform) &&
                (!(component is Behaviour behaviour) || (_behaviours.TryGetValue(behaviour, out bool on) ? on : behaviour.enabled));

            internal Material[] Materials(Renderer part) => _materials.TryGetValue(part, out var mats) ? mats : part.sharedMaterials;

            bool IsActive(Transform part)
            {
                for (Transform current = part; current != null; current = current.parent)
                {
                    if (current.CompareTag("EditorOnly")) return false;
                    var obj = current.gameObject;
                    if (!(_active.TryGetValue(obj, out bool active) ? active : obj.activeSelf)) return false;
                    if (current == _root) return true;
                }
                return false;
            }

            void Read(TogglePreview.ClipAt sample)
            {
                foreach (var binding in AnimationUtility.GetCurveBindings(sample.clip))
                {
                    string property = binding.propertyName;
                    bool shape = property.StartsWith("blendShape.", StringComparison.Ordinal);
                    if (property != "m_IsActive" && property != "m_Enabled" && !shape) continue;
                    var curve = AnimationUtility.GetEditorCurve(sample.clip, binding);
                    if (curve == null || curve.length == 0) continue;
                    var target = AnimationUtility.GetAnimatedObject(_root.gameObject, binding);
                    float value = curve.Evaluate(sample.time);
                    if (property == "m_IsActive" && target is GameObject go) _active[go] = value >= 0.5f;
                    else if (property == "m_Enabled" && target is Renderer renderer) _visible[renderer] = value >= 0.5f;
                    else if (property == "m_Enabled" && target is Behaviour behaviour) _behaviours[behaviour] = value >= 0.5f;
                    else if (shape && target is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                    {
                        int index = skin.sharedMesh.GetBlendShapeIndex(property.Substring("blendShape.".Length));
                        if (index >= 0) _weights[(skin, index)] = value;
                    }
                }
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(sample.clip))
                {
                    const string prefix = "m_Materials.Array.data[";
                    string property = binding.propertyName;
                    if (!property.StartsWith(prefix, StringComparison.Ordinal) || !property.EndsWith("]", StringComparison.Ordinal)
                        || !int.TryParse(property.Substring(prefix.Length, property.Length - prefix.Length - 1),
                            NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                        || !(AnimationUtility.GetAnimatedObject(_root.gameObject, binding) is Renderer renderer)) continue;
                    var keys = AnimationUtility.GetObjectReferenceCurve(sample.clip, binding);
                    if (keys == null || keys.Length == 0) continue;
                    int at = 0;
                    while (at + 1 < keys.Length && keys[at + 1].time <= sample.time) at++;
                    var value = keys[at].value;
                    var materials = Materials(renderer);
                    if (index >= materials.Length || (value != null && !(value is Material))) continue;
                    materials[index] = value as Material;
                    _materials[renderer] = materials;
                }
            }

            internal T WithPreview<T>(Func<T> build)
            {
                if (!EditorSceneManager.IsPreviewScene(_root.gameObject.scene)
                    || _root.parent == null || _root.parent.gameObject.activeInHierarchy)
                    throw new InvalidOperationException(Loc.T("The processed avatar is outside its isolated preview."));

                var restore = new Stack<Action>();
                try
                {
                    foreach (var entry in _active)
                    {
                        bool original = entry.Key.activeSelf;
                        restore.Push(() => entry.Key.SetActive(original));
                        entry.Key.SetActive(entry.Value);
                    }
                    foreach (var entry in _visible)
                    {
                        bool original = entry.Key.enabled;
                        restore.Push(() => entry.Key.enabled = original);
                        entry.Key.enabled = entry.Value;
                    }
                    foreach (var entry in _materials)
                    {
                        var original = entry.Key.sharedMaterials;
                        restore.Push(() => entry.Key.sharedMaterials = original);
                        entry.Key.sharedMaterials = entry.Value;
                    }
                    foreach (var entry in _weights)
                    {
                        var (part, shape) = entry.Key;
                        float previous = part.GetBlendShapeWeight(shape);
                        restore.Push(() => part.SetBlendShapeWeight(shape, previous));
                        part.SetBlendShapeWeight(shape, entry.Value);
                    }
                    return build();
                }
                finally
                {
                    while (restore.Count > 0) restore.Pop()();
                }
            }
        }
    }
}

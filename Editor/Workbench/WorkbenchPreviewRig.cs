using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>A renderer-only avatar in a disposable, isolated preview scene.</summary>
    internal sealed class WorkbenchPreviewRig : IDisposable
    {
        internal enum Pose { Original, Crouch, Seated, Reach, HeadTurn }
        internal enum Lighting { Studio, Daylight, Club }

        [Serializable]
        internal struct ShapeWeight
        {
            public string renderer;
            public string shape;
            public float value;
        }

        readonly PreviewRenderUtility _preview = new PreviewRenderUtility();
        readonly List<Material> _materials = new List<Material>();
        readonly Dictionary<Material, Material> _materialCopies = new Dictionary<Material, Material>();
        readonly Dictionary<Transform, Transform> _copies = new Dictionary<Transform, Transform>();
        readonly Dictionary<string, GameObject> _parts = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        readonly Dictionary<GameObject, string> _partKeys = new Dictionary<GameObject, string>();
        readonly Dictionary<string, SkinnedMeshRenderer> _skinByKey = new Dictionary<string, SkinnedMeshRenderer>(StringComparer.Ordinal);
        Transform _figure;
        Animator _animator;
        TransformState[] _startingPose;
        SkinState[] _startingShapes;
        (Texture2D texture, uint version)[] _comparisonTextures;
        (Vector2 size, Vector3 centre, float radius, Vector2 orbit, Lighting lighting, float scale, int quality, ColorSpace colorSpace) _comparisonView;
        RenderTexture _comparisonFrame;
        bool _comparisonChecked;
        bool _disposed;

        readonly struct TransformState
        {
            readonly Transform _part;
            readonly Vector3 _position, _scale;
            readonly Quaternion _rotation;
            readonly bool _active;

            internal TransformState(Transform part)
            {
                _part = part;
                _position = part.localPosition;
                _rotation = part.localRotation;
                _scale = part.localScale;
                _active = part.gameObject.activeSelf;
            }

            internal void Restore()
            {
                _part.SetLocalPositionAndRotation(_position, _rotation);
                _part.localScale = _scale;
                _part.gameObject.SetActive(_active);
            }
        }

        readonly struct SkinState
        {
            internal readonly SkinnedMeshRenderer Renderer;
            readonly float[] _weights;

            internal SkinState(SkinnedMeshRenderer renderer)
            {
                Renderer = renderer;
                _weights = new float[renderer.sharedMesh.blendShapeCount];
                for (int i = 0; i < _weights.Length; i++) _weights[i] = renderer.GetBlendShapeWeight(i);
            }

            internal void Restore()
            {
                for (int i = 0; i < _weights.Length; i++) Renderer.SetBlendShapeWeight(i, _weights[i]);
            }

            internal IEnumerable<ShapeWeight> ShapeWeights(string key)
            {
                for (int i = 0; i < _weights.Length; i++)
                    yield return new ShapeWeight { renderer = key, shape = Renderer.sharedMesh.GetBlendShapeName(i), value = _weights[i] };
            }
        }

        internal Bounds Frame { get; private set; }
        internal bool IsHumanoid => _animator && _animator.isHuman;
        internal Camera Camera => _preview.camera;
        internal Renderer[] Parts { get; }
        readonly bool[] _startingRendererEnabled;
        readonly bool[] _startingRendererForcedOff;
        readonly string[] _rendererKeys;
        internal IReadOnlyList<string> VisibleParts => _parts.Where(pair => pair.Value.activeSelf).Select(pair => pair.Key).ToArray();
        internal IReadOnlyList<string> EnabledRenderers => Parts.Select((renderer, index) => (renderer, index))
            .Where(item => item.renderer.enabled && !item.renderer.forceRenderingOff).Select(item => _rendererKeys[item.index]).ToArray();

        internal WorkbenchPreviewRig(Transform source)
        {
            try
            {
                if (!source) throw new ArgumentNullException(nameof(source));
                var stage = EditorUtility.CreateGameObjectWithHideFlags("Avistry preview", HideFlags.HideAndDontSave);
                _preview.AddSingleGO(stage);
                _figure = CopyHierarchy(source, stage.transform, ".");
                _figure.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                _figure.localScale = source.lossyScale;

                foreach (var renderer in source.GetComponentsInChildren<Renderer>(true))
                    CopyRenderer(renderer);

                var animator = source.GetComponent<Animator>();
                if (animator && animator.avatar && animator.avatar.isHuman && animator.avatar.isValid)
                {
                    _animator = _figure.gameObject.AddComponent<Animator>();
                    _animator.avatar = animator.avatar;
                    _animator.fireEvents = false;
                    _animator.applyRootMotion = false;
                    _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }

                _startingPose = _copies.Values.Select(part => new TransformState(part)).ToArray();
                Parts = _figure.GetComponentsInChildren<Renderer>(true);
                _startingRendererEnabled = Parts.Select(renderer => renderer.enabled).ToArray();
                _startingRendererForcedOff = Parts.Select(renderer => renderer.forceRenderingOff).ToArray();
                _rendererKeys = Parts.Select(RendererKey).ToArray();
                _startingShapes = Parts.OfType<SkinnedMeshRenderer>().Select(renderer => new SkinState(renderer)).ToArray();
                foreach (var skin in _startingShapes)
                    _skinByKey[RendererKey(skin.Renderer)] = skin.Renderer;
                var visible = Parts.Where(part => part.enabled && !part.forceRenderingOff && part.gameObject.activeInHierarchy).ToArray();
                if (visible.Length == 0) visible = Parts;
                var frame = visible.Length > 0 ? visible[0].bounds : new Bounds(Vector3.up, Vector3.one * 2);
                for (int i = 1; i < visible.Length; i++) frame.Encapsulate(visible[i].bounds);
                Frame = frame;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Sample(Pose pose, AnimationClip clip, float time, string[] visibleParts)
            => SamplePose(pose, clip, time, visibleParts, null);

        internal void SamplePose(Pose pose, AnimationClip clip, float time, string[] visibleParts, ShapeWeight[] savedWeights)
        {
            InvalidateComparisonFrame();
            foreach (var part in _startingPose) part.Restore();
            for (int i = 0; i < Parts.Length; i++)
            {
                Parts[i].enabled = _startingRendererEnabled[i];
                Parts[i].forceRenderingOff = _startingRendererForcedOff[i];
            }
            foreach (var skin in _startingShapes) skin.Restore();
            if (savedWeights != null)
                foreach (var weight in savedWeights)
                {
                    if (string.IsNullOrEmpty(weight.renderer) || string.IsNullOrEmpty(weight.shape) ||
                        !_skinByKey.TryGetValue(weight.renderer, out var renderer) || !renderer.sharedMesh) continue;
                    int index = renderer.sharedMesh.GetBlendShapeIndex(weight.shape);
                    if (index >= 0) renderer.SetBlendShapeWeight(index, weight.value);
                }
            if (clip)
                ApplyClip(clip, time);
            else if (IsHumanoid)
                PoseHumanoid(pose, Mathf.Clamp01(time));

            if (visibleParts != null)
            {
                var visible = new HashSet<string>(visibleParts, StringComparer.Ordinal);
                foreach (var pair in _parts)
                    pair.Value.SetActive(visible.Contains(pair.Key));
            }
        }

        internal ShapeWeight[] BaseShapeWeights() => _startingShapes.SelectMany(skin => skin.ShapeWeights(RendererKey(skin.Renderer))).ToArray();

        string RendererKey(Renderer renderer) => _partKeys[renderer.gameObject] + "|" + renderer.GetType().Name;

        internal Transform Find(Transform source) => source && _copies.TryGetValue(source, out var copy) ? copy : null;

        internal SkinnedMeshRenderer Find(SkinnedMeshRenderer source) =>
            source ? Find(source.transform)?.GetComponent<SkinnedMeshRenderer>() : null;

        internal void ApplyClip(AnimationClip clip, float normalisedTime)
        {
            if (clip && IsSafeClip(clip))
            {
                InvalidateComparisonFrame();
                clip.SampleAnimation(_figure.gameObject, Mathf.Clamp01(normalisedTime) * clip.length);
            }
        }

        internal void RestoreRendererVisibility(string[] enabledRenderers)
        {
            if (enabledRenderers == null) return;
            InvalidateComparisonFrame();
            var enabled = new HashSet<string>(enabledRenderers, StringComparer.Ordinal);
            for (int i = 0; i < Parts.Length; i++)
            {
                Parts[i].enabled = enabled.Contains(_rendererKeys[i]);
                Parts[i].forceRenderingOff = false;
            }
        }

        internal Vector3 PortraitCentre =>
            IsHumanoid && _animator.GetBoneTransform(HumanBodyBones.Head) is Transform head && head
                ? head.position + _figure.up * Frame.size.y * 0.045f
                : Frame.center + Vector3.up * Frame.extents.y * 0.7f;

        internal string PartLabel(Renderer renderer)
        {
            string path = AnimationUtility.CalculateTransformPath(renderer.transform, _figure);
            return string.IsNullOrEmpty(path) ? _figure.name : path;
        }

        internal RenderTexture RenderComparisonFrame(Rect dimensions, Vector3 centre, float radius, Vector2 orbit, Lighting lighting)
        {
            if (GraphicsSettings.currentRenderPipeline != null)
                return Render(dimensions, centre, radius, orbit, lighting, false);

            if (!_comparisonChecked)
            {
                _comparisonTextures = TrackComparisonTextures();
                _comparisonChecked = true;
            }
            if (_comparisonTextures == null)
                return Render(dimensions, centre, radius, orbit, lighting, false);

            var view = (dimensions.size, centre, radius, orbit, lighting, EditorGUIUtility.pixelsPerPoint,
                QualitySettings.GetQualityLevel(), QualitySettings.activeColorSpace);
            bool changed = false;
            for (int i = 0; i < _comparisonTextures.Length; i++)
            {
                var (texture, version) = _comparisonTextures[i];
                if (!texture) return Render(dimensions, centre, radius, orbit, lighting, false);
                uint currentVersion = texture.updateCount;
                changed |= currentVersion != version;
                _comparisonTextures[i].version = currentVersion;
            }
            if (!changed && _comparisonFrame && _comparisonFrame.IsCreated() && _comparisonView.Equals(view))
                return _comparisonFrame;

            _comparisonFrame = Render(dimensions, centre, radius, orbit, lighting, false);
            _comparisonView = view;
            return _comparisonFrame;
        }

        (Texture2D texture, uint version)[] TrackComparisonTextures()
        {
            // Third-party shaders, property blocks and dynamic textures may change on each render.
            if (Parts.Any(part => part.HasPropertyBlock())) return null;
            var textures = new HashSet<Texture2D>();
            foreach (var material in _materials)
            {
                var shader = material.shader;
                if (!shader || shader.name != "Standard" || AssetDatabase.GetAssetPath(shader) != "Resources/unity_builtin_extra")
                    return null;
                foreach (int property in material.GetTexturePropertyNameIDs())
                {
                    var texture = material.GetTexture(property);
                    if (!texture) continue;
                    if (!(texture is Texture2D image) || image.streamingMipmaps) return null;
                    textures.Add(image);
                }
            }
            return textures.Select(texture => (texture, texture.updateCount)).ToArray();
        }

        internal void InvalidateComparisonFrame() => _comparisonFrame = null;

        internal RenderTexture Render(Rect dimensions, Vector3 centre, float radius, Vector2 orbit, Lighting lighting, bool transparent)
        {
            // Captures also use this render target and camera.
            InvalidateComparisonFrame();
            var camera = _preview.camera;
            ApplyLights(lighting);
            camera.allowHDR = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = transparent ? Color.clear : Background(lighting);
            _preview.BeginPreview(dimensions, null);
            Texture result = null;
            try
            {
                CameraFrame(camera, dimensions, centre, radius, orbit);
                camera.pixelRect = new Rect(0, 0, camera.targetTexture.width, camera.targetTexture.height);
                _preview.Render(GraphicsSettings.currentRenderPipeline != null, false);
            }
            finally { result = _preview.EndPreview(); }
            return (RenderTexture)result;
        }

        internal static void CameraFrame(Camera camera, Rect dimensions, Vector3 centre, float radius, Vector2 orbit)
        {
            radius = Mathf.Max(0.025f, radius);
            float aspect = dimensions.width / Mathf.Max(1f, dimensions.height);
            float distance = Mathf.Max(1f, radius * 3f);
            var offset = Quaternion.Euler(-orbit.y, orbit.x, 0) * Vector3.forward * distance;
            camera.transform.SetPositionAndRotation(centre + offset, Quaternion.LookRotation(-offset, Vector3.up));
            camera.orthographic = true;
            camera.aspect = aspect;
            camera.orthographicSize = radius / Mathf.Max(0.2f, Mathf.Min(1f, aspect));
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = distance + radius * 8f + 50f;
        }

        internal static bool IsSafeClip(AnimationClip clip)
        {
            if (!clip) return true;
            if (AnimationUtility.GetObjectReferenceCurveBindings(clip).Length != 0) return false;
            return AnimationUtility.GetCurveBindings(clip).All(binding =>
                binding.type == typeof(Transform) || binding.type == typeof(Animator) ||
                binding.type == typeof(GameObject) && binding.propertyName == "m_IsActive" ||
                typeof(Renderer).IsAssignableFrom(binding.type) && binding.propertyName == "m_Enabled" ||
                binding.type == typeof(SkinnedMeshRenderer) &&
                binding.propertyName.StartsWith("blendShape.", StringComparison.Ordinal));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _preview.Cleanup();
            foreach (var material in _materials)
                if (material) Object.DestroyImmediate(material);
            _materials.Clear();
            _materialCopies.Clear();
        }

        Transform CopyHierarchy(Transform source, Transform parent, string key)
        {
            var copy = EditorUtility.CreateGameObjectWithHideFlags(source.name, HideFlags.HideAndDontSave);
            copy.SetActive(false);
            copy.transform.SetParent(parent, false);
            copy.transform.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
            copy.transform.localScale = source.localScale;
            _copies.Add(source, copy.transform);
            _parts.Add(key, copy);
            _partKeys.Add(copy, key);
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < source.childCount; i++)
            {
                var child = source.GetChild(i);
                occurrences.TryGetValue(child.name, out int occurrence);
                occurrences[child.name] = occurrence + 1;
                CopyHierarchy(child, copy.transform, key + "/" + child.name.Length + ":" + child.name + ":" + occurrence);
            }
            copy.SetActive(source.gameObject.activeSelf);
            return copy.transform;
        }

        void CopyRenderer(Renderer source)
        {
            var owner = _copies[source.transform].gameObject;
            Renderer copy;
            if (source is SkinnedMeshRenderer skin && skin.sharedMesh)
            {
                var sourceBones = skin.bones;
                if (sourceBones.Any(bone => bone && !_copies.ContainsKey(bone))) return;
                var target = owner.AddComponent<SkinnedMeshRenderer>();
                target.sharedMesh = skin.sharedMesh;
                target.rootBone = skin.rootBone && _copies.TryGetValue(skin.rootBone, out var rootBone) ? rootBone : null;
                target.bones = sourceBones.Select(bone => bone ? _copies[bone] : null).ToArray();
                target.localBounds = skin.localBounds;
                target.updateWhenOffscreen = true;
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                    target.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                copy = target;
            }
            else if (source is MeshRenderer && source.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh)
            {
                owner.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                copy = owner.AddComponent<MeshRenderer>();
            }
            else return;

            var shared = source.sharedMaterials;
            copy.sharedMaterials = shared.Select(CopyMaterial).ToArray();
            copy.enabled = source.enabled;
            copy.forceRenderingOff = source.forceRenderingOff;
            copy.shadowCastingMode = source.shadowCastingMode;
            copy.receiveShadows = source.receiveShadows;
            var properties = new MaterialPropertyBlock();
            source.GetPropertyBlock(properties);
            if (!properties.isEmpty) copy.SetPropertyBlock(properties);
            for (int i = 0; i < shared.Length; i++)
            {
                source.GetPropertyBlock(properties, i);
                if (!properties.isEmpty) copy.SetPropertyBlock(properties, i);
            }
        }

        Material CopyMaterial(Material source)
        {
            if (!source) return null;
            if (_materialCopies.TryGetValue(source, out var copy)) return copy;
            copy = new Material(source) { hideFlags = HideFlags.HideAndDontSave };
            _materialCopies.Add(source, copy);
            _materials.Add(copy);
            return copy;
        }

        void PoseHumanoid(Pose pose, float time)
        {
            if (pose == Pose.Original || !IsHumanoid) return;
            float amount = Mathf.Sin(time * Mathf.PI);
            switch (pose)
            {
                case Pose.Crouch:
                    LowerHips(0.14f * amount);
                    BendLegs(48f * amount, 90f * amount);
                    Bend(HumanBodyBones.Spine, 16f * amount, _figure.right);
                    break;
                case Pose.Seated:
                    LowerHips(0.22f * amount);
                    BendLegs(80f * amount, 82f * amount);
                    break;
                case Pose.Reach:
                    Reach(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
                        (-_figure.right + _figure.up * 1.8f + _figure.forward * 0.4f).normalized, amount);
                    Reach(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
                        (_figure.right + _figure.up * 1.8f + _figure.forward * 0.4f).normalized, amount);
                    break;
                case Pose.HeadTurn:
                    Bend(HumanBodyBones.Head, 55f * Mathf.Sin(time * Mathf.PI * 2), _figure.up);
                    break;
            }
        }

        void BendLegs(float upper, float lower)
        {
            Bend(HumanBodyBones.LeftUpperLeg, -upper, _figure.right);
            Bend(HumanBodyBones.RightUpperLeg, -upper, _figure.right);
            Bend(HumanBodyBones.LeftLowerLeg, lower, _figure.right);
            Bend(HumanBodyBones.RightLowerLeg, lower, _figure.right);
            Bend(HumanBodyBones.LeftFoot, upper - lower, _figure.right);
            Bend(HumanBodyBones.RightFoot, upper - lower, _figure.right);
        }

        void LowerHips(float amount)
        {
            var hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            if (hips) hips.position -= _figure.up * Frame.size.y * amount;
        }

        void Bend(HumanBodyBones part, float angle, Vector3 axis)
        {
            var bone = _animator.GetBoneTransform(part);
            if (bone) bone.rotation = Quaternion.AngleAxis(angle, axis) * bone.rotation;
        }

        void Reach(HumanBodyBones start, HumanBodyBones end, Vector3 direction, float amount)
        {
            var arm = _animator.GetBoneTransform(start);
            var elbow = _animator.GetBoneTransform(end);
            if (!arm || !elbow) return;
            var turn = Quaternion.FromToRotation(elbow.position - arm.position, direction);
            arm.rotation = Quaternion.Slerp(Quaternion.identity, turn, amount) * arm.rotation;
        }

        void ApplyLights(Lighting lighting)
        {
            var key = _preview.lights[0];
            var fill = _preview.lights[1];
            switch (lighting)
            {
                case Lighting.Daylight:
                    _preview.ambientColor = new Color(0.53f, 0.61f, 0.70f);
                    key.color = new Color(1f, 0.93f, 0.82f);
                    key.intensity = 1.2f;
                    key.transform.rotation = Quaternion.Euler(49, 18, 0);
                    fill.color = new Color(0.65f, 0.79f, 1f);
                    fill.intensity = 0.52f;
                    fill.transform.rotation = Quaternion.Euler(20, 214, 0);
                    break;
                case Lighting.Club:
                    _preview.ambientColor = new Color(0.055f, 0.045f, 0.10f);
                    key.color = new Color(0.48f, 0.24f, 0.97f);
                    key.intensity = 0.62f;
                    key.transform.rotation = Quaternion.Euler(24, 136, 0);
                    fill.color = new Color(0.31f, 0.67f, 1f);
                    fill.intensity = 0.68f;
                    fill.transform.rotation = Quaternion.Euler(27, -40, 0);
                    break;
                default:
                    _preview.ambientColor = new Color(0.36f, 0.36f, 0.39f);
                    key.color = new Color(1f, 0.95f, 0.91f);
                    key.intensity = 0.93f;
                    key.transform.rotation = Quaternion.Euler(38, 148, 0);
                    fill.color = new Color(0.72f, 0.81f, 1f);
                    fill.intensity = 0.46f;
                    fill.transform.rotation = Quaternion.Euler(20, -44, 0);
                    break;
            }
        }

        static Color Background(Lighting lighting)
        {
            switch (lighting)
            {
                case Lighting.Club: return new Color(0.07f, 0.055f, 0.12f);
                case Lighting.Daylight: return new Color(0.34f, 0.41f, 0.49f);
                default: return new Color(0.13f, 0.14f, 0.18f);
            }
        }
    }
}

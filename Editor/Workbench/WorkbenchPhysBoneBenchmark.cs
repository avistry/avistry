using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>Measures two real SDK chains on the same Play Mode frames.</summary>
    internal sealed class WorkbenchPhysBoneBenchmark : IDisposable
    {
        internal const string PhysBoneName = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone";
        const string ColliderName = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider";
        const float WarmupSeconds = 0.6f, MotionSeconds = 1.2f, RestSeconds = 2.8f, Tolerance = 0.005f;
        const int MinimumSamples = 24;
        const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

        internal sealed class Measurement
        {
            internal float peak;
            internal float? settle;
        }

        sealed class Run
        {
            internal Transform anchor, tip;
            internal Component component;
            internal Vector3 baseline;
            internal float peak;
            internal readonly List<(float time, Vector3 position)> rest = new List<(float, Vector3)>();
        }

        Run _a, _b;
        float _start, _motionStart, _amplitude;
        int _frame = -1, _motionSamples;
        bool _started, _disposed;
        readonly Action _changed;

        internal Measurement Before { get; private set; }
        internal Measurement After { get; private set; }
        internal string Problem { get; private set; }
        internal bool Running => !_disposed;

        internal WorkbenchPhysBoneBenchmark(Transform source, Component physBone, IReadOnlyDictionary<string, float> values,
            Action changed)
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
                throw new InvalidOperationException(Loc.T("Run the comparison in unpaused Unity Play Mode."));
            if (source == null || physBone == null || physBone.GetType().FullName != PhysBoneName ||
                !physBone.transform.IsChildOf(source) || !(physBone is Behaviour enabled) || !enabled.isActiveAndEnabled)
                throw new InvalidOperationException(Loc.T("Choose an enabled PhysBone inside the selected avatar."));

            _changed = changed;
            try
            {
                _a = Copy(source, physBone, null);
                _b = Copy(source, physBone, values);
                _start = Time.unscaledTime;
                EditorApplication.update += Tick;
                EditorApplication.playModeStateChanged += PlayModeChanged;
                AssemblyReloadEvents.beforeAssemblyReload += Dispose;
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static Run Copy(Transform source, Component physBone, IReadOnlyDictionary<string, float> values)
        {
            var anchor = new GameObject("Avistry PhysBone comparison") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(anchor, source.gameObject.scene);
            anchor.SetActive(false);
            try
            {
                var jointMap = new Dictionary<Transform, Transform>();
                var componentMap = new Dictionary<Component, Component>();
                var root = CopyTree(source, anchor.transform, jointMap);
                root.SetPositionAndRotation(source.position, source.rotation);
                root.localScale = source.lossyScale;

                using var original = new SerializedObject(physBone);
                var colliders = original.FindProperty("colliders");
                if (colliders == null || !colliders.isArray)
                    throw new InvalidOperationException(Loc.T("This SDK version does not expose the expected PhysBone fields."));
                for (int i = 0; i < colliders.arraySize; i++)
                {
                    if (!(colliders.GetArrayElementAtIndex(i).objectReferenceValue is Component collider) ||
                        componentMap.ContainsKey(collider)) continue;
                    if (collider.GetType().FullName != ColliderName || !jointMap.TryGetValue(collider.transform, out var joint))
                        throw new InvalidOperationException(Loc.T("A collider is outside this avatar or uses an unsupported type."));
                    var clone = joint.gameObject.AddComponent(collider.GetType());
                    componentMap.Add(collider, clone);
                }

                var copy = jointMap[physBone.transform].gameObject.AddComponent(physBone.GetType());
                componentMap.Add(physBone, copy);
                foreach (var pair in componentMap)
                {
                    EditorUtility.CopySerialized(pair.Key, pair.Value);
                    using var data = new SerializedObject(pair.Value);
                    var property = data.GetIterator();
                    while (property.Next(true))
                    {
                        if (property.propertyPath.StartsWith("m_", StringComparison.Ordinal) ||
                            property.propertyType != SerializedPropertyType.ObjectReference) continue;
                        if (property.objectReferenceValue is Transform oldJoint)
                        {
                            if (!jointMap.TryGetValue(oldJoint, out var replacement))
                                throw new InvalidOperationException(Loc.T("A PhysBone reference points outside this avatar."));
                            property.objectReferenceValue = replacement;
                        }
                        else if (property.objectReferenceValue is Component originalComponent)
                        {
                            if (!componentMap.TryGetValue(originalComponent, out var replacement))
                                throw new InvalidOperationException(Loc.T("A PhysBone reference could not be copied."));
                            property.objectReferenceValue = replacement;
                        }
                    }

                    if (pair.Key == physBone)
                    {
                        SetEnum(data, "allowCollision", "False");
                        SetEnum(data, "allowGrabbing", "False");
                        SetEnum(data, "allowPosing", "False");
                        var parameter = data.FindProperty("parameter");
                        if (parameter != null) parameter.stringValue = "";
                        if (values != null)
                            foreach (var value in values)
                            {
                                var field = data.FindProperty(value.Key);
                                if (field == null || field.propertyType != SerializedPropertyType.Float)
                                    throw new InvalidOperationException(Loc.T("A PhysBone setting is unavailable in this SDK."));
                                field.floatValue = value.Value;
                            }
                    }
                    else
                    {
                        SetEnum(data, "globalCollision", "False");
                    }

                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                anchor.SetActive(true);
                return new Run { anchor = anchor.transform, component = copy };
            }
            catch
            {
                anchor.SetActive(false);
                Object.DestroyImmediate(anchor);
                throw;
            }
        }

        static Transform CopyTree(Transform source, Transform parent, Dictionary<Transform, Transform> map)
        {
            var copy = new GameObject(source.name) { hideFlags = HideFlags.HideAndDontSave };
            var joint = copy.transform;
            joint.SetParent(parent, false);
            joint.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
            joint.localScale = source.localScale;
            copy.SetActive(source.gameObject.activeSelf);
            map.Add(source, joint);
            foreach (Transform child in source) CopyTree(child, joint, map);
            return joint;
        }

        static void SetEnum(SerializedObject data, string name, string value)
        {
            var field = data.FindProperty(name);
            if (field == null) return;
            if (field.propertyType == SerializedPropertyType.Boolean) { field.boolValue = value == "True"; return; }
            if (field.propertyType != SerializedPropertyType.Enum) return;
            int at = Array.IndexOf(field.enumNames, value);
            if (at >= 0) field.enumValueIndex = at;
        }

        static Transform FindTip(Component copy)
        {
            var bones = copy.GetType().GetField("bones", PublicInstance)?.GetValue(copy) as IList;
            if (bones == null || bones.Count < 2) return null;
            var first = bones[0];
            if (first == null) return null;
            var joint = first.GetType().GetField("transform", PublicInstance);
            var pbRoot = joint?.GetValue(first) as Transform;
            if (pbRoot == null) return null;
            return bones.Cast<object>().Select(bone => joint.GetValue(bone) as Transform)
                .Where(tip => tip != null && tip != pbRoot && tip.IsChildOf(pbRoot))
                .OrderByDescending(tip => (tip.position - pbRoot.position).sqrMagnitude).FirstOrDefault();
        }

        internal static float Input(float time, float amplitude)
        {
            if (time <= 0f || time >= MotionSeconds) return 0f;
            float fraction = time / MotionSeconds;
            return Mathf.Sin(fraction * Mathf.PI * 4f) * Mathf.Sin(fraction * Mathf.PI) * amplitude;
        }

        void Tick()
        {
            if (!EditorApplication.isPlaying || _a?.anchor == null || _b?.anchor == null)
            {
                Dispose();
                return;
            }
            if (EditorApplication.isPaused || _frame == Time.frameCount) return;
            _frame = Time.frameCount;
            float now = Time.unscaledTime;
            if (!_started)
            {
                if (now - _start < WarmupSeconds) return;
                _a.tip = FindTip(_a.component);
                _b.tip = FindTip(_b.component);
                if (_a.tip == null || _b.tip == null)
                {
                    Problem = Loc.T("The SDK did not produce a measurable chain with two real transforms.");
                    Finish();
                    return;
                }
                _a.baseline = Position(_a);
                _b.baseline = Position(_b);
                _amplitude = Mathf.Clamp(Vector3.Distance(_a.tip.position, _a.component.transform.position) * 0.5f, 0.05f, 0.35f);
                _motionStart = now;
                _started = true;
            }

            float time = now - _motionStart;
            Sample(_a, time);
            Sample(_b, time);
            if (time < MotionSeconds) _motionSamples++;
            float x = Input(time, _amplitude);
            _a.anchor.position = _b.anchor.position = Vector3.right * x;
            if (time < MotionSeconds + RestSeconds) return;

            if (_motionSamples < MinimumSamples || _a.rest.Count < MinimumSamples)
                Problem = Loc.T("Too few Play Mode frames were sampled. Try again with a higher Game view frame rate.");
            else
            {
                Before = Measure(_a);
                After = Measure(_b);
            }
            Finish();
        }

        static Vector3 Position(Run run) => run.tip.position - run.anchor.position;

        static void Sample(Run run, float time)
        {
            Vector3 position = Position(run);
            run.peak = Mathf.Max(run.peak, Vector3.Distance(run.baseline, position));
            if (time >= MotionSeconds) run.rest.Add((time - MotionSeconds, position));
        }

        static Measurement Measure(Run run)
        {
            float endTime = run.rest[run.rest.Count - 1].time;
            Vector3 end = run.rest[run.rest.Count - 1].position;
            int lastOutside = run.rest.FindLastIndex(sample => Vector3.Distance(end, sample.position) > Tolerance);
            float settled = run.rest[lastOutside + 1].time;
            return new Measurement { peak = run.peak, settle = endTime - settled >= 0.25f ? settled : (float?)null };
        }

        void Finish()
        {
            Dispose();
            _changed?.Invoke();
        }

        void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode) Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            Destroy(_a);
            Destroy(_b);
        }

        static void Destroy(Run run)
        {
            if (run?.anchor == null) return;
            run.anchor.gameObject.SetActive(false);
            Object.DestroyImmediate(run.anchor.gameObject);
        }
    }
}

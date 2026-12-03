using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion
    {
        SkinnedMeshRenderer _expressionMesh;
        Mesh _expressionSource;
        readonly HashSet<int> _activeShapes = new HashSet<int>();
        string _expressionSearch = "", _shapeCheck;
        float _expressionWeight = 100f, _expressionFrame;
        int _shapePage;
        AnimationClip _clipA, _clipB, _cachedSourceA, _cachedSourceB, _filteredA, _filteredB;

        void DrawExpressions()
        {
            StudioGUI.SubHead(Loc.T("Expression combinations"));
            if (_expressionMesh == null) _expressionMesh = InitialFace();
            var mesh = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(Loc.T("Face part"), _expressionMesh,
                typeof(SkinnedMeshRenderer), true);
            if (mesh != _expressionMesh && (mesh == null || mesh.transform.IsChildOf(_root)))
            {
                _expressionMesh = mesh;
                _activeShapes.Clear();
                _shapeCheck = null;
                _shapePage = 0;
            }

            var sourceMesh = _expressionMesh == null ? null : _expressionMesh.sharedMesh;
            if (sourceMesh != _expressionSource)
            {
                _expressionSource = sourceMesh;
                _activeShapes.Clear();
                _shapeCheck = null;
                _shapePage = 0;
            }
            if (sourceMesh == null || sourceMesh.blendShapeCount == 0)
                EditorGUILayout.HelpBox(Loc.T("Choose a face part with blend shapes to test blinks, smiles and mouth shapes."),
                    MessageType.Info);
            else DrawShapeGrid(sourceMesh);

            DrawGestures();
            _clipA = (AnimationClip)EditorGUILayout.ObjectField(Loc.T("First clip"), _clipA, typeof(AnimationClip), false);
            _clipB = (AnimationClip)EditorGUILayout.ObjectField(Loc.T("Second clip"), _clipB, typeof(AnimationClip), false);
            if (_clipA != null || _clipB != null)
            {
                _expressionFrame = EditorGUILayout.Slider(Loc.T("Clip position"), _expressionFrame, 0f, 1f);
                if (_activeShapes.Count > 0) EditorGUILayout.LabelField(Loc.T("Selected shape weights apply after the clips."), EditorStyles.wordWrappedMiniLabel);
            }
            UpdateExpressionClips();
            DrawExpressionWarnings();
            FaceCameraControls();

            var rig = FaceRig();
            var view = GUILayoutUtility.GetRect(20f, 255f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                rig.Sample(WorkbenchPreviewRig.Pose.Original, _filteredA, _expressionFrame, null);
                rig.ApplyClip(_filteredB, _expressionFrame);
                var target = rig.Find(_expressionMesh);
                if (target != null && sourceMesh != null && target.sharedMesh == sourceMesh)
                    foreach (int i in _activeShapes)
                        if (i < sourceMesh.blendShapeCount) target.SetBlendShapeWeight(i, _expressionWeight);
                bool portrait = _clipA == null && _clipB == null;
                Vector3? centre = portrait ? rig.PortraitCentre : null;
                if (portrait && target != null && target.bounds.size.y < 0.75f) centre = target.bounds.center;
                DrawFace(rig, view, _faceYaw, centre, portrait ? 3f : 1f);
            }
        }

        void DrawShapeGrid(Mesh mesh)
        {
            const int perPage = 12;
            var search = EditorGUILayout.TextField(Loc.T("Find a shape"), _expressionSearch);
            if (search != _expressionSearch) { _expressionSearch = search; _shapePage = 0; }
            var matches = Enumerable.Range(0, mesh.blendShapeCount).Where(index => mesh.GetBlendShapeName(index)
                .IndexOf(_expressionSearch, System.StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            _shapePage = Mathf.Clamp(_shapePage, 0, Mathf.Max(0, (matches.Length - 1) / perPage));
            var page = matches.Skip(_shapePage * perPage).Take(perPage).ToArray();
            for (int i = 0; i < page.Length; i += 2)
            {
                using (new EditorGUILayout.HorizontalScope())
                    for (int j = i; j < Mathf.Min(i + 2, page.Length); j++)
                    {
                        int index = page[j];
                        string name = mesh.GetBlendShapeName(index);
                        bool selected = _activeShapes.Contains(index);
                        if (GUILayout.Toggle(selected, new GUIContent(name, name), EditorStyles.miniButton) == selected) continue;
                        if (selected) _activeShapes.Remove(index);
                        else _activeShapes.Add(index);
                        _shapeCheck = null;
                    }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_shapePage == 0))
                    if (GUILayout.Button(Loc.T("Previous shapes"), EditorStyles.miniButton)) _shapePage--;
                using (new EditorGUI.DisabledScope((_shapePage + 1) * perPage >= matches.Length))
                    if (GUILayout.Button(Loc.T("Next shapes"), EditorStyles.miniButton)) _shapePage++;
                using (new EditorGUI.DisabledScope(_activeShapes.Count == 0))
                    if (GUILayout.Button(Loc.T("Clear"), EditorStyles.miniButton)) { _activeShapes.Clear(); _shapeCheck = null; }
            }

            if (_activeShapes.Count == 0) return;
            EditorGUILayout.LabelField(Loc.F("{0} shapes selected", _activeShapes.Count));
            _expressionWeight = EditorGUILayout.Slider(Loc.T("Shape weight"), _expressionWeight, 0f, 100f);
            using (new EditorGUI.DisabledScope(_activeShapes.Count < 2))
                if (GUILayout.Button(Loc.T("Check overlap"), EditorStyles.miniButton)) CheckShapeOverlap(mesh);
            if (_shapeCheck != null) EditorGUILayout.HelpBox(_shapeCheck, MessageType.Info);
        }

        void CheckShapeOverlap(Mesh mesh)
        {
            if (_activeShapes.Count > 10 || mesh.vertexCount > 250000)
            {
                _shapeCheck = Loc.T("This check supports up to ten shapes on a face part with 250,000 vertices or fewer.");
                return;
            }
            try
            {
                int overlap = ShapeOverlap(mesh, _activeShapes);
                _shapeCheck = overlap > 0 ? Loc.F("{0:N0} points move in more than one selected shape. Look closely at the combined expression.", overlap)
                    : Loc.T("The selected shapes move separate points in the recorded shape frames.");
            }
            catch (Exception e) { _shapeCheck = Loc.F("Could not read the selected shapes: {0}", e.Message); }
        }

        internal static int ShapeOverlap(Mesh mesh, IEnumerable<int> selected)
        {
            var hits = new byte[mesh.vertexCount];
            var position = new Vector3[mesh.vertexCount];
            var moved = new bool[mesh.vertexCount];
            int overlap = 0;
            foreach (int shape in selected.Distinct())
            {
                if (shape < 0 || shape >= mesh.blendShapeCount) continue;
                Array.Clear(moved, 0, moved.Length);
                for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                {
                    mesh.GetBlendShapeFrameVertices(shape, frame, position, null, null);
                    for (int i = 0; i < position.Length; i++) moved[i] |= position[i].sqrMagnitude > 0.0000000001f;
                }
                for (int i = 0; i < moved.Length; i++)
                    if (moved[i] && hits[i] < 2 && ++hits[i] == 2) overlap++;
            }
            return overlap;
        }

        SkinnedMeshRenderer InitialFace()
        {
            var descriptor = Vrc.DescriptorOn(_root);
            var teacher = Vrc.GetField(descriptor, "VisemeSkinnedMesh") as SkinnedMeshRenderer;
            if (teacher != null && teacher.transform.IsChildOf(_root)) return teacher;
            return _root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0)
                .OrderByDescending(r => r.name.IndexOf("face", System.StringComparison.OrdinalIgnoreCase) >= 0)
                .ThenByDescending(r => r.sharedMesh.blendShapeCount).FirstOrDefault();
        }

        void UpdateExpressionClips()
        {
            if (_clipA != _cachedSourceA)
            {
                DestroyClip(ref _filteredA, _cachedSourceA);
                _cachedSourceA = _clipA;
                _filteredA = ShapeAndBoneClip(_clipA);
            }
            if (_clipB != _cachedSourceB)
            {
                DestroyClip(ref _filteredB, _cachedSourceB);
                _cachedSourceB = _clipB;
                _filteredB = ShapeAndBoneClip(_clipB);
            }
        }

        internal static AnimationClip ShapeAndBoneClip(AnimationClip source)
        {
            if (source == null) return null;
            if (WorkbenchPreviewRig.IsSafeClip(source)) return source;
            var bindings = AnimationUtility.GetCurveBindings(source).Where(binding => binding.type == typeof(Transform)
                || binding.type == typeof(SkinnedMeshRenderer) && binding.propertyName.StartsWith("blendShape.",
                    System.StringComparison.Ordinal)).ToArray();
            if (bindings.Length == 0) return null;
            var clip = new AnimationClip { hideFlags = HideFlags.HideAndDontSave, frameRate = source.frameRate };
            foreach (var binding in bindings) AnimationUtility.SetEditorCurve(clip, binding, AnimationUtility.GetEditorCurve(source, binding));
            return clip;
        }

        void DrawExpressionWarnings()
        {
            if (_clipA != null && _filteredA == null || _clipB != null && _filteredB == null)
                EditorGUILayout.HelpBox(Loc.T("A clip has no supported bone or blend-shape curves to preview."),
                    MessageType.Info);
            else if (_clipA != _filteredA || _clipB != _filteredB)
                EditorGUILayout.HelpBox(Loc.T("The preview uses the bone and shape curves from mixed clips."), MessageType.Info);
            if (_filteredA == null || _filteredB == null) return;
            var (shared, differing) = SharedClipValues(_filteredA, _filteredB, _expressionFrame);
            if (shared > 0)
                EditorGUILayout.HelpBox(Loc.F("Both clips key {0} of the same properties. {1} values differ here. The second clip takes priority.",
                    shared, differing), differing > 0 ? MessageType.Warning : MessageType.Info);
        }

        internal static (int shared, int differing) SharedClipValues(AnimationClip first, AnimationClip second, float position)
        {
            var shared = AnimationUtility.GetCurveBindings(first).Intersect(AnimationUtility.GetCurveBindings(second)).ToArray();
            float firstTime = Mathf.Clamp01(position) * first.length;
            float secondTime = Mathf.Clamp01(position) * second.length;
            int differing = shared.Count(binding =>
            {
                var a = AnimationUtility.GetEditorCurve(first, binding);
                var b = AnimationUtility.GetEditorCurve(second, binding);
                return a != null && b != null && !Mathf.Approximately(a.Evaluate(firstTime), b.Evaluate(secondTime));
            });
            return (shared.Length, differing);
        }

        void ClearExpressionClips()
        {
            DestroyClip(ref _filteredA, _cachedSourceA);
            DestroyClip(ref _filteredB, _cachedSourceB);
            _cachedSourceA = _cachedSourceB = null;
        }

        static void DestroyClip(ref AnimationClip clip, AnimationClip source)
        {
            if (clip != null && clip != source) Object.DestroyImmediate(clip);
            clip = null;
        }
    }
}

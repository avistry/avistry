using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    /// <summary>Keeps both preview scenes on the same camera, lighting and animation frame.</summary>
    internal sealed partial class WorkbenchPreview : IDisposable
    {
        Transform _root;
        GameObject _prefabSource, _selectedCheckpoint;
        GameObject[] _checkpoints = Array.Empty<GameObject>();
        string[] _checkpointTitles = Array.Empty<string>();
        WorkbenchPreviewRig _original, _live, _checkpoint;
        WorkbenchPreviewRig.Pose _pose;
        WorkbenchPreviewRig.Lighting _lighting;
        AnimationClip _clip;
        Vector2 _orbit, _scroll;
        Vector3 _centre;
        float _radius, _time;
        double _lastTick;
        int _checkpointVersion = -1;
        bool _dirty = true, _sampleDirty = true, _fitPending, _playing, _pan, _disposed;
        bool _originalHasPrefab, _comparisonOpen = true;
        string _notice;
        Action _repaint;

        WorkbenchPreviewRig Reference => _selectedCheckpoint ? _checkpoint : _original;
        bool HasMotion => _clip ? _clip.length > 0f : _pose != WorkbenchPreviewRig.Pose.Original;
        string OriginalLabel => _originalHasPrefab ? Loc.T("Original prefab") : Loc.T("Opening snapshot");

        internal WorkbenchPreview()
        {
            ObjectChangeEvents.changesPublished += OnObjectsChanged;
            EditorApplication.projectChanged += Invalidate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            Undo.undoRedoPerformed += Invalidate;
        }

        /// <summary>Stops motion playback while another workbench page is active.</summary>
        internal void Suspend()
        {
            SetPlaying(false);
            _repaint = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Suspend();
            ObjectChangeEvents.changesPublished -= OnObjectsChanged;
            EditorApplication.projectChanged -= Invalidate;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            Undo.undoRedoPerformed -= Invalidate;
            ReleaseRigs();
        }

        internal void Draw(Transform root, Action repaint)
        {
            _repaint = repaint;
            if (Event.current.type == EventType.Layout)
                Sync(root);

            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
                {
                    if (StudioGUI.Card(ref _comparisonOpen, Loc.T("Avatar comparison")))
                    {
                        if (_live != null) DrawComparison();
                        else StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Preview is unavailable."));
                    }
                    StudioGUI.EndCard();

                    if (!string.IsNullOrEmpty(_notice))
                        StudioGUI.Banner(StudioGUI.BannerKind.Info, _notice);
                    if (_live != null) DrawPreviewTools();
                }
            }
        }

        internal void Sync(Transform root)
        {
            if (_root != root || (!root && _live != null))
            {
                SetPlaying(false);
                ReleaseRigs();
                _root = root;
                _checkpointVersion = -1;
                _originalHasPrefab = false;
                _prefabSource = null;
                _selectedCheckpoint = null;
                _pose = WorkbenchPreviewRig.Pose.Original;
                _clip = null;
                _notice = null;
                _time = 0f;
                _fitPending = _dirty = _sampleDirty = true;
                ResetPreviewTools();
            }

            if (!_root || EditorApplication.isPlayingOrWillChangePlaymode) return;
            bool checkpointsChanged = _checkpointVersion != WorkbenchCheckpoints.Version;
            if (!_dirty && !checkpointsChanged) return;
            bool refreshAssets = _dirty;
            _dirty = false;
            _checkpointVersion = WorkbenchCheckpoints.Version;
            try
            {
                if (refreshAssets)
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(_root.gameObject);
                    if (_original == null || (source && source != _prefabSource) || (!source && _originalHasPrefab))
                    {
                        _prefabSource = source;
                        _originalHasPrefab = source;
                        ReplaceRig(ref _original, source ? source.transform : _root);
                    }
                    ReplaceRig(ref _live, _root);
                    _sampleDirty = true;
                }
                _checkpoints = WorkbenchCheckpoints.List(_root).Where(checkpoint => checkpoint).ToArray();
                _checkpointTitles = _checkpoints.Select(WorkbenchCheckpoints.Title).ToArray();
                var choice = WorkbenchCheckpoints.GetPinned(_root);
                if (!_checkpoints.Contains(choice)) choice = null;
                if (choice != _selectedCheckpoint || refreshAssets)
                {
                    _selectedCheckpoint = choice;
                    ReplaceRig(ref _checkpoint, choice ? choice.transform : null);
                    _sampleDirty = true;
                }
                if (_fitPending)
                {
                    FitCamera();
                    _fitPending = false;
                }
            }
            catch (Exception ex)
            {
                _notice = Loc.F("The preview could not read this avatar ({0}).", ex.GetType().Name);
            }
        }

        static void ReplaceRig(ref WorkbenchPreviewRig rig, Transform source)
        {
            var next = source ? new WorkbenchPreviewRig(source) : null;
            rig?.Dispose();
            rig = next;
        }

        void ReleaseRigs()
        {
            ReplaceRig(ref _live, null);
            ReplaceRig(ref _original, null);
            ReplaceRig(ref _checkpoint, null);
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                SetPlaying(false);
                ReleaseRigs();
            }
            Invalidate();
        }

        void OnObjectsChanged(ref ObjectChangeEventStream stream)
        {
            if (!_root || _dirty) return;
            var scene = _root.gameObject.scene;
            for (int i = 0; i < stream.length; i++)
            {
                bool changed;
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var properties);
                        changed = properties.scene == scene && IsAvatarObject(properties.instanceId);
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructure:
                        stream.GetChangeGameObjectStructureEvent(i, out var structure);
                        changed = structure.scene == scene && IsAvatarObject(structure.instanceId);
                        break;
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                        stream.GetChangeGameObjectStructureHierarchyEvent(i, out var hierarchy);
                        changed = hierarchy.scene == scene && IsAvatarObject(hierarchy.instanceId);
                        break;
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                        stream.GetCreateGameObjectHierarchyEvent(i, out var create);
                        changed = create.scene == scene && IsAvatarObject(create.instanceId);
                        break;
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                        stream.GetDestroyGameObjectHierarchyEvent(i, out var destroy);
                        changed = destroy.scene == scene && IsAvatarObject(destroy.parentInstanceId);
                        break;
                    case ObjectChangeKind.ChangeGameObjectParent:
                        stream.GetChangeGameObjectParentEvent(i, out var reparent);
                        changed = reparent.previousScene == scene || reparent.newScene == scene;
                        break;
                    case ObjectChangeKind.UpdatePrefabInstances:
                        stream.GetUpdatePrefabInstancesEvent(i, out var prefab);
                        changed = prefab.scene == scene;
                        break;
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        changed = true;
                        break;
                    default:
                        changed = false;
                        break;
                }
                if (!changed) continue;
                Invalidate();
                return;
            }
        }

        bool IsAvatarObject(int instanceId)
        {
            var changed = EditorUtility.InstanceIDToObject(instanceId);
            var transform = changed is GameObject go ? go.transform : (changed as Component)?.transform;
            return transform && (transform.IsChildOf(_root) || _root.IsChildOf(transform));
        }

        void Invalidate()
        {
            _dirty = true;
            _original?.InvalidateComparisonFrame();
            _live?.InvalidateComparisonFrame();
            _checkpoint?.InvalidateComparisonFrame();
            _repaint?.Invoke();
        }

        void DrawComparison()
        {
            var choices = new string[_checkpoints.Length + 1];
            choices[0] = OriginalLabel;
            Array.Copy(_checkpointTitles, 0, choices, 1, _checkpointTitles.Length);
            int current = Array.IndexOf(_checkpoints, _selectedCheckpoint) + 1;
            using (new EditorGUILayout.HorizontalScope())
            {
                int next = EditorGUILayout.Popup(Loc.T("Compare with"), current, choices);
                if (next != current)
                {
                    WorkbenchCheckpoints.Pin(_root, next == 0 ? null : _checkpoints[next - 1]);
                    _repaint?.Invoke();
                }
                if (GUILayout.Button(Loc.T("Refresh"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    Invalidate();
            }

            DrawPose();
            DrawLighting();

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(choices[current], EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
                GUILayout.Label(Loc.T("Live avatar"), EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
            }
            var area = GUILayoutUtility.GetRect(0f, 260f, GUILayout.ExpandWidth(true));
            const float gutter = 4f;
            float width = (area.width - gutter) * 0.5f;
            var left = new Rect(area.x, area.y, width, area.height);
            var right = new Rect(area.x + width + gutter, area.y, width, area.height);
            HandleCamera(area);
            if (Event.current.type == EventType.Repaint && width >= 2f)
            {
                try
                {
                    Sample();
                    DrawRig(Reference, left);
                    DrawRig(_live, right);
                    DrawPreviewOverlays(right);
                }
                catch (Exception ex)
                {
                    _notice = Loc.F("The preview could not draw this pose ({0}).", ex.GetType().Name);
                }
            }
            GUILayout.Label(Loc.T("Drag to orbit · Middle-drag to pan · Scroll to zoom"), StudioGUI.Hint);
        }

        void DrawPose()
        {
            EditorGUI.BeginChangeCheck();
            var clip = (AnimationClip)EditorGUILayout.ObjectField(Loc.T("Animation clip"), _clip, typeof(AnimationClip), false);
            if (EditorGUI.EndChangeCheck())
            {
                if (WorkbenchPreviewRig.IsSafeClip(clip))
                {
                    _clip = clip;
                    _time = 0f;
                    _sampleDirty = true;
                    _notice = null;
                    SetPlaying(false);
                }
                else
                {
                    _notice = Loc.T("Choose a clip that only animates pose, shape weights or part visibility.");
                }
            }
            using (new EditorGUI.DisabledScope(_clip || !_live.IsHumanoid))
            {
                var poses = new[] { Loc.T("Current pose"), Loc.T("Crouch"), Loc.T("Seated"), Loc.T("Reach"), Loc.T("Head turn") };
                int choice = EditorGUILayout.Popup(Loc.T("Pose preset"), (int)_pose, poses);
                if (choice != (int)_pose)
                {
                    _pose = (WorkbenchPreviewRig.Pose)choice;
                    _time = _pose == WorkbenchPreviewRig.Pose.HeadTurn ? 0.25f : 0.5f;
                    _sampleDirty = true;
                    SetPlaying(false);
                }
            }
            if (!_clip && !_live.IsHumanoid)
                GUILayout.Label(Loc.T("Pose presets require a humanoid rig. You can scrub a compatible animation clip."), StudioGUI.Hint);

            using (new EditorGUI.DisabledScope(!HasMotion))
            using (new EditorGUILayout.HorizontalScope())
            {
                int length = _clip ? Mathf.Max(1, Mathf.RoundToInt(_clip.length * _clip.frameRate)) : 60;
                int frame = Mathf.RoundToInt(_time * length);
                int next = EditorGUILayout.IntSlider(Loc.T("Frame"), frame, 0, length);
                if (next != frame)
                {
                    _time = next / (float)length;
                    _sampleDirty = true;
                    SetPlaying(false);
                }
                if (GUILayout.Button(_playing ? Loc.T("Pause") : Loc.T("Play"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    SetPlaying(!_playing);
            }
        }

        void DrawLighting()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var lights = new[] { Loc.T("Studio"), Loc.T("Daylight"), Loc.T("Dark club") };
                _lighting = (WorkbenchPreviewRig.Lighting)EditorGUILayout.Popup(Loc.T("Lighting"), (int)_lighting, lights);
                if (GUILayout.Button(Loc.T("Fit both"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    FitCamera();
            }
        }

        void DrawRig(WorkbenchPreviewRig rig, Rect rect)
        {
            if (rig == null)
            {
                EditorGUI.DrawRect(rect, StudioGUI.GroupBg);
                return;
            }
            var image = rig.RenderComparisonFrame(rect, _centre, _radius, _orbit, _lighting);
            if (image) GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
        }

        void HandleCamera(Rect area)
        {
            var evt = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive, area);
            if (evt.type == EventType.Repaint) EditorGUIUtility.AddCursorRect(area, MouseCursor.Orbit, id);
            switch (evt.GetTypeForControl(id))
            {
                case EventType.MouseDown when area.Contains(evt.mousePosition) && (evt.button == 0 || evt.button == 2):
                    GUIUtility.hotControl = id;
                    _pan = evt.button == 2 || evt.shift;
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (_pan)
                    {
                        var direction = Quaternion.Euler(-_orbit.y, _orbit.x, 0f);
                        float scale = 2f * _radius / Mathf.Max(1f, Mathf.Min(area.width * 0.5f, area.height));
                        _centre += direction * new Vector3(evt.delta.x, evt.delta.y, 0f) * scale;
                    }
                    else
                    {
                        _orbit.x = Mathf.Repeat(_orbit.x - evt.delta.x * 0.6f, 360f);
                        _orbit.y = Mathf.Clamp(_orbit.y + evt.delta.y * 0.6f, -85f, 85f);
                    }
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    break;
                case EventType.ScrollWheel when area.Contains(evt.mousePosition):
                    _radius = Mathf.Clamp(_radius * Mathf.Exp(evt.delta.y * 0.055f), 0.025f, 1000f);
                    break;
                default:
                    return;
            }
            evt.Use();
            _repaint?.Invoke();
        }

        void FitCamera()
        {
            if (_live == null) return;
            var frame = _live.Frame;
            if (Reference != null) frame.Encapsulate(Reference.Frame);
            _centre = frame.center;
            _radius = Mathf.Max(0.04f, frame.extents.magnitude * 1.08f);
            _orbit = Vector2.zero;
        }

        void Sample()
        {
            if (!_sampleDirty || _live == null) return;
            _live.SamplePose(_pose, _clip, _time, _noteVisibleParts, _noteShapeWeights);
            _live.RestoreRendererVisibility(_noteEnabledRenderers);
            Reference?.Sample(_pose, _clip, _time, null);
            _sampleDirty = false;
            PoseChanged();
        }

        void SetPlaying(bool playing)
        {
            if (_playing == playing) return;
            _playing = playing;
            if (playing)
            {
                _lastTick = EditorApplication.timeSinceStartup;
                if (_time >= 1f) _time = 0f;
                EditorApplication.update += Tick;
            }
            else EditorApplication.update -= Tick;
        }

        void Tick()
        {
            if (!HasMotion || !_root)
            {
                SetPlaying(false);
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            float duration = _clip ? Mathf.Max(0.10f, _clip.length) : 2f;
            _time = Mathf.Repeat(_time + (float)(now - _lastTick) / duration, 1f);
            _lastTick = now;
            _sampleDirty = true;
            _repaint?.Invoke();
        }

        partial void DrawPreviewTools();
        partial void DrawPreviewOverlays(Rect liveRect);
        partial void PoseChanged();
        partial void ResetPreviewTools();
    }
}

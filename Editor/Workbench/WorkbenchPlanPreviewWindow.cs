using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    /// <summary>Renders selected scene edits on an isolated copy while their plan is waiting for review.</summary>
    internal sealed class WorkbenchPlanPreviewWindow : EditorWindow
    {
        Transform _root;
        WorkbenchPreviewRig _current, _proposal;
        Bounds _frame;
        Vector2 _orbit;
        string _notice;

        internal static void Open(Transform root)
        {
            var window = GetWindow<WorkbenchPlanPreviewWindow>(true, Loc.T("Preview scene edits"));
            window.minSize = new Vector2(460f, 340f);
            window._root = root;
            window.RefreshRigs();
            window.Show();
        }

        void OnEnable()
        {
            AgentAccess.Changed += OnReviewChanged;
            AvistryContext.AvatarChanged += OnReviewChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable()
        {
            AgentAccess.Changed -= OnReviewChanged;
            AvistryContext.AvatarChanged -= OnReviewChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            ReleaseRigs();
        }

        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) Close();
        }

        void OnReviewChanged()
        {
            if (_root && (!AgentApi.ReviewedPlanWaiting(_root, out _, out _) || AvistryContext.CurrentAvatar != _root))
            {
                ReleaseRigs();
                _notice = Loc.T("This plan review has closed.");
                Repaint();
            }
        }

        void RefreshRigs()
        {
            ReleaseRigs();
            var fail = AgentApi.ReviewedScenePreview(_root, out var changes);
            if (fail != null)
            {
                _notice = fail.message;
                return;
            }
            try
            {
                _current = new WorkbenchPreviewRig(_root);
                _proposal = new WorkbenchPreviewRig(_root);
                foreach (var change in changes)
                    AgentApi.ApplyScenePartPreview(change, _proposal);
                _frame = _current.Frame;
                foreach (var part in _proposal.Parts)
                    if (part.enabled && !part.forceRenderingOff && part.gameObject.activeInHierarchy)
                        _frame.Encapsulate(part.bounds);
                _notice = null;
            }
            catch (Exception ex)
            {
                ReleaseRigs();
                _notice = Loc.F("The scene change could not be previewed ({0}).", ex.GetType().Name);
            }
        }

        void ReleaseRigs()
        {
            _current?.Dispose();
            _proposal?.Dispose();
            _current = _proposal = null;
        }

        void OnGUI()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
            {
                using (new EditorGUI.DisabledScope(!_root))
                    if (GUILayout.Button(Loc.T("Refresh selected edits"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        RefreshRigs();
                if (_current == null || _proposal == null)
                {
                    if (!string.IsNullOrEmpty(_notice)) GUILayout.Label(_notice, EditorStyles.wordWrappedLabel);
                    return;
                }

                _orbit.x = EditorGUILayout.Slider(Loc.T("Rotate"), _orbit.x, -180f, 180f);
                _orbit.y = EditorGUILayout.Slider(Loc.T("Tilt"), _orbit.y, -85f, 85f);
                var area = GUILayoutUtility.GetRect(0f, 235f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                if (Event.current.type != EventType.Repaint || area.width < 10f) return;
                float width = (area.width - 4f) * 0.5f;
                var before = new Rect(area.x, area.y, width, area.height);
                var after = new Rect(area.x + width + 4f, area.y, width, area.height);
                try
                {
                    DrawSide(before, Loc.T("Current avatar"), _current);
                    DrawSide(after, Loc.T("Selected scene edits"), _proposal);
                }
                catch (Exception ex)
                {
                    ReleaseRigs();
                    _notice = Loc.F("The scene change could not be previewed ({0}).", ex.GetType().Name);
                    Repaint();
                }
            }
        }

        void DrawSide(Rect rect, string title, WorkbenchPreviewRig rig)
        {
            const float header = 20f;
            GUI.Label(new Rect(rect.x, rect.y, rect.width, header), title, EditorStyles.miniBoldLabel);
            rect.yMin += header;
            if (rect.height < 2f) return;
            float radius = Mathf.Max(0.04f, _frame.extents.magnitude * 1.08f);
            var image = rig.Render(rect, _frame.center, radius, _orbit, WorkbenchPreviewRig.Lighting.Studio, false);
            if (image) GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
        }
    }
}

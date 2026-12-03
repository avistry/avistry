using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPreview
    {
        partial void DrawCapture();
        int _bodyPart, _outfitPart = 1, _selectedCrossing = -1;
        bool _clippingOpen;
        IReadOnlyList<Vector3> _crossings;

        partial void DrawPreviewTools()
        {
            DrawClipping();
            DrawCapture();
            DrawNotes();
        }

        partial void DrawPreviewOverlays(Rect liveRect)
        {
            if (!_clippingOpen || _crossings == null) return;
            for (int i = 0; i < _crossings.Count; i++)
            {
                var point = _live.Camera.WorldToViewportPoint(_crossings[i]);
                if (point.z < 0f || point.x < 0f || point.x > 1f || point.y < 0f || point.y > 1f) continue;
                var marker = new Vector2(liveRect.x + point.x * liveRect.width, liveRect.y + (1f - point.y) * liveRect.height);
                var colour = i == _selectedCrossing ? Color.white : new Color(1f, 0.6f, 0.2f);
                EditorGUI.DrawRect(new Rect(marker.x - 5f, marker.y - 1f, 10f, 2f), colour);
                EditorGUI.DrawRect(new Rect(marker.x - 1f, marker.y - 5f, 2f, 10f), colour);
            }
        }

        partial void PoseChanged()
        {
            _crossings = null;
            _selectedCrossing = -1;
        }

        partial void ResetPreviewTools()
        {
            PoseChanged();
            _bodyPart = 0;
            _outfitPart = 1;
            _noteVisibleParts = null;
            _noteEnabledRenderers = null;
            _noteShapeWeights = null;
            _noteDraft = null;
            _captureNotice = null;
        }

        void DrawClipping()
        {
            if (StudioGUI.Card(ref _clippingOpen, Loc.T("Clothing intersections")))
            {
                var parts = _live.Parts.Where(WorkbenchPreviewClipping.CanRead).ToArray();
                if (parts.Length < 2)
                    StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("This check needs two readable parts."));
                else DrawClippingControls(parts);
            }
            StudioGUI.EndCard();
        }

        void DrawClippingControls(Renderer[] parts)
        {
            var labels = parts.Select(_live.PartLabel).ToArray();
            EditorGUI.BeginChangeCheck();
            _bodyPart = EditorGUILayout.Popup(Loc.T("Body part"), Mathf.Clamp(_bodyPart, 0, parts.Length - 1), labels);
            _outfitPart = EditorGUILayout.Popup(Loc.T("Clothing part"), Mathf.Clamp(_outfitPart, 0, parts.Length - 1), labels);
            if (EditorGUI.EndChangeCheck()) PoseChanged();

            var body = parts[_bodyPart];
            var outfit = parts[_outfitPart];
            bool visible = IsShown(body) && IsShown(outfit);
            GUILayout.Label(Loc.T("Checks for surface crossings at the current pose. Dense parts are sampled."), StudioGUI.Hint);
            using (new EditorGUI.DisabledScope(!visible || body == outfit || _playing))
            {
                if (GUILayout.Button(Loc.T("Check for crossings"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    try
                    {
                        Sample();
                        _crossings = WorkbenchPreviewClipping.Find(body, outfit);
                        _selectedCrossing = -1;
                        _notice = null;
                    }
                    catch (Exception ex)
                    {
                        _notice = Loc.F("The intersection check could not read these parts ({0}).", ex.GetType().Name);
                    }
                    _repaint?.Invoke();
                }
            }
            if (!visible)
                GUILayout.Label(Loc.T("Show both parts in the live preview to check them."), StudioGUI.Hint);
            if (_crossings == null) return;
            if (_crossings.Count == 0)
                GUILayout.Label(Loc.T("No surface crossings found in this sample."), StudioGUI.Hint);
            for (int i = 0; i < _crossings.Count; i++)
            {
                if (!GUILayout.Button(Loc.F("Frame crossing {0}", i + 1), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    continue;
                _selectedCrossing = i;
                _centre = _crossings[i];
                _radius = Mathf.Max(0.035f, _live.Frame.extents.magnitude * 0.22f);
                _repaint?.Invoke();
            }
        }

        static bool IsShown(Renderer part) => part.enabled && !part.forceRenderingOff && part.gameObject.activeInHierarchy;
    }
}

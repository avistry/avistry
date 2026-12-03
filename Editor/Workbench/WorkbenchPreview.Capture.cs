using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPreview
    {
        internal enum CaptureKind { Thumbnail, Transparent, Comparison, Turntable }

        bool _captureOpen, _captureBusy;
        CaptureKind _captureKind;
        string _captureNotice;

        partial void DrawCapture()
        {
            if (StudioGUI.Card(ref _captureOpen, Loc.T("Capture")))
            {
                var outputs = new[] { Loc.T("Thumbnail"), Loc.T("Transparent PNG"), Loc.T("Before and after"), Loc.T("Turntable frames") };
                _captureKind = (CaptureKind)EditorGUILayout.Popup(Loc.T("Output"), (int)_captureKind, outputs);
                if (_captureKind == CaptureKind.Thumbnail)
                    DrawThumbnailProof();
                if (_captureKind == CaptureKind.Turntable)
                    GUILayout.Label(Loc.T("Exports 24 PNG frames around the live avatar's current pose."), StudioGUI.Hint);
                using (new EditorGUI.DisabledScope(_captureBusy || (_captureKind == CaptureKind.Comparison && Reference == null)))
                    if (GUILayout.Button(Loc.T("Choose folder and export"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        ChooseCaptureFolder();
                if (!string.IsNullOrEmpty(_captureNotice))
                    GUILayout.Label(_captureNotice, EditorStyles.wordWrappedMiniLabel);
            }
            StudioGUI.EndCard();
        }

        void DrawThumbnailProof()
        {
            GUILayout.Label(Loc.T("Circular crop guide"), EditorStyles.miniBoldLabel);
            var rect = GUILayoutUtility.GetRect(156f, 156f, GUILayout.ExpandWidth(false));
            if (Event.current.type != EventType.Repaint) return;
            try
            {
                Sample();
                var (centre, radius) = ThumbnailFrame();
                var image = _live.Render(rect, centre, radius, _orbit, _lighting, false);
                if (image) GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
                var points = new Vector3[49];
                for (int i = 0; i < points.Length; i++)
                {
                    float angle = i * (2f * Mathf.PI / (points.Length - 1));
                    points[i] = rect.center + WorkbenchPreviewCapture.CropRadius * rect.width *
                        new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                }
                Handles.BeginGUI();
                try
                {
                    using (new Handles.DrawingScope(Color.white))
                        Handles.DrawAAPolyLine(2f, points);
                }
                finally { Handles.EndGUI(); }
            }
            catch (Exception ex)
            {
                _captureNotice = Loc.F("The thumbnail guide could not be drawn ({0}).", ex.GetType().Name);
            }
        }

        void ChooseCaptureFolder()
        {
            string parent = EditorUtility.OpenFolderPanel(Loc.T("Export avatar capture"), "", "");
            if (string.IsNullOrEmpty(parent)) return;
            CaptureKind kind = _captureKind;
            SetPlaying(false);
            _captureBusy = true;
            EditorApplication.delayCall += () =>
            {
                if (_disposed) return;
                try
                {
                    string folder = SaveCapture(parent, kind);
                    _captureNotice = Loc.F("Saved to {0}.", Path.GetFileName(folder));
                }
                catch (OperationCanceledException) { _captureNotice = Loc.T("Capture cancelled."); }
                catch (Exception ex) { _captureNotice = Loc.F("The capture could not be saved ({0}).", ex.GetType().Name); }
                finally
                {
                    _captureBusy = false;
                    _repaint?.Invoke();
                }
            };
        }

        /// <summary>Exports the current preview to a new folder. Each file is written only once.</summary>
        internal string SaveCapture(string parent, CaptureKind kind)
        {
            if (_live == null || !_root) throw new InvalidOperationException("The live preview is unavailable.");
            Sample();
            return WorkbenchPreviewCapture.Export(parent, folder =>
            {
                switch (kind)
                {
                    case CaptureKind.Thumbnail:
                        var (centre, radius) = ThumbnailFrame();
                        var thumbnail = CaptureFrame(_live, 512, centre, radius, _orbit, false);
                        try
                        {
                            WorkbenchPreviewCapture.WritePng(Path.Combine(folder, "thumbnail.png"), thumbnail);
                            WorkbenchPreviewCapture.WriteCircleProof(Path.Combine(folder, "thumbnail-circle-proof.png"), thumbnail);
                        }
                        finally { Object.DestroyImmediate(thumbnail); }
                        break;
                    case CaptureKind.Transparent:
                        SaveFrame(folder, "avatar-transparent.png", 1024, _orbit, true);
                        break;
                    case CaptureKind.Comparison:
                        SaveComparison(folder);
                        break;
                    case CaptureKind.Turntable:
                        SaveTurntable(folder);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(kind));
                }
            });
        }

        void SaveComparison(string folder)
        {
            if (Reference == null) throw new InvalidOperationException("There is no comparison reference.");
            const int size = 768;
            var before = CaptureFrame(Reference, size, _centre, _radius, _orbit, false);
            Texture2D after = null;
            try
            {
                after = CaptureFrame(_live, size, _centre, _radius, _orbit, false);
                WorkbenchPreviewCapture.WritePair(Path.Combine(folder, "before-after.png"), before, after);
            }
            finally
            {
                Object.DestroyImmediate(before);
                if (after) Object.DestroyImmediate(after);
            }
        }

        void SaveTurntable(string folder)
        {
            const int frames = 24;
            try
            {
                for (int i = 0; i < frames; i++)
                {
                    if (EditorUtility.DisplayCancelableProgressBar(Loc.T("Export turntable"), Loc.F("Frame {0} of {1}", i + 1, frames),
                        i / (float)frames))
                        throw new OperationCanceledException();
                    var orbit = _orbit + Vector2.right * (360f * i / frames);
                    SaveFrame(folder, $"turntable-{i + 1:00}.png", 640, orbit, false);
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        void SaveFrame(string folder, string name, int size, Vector2 orbit, bool transparent)
        {
            var frame = CaptureFrame(_live, size, _centre, _radius, orbit, transparent);
            try { WorkbenchPreviewCapture.WritePng(Path.Combine(folder, name), frame); }
            finally { Object.DestroyImmediate(frame); }
        }

        Texture2D CaptureFrame(WorkbenchPreviewRig rig, int size, Vector3 centre, float radius, Vector2 orbit, bool transparent)
        {
            var rect = new Rect(0f, 0f, size, size);
            var frame = rig.Render(rect, centre, radius, orbit, _lighting, transparent);
            if (!frame) throw new InvalidOperationException("The preview could not render a frame.");
            return WorkbenchPreviewCapture.Read(frame, size, size);
        }

        (Vector3 centre, float radius) ThumbnailFrame() =>
            (_live.PortraitCentre, Mathf.Max(0.06f, _live.Frame.extents.magnitude * 0.42f));
    }
}

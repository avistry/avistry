using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPreview
    {
        bool _notesOpen;
        string _noteDraft;
        string[] _noteVisibleParts, _noteEnabledRenderers;
        WorkbenchPreviewRig.ShapeWeight[] _noteShapeWeights;

        void DrawNotes()
        {
            if (StudioGUI.Card(ref _notesOpen, Loc.T("Preview notes")))
            {
                string key = WorkbenchPreviewNotes.Key(_root);
                if (key == null)
                    StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Save this avatar's scene before adding notes."));
                else DrawNoteRows(key);
            }
            StudioGUI.EndCard();
        }

        void DrawNoteRows(string key)
        {
            var notes = WorkbenchPreviewNotes.instance;
            if (_noteVisibleParts != null &&
                StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Showing the outfit saved with this note."), Loc.T("Use live outfit")))
            {
                _noteVisibleParts = null;
                _noteEnabledRenderers = null;
                _noteShapeWeights = null;
                _sampleDirty = true;
                _repaint?.Invoke();
            }

            GUILayout.Label(Loc.T("Feedback"), EditorStyles.miniBoldLabel);
            _noteDraft = EditorGUILayout.TextArea(_noteDraft ?? "", GUILayout.MinHeight(45f));
            using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_noteDraft)))
            {
                if (GUILayout.Button(Loc.T("Save note"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    SaveCurrentNote(key);
            }
            foreach (var note in notes.For(key))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(note.text, EditorStyles.wordWrappedLabel, GUILayout.ExpandWidth(true));
                    if (GUILayout.Button(Loc.T("Open"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        OpenNote(note);
                    if (GUILayout.Button(Loc.T("Remove"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        notes.Remove(note);
                }
            }
        }

        void SaveCurrentNote(string key)
        {
            try
            {
                SetPlaying(false);
                Sample();
                string clip = WorkbenchPreviewNotes.AssetKey(_clip);
                if (_clip && string.IsNullOrEmpty(clip))
                {
                    _notice = Loc.T("Save the animation clip as an asset before adding a note.");
                    return;
                }
                WorkbenchPreviewNotes.instance.Add(new WorkbenchPreviewNotes.Note
                {
                    avatar = key,
                    text = _noteDraft.Trim(),
                    clip = clip,
                    checkpoint = WorkbenchPreviewNotes.AssetKey(_selectedCheckpoint),
                    visibleParts = _live.VisibleParts.ToArray(),
                    enabledRenderers = _live.EnabledRenderers.ToArray(),
                    shapeWeights = _noteShapeWeights?.ToArray() ?? _live.BaseShapeWeights(),
                    orbit = _orbit,
                    centre = _centre,
                    radius = _radius,
                    time = _time,
                    pose = _pose,
                    lighting = _lighting
                });
                _noteDraft = null;
                _notice = null;
            }
            catch (Exception ex)
            {
                _notice = Loc.F("The note could not be saved ({0}).", ex.GetType().Name);
            }
        }

        void OpenNote(WorkbenchPreviewNotes.Note note)
        {
            var clip = WorkbenchPreviewNotes.FindAsset<AnimationClip>(note.clip);
            var checkpoint = WorkbenchPreviewNotes.FindAsset<GameObject>(note.checkpoint);
            if ((!string.IsNullOrEmpty(note.clip) && (!clip || !WorkbenchPreviewRig.IsSafeClip(clip))) ||
                (!string.IsNullOrEmpty(note.checkpoint) && (!checkpoint || !WorkbenchCheckpoints.List(_root).Contains(checkpoint))))
            {
                _notice = Loc.T("This note refers to a clip or checkpoint that is unavailable.");
                return;
            }

            SetPlaying(false);
            WorkbenchCheckpoints.Pin(_root, checkpoint);
            _clip = clip;
            _centre = note.centre;
            _orbit = note.orbit;
            _radius = Mathf.Clamp(note.radius, 0.025f, 1000f);
            _time = Mathf.Clamp01(note.time);
            _pose = note.pose;
            _lighting = note.lighting;
            _noteVisibleParts = note.visibleParts;
            _noteEnabledRenderers = note.enabledRenderers;
            _noteShapeWeights = note.shapeWeights;
            _sampleDirty = true;
            _comparisonOpen = true;
            _scroll = Vector2.zero;
            _notice = null;
            _repaint?.Invoke();
        }
    }
}

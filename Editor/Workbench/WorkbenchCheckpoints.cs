using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchCheckpoints
    {
        string _name = "";
        string _status;
        Transform _root;
        GameObject _compared;
        IReadOnlyList<Change> _changes;
        IReadOnlyList<GameObject> _options;
        int _optionsVersion = -1;
        bool _saveOpen = true;
        bool _compareOpen = true;

        internal void Draw(Transform root)
        {
            if (_root != root)
            {
                _root = root;
                _optionsVersion = -1;
                _changes = null;
                _status = null;
            }
            string id = AvatarId(root);
            if (id == null)
            {
                EditorGUILayout.HelpBox(Loc.T("Save the avatar in a scene before making a checkpoint."), MessageType.Info);
                return;
            }
            if (StudioGUI.Card(ref _saveOpen, Loc.T("Save a checkpoint")))
            {
                EditorGUILayout.LabelField(Loc.T("Save the hierarchy and copies of materials, animations and expression assets. Meshes, textures and shaders stay linked."), EditorStyles.wordWrappedLabel);
                _name = EditorGUILayout.TextField(Loc.T("Checkpoint name"), _name);
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(_name) || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(Loc.T("Save checkpoint"))) Attempt(() =>
                    {
                        var prefab = Capture(root, _name);
                        Pin(root, prefab);
                        _name = "";
                        _changes = null;
                        _status = Loc.F("Saved {0} as the preview baseline.", Title(prefab));
                    });
            }
            StudioGUI.EndCard();

            if (StudioGUI.Card(ref _compareOpen, Loc.T("Review checkpoint changes"))) DrawCompare(root);
            StudioGUI.EndCard();
            if (!string.IsNullOrEmpty(_status)) EditorGUILayout.HelpBox(_status, MessageType.None);
        }

        void DrawCompare(Transform root)
        {
            if (_optionsVersion != Version || _options == null || _options.Any(item => item == null))
            {
                _options = List(root);
                _optionsVersion = Version;
            }
            var pinned = GetPinned(root);
            var names = new List<string> { Loc.T("No baseline") };
            names.AddRange(_options.Select(Title));
            int index = _options.ToList().IndexOf(pinned) + 1;
            int selection = EditorGUILayout.Popup(Loc.T("Compare with"), index, names.ToArray());
            if (selection != index)
            {
                pinned = selection == 0 ? null : _options[selection - 1];
                Pin(root, pinned);
                _changes = null;
            }

            if (pinned == null) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(Loc.T("Check changes"))) Attempt(() =>
                {
                    _changes = Compare(root, pinned);
                    _compared = pinned;
                });
                if (GUILayout.Button(Loc.T("Select prefab"))) EditorGUIUtility.PingObject(pinned);
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(Loc.T("Restore as scene copy")) && StudioDialog.Ask(Loc.T("Restore as a copy"),
                    Loc.T("Put a new copy of this checkpoint beside this avatar?"), Loc.T("Restore copy"), Loc.T("Cancel")))
                    Attempt(() =>
                    {
                        var copy = RestoreCopy(root, pinned);
                        Selection.activeGameObject = copy;
                        _status = Loc.T("Restored a new scene copy. Use Undo to remove it.");
                    });
            if (_compared != pinned || _changes == null) return;
            if (_changes.Count == 0) EditorGUILayout.LabelField(Loc.T("No changes found in the checked settings."), EditorStyles.wordWrappedLabel);
            foreach (var change in _changes)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUILayout.VerticalScope())
                    {
                        EditorGUILayout.LabelField(change.Label, EditorStyles.wordWrappedLabel);
                        if (change.Before != null) EditorGUILayout.LabelField(Loc.F("Saved: {0}    Current: {1}", change.Before, change.Current), EditorStyles.wordWrappedMiniLabel);
                    }
                    if (!change.CanRestore) continue;
                    using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                        if (!GUILayout.Button(Loc.T("Restore"), GUILayout.Width(68))) continue;
                    Attempt(() =>
                    {
                        Apply(root, pinned, change);
                        _changes = Compare(root, pinned);
                        _status = Loc.T("Restored the selected setting. Use Undo to revert it.");
                    });
                    break;
                }
            }
        }

        void Attempt(Action action)
        {
            _status = null;
            try { action(); }
            catch (Exception e) { _status = e.Message; }
        }
    }
}

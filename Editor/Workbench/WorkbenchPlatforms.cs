using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPlatforms : IDisposable
    {
        Transform _pc, _quest;
        string _pairKey, _message;
        bool _disposed, _pending, _messageError;
        bool _pairOpen = true, _buildOpen, _fixOpen, _outfitOpen;
        int _selectionVersion;

        internal WorkbenchPlatforms()
        {
            AvistryContext.AvatarChanged += OnAvatarChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.quitting += Dispose;
            Undo.undoRedoPerformed += OnUndoRedo;
        }

        internal void Draw(Transform root, Action repaint)
        {
            if (_disposed) return;
            if (root != _pc) SelectPc(root);
            if (root == null)
            {
                EditorGUILayout.HelpBox(Loc.T("Choose an avatar to compare platforms or check an outfit."), MessageType.Info);
                return;
            }

            using (new EditorGUI.DisabledScope(_pending || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if (StudioGUI.Card(ref _pairOpen, Loc.T("PC and Quest pair"), _quest == null ? null : _quest.name))
                    DrawPair(repaint);
                StudioGUI.EndCard();
                if (StudioGUI.Card(ref _buildOpen, Loc.T("Processed avatar preview")))
                    DrawBuildPreview(repaint);
                else if (_build != null)
                    Schedule(CloseBuildPreview, repaint);
                StudioGUI.EndCard();
                if (StudioGUI.Card(ref _fixOpen, Loc.T("Quest fix queue")))
                    DrawQuestQueue(repaint);
                StudioGUI.EndCard();
                if (StudioGUI.Card(ref _outfitOpen, Loc.T("Outfit performance")))
                    DrawOutfits(repaint);
                StudioGUI.EndCard();
            }
            if (_pending) GUILayout.Label(Loc.T("Working…"), StudioGUI.Hint);
            if (!string.IsNullOrEmpty(_message))
                EditorGUILayout.HelpBox(_message, _messageError ? MessageType.Warning : MessageType.Info);
        }

        void OnAvatarChanged() => SelectPc(AvistryContext.CurrentAvatar);

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) InvalidateSelection();
        }

        void OnUndoRedo() => InvalidateSelection();

        void SelectPc(Transform root)
        {
            _pc = root;
            _quest = null;
            _pairKey = null;
            if (SavedSceneId(root, out var savedId))
            {
                _pairKey = "Avistry.Workbench.Pair." + savedId;
                string target = EditorUserSettings.GetConfigValue(_pairKey);
                if (!string.IsNullOrEmpty(target) && GlobalObjectId.TryParse(target, out var id)
                    && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is GameObject go
                    && ValidPair(_pc, go.transform))
                    _quest = go.transform;
            }
            InvalidateSelection();
        }

        void SelectQuest(Transform root)
        {
            if (root != null && !ValidPair(_pc, root))
            {
                SetMessage(Loc.T("Choose a separate avatar with a VRChat descriptor in an open scene."), error: true);
                return;
            }
            _quest = root;
            if (!string.IsNullOrEmpty(_pairKey))
                EditorUserSettings.SetConfigValue(_pairKey, SavedSceneId(root, out var other) ? other.ToString() : "");
            InvalidateSelection();
        }

        static bool SavedSceneId(Transform root, out GlobalObjectId id)
        {
            id = default;
            if (!IsSceneAvatar(root) || string.IsNullOrEmpty(root.gameObject.scene.path)) return false;
            id = GlobalObjectId.GetGlobalObjectIdSlow(root.gameObject);
            return id.targetObjectId != 0;
        }

        void InvalidateSelection()
        {
            _selectionVersion++;
            _pair = null;
            _sourceFit = _targetFit = null;
            _fit.Clear();
            _questQueue = null;
            _outfits = null;
            CloseBuildPreview();
            _message = null;
        }

        static bool ValidPair(Transform pc, Transform quest) => IsSceneAvatar(pc) && IsSceneAvatar(quest)
            && !pc.IsChildOf(quest) && !quest.IsChildOf(pc);

        static bool IsSceneAvatar(Transform root) => root != null
            && root.gameObject.scene.IsValid() && root.gameObject.scene.isLoaded
            && !EditorSceneManager.IsPreviewScene(root.gameObject.scene)
            && PrefabStageUtility.GetPrefabStage(root.gameObject) == null
            && !EditorUtility.IsPersistent(root) && Vrc.DescriptorOn(root) != null;

        void Schedule(Action operation, Action repaint)
        {
            if (_pending || _disposed) return;
            _pending = true;
            _message = null;
            int version = _selectionVersion;
            EditorApplication.delayCall += () =>
            {
                try
                {
                    if (!_disposed && version == _selectionVersion && !EditorApplication.isPlayingOrWillChangePlaymode)
                        operation();
                }
                catch (Exception e)
                {
                    SetMessage(e.Message, error: true);
                }
                finally
                {
                    _pending = false;
                    if (!_disposed) repaint?.Invoke();
                }
            };
        }

        void SetMessage(string text, bool error = false)
        {
            _message = text;
            _messageError = error;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AvistryContext.AvatarChanged -= OnAvatarChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            EditorApplication.quitting -= Dispose;
            Undo.undoRedoPerformed -= OnUndoRedo;
            InvalidateSelection();
        }
    }
}

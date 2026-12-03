using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Avistry.Textures
{
    [Serializable]
    internal sealed class AvatarWorkbenchView : IModuleView
    {
        static readonly string[] PageIds = { "preview", "checkpoints", "motion", "platforms", "assets", "helper" };

        [SerializeField] int _page;
        [NonSerialized] IModuleHost _host;
        [NonSerialized] WorkbenchPreview _preview;
        [NonSerialized] WorkbenchCheckpoints _checkpoints;
        [NonSerialized] WorkbenchAssets _assets;
        [NonSerialized] WorkbenchMotion _motion;
        [NonSerialized] WorkbenchPlatforms _platforms;
        [NonSerialized] Vector2 _scroll;

        public string Page => PageIds[Mathf.Clamp(_page, 0, PageIds.Length - 1)];
        public string Focus => null;

        public void Activate(IModuleHost host)
        {
            _host = host;
            AvistryContext.AvatarChanged += Repaint;
            EditorApplication.hierarchyChanged += Repaint;
            Undo.undoRedoPerformed += Repaint;
        }

        public void Deactivate()
        {
            AvistryContext.AvatarChanged -= Repaint;
            EditorApplication.hierarchyChanged -= Repaint;
            Undo.undoRedoPerformed -= Repaint;
            ReleasePreview();
            ReleaseOtherViews();
            _checkpoints = null;
            _assets = null;
            _host = null;
        }

        public void Apply(string page, string focus)
        {
            int index = Array.IndexOf(PageIds, page);
            if (index < 0 || _page == index) return;
            _preview?.Suspend();
            ReleaseOtherViews();
            _page = index;
            _scroll = Vector2.zero;
        }

        public void OnGUI(Rect rect)
        {
            GUILayout.BeginArea(rect);
            try
            {
                GUILayout.Space(6);
                using (new EditorGUILayout.HorizontalScope(EditorStyles.inspectorDefaultMargins))
                {
                    int current = Mathf.Clamp(_page, 0, PageIds.Length - 1);
                    var pages = new[]
                    {
                        new GUIContent(Loc.T("Preview")),
                        new GUIContent(Loc.T("Checkpoints")),
                        new GUIContent(Loc.T("Motion")),
                        new GUIContent(Loc.T("PC and Quest")),
                        new GUIContent(Loc.T("Assets")),
                        new GUIContent(Loc.T("Helper plans"))
                    };
                    int next = StudioGUI.Segmented(current, pages);
                    if (next != current) _host?.Navigate(AvatarWorkbenchModule.Id, PageIds[next]);
                }

                var avatar = AvistryContext.CurrentAvatar;
                if (!IsSceneAvatar(avatar))
                {
                    ReleasePreview();
                    ReleaseOtherViews();
                    _checkpoints = null;
                    using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
                    {
                        var selected = Selection.activeTransform;
                        bool useSelection = StudioGUI.EmptyState(Loc.T("Choose an avatar"),
                            Loc.T("Use the top bar or select an avatar root in the Hierarchy."), Loc.T("Use selection"),
                            IsSceneAvatar(selected) ? null : Loc.T("Select your avatar in the Hierarchy first."));
                        if (useSelection)
                            AvistryContext.SetCurrentAvatar(AvistryContext.AvatarRootOf(selected) ?? selected);
                    }
                    return;
                }

                if (Page == "preview")
                {
                    (_preview ??= new WorkbenchPreview()).Draw(avatar, Repaint);
                    return;
                }

                using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
                {
                    _scroll = scroll.scrollPosition;
                    using (new EditorGUILayout.VerticalScope(EditorStyles.inspectorDefaultMargins))
                    {
                        switch (Page)
                        {
                            case "checkpoints": (_checkpoints ??= new WorkbenchCheckpoints()).Draw(avatar); break;
                            case "motion": (_motion ??= new WorkbenchMotion()).Draw(avatar, Repaint); break;
                            case "platforms": (_platforms ??= new WorkbenchPlatforms()).Draw(avatar, Repaint); break;
                            case "assets": (_assets ??= new WorkbenchAssets()).Draw(avatar); break;
                            case "helper": WorkbenchHelperPlans.Draw(avatar); break;
                        }
                    }
                }
            }
            finally { GUILayout.EndArea(); }
        }

        void Repaint() => _host?.Repaint();

        void ReleasePreview()
        {
            _preview?.Dispose();
            _preview = null;
        }

        void ReleaseOtherViews()
        {
            _motion?.Dispose();
            _motion = null;
            _platforms?.Dispose();
            _platforms = null;
        }

        static bool IsSceneAvatar(Transform root) => root != null && !EditorUtility.IsPersistent(root)
            && root.gameObject.scene.IsValid() && root.gameObject.scene.isLoaded
            && !EditorSceneManager.IsPreviewScene(root.gameObject.scene)
            && PrefabStageUtility.GetPrefabStage(root.gameObject) == null;
    }
}

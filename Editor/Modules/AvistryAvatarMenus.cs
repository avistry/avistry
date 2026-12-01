using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Right-click an avatar in the Hierarchy to open a module on it, and grey out Tools > Avistry entries for
    // modules that are switched off in the Modules window.
    internal static class AvistryAvatarMenus
    {
        internal const string SwitchesItem = "GameObject/Avistry/Show switches and toggles";
        internal const string PerformanceItem = "GameObject/Avistry/Check performance";
        internal const string UploadItem = "Tools/Avistry/Before you upload";
        internal const string UploadItemHierarchy = "GameObject/Avistry/Before you upload";

        // The avatar the selection belongs to, or null when something else is selected.
        static Transform SelectedAvatar()
        {
            var go = Selection.activeGameObject;
            if (go == null || EditorUtility.IsPersistent(go)) return null;
            return AvistryContext.AvatarRootOf(go.transform);
        }

        static bool On(string id)
        {
            var m = ModuleRegistry.Find(id);
            return m != null && m.Available && ModuleRegistry.IsEnabled(id);
        }

        [MenuItem(SwitchesItem, false, 22)]
        static void ShowSwitches()
        {
            AvistryContext.SetCurrentAvatar(SelectedAvatar());
            FeaturesWindow.Open(null, null);
        }

        [MenuItem(SwitchesItem, true)]
        static bool ShowSwitchesValid()
        {
            var r = SelectedAvatar();
            return r != null && Vrc.DescriptorOn(r) != null && On(AvistryContext.Features);
        }

        [MenuItem(PerformanceItem, false, 23)]
        static void CheckPerformance()
        {
            AvistryContext.SetCurrentAvatar(SelectedAvatar());
            PerformanceWindow.Open();
        }

        [MenuItem(PerformanceItem, true)]
        static bool CheckPerformanceValid() => SelectedAvatar() != null && On(AvistryContext.Performance);

        [MenuItem("Tools/Avistry/Animations & Toggles", true)]
        static bool FeaturesMenuValid() => On(AvistryContext.Features);

        [MenuItem("Tools/Avistry/Performance", true)]
        static bool PerformanceMenuValid() => On(AvistryContext.Performance);

        [MenuItem(UploadItem, false, 23)]
        static void OpenUploadCheck() => AvistryShellWindow.OpenModule(AvistryContext.UploadCheck, null)?.UploadCheck.Queue();

        // Priority 24 keeps it below the entries at 20 to 23 in the same menu.
        [MenuItem(UploadItemHierarchy, false, 24)]
        static void CheckBeforeUpload()
        {
            var root = SelectedAvatar();
            bool same = root == AvistryContext.CurrentAvatar;
            AvistryContext.SetCurrentAvatar(root);
            var shell = AvistryShellWindow.OpenModule(AvistryContext.UploadCheck, null);
            if (same) shell?.UploadCheck.Queue();
        }

        [MenuItem(UploadItemHierarchy, true)]
        static bool CheckBeforeUploadValid() => SelectedAvatar() != null;
    }
}

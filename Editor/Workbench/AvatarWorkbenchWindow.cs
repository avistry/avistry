using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class AvatarWorkbenchWindow : AvistryShellWindow
    {
        protected override string HomeModule => AvatarWorkbenchModule.Id;
        protected override Vector2 MinSize => new Vector2(480f, 450f);

        [MenuItem("Tools/Avistry/Avatar workbench", false, 22)]
        internal static void OpenWindow() => OpenModule(AvatarWorkbenchModule.Id, typeof(AvatarWorkbenchWindow));

        [MenuItem("Tools/Avistry/Avatar workbench", true)]
        static bool CanOpen() => ModuleRegistry.IsEnabled(AvatarWorkbenchModule.Id);
    }
}

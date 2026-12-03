using UnityEditor;

namespace Avistry.Textures
{
    [InitializeOnLoad]
    internal sealed class AvatarWorkbenchModule : IAvistryModule
    {
        internal const string Id = "workbench";

        static AvatarWorkbenchModule() => ModuleRegistry.Register(new AvatarWorkbenchModule());

        string IAvistryModule.Id => Id;
        public string Name => Loc.T("Avatar workbench");
        public string Summary => Loc.T("Compare avatar versions, test motion and outfits, and prepare PC and Quest.");
        public string FootprintNote => Loc.T("Tools can make working copies when you ask.");
        public ModuleFootprint Footprint => ModuleFootprint.Nothing;
        public bool AlwaysOn => false;
        public bool Available => true;
        public void Open() => AvatarWorkbenchWindow.OpenWindow();
    }
}

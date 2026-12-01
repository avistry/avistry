using UnityEditor;

namespace Avistry.Textures
{
    [InitializeOnLoad]
    internal sealed class TexturesModule : IAvistryModule
    {
        static TexturesModule()
        {
            ModuleRegistry.Register(new TexturesModule());
        }

        public string Id => "textures";
        public string Name => Loc.T("Textures");
        public string Summary => Loc.T("Recolour, paint on layers and bake maps for your avatar's textures.");
        public string FootprintNote => Loc.T("Adds nothing to your upload. Saves new textures and materials only.");
        public ModuleFootprint Footprint => ModuleFootprint.Nothing;
        public bool AlwaysOn => true;
        public bool Available => true;

        public void Open() => AvatarTextureWindow.Open();
    }
}

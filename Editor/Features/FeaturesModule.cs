using UnityEditor;

namespace Avistry.Textures
{
    [InitializeOnLoad]
    internal sealed class FeaturesModule : IAvistryModule
    {
        static FeaturesModule() => ModuleRegistry.Register(new FeaturesModule());

        public string Id => "features";
        public string Name => Loc.T("Animations & Toggles");
        public string Summary => Loc.T("See every switch, slider and menu item on your avatar, hide the ones you do not want and check what is wrong.");
        public string FootprintNote => Loc.T("Reading changes nothing. When you hide or remove a switch, Avistry saves copies of your menu, value and animator files and your avatar uses those. Your originals stay as they are.");
        public ModuleFootprint Footprint => ModuleFootprint.AddsToAvatar;
        public bool AlwaysOn => false;
        public bool Available => Vrc.Available;

        public void Open() => FeaturesWindow.Open(null, null);
    }
}

using UnityEngine;

namespace Avistry.Textures
{
    // Test hook for the hand-off from Save as colour version to the Create tab. It runs what the toast's
    // Make a switch button runs, without the navigation, so no Animations & Toggles window has to open.
    partial class AvatarTextureWindow
    {
        internal int AutoColourSwitchPairs() => _lastSwitchPairs == null ? 0 : _lastSwitchPairs.Count;

        internal Component AutoColourSwitchDescriptor() => _lastSwitchDescriptor;

        internal string AutoColourVersionToSwitch() =>
            PrepareColourSwitch() ? null : "No colour version with a VRChat avatar was saved yet.";
    }
}

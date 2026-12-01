using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        bool UnsavedForUpdate => hasUnsavedChanges || (_unsaved && _recipe != null && _recipe.layers.Count > 0);

        // Installing an update reloads every script, so edits that only live in an open window would be lost.
        internal static bool AnyUnsavedEdits()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>())
                if (w != null && !w._automationSandbox && w.UnsavedForUpdate) return true;
            return false;
        }

        internal static void SaveDraftsForUpdate()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>())
                if (w != null && !w._automationSandbox && w.UnsavedForUpdate) w.SaveEditAsset();
        }
    }
}

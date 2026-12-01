using UnityEngine;

namespace Avistry.Textures
{
    // Holds the Textures window's module shell outside the window, so the window's Undo snapshots never touch
    // navigation. Created with HideFlags.HideAndDontSave by the Textures window and destroyed with it.
    internal sealed class ModuleShellState : ScriptableObject
    {
        [SerializeField] ModuleShell _shell = new ModuleShell();

        internal ModuleShell Shell => _shell ??= new ModuleShell();

        internal static ModuleShellState Create()
        {
            var s = CreateInstance<ModuleShellState>();
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }
    }
}

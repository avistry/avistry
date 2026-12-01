using System.Collections.Generic;
using System.Linq;

namespace Avistry.Textures
{
    // Test hooks for the round 2 core Textures changes: kept layers listed from Library, the other-avatar note and
    // the tool hint. Each one runs the same code the window runs.
    partial class AvatarTextureWindow
    {
        // The parts the kept copies belong to, newest first.
        internal List<string> AutoKeptParts()
        {
            _keptStamp = -1;
            RefreshKeptLayers();
            return ListAutosaves().Select(k => k.renderer.name).ToList();
        }

        internal string AutoOpenKept(int index)
        {
            var list = ListAutosaves();
            if (index < 0 || index >= list.Count) return "There are " + list.Count + " kept copies.";
            OpenKeptLayers(list[index]);
            AutoSettle();
            return null;
        }

        // The sentence the Pick tab shows when the loaded part is on another avatar than the shared one, or null.
        internal string AutoOtherAvatarNote()
        {
            _otherNoteStamp = -1;
            return OtherAvatarNote();
        }

        // None, Decals or FaceShadow: what the simple Pick tab hints at for the loaded texture.
        internal string AutoToolHint()
        {
            _toolHintStamp = -1;
            RefreshToolHint();
            return _toolHint.ToString();
        }

        internal void AutoShowToolHint() { RefreshToolHint(); ShowToolHint(); AutoSettle(); }

        internal int AutoSceneAvatarCount() { _sceneAvatarsStamp = -1; return SceneAvatarList().Count; }
    }
}

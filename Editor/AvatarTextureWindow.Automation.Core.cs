using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for the core Textures window: the kept copy of unsaved layers, the layer menu, the save follow-ups,
    // the avatar's parts and the keys. Each one runs the same code the window runs.
    partial class AvatarTextureWindow
    {
        // Writes the kept copy now instead of after the usual wait. Returns null when the files are there.
        internal string AutoAutosaveNow()
        {
            if (!AutosaveTarget(out var meta)) return "The target is not a project texture, so nothing is kept.";
            AutosaveWrite();
            string name = AutosaveName(meta);
            return File.Exists(Path.Combine(AutosaveFolder, name + ".json")) && File.Exists(Path.Combine(AutosaveFolder, name + ".recipe")) ? null
                : "The kept copy was not written.";
        }

        // One pass of the timer: saves, drafts and Start fresh clear the kept copy here.
        internal void AutoAutosaveTick() => AutosaveTick();

        internal string AutoAutosaveName() => AutosaveTarget(out var meta) ? AutosaveName(meta) : null;

        internal string AutoAutosaveFolder => AutosaveFolder;

        // The layer count of the copy the Panel would offer, or -1 when it offers none.
        internal int AutoAutosaveOffer()
        {
            RefreshAutosaveOffer();
            return _autosaveOffer != null ? _autosaveOffer.layers : -1;
        }

        internal string AutoRecover() { var problem = RecoverAutosave(); AutoSettle(); return problem; }

        internal void AutoDiscardAutosave() { DiscardAutosave(); AutoSettle(); }

        // item is one of: rename, duplicate, delete, mergeDown, clip, selectPieces, limitToSelection, opacity25 ... opacity100,
        // maskShow, maskHide. text is the new name for rename.
        internal string AutoLayerMenu(string layerId, string item, string text)
        {
            var layer = _recipe?.layers.Find(l => l != null && l.id == layerId);
            if (layer == null) return "No layer has that id.";
            if (item == "rename" && text != null) { RenameLayer(layerId, text); AutoSettle(); return null; }
            var entry = LayerMenuItems(layer).Find(x => x.id == item);
            if (entry == null) return "The menu has no entry '" + item + "' for this layer.";
            if (!entry.enabled) return "The entry '" + item + "' is disabled for this layer.";
            entry.run();
            AutoSettle();
            return null;
        }

        internal List<string> AutoLayerMenuIds(string layerId)
        {
            var layer = _recipe?.layers.Find(l => l != null && l.id == layerId);
            var ids = new List<string>();
            if (layer != null) foreach (var item in LayerMenuItems(layer)) if (item.enabled) ids.Add(item.id);
            return ids;
        }

        internal void AutoToggleSolo(string layerId) { ToggleLayerSolo(layerId); AutoSettle(); }

        internal bool AutoSoloActive => SoloActive;

        internal string AutoRenamingLayerId => _renameLayerId;

        internal string AutoChangeSavedLayers()
        {
            var edit = LastBakeFiles.edit;
            if (edit == null) return "There is no saved edit to open.";
            OpenSavedEdit(edit);
            AutoSettle();
            return null;
        }

        internal string AutoUseOriginal() { var problem = UseOriginalMaterial(OriginalSourceEdit()); AutoSettle(); return problem; }

        internal bool AutoCanUseOriginal => CanUseOriginal(OriginalSourceEdit());

        // Picks one of the buttons the empty Pick tab offers for the avatar picked in another module (0 is the big one).
        internal string AutoPickAvatarPart(int index)
        {
            RefreshAvatarParts();
            if (_avatarPartsRoot == null) return "No avatar is offered.";
            if (index < 0 || index >= _avatarParts.Count) return "The avatar offers " + _avatarParts.Count + " part(s).";
            SetRendererChecked(_avatarParts[index]);
            AutoSettle();
            return null;
        }

        internal List<Renderer> AutoAvatarParts() { RefreshAvatarParts(); return new List<Renderer>(_avatarParts); }

        // Feeds a key press through the same handlers OnGUI uses. Returns true when a handler used it.
        internal bool AutoSendKey(KeyCode key, EventModifiers modifiers)
        {
            var e = new Event
            {
                type = EventType.KeyDown, keyCode = key, modifiers = modifiers,
            };
            HandleShortcuts(e);
            HandleSelectKeys(e);
            HandleLayerCommands(e);
            AutoSettle();
            return e.type == EventType.Used;
        }
    }
}

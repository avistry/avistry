using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for the Colour and Save work. Each one runs the code the matching button runs.
    partial class AvatarTextureWindow
    {
        internal string AutoRecolour(float hue, float saturation, float brightness)
        {
            if (_material == null || !Recolour.Supports(_material)) return "The picked material is not a Poiyomi or lilToon material.";
            if (_rcSessionFor != _material) StartRecolourSession();
            UnityEditor.Undo.RecordObject(this, "Recolour");
            _rc.hue = hue; _rc.saturation = saturation; _rc.brightness = brightness;
            ApplyRecolour();
            FinalizeRecolourIfIdle();
            AutoSettle();
            return null;
        }

        internal string AutoRecolourScope(int scope)
        {
            if (_material == null) return "No material.";
            if (_rcSessionFor != _material) StartRecolourSession();
            SetRecolourMaterialScope((RecolourMaterialScope)scope);
            AutoSettle();
            return null;
        }

        internal List<Material> AutoRecolourIncluded() => _rcEntries.Where(e => e.material != null).Select(e => e.material).ToList();

        internal string AutoLeftOut(Material m) => RecolourLeftOut(m);

        internal string AutoIncludeRecolour(Material m, bool on) { SetRecolourIncluded(m, on); AutoSettle(); return null; }

        internal string AutoSaveColourVersion()
        {
            string why = SaveColourVersion();
            AutoSettle();
            return why;
        }

        internal string AutoRecolourToTexture(out bool closeMatch)
        {
            string why = RecolourIntoTexture(out closeMatch);
            AutoSettle();
            return why;
        }

        internal void AutoResetRecolour() { ResetRecolour(); AutoSettle(); }

        internal bool AutoToastUndoOffered => _toastShowUndo && !string.IsNullOrEmpty(_toastText) && UnityEditor.EditorApplication.timeSinceStartup <= _toastUntil;

        // The same call the toast's Undo button makes.
        internal void AutoToastUndo() { UndoFromToast(); AutoSettle(); }

        internal string AutoSaveMemoryNote(out float newMb, out bool originalStillUsed) => SaveMemoryNote(out newMb, out originalStillUsed);

        internal bool AutoUnlockHere() => UnlockForFeature(_material, "test");
    }
}

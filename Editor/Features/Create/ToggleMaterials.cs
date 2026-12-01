using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Material side of a toggle: values are only ever animated on Avistry's own editable copies, never on an original.
    internal static class ToggleMaterials
    {
        // Returns the editable material in the slot (making the "_ats" copy first when the slot still holds an original).
        // The copy replaces the original on every part that used it, under Undo.
        internal static Material EnsureCopy(Renderer r, int slot, out string error)
        {
            error = null;
            if (r == null) { error = Loc.T("The part is gone."); return null; }
            var mats = r.sharedMaterials;
            if (slot < 0 || slot >= mats.Length || mats[slot] == null) { error = Loc.F("'{0}' has no material in slot {1}.", r.name, slot + 1); return null; }
            var m = mats[slot];
            if (!Exporter.IsToolCopy(m))
            {
                var users = TargetResolver.FindMaterialUsers(TargetResolver.AvatarRoot(r), m);
                string path = Exporter.CopyMaterial(m, users, () => true);
                m = path == null ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null) { error = Loc.F("Could not make an editable copy of '{0}'.", mats[slot].name); return null; }
            }
            if (ShaderProfiles.Detect(m.shader) == ShaderFamily.Poiyomi && MaterialWriter.IsPoiyomiLocked(m) && !MaterialWriter.UnlockPoiyomi(new[] { m }))
                error = Loc.F("'{0}' is still locked. Unlock it in the Poiyomi inspector, then try again.", m.name);
            return m;
        }

        // Makes copies, turns on the shader switches the value needs and marks Poiyomi properties as Animated.
        internal static bool Prepare(IEnumerable<MaterialValueTarget> targets, List<string> notes, out string error)
        {
            error = null;
            var done = new HashSet<Material>();
            foreach (var t in targets)
            {
                var m = EnsureCopy(t.renderer, t.slot, out error);
                if (m == null) return false;
                if (error != null) return false;
                Undo.RecordObject(m, Loc.T("Prepare material"));
                foreach (string toggle in t.switchOn)
                    if (m.HasProperty(toggle) && m.GetFloat(toggle) < 0.5f) m.SetFloat(toggle, 1f);
                if (ShaderProfiles.Detect(m.shader) == ShaderFamily.Poiyomi && !MaterialWriter.IsPoiyomiLocked(m))
                {
                    if (!m.HasProperty(t.property)) { notes.Add(Loc.F("'{0}' has no property {1}.", m.name, t.property)); continue; }
                    if (!PoiyomiAnimationSettings.IsMarked(m, t.property))
                    {
                        PoiyomiAnimationSettings.Mark(m, t.property);
                        notes.Add(Loc.F("Marked {0} as Animated on {1}.", t.property, m.name));
                    }
                }
                EditorUtility.SetDirty(m);
                done.Add(m);
            }
            foreach (var m in done) AssetDatabase.SaveAssetIfDirty(m);
            return true;
        }
    }
}

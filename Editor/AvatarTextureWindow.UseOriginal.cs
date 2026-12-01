using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // "Use the original again": puts the material an edit was made from back on the avatar, in place of the saved copy.
    // The saved copy and its files stay in the project; this only changes which material the avatar uses.
    partial class AvatarTextureWindow
    {
        // Shown only while the avatar wears a material other than the one the edit started from. The saved copy of
        // that edit counts as the one being replaced, so another material is never swapped by mistake.
        bool CanUseOriginal(TextureRecipe edit) => edit != null && edit.sourceMaterial != null && _material != null && _renderer != null &&
            edit.sourceMaterial != _material && (edit.bakedMaterial == null || edit.bakedMaterial == _material);

        TextureRecipe OriginalSourceEdit() => LastBakeFiles.edit != null && _savedBlockVisible ? LastBakeFiles.edit : _editThatMadeTexture;

        void DrawUseOriginalButton(TextureRecipe edit)
        {
            if (!CanUseOriginal(edit)) return;
            StudioGUI.Count("save.useOriginal");
            var content = new GUIContent(Loc.T("Use the original again"),
                Loc.F("Put ‘{0}’ back on your avatar instead of the saved copy. The saved files stay in your project. Ctrl+Z undoes it.", edit.sourceMaterial.name));
            if (GUILayout.Button(content, EditorStyles.miniButton))
                EditorApplication.delayCall += () => { if (this != null) UseOriginalMaterial(edit); };
        }

        static int SwapMaterialOnAvatar(Transform root, Material from, Material to)
        {
            int swapped = 0;
            foreach (var user in TargetResolver.FindMaterialUsers(root, from))
            {
                if (user.renderer == null) continue;
                var materials = user.renderer.sharedMaterials;
                if (user.materialIndex >= materials.Length || materials[user.materialIndex] != from) continue;
                Undo.RecordObject(user.renderer, "Use original material");
                materials[user.materialIndex] = to;
                user.renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(user.renderer);
                swapped++;
            }
            return swapped;
        }

        // Returns null when the original is back, or the reason it is not.
        string UseOriginalMaterial(TextureRecipe edit)
        {
            if (_needsRebuild || !CanUseOriginal(edit)) return "There is no saved copy of the original material to switch from.";
            EndStroke();
            // Layers still open are kept as a draft first, the same as when switching to another part.
            if (!PlanTargetChange("material", out var clearLayers)) return "Cancelled.";
            var from = _material;
            var original = edit.sourceMaterial;
            var root = TargetResolver.AvatarRoot(_renderer);
            int swapped = 0;
            WithTargetUndo("Use original material", () =>
            {
                clearLayers();
                swapped += SwapMaterialOnAvatar(root, from, original);
                // Parts included in the save got their own copies; they go back too.
                var included = edit.includedLayout?.included;
                if (included != null)
                    foreach (var part in included)
                        if (part != null && part.bakedMaterial != null && part.sourceMaterial != null && part.bakedMaterial != part.sourceMaterial)
                            swapped += SwapMaterialOnAvatar(root, part.bakedMaterial, part.sourceMaterial);
                _savedBlockVisible = false;
                _needsRebuild = true;
            });
            if (swapped == 0) return "No part on this avatar used the saved copy.";
            Toast(Loc.F("‘{0}’ is back on your avatar. The saved copy stays in your project.", original.name), MessageType.Info, 6f, Undo.GetCurrentGroup());
            return null;
        }
    }
}

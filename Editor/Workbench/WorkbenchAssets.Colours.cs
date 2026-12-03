using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchAssets
    {
        WorkbenchColourRoles _palette;
        Renderer _colourPart;
        int _colourSlot, _colourProperty, _roleIndex;
        string _newRole = "";
        Color _newColour = Color.white;

        void DrawColours(Transform root)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _palette = (WorkbenchColourRoles)EditorGUILayout.ObjectField(Loc.T("Colour roles"), _palette,
                    typeof(WorkbenchColourRoles), false);
                if (GUILayout.Button(Loc.T("New palette"), GUILayout.ExpandWidth(false))) CreatePalette();
            }
            if (_palette == null) return;

            foreach (var role in _palette.roles)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using var change = new EditorGUI.ChangeCheckScope();
                    string label = EditorGUILayout.DelayedTextField(role.label).Trim();
                    Color colour = EditorGUILayout.ColorField(role.colour);
                    if (change.changed && label.Length > 0 && !_palette.roles.Any(other =>
                        other != role && string.Equals(label, other.label, StringComparison.OrdinalIgnoreCase)))
                        EditPalette(() => { role.label = label; role.colour = colour; });
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _newRole = EditorGUILayout.TextField(Loc.T("Role name"), _newRole);
                _newColour = EditorGUILayout.ColorField(_newColour);
                string name = _newRole.Trim();
                bool canAdd = name.Length > 0 && !_palette.roles.Any(role =>
                    string.Equals(name, role.label, StringComparison.OrdinalIgnoreCase));
                using (new EditorGUI.DisabledScope(!canAdd))
                    if (GUILayout.Button(Loc.T("Add role"), GUILayout.ExpandWidth(false)))
                    {
                        EditPalette(() => _palette.roles.Add(new WorkbenchColourRoles.Role
                            { id = Guid.NewGuid().ToString("N"), label = name, colour = _newColour }));
                        _newRole = "";
                    }
            }

            string owner = WorkbenchColourRoles.SceneId(root.gameObject);
            if (owner == null)
            {
                EditorGUILayout.HelpBox(Loc.T("Save the scene and avatar before assigning roles to its material slots."), MessageType.Info);
                return;
            }

            if (_palette.roles.Count > 0)
            {
                DrawColourAssignment(root, owner);
                DrawColourReview(root);
            }
        }

        void CreatePalette()
        {
            var palette = ScriptableObject.CreateInstance<WorkbenchColourRoles>();
            var path = AssetDatabase.GenerateUniqueAssetPath(Exporter.SaveFolder("Palettes") + "/Outfit colours.asset");
            AssetDatabase.CreateAsset(palette, path);
            if (!EditorUtility.IsPersistent(palette))
            {
                UnityEngine.Object.DestroyImmediate(palette);
                throw new InvalidOperationException(Loc.T("Unity could not save the palette."));
            }
            _palette = palette;
        }

        void DrawColourAssignment(Transform root, string owner)
        {
            var selected = (Renderer)EditorGUILayout.ObjectField(Loc.T("Outfit part"), _colourPart, typeof(Renderer), true);
            _colourPart = selected != null && selected.transform.IsChildOf(root) ? selected : null;
            if (_colourPart == null) return;
            string rendererId = WorkbenchColourRoles.SceneId(_colourPart);
            var materials = _colourPart.sharedMaterials;
            if (rendererId == null || materials.Length == 0) return;

            var labels = materials.Select((material, index) => Loc.F("Slot {0} · {1}", index + 1,
                material == null ? Loc.T("Empty") : material.name)).ToArray();
            _colourSlot = EditorGUILayout.Popup(Loc.T("Material slot"), Mathf.Clamp(_colourSlot, 0, materials.Length - 1), labels);
            var properties = WorkbenchColourRoles.ColourProperties(materials[_colourSlot]);
            if (properties.Length == 0)
            {
                EditorGUILayout.HelpBox(Loc.T("This slot has no editable colour properties."), MessageType.Info);
                return;
            }

            _colourProperty = EditorGUILayout.Popup(Loc.T("Colour property"), Mathf.Clamp(_colourProperty, 0, properties.Length - 1),
                properties);
            string property = properties[_colourProperty];
            int materialIndex = _colourSlot;
            var existing = _palette.slots.Find(slot => slot.avatar == owner && slot.renderer == rendererId &&
                slot.index == materialIndex && slot.property == property);
            int existingIndex = existing == null ? -1 : _palette.roles.FindIndex(role => role.id == existing.role);
            int initialIndex = existingIndex >= 0 ? existingIndex : _roleIndex;
            bool useOverride = existing != null && existing.useOverride;
            using (var changed = new EditorGUI.ChangeCheckScope())
            {
                _roleIndex = EditorGUILayout.Popup(Loc.T("Role"), Mathf.Clamp(initialIndex, 0, _palette.roles.Count - 1),
                    _palette.roles.Select(role => role.label).ToArray());
                useOverride = EditorGUILayout.Toggle(Loc.T("Override for this slot"), useOverride);
                var colour = useOverride ? EditorGUILayout.ColorField(Loc.T("Slot colour"),
                    existing?.colourOverride ?? _palette.roles[_roleIndex].colour) : default;
                bool save = existing != null && changed.changed;
                if (existing == null) save = GUILayout.Button(Loc.T("Assign role"), GUILayout.ExpandWidth(false));
                if (save)
                    EditPalette(() =>
                    {
                        var slot = existing ?? new WorkbenchColourRoles.Slot
                            { avatar = owner, renderer = rendererId, index = materialIndex, property = property };
                        if (existing == null) _palette.slots.Add(slot);
                        slot.role = _palette.roles[_roleIndex].id;
                        slot.useOverride = useOverride;
                        slot.colourOverride = colour;
                    });
            }

            if (existing != null && GUILayout.Button(Loc.T("Remove assignment"), GUILayout.ExpandWidth(false)))
                EditPalette(() => _palette.slots.Remove(existing));
        }

        void DrawColourReview(Transform root)
        {
            if (GUILayout.Button(Loc.T("Review outfit colour changes"), GUILayout.ExpandWidth(false)))
            {
                var changes = _palette.Plan(root, out int stale);
                if (changes.Count == 0)
                {
                    _assetMessage = stale == 0 ? Loc.T("No colour changes to apply.") : Loc.T("No current slots match the saved roles.");
                    return;
                }
                var rows = changes.Select(change => Loc.F("{0} · slot {1} · {2}   {3} → {4}", change.renderer.name,
                    change.index + 1, change.property, "#" + ColorUtility.ToHtmlStringRGBA(change.before),
                    "#" + ColorUtility.ToHtmlStringRGBA(change.after)));
                string review = string.Join("\n", rows);
                if (stale > 0) review += "\n\n" + Loc.F("{0} saved assignments could not be matched.", stale);
                if (StudioDialog.Ask(Loc.T("Apply outfit colours"), review, Loc.T("Save material copies"), Loc.T("Cancel")))
                    _assetMessage = _palette.Apply(root, changes) ? Loc.T("Colour copies assigned. Ctrl+Z restores the slots.")
                        : Loc.T("The avatar changed. Review the colour changes again.");
            }
        }

        void EditPalette(Action change)
        {
            Undo.RecordObject(_palette, Loc.T("Edit colour roles"));
            change();
            EditorUtility.SetDirty(_palette);
        }
    }
}

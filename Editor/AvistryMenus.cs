using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static class AvistryMenus
    {
        const string EditItem = "GameObject/Avistry/Edit textures in Avistry";
        const string FindItem = "Assets/Avistry/Find parts using this texture";
        const string SwitchItem = "GameObject/Avistry/Make a switch for this";

        // The avatar root itself, as opposed to a part inside it. It has no renderer, so it opens Textures on its part list.
        static Transform SelectedAvatarRoot()
        {
            var go = Selection.activeGameObject;
            if (go == null || EditorUtility.IsPersistent(go) || go.GetComponent<Renderer>() != null) return null;
            var root = AvistryContext.AvatarRootOf(go.transform);
            return root == go.transform ? root : null;
        }

        [MenuItem(EditItem, false, 20)]
        static void EditTextures()
        {
            var go = Selection.activeGameObject;
            var root = SelectedAvatarRoot();
            if (root != null)
            {
                AvistryContext.SetCurrentAvatar(root);
                AvatarTextureWindow.Open(false);
                return;
            }
            AvistryContext.RequestEditTexture(go.GetComponent<Renderer>(), null);
        }

        [MenuItem(EditItem, true)]
        static bool EditTexturesValid() => Selection.activeGameObject != null
            && (Selection.activeGameObject.GetComponent<Renderer>() != null || SelectedAvatarRoot() != null);

        // The parts to make a switch for: scene objects inside one avatar, never the avatar itself.
        internal static bool SwitchParts(GameObject[] selected, out Component descriptor, out GameObject[] parts)
        {
            descriptor = null;
            parts = null;
            if (!Vrc.Available || selected == null || selected.Length == 0) return false;
            Transform root = null;
            var list = new List<GameObject>();
            foreach (var go in selected)
            {
                if (go == null || EditorUtility.IsPersistent(go) || !go.scene.IsValid()) return false;
                var r = AvistryContext.AvatarRootOf(go.transform);
                if (r == null || r == go.transform || root != null && r != root) return false;
                root = r;
                list.Add(go);
            }
            descriptor = Vrc.DescriptorOn(root);
            parts = list.ToArray();
            return descriptor != null;
        }

        // A multi-selection runs a GameObject menu item once per object, so only the active one starts it.
        [MenuItem(SwitchItem, false, 21)]
        static void MakeSwitch(MenuCommand command)
        {
            if (command.context != null && command.context != Selection.activeGameObject) return;
            if (!SwitchParts(Selection.gameObjects, out _, out var parts)) return;
            FeaturesView.RequestCreate(parts);
            FeaturesWindow.Open(null, null);
        }

        [MenuItem(SwitchItem, true)]
        static bool MakeSwitchValid() => ModuleRegistry.IsEnabled(AvistryContext.Features) && SwitchParts(Selection.gameObjects, out _, out _);

        [MenuItem(FindItem, false, 2000)]
        static void FindParts()
        {
            var parts = AvistryContext.FindPartsUsing(null, Selection.activeObject as Texture);
            if (parts.Count == 0)
            {
                string none = Loc.T("No part in the open scenes uses this texture.");
                // The Project window that ran the menu shows the result where the user is looking.
                if (EditorWindow.focusedWindow != null) EditorWindow.focusedWindow.ShowNotification(new GUIContent(none), 3);
                else Debug.Log("[Avistry] " + none);
                return;
            }
            Selection.objects = parts.Select(r => (Object)r.gameObject).ToArray();
        }

        [MenuItem(FindItem, true)]
        static bool FindPartsValid() => Selection.activeObject is Texture;
    }
}

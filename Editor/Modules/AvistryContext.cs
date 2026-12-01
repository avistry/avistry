using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Avistry.Textures
{
    // The avatar and part the modules share, so picking one in a module is picked in the others.
    internal static class AvistryContext
    {
        internal const string Textures = "textures", Features = "features", Performance = "performance", Modules = "modules",
            Updates = "updates", UploadCheck = "upload";

        const string SessionKey = "Avistry.CurrentAvatar";
        // Per project, so a restart (which clears SessionState) still opens on the avatar you last worked on.
        const string ProjectKey = "Avistry.CurrentAvatar";

        static Transform _avatar;
        static bool _restored;
        static double _retryAt;

        internal static event Action AvatarChanged;
        internal static event Action<Renderer> PartPicked;
        internal static event Action<Renderer, Material, Texture> EditTextureRequested;

        internal static Transform CurrentAvatar
        {
            get
            {
                // Retried at most once a second: a lookup made before the scene finished loading must not stick.
                if (_avatar == null && (!_restored || EditorApplication.timeSinceStartup >= _retryAt)) Restore();
                return _avatar;
            }
        }

        internal static void SetCurrentAvatar(Transform root)
        {
            _restored = true;
            if (root == _avatar) return;
            _avatar = root;
            try
            {
                string id = root == null ? "" : GlobalObjectId.GetGlobalObjectIdSlow(root.gameObject).ToString();
                SessionState.SetString(SessionKey, id);
                EditorUserSettings.SetConfigValue(ProjectKey, id);
            }
            catch (Exception) { }
            AvatarChanged?.Invoke();
        }

        internal static void RaisePartPicked(Renderer r)
        {
            if (r == null) return;
            var root = AvatarRootOf(r);
            if (root != null) SetCurrentAvatar(root);
            PartPicked?.Invoke(r);
        }

        internal static Transform AvatarRootOf(Component c) => c == null ? null : PerfScan.FindRoot(c.gameObject, requireAvatar: true);

        internal static void RequestEditTexture(Renderer r, Material m, Texture tex = null)
        {
            AvatarTextureWindow.Open(false);
            // The window may be new this frame; raise on the next tick so it has subscribed.
            EditorApplication.delayCall += () => EditTextureRequested?.Invoke(r, m, tex);
        }

        internal static List<Renderer> FindPartsUsing(Transform root, Material m)
        {
            var found = new List<Renderer>();
            if (m == null) return found;
            foreach (var r in Renderers(root))
            {
                foreach (var sm in r.sharedMaterials)
                    if (sm == m) { found.Add(r); break; }
            }
            return found;
        }

        internal static List<Renderer> FindPartsUsing(Transform root, Texture t)
        {
            var found = new List<Renderer>();
            if (t == null) return found;
            foreach (var r in Renderers(root))
            {
                if (UsesTexture(r, t)) found.Add(r);
            }
            return found;
        }

        static bool UsesTexture(Renderer r, Texture t)
        {
            foreach (var sm in r.sharedMaterials)
            {
                if (sm == null || sm.shader == null) continue;
                foreach (var prop in sm.GetTexturePropertyNames())
                    if (sm.GetTexture(prop) == t) return true;
            }
            return false;
        }

        static IEnumerable<Renderer> Renderers(Transform root)
        {
            if (root != null)
            {
                foreach (var r in root.GetComponentsInChildren<Renderer>(true)) yield return r;
                yield break;
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (var go in s.GetRootGameObjects())
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true)) yield return r;
            }
        }

        // The latch stops a slow lookup on every read; a scene opening is when a remembered avatar can start to resolve.
        [InitializeOnLoadMethod]
        static void HookScenes()
        {
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (s, m) => { if (_avatar == null) _restored = false; };
            EditorApplication.delayCall += () => { if (_avatar == null) _restored = false; };
        }

        static void Restore()
        {
            _restored = true;
            _retryAt = EditorApplication.timeSinceStartup + 1.0;
            var go = Resolve(SessionState.GetString(SessionKey, "")) ?? Resolve(EditorUserSettings.GetConfigValue(ProjectKey));
            if (go == null) return;
            _avatar = go.transform;
            AvatarChanged?.Invoke();
        }

        // An object of a scene that was never saved has no stable id; it simply does not resolve.
        static GameObject Resolve(string s)
        {
            try
            {
                if (string.IsNullOrEmpty(s) || !GlobalObjectId.TryParse(s, out var id)) return null;
                return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as GameObject;
            }
            catch (Exception) { return null; }
        }

        // The avatars in the open scenes, for the avatar chip. Needs the VRChat SDK to know what an avatar is.
        internal static List<Transform> SceneAvatars()
        {
            var list = new List<Transform>();
            foreach (var d in Vrc.FindDescriptors())
                if (d != null && !list.Contains(d.transform)) list.Add(d.transform);
            return list;
        }
    }
}

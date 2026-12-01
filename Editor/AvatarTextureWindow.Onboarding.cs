using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        static GUIContent NewToUnityText => new GUIContent(Loc.T(
            "New to Unity? The Hierarchy is the list of everything in your scene: click a part of your avatar there to start. " +
            "Nothing changes your files until you press Save, and Ctrl+Z undoes your edits."));

        static bool? s_newToUnityDismissed;

        static bool NewToUnityDismissed => s_newToUnityDismissed ??= EditorPrefs.GetBool(StudioMode.NewToUnityKey, false);

        void DismissNewToUnity()
        {
            s_newToUnityDismissed = true;
            EditorPrefs.SetBool(StudioMode.NewToUnityKey, true);
            Repaint();
        }

        // One dismissible line. The longer explanation is its tooltip; the glossary and skill tree are in the gear menu.
        void DrawNewToUnityBanner()
        {
            StudioGUI.Count("onboarding.newToUnity");
            if (StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("New to Unity? Click a part of your avatar in the Hierarchy to start."),
                    Loc.T("Got it"), null, NewToUnityText.text))
                DismissNewToUnity();
        }

        const int AvatarPartChips = 6;
        [NonSerialized] Transform _avatarPartsRoot;
        [NonSerialized] int _avatarPartsStamp = -1;
        [NonSerialized] readonly List<Renderer> _avatarParts = new List<Renderer>();
        [NonSerialized] readonly List<(Renderer part, bool pinned)> _avatarChips = new List<(Renderer, bool)>();

        [NonSerialized] int _sceneAvatarsStamp = -1;
        [NonSerialized] readonly List<Transform> _sceneAvatars = new List<Transform>();

        // The avatars of the open scenes, looked up again only when the scene changes. The lookup needs the VRChat
        // SDK; without it the list stays empty and nothing is offered, as before.
        List<Transform> SceneAvatarList()
        {
            if (_sceneAvatarsStamp != _envStamp)
            {
                _sceneAvatarsStamp = _envStamp;
                _sceneAvatars.Clear();
                try
                {
                    foreach (var t in AvistryContext.SceneAvatars())
                        if (t != null && t.gameObject.scene.IsValid()) _sceneAvatars.Add(t);
                }
                catch (Exception) { }
            }
            _sceneAvatars.RemoveAll(t => t == null);
            return _sceneAvatars;
        }

        // The avatar another module picked, or the only avatar in the open scenes. It never picks a part by itself.
        Transform OfferedAvatar()
        {
            var root = AvistryContext.CurrentAvatar;
            if (root != null && root.gameObject.scene.IsValid()) return root;
            var avatars = SceneAvatarList();
            return avatars.Count == 1 ? avatars[0] : null;
        }

        [NonSerialized] Renderer _otherNoteRenderer;
        [NonSerialized] Transform _otherNoteAvatar, _otherNoteMine;
        [NonSerialized] int _otherNoteStamp = -1;

        // The avatar the loaded part belongs to when the other modules show a different one. Resolved on Layout only.
        Transform OtherAvatarOf(out Transform mine)
        {
            var current = AvistryContext.CurrentAvatar;
            if (_renderer != _otherNoteRenderer || current != _otherNoteAvatar || _otherNoteStamp != _envStamp)
            {
                _otherNoteRenderer = _renderer;
                _otherNoteAvatar = current;
                _otherNoteStamp = _envStamp;
                var own = _renderer != null && current != null ? AvistryContext.AvatarRootOf(_renderer) : null;
                _otherNoteMine = own != null && own != current ? own : null;
            }
            mine = _otherNoteMine;
            return _otherNoteMine != null ? current : null;
        }

        internal string OtherAvatarNote()
        {
            var other = OtherAvatarOf(out var mine);
            return other == null ? null : Loc.F("You are editing a part of {0}. Other modules show {1}.", mine.name, other.name);
        }

        // First the part edited last on this avatar, then the biggest meshes. Resolved on Layout only, and again when the
        // avatar or the scene changes, so Layout and Repaint draw the same buttons.
        void RefreshAvatarParts()
        {
            var root = OfferedAvatar();
            bool stale = root != _avatarPartsRoot || _avatarPartsStamp != _envStamp;
            foreach (var part in _avatarParts) if (part == null) stale = true;
            if (!stale) return;
            _avatarPartsRoot = root;
            _avatarPartsStamp = _envStamp;
            _avatarParts.Clear();
            _avatarChips.Clear();
            if (root == null) return;
            var parts = new List<Renderer>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != null && IsMeshRenderer(r) && r.sharedMaterials.Any(m => m != null)) parts.Add(r);
            parts.Sort((a, b) => (MeshOf(b) != null ? MeshOf(b).vertexCount : 0).CompareTo(MeshOf(a) != null ? MeshOf(a).vertexCount : 0));
            RefreshRecentParts();
            foreach (var (recent, _) in _recentParts)
                if (recent != null && parts.Remove(recent)) { parts.Insert(0, recent); break; }
            for (int i = 0; i < parts.Count && i <= AvatarPartChips; i++) _avatarParts.Add(parts[i]);
            for (int i = 1; i < _avatarParts.Count; i++) _avatarChips.Add((_avatarParts[i], false));
        }

        static List<Renderer> PartsOf(Transform root) => root.GetComponentsInChildren<Renderer>(true)
            .Where(x => x != null && IsMeshRenderer(x) && x.sharedMaterials.Any(m => m != null)).ToList();

        List<Renderer> PartChoices()
        {
            IEnumerable<Renderer> all;
            var sel = Selection.activeGameObject;
            var avatar = OfferedAvatar();
            if (sel != null)
            {
                var any = ResolveRenderer(sel);
                var root = (any != null ? TargetResolver.AvatarRoot(any) : null) ?? sel.transform.root;
                all = root.GetComponentsInChildren<Renderer>(true);
            }
            else if (avatar != null) all = avatar.GetComponentsInChildren<Renderer>(true);
            else all = FindObjectsOfType<Renderer>(true);
            return all.Where(x => x != null && IsMeshRenderer(x) && x.gameObject.scene.IsValid() && x.sharedMaterials.Any(m => m != null)).ToList();
        }

        void DrawPartListMenu(List<Renderer> parts = null)
        {
            var menu = new GenericMenu();
            parts ??= PartChoices();
            if (parts.Count == 0) menu.AddDisabledItem(new GUIContent(Loc.T("No parts found. Open a scene with your avatar.")));
            foreach (var p in parts)
            {
                var part = p;
                var root = TargetResolver.AvatarRoot(part);
                string label = root != null && root != part.transform ? $"{root.name} / {part.name}" : part.name;
                menu.AddItem(new GUIContent(NoSubmenu(label)), part == _renderer, () => SetRendererChecked(part));
            }
            menu.ShowAsContext();
        }

        string SlotStatusText() => Msg.M25SlotStatus(_material != null);
    }
}

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        const string RecentPartsKey = "Avistry.RecentParts";
        const int RecentPartsMax = 8;

        [NonSerialized] string _recentRaw;
        [NonSerialized] readonly List<(Renderer part, bool pinned)> _recentParts = new();
        [NonSerialized] Renderer _recentSeen;
        [NonSerialized] readonly HashSet<Renderer> _recentOnAvatar = new();
        [NonSerialized] Transform _recentAvatar;

        [InitializeOnLoadMethod]
        static void SubscribeRecentParts() => AvistryContext.PartPicked += PushRecentPart;

        // Per project, so another project's list never shows parts that are not in this one.
        static List<(string id, bool pinned)> ReadRecentParts()
        {
            var list = new List<(string, bool)>();
            string raw = EditorUserSettings.GetConfigValue(RecentPartsKey);
            if (string.IsNullOrEmpty(raw)) return list;
            foreach (var item in raw.Split(';'))
            {
                if (item.Length == 0) continue;
                bool pinned = item[0] == '*';
                string id = pinned ? item.Substring(1) : item;
                if (id.Length > 0) list.Add((id, pinned));
            }
            return list;
        }

        static void WriteRecentParts(List<(string id, bool pinned)> list)
        {
            var parts = new List<string>();
            foreach (var (id, pinned) in list) parts.Add((pinned ? "*" : "") + id);
            EditorUserSettings.SetConfigValue(RecentPartsKey, string.Join(";", parts));
        }

        static void PushRecentPart(Renderer r)
        {
            if (r == null || EditorUtility.IsPersistent(r)) return;
            string id = GlobalObjectId.GetGlobalObjectIdSlow(r).ToString();
            var list = ReadRecentParts();
            bool pinned = false;
            int at = list.FindIndex(x => x.id == id);
            if (at >= 0) { pinned = list[at].pinned; list.RemoveAt(at); }
            list.Insert(0, (id, pinned));
            for (int i = list.Count - 1; i >= 0 && list.Count > RecentPartsMax; i--)
                if (!list[i].pinned) list.RemoveAt(i);
            if (list.Count > RecentPartsMax) list.RemoveRange(RecentPartsMax, list.Count - RecentPartsMax);
            WriteRecentParts(list);
        }

        // Picks that do not pass through the shared event (the Scene view, the AI helper) still count.
        void NoteCurrentPartForRecents()
        {
            if (_renderer == _recentSeen) return;
            _recentSeen = _renderer;
            if (_renderer != null) PushRecentPart(_renderer);
        }

        void RefreshRecentParts()
        {
            string raw = EditorUserSettings.GetConfigValue(RecentPartsKey) ?? "";
            var avatar = AvistryContext.CurrentAvatar;
            bool stale = raw != _recentRaw || avatar != _recentAvatar;
            foreach (var (part, _) in _recentParts) if (part == null) stale = true;
            if (!stale) return;
            _recentRaw = raw;
            _recentAvatar = avatar;
            _recentParts.Clear();
            _recentOnAvatar.Clear();
            foreach (var (id, pinned) in ReadRecentParts())
            {
                if (!GlobalObjectId.TryParse(id, out var gid)) continue;
                if (GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) is not Renderer r || r == null) continue;
                _recentParts.Add((r, pinned));
                if (avatar != null && AvistryContext.AvatarRootOf(r) == avatar) _recentOnAvatar.Add(r);
            }
        }

        // The Part field's menu: recent parts (pinned first marked ●), the part selected in the Hierarchy, every part of the
        // avatar, and a small Pin/Remove group for the recents. It is built when the field is clicked, from lists that
        // Layout already refreshed.
        void FillPartMenu(GenericMenu menu)
        {
            int limit = Advanced ? RecentPartsMax : 3;
            var shown = new List<(Renderer part, bool pinned)>();
            // The parts of the avatar picked in the other modules come first.
            for (int pass = 0; pass < 2; pass++)
                foreach (var item in _recentParts)
                {
                    if (item.part == null || item.part == _renderer || _recentOnAvatar.Contains(item.part) != (pass == 0)) continue;
                    if (shown.Count < limit) shown.Add(item);
                }
            var suggested = SuggestedRenderer;
            foreach (var (part, pinned) in shown)
            {
                var pick = part;
                var root = AvistryContext.AvatarRootOf(part);
                string label = (pinned ? "● " : "") + PartMenuName(part, root);
                menu.AddItem(new GUIContent(label), false, () => SetRendererChecked(pick));
            }
            if (suggested != null)
            {
                if (shown.Count > 0) menu.AddSeparator("");
                menu.AddItem(new GUIContent(Loc.F("From the Hierarchy: ‘{0}’", NoSubmenu(suggested.name))), false, () => SetRendererChecked(suggested));
            }
            var all = PartChoices();
            string allLabel = Loc.T("All parts") + "/";
            if (shown.Count > 0 || suggested != null) menu.AddSeparator("");
            if (all.Count == 0) menu.AddDisabledItem(new GUIContent(Loc.T("No parts found. Open a scene with your avatar.")));
            foreach (var p in all)
            {
                var part = p;
                menu.AddItem(new GUIContent(allLabel + PartMenuName(part, TargetResolver.AvatarRoot(part))), part == _renderer, () => SetRendererChecked(part));
            }
            // The part being edited is not in the pick list above, but it can still be pinned or removed.
            var manage = new List<(Renderer part, bool pinned)>();
            foreach (var item in _recentParts)
                if (item.part != null && manage.Count < limit) manage.Add(item);
            if (manage.Count == 0) return;
            menu.AddSeparator("");
            foreach (var (part, pinned) in manage)
            {
                string id = GlobalObjectId.GetGlobalObjectIdSlow(part).ToString();
                string name = NoSubmenu(part.name);
                bool isPinned = pinned;
                menu.AddItem(new GUIContent(Loc.T("Recent parts") + "/" + (isPinned ? Loc.F("Unpin ‘{0}’", name) : Loc.F("Pin ‘{0}’ to the top", name))), false, () =>
                {
                    var list = ReadRecentParts();
                    int at = list.FindIndex(x => x.id == id);
                    if (at >= 0) { list[at] = (id, !isPinned); WriteRecentParts(list); }
                    Repaint();
                });
                menu.AddItem(new GUIContent(Loc.T("Recent parts") + "/" + Loc.F("Remove ‘{0}’ from the list", name)), false, () =>
                {
                    var list = ReadRecentParts();
                    list.RemoveAll(x => x.id == id);
                    WriteRecentParts(list);
                    Repaint();
                });
            }
        }

        static string PartMenuName(Renderer part, Transform root) =>
            NoSubmenu(root != null && root != part.transform ? $"{root.name} / {part.name}" : part.name);

        static void LinkRow(string label, string text, UnityEngine.Object target, string tooltip = null)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(label, GUILayout.Width(Mathf.Max(60f, EditorGUIUtility.labelWidth - 4f)));
                StudioGUI.ObjectName(text, target, null, tooltip, GUILayout.MinWidth(0));
            }
        }
    }
}

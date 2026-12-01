using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Non-blocking heads-up when a menu item or animation on the avatar also drives the material being edited.
    public partial class AvatarTextureWindow
    {
        const string FeatureNoteHidePrefix = "Avistry.FeatureNotes.Hide.";

        List<AnimationIndex.Note> _fnNotes = new List<AnimationIndex.Note>();
        Renderer _fnRenderer;
        int _fnSlot = -1, _fnVersion = -1;
        bool _fnQueued;

        List<AnimationIndex.Note> FeatureNotes()
        {
            if (_renderer == null || _material == null || !ModuleRegistry.IsEnabled("features"))
                return _fnNotes.Count == 0 ? _fnNotes : (_fnNotes = new List<AnimationIndex.Note>());
            // A scan can walk the whole avatar, so it runs after this frame and the old notes show meanwhile.
            if ((_fnRenderer != _renderer || _fnSlot != _materialIndex || _fnVersion != FeatureScanner.Version) && !_fnQueued)
            {
                _fnQueued = true;
                var renderer = _renderer; int slot = _materialIndex;
                EditorApplication.delayCall += () =>
                {
                    _fnQueued = false;
                    if (this == null) return;
                    _fnRenderer = renderer; _fnSlot = slot; _fnVersion = FeatureScanner.Version;
                    _fnNotes = renderer != null ? AnimationIndex.NotesFor(renderer, slot) : new List<AnimationIndex.Note>();
                    Repaint();
                };
            }
            return _fnNotes;
        }

        string FeatureNoteKey()
        {
            string path = _material != null ? AssetDatabase.GetAssetPath(_material) : "";
            string id = path.Length > 0 ? AssetDatabase.AssetPathToGUID(path) : _material != null ? _material.name : "";
            return FeatureNoteHidePrefix + id;
        }

        static string FeatureNoteList(IEnumerable<AnimationIndex.Note> notes)
        {
            var names = notes.Select(n => string.IsNullOrEmpty(n.menuPath) ? n.featureLabel : n.menuPath)
                .Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
            string text = string.Join(", ", names.Take(3));
            return names.Count > 3 ? Loc.F("{0} and {1} more", text, names.Count - 3) : text;
        }

        void DrawFeatureNotes()
        {
            var notes = FeatureNotes();
            if (notes.Count == 0) return;
            bool hidden = EditorPrefs.GetBool(FeatureNoteKey(), false);

            var locked = notes.Where(n => n.inactiveAfterLock).ToList();
            var info = hidden ? new List<AnimationIndex.Note>() : notes.Where(n => !n.inactiveAfterLock).ToList();
            bool hiddenInfo = hidden && notes.Any(n => !n.inactiveAfterLock);
            if (locked.Count == 0 && info.Count == 0 && !hiddenInfo) return;

            if (!Advanced)
            {
                DrawFeatureNotesSimple(notes, locked, info);
                return;
            }

            if (locked.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    StudioGUI.CheckRow(StudioGUI.Check.Problem, Loc.F("This slider does nothing in VRChat because the material was locked without it ({0}). Press Fix, then Mark as Animated in the Materials tab.", FeatureNoteList(locked)));
                    var firstLocked = locked.FirstOrDefault(n => n.descriptor != null);
                    if (StudioGUI.ButtonWhy(Loc.T("Fix"), firstLocked == null ? Loc.T("Nothing to open.") : null, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        ShowFeatures(firstLocked.descriptor, firstLocked.featureId);
                }
            }

            DrawFeatureNoteGroup(info, AnimationIndex.NoteKind.Colour, n => Loc.F("A menu item changes this material's colour: {0}. Your new colour may look different in game.", n));
            DrawFeatureNoteGroup(info, AnimationIndex.NoteKind.Visibility, n => Loc.F("A menu item shows or hides this material: {0}.", n));
            DrawFeatureNoteGroup(info, AnimationIndex.NoteKind.Texture, n => Loc.F("A menu item swaps a texture on this material: {0}. Your edit will not show while that item is on.", n));
            DrawFeatureNoteGroup(info, AnimationIndex.NoteKind.Swap, n => Loc.F("A menu item swaps this material for another one: {0}.", n));
            DrawFeatureNoteGroup(info, AnimationIndex.NoteKind.Other, n => Loc.F("A menu item also changes this material: {0}.", n));

            if (hiddenInfo)
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Loc.T("Animation notes are hidden for this material."), StudioGUI.Hint);
                    if (GUILayout.Button(Loc.T("Show them again"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    {
                        EditorPrefs.DeleteKey(FeatureNoteKey());
                        Repaint();
                    }
                }

            using (new EditorGUILayout.HorizontalScope())
            {
                var module = ModuleRegistry.Find("features");
                string why = module == null || !module.Available ? Loc.T("Animations & Toggles is not available in this project.")
                    : !ModuleRegistry.IsEnabled("features") ? Loc.T("Switch on Animations & Toggles in the Modules window first.") : null;
                if (StudioGUI.ButtonWhy(Loc.T("Show in Animations & Toggles"), why, EditorStyles.miniButton))
                {
                    var first = notes.FirstOrDefault(n => n.descriptor != null);
                    if (first != null) ShowFeatures(first.descriptor, first.featureId);
                    else
                    {
                        if (_renderer != null) Selection.activeGameObject = _renderer.transform.root.gameObject;
                        module.Open();
                    }
                }
                if (info.Count > 0 && GUILayout.Button(new GUIContent(Loc.T("Hide these notes"), Loc.T("Warnings that break your avatar always stay visible.")), EditorStyles.miniButton))
                {
                    EditorPrefs.SetBool(FeatureNoteKey(), true);
                    Repaint();
                }
            }
        }

        // One short row per kind of note; the full wording is in the tooltip and More options.
        void DrawFeatureNotesSimple(List<AnimationIndex.Note> notes, List<AnimationIndex.Note> locked, List<AnimationIndex.Note> info)
        {
            if (locked.Count > 0)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    StudioGUI.CheckRow(StudioGUI.Check.Problem, Loc.T("A slider does nothing in VRChat."),
                        Loc.F("This slider does nothing in VRChat because the material was locked without it ({0}). Press Fix, then Mark as Animated in the Materials tab.", FeatureNoteList(locked)));
                    var firstLocked = locked.FirstOrDefault(n => n.descriptor != null);
                    if (StudioGUI.ButtonWhy(Loc.T("Fix"), firstLocked == null ? Loc.T("Nothing to open.") : null, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        ShowFeatures(firstLocked.descriptor, firstLocked.featureId);
                }
            }

            if (info.Count == 0) return;
            int count = info.Select(n => string.IsNullOrEmpty(n.menuPath) ? n.featureLabel : n.menuPath)
                .Where(s => !string.IsNullOrEmpty(s)).Distinct().Count();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(count <= 1 ? Loc.T("A menu item changes this material.") : Loc.F("{0} menu items change this material.", count),
                    StudioGUI.Hint, GUILayout.MinWidth(0f));
                var module = ModuleRegistry.Find("features");
                string why = module == null || !module.Available ? Loc.T("Animations & Toggles is not available in this project.")
                    : !ModuleRegistry.IsEnabled("features") ? Loc.T("Switch on Animations & Toggles in the Modules window first.") : null;
                if (StudioGUI.ButtonWhy(Loc.T("Show"), why, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                {
                    var first = notes.FirstOrDefault(n => n.descriptor != null);
                    if (first != null) ShowFeatures(first.descriptor, first.featureId);
                    else
                    {
                        if (_renderer != null) Selection.activeGameObject = _renderer.transform.root.gameObject;
                        module.Open();
                    }
                }
            }
        }

        static void DrawFeatureNoteGroup(List<AnimationIndex.Note> notes, AnimationIndex.NoteKind kind, System.Func<string, string> format)
        {
            var group = notes.Where(n => n.kind == kind).ToList();
            if (group.Count > 0) StudioGUI.CheckRow(StudioGUI.Check.Note, format(FeatureNoteList(group)));
        }

        // The same notes as DrawFeatureNotes, as items for one Notes row. Problems keep their Fix action.
        internal void AddFeatureNoteItems(List<StudioGUI.Note> into)
        {
            var notes = FeatureNotes();
            if (notes.Count == 0) return;
            bool hidden = EditorPrefs.GetBool(FeatureNoteKey(), false);
            var locked = notes.Where(n => n.inactiveAfterLock).ToList();
            var info = hidden ? new List<AnimationIndex.Note>() : notes.Where(n => !n.inactiveAfterLock).ToList();
            bool hiddenInfo = hidden && notes.Any(n => !n.inactiveAfterLock);

            var module = ModuleRegistry.Find("features");
            string why = module == null || !module.Available ? Loc.T("Animations & Toggles is not available in this project.")
                : !ModuleRegistry.IsEnabled("features") ? Loc.T("Switch on Animations & Toggles in the Modules window first.") : null;
            void ShowFirst()
            {
                if (why != null) { Toast(why, MessageType.Info, 4f); return; }
                var first = notes.FirstOrDefault(n => n.descriptor != null);
                if (first != null) ShowFeatures(first.descriptor, first.featureId);
                else
                {
                    if (_renderer != null) Selection.activeGameObject = _renderer.transform.root.gameObject;
                    module.Open();
                }
            }
            void Add(StudioGUI.Check state, string text, string tip = null, string action = null, System.Action fn = null) =>
                into.Add(new StudioGUI.Note { text = text, tooltip = tip, state = state, actionLabel = action, action = fn });

            if (locked.Count > 0)
            {
                var firstLocked = locked.FirstOrDefault(n => n.descriptor != null);
                string full = Loc.F("This slider does nothing in VRChat because the material was locked without it ({0}). Press Fix, then Mark as Animated in the Materials tab.", FeatureNoteList(locked));
                Add(StudioGUI.Check.Problem, Advanced ? full : Loc.T("A slider does nothing in VRChat."), Advanced ? null : full,
                    firstLocked != null ? Loc.T("Fix") : null, firstLocked != null ? () => ShowFeatures(firstLocked.descriptor, firstLocked.featureId) : null);
            }

            if (!Advanced)
            {
                if (info.Count == 0) return;
                int count = info.Select(n => string.IsNullOrEmpty(n.menuPath) ? n.featureLabel : n.menuPath)
                    .Where(s => !string.IsNullOrEmpty(s)).Distinct().Count();
                Add(StudioGUI.Check.Note, count <= 1 ? Loc.T("A menu item changes this material.") : Loc.F("{0} menu items change this material.", count),
                    null, Loc.T("Show"), ShowFirst);
                return;
            }

            void Kind(AnimationIndex.NoteKind kind, System.Func<string, string> format)
            {
                var group = info.Where(n => n.kind == kind).ToList();
                if (group.Count > 0) Add(StudioGUI.Check.Note, format(FeatureNoteList(group)));
            }
            Kind(AnimationIndex.NoteKind.Colour, n => Loc.F("A menu item changes this material's colour: {0}. Your new colour may look different in game.", n));
            Kind(AnimationIndex.NoteKind.Visibility, n => Loc.F("A menu item shows or hides this material: {0}.", n));
            Kind(AnimationIndex.NoteKind.Texture, n => Loc.F("A menu item swaps a texture on this material: {0}. Your edit will not show while that item is on.", n));
            Kind(AnimationIndex.NoteKind.Swap, n => Loc.F("A menu item swaps this material for another one: {0}.", n));
            Kind(AnimationIndex.NoteKind.Other, n => Loc.F("A menu item also changes this material: {0}.", n));
            if (hiddenInfo)
                Add(StudioGUI.Check.Note, Loc.T("Animation notes are hidden for this material."), null, Loc.T("Show them again"), () =>
                {
                    EditorPrefs.DeleteKey(FeatureNoteKey());
                    Repaint();
                });
            if (info.Count > 0)
                Add(StudioGUI.Check.Note, Loc.T("Show in Animations & Toggles"), Loc.T("Warnings that break your avatar always stay visible."), Loc.T("Hide these notes"), () =>
                {
                    EditorPrefs.SetBool(FeatureNoteKey(), true);
                    Repaint();
                });
            else if (notes.Count > 0)
                Add(StudioGUI.Check.Note, Loc.T("Show in Animations & Toggles"), null, Loc.T("Show"), ShowFirst);
        }

        string FeatureSwapSaveNoteText()
        {
            var swaps = FeatureNotes().Where(n => n.kind == AnimationIndex.NoteKind.Swap).ToList();
            return swaps.Count == 0 ? null
                : Loc.F("A menu item swaps this material ({0}). It still points to the original material, so the new copy will not be used when it is on.", FeatureNoteList(swaps));
        }

        // Shown before saving: the new material copy goes on the avatar, but swap animations keep pointing at the original.
        void DrawFeatureSwapSaveNote()
        {
            var swaps = FeatureNotes().Where(n => n.kind == AnimationIndex.NoteKind.Swap).ToList();
            if (swaps.Count == 0) return;
            StudioGUI.CheckRow(StudioGUI.Check.Note, Loc.F("A menu item swaps this material ({0}). It still points to the original material, so the new copy will not be used when it is on.", FeatureNoteList(swaps)));
        }
    }
}

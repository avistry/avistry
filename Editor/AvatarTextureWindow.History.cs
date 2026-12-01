using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [Serializable]
        struct HistoryEntry
        {
            public int revision;
            public int group;
            public string name;
            public string recipeJson;
            public string activeLayerId;
        }

        const int HistoryMax = 200;
        const int HistoryShown = 20;
        const int HistoryCharacterBudget = 16 * 1024 * 1024;
        // SessionState is written on every script reload, so it keeps a much smaller share than the live list.
        const int HistorySavedBudget = 2 * 1024 * 1024;

        [SerializeField] int _historyRevision;
        [NonSerialized] bool _foldHistory;
        [NonSerialized] readonly List<HistoryEntry> _history = new List<HistoryEntry>();
        [NonSerialized] int _historyPos = -1;
        [NonSerialized] HistoryEntry _historyStart;
        [NonSerialized] int _nextHistoryRevision, _historyCharacters;
        // The first rebuild after a script reload sees no built target, which would otherwise wipe the steps just restored.
        [NonSerialized] bool _keepHistoryOnRebuild;

        void RecordHistory(int? undoGroup = null)
        {
            string json = EditorJsonUtility.ToJson(_recipe);
            var current = _historyPos < 0 ? _historyStart : _history[_historyPos];
            if (json == current.recipeJson) return;

            int group = undoGroup ?? Undo.GetCurrentGroup();
            // A newer edit is what Undo would take back now, so the toast no longer offers it.
            if (_toastShowUndo && group > _toastUndoGroup) { _toastShowUndo = false; Repaint(); }
            string name = Undo.GetCurrentGroupName();
            if (string.IsNullOrEmpty(name)) name = "Edit";

            while (_history.Count > 0 && (_history.Count > _historyPos + 1 || _history[_history.Count - 1].group >= group))
            {
                int last = _history.Count - 1;
                _historyCharacters -= _history[last].recipeJson.Length;
                _history.RemoveAt(last);
            }

            Undo.RecordObject(this, name);
            _historyRevision = ++_nextHistoryRevision;
            _history.Add(new HistoryEntry
            {
                revision = _historyRevision, group = group, name = name, recipeJson = json, activeLayerId = _activeLayerId,
            });
            _historyCharacters += json.Length;
            while (_history.Count > 1 && (_history.Count > HistoryMax || _historyCharacters > HistoryCharacterBudget))
            {
                _historyCharacters -= _historyStart.recipeJson.Length;
                var start = _history[0];
                start.name = null;
                _historyStart = start;
                _history.RemoveAt(0);
            }
            _historyPos = _history.Count - 1;
            AutosaveMarkDirty();
        }

        void ClearHistory()
        {
            _history.Clear();
            _historyPos = -1;
            _nextHistoryRevision = Mathf.Max(_nextHistoryRevision, _historyRevision);
            _historyStart = new HistoryEntry
            {
                revision = _historyRevision,
                recipeJson = _recipe != null ? EditorJsonUtility.ToJson(_recipe) : "",
                activeLayerId = _activeLayerId,
            };
            _historyCharacters = _historyStart.recipeJson.Length;
        }

        [Serializable]
        sealed class SavedHistory
        {
            public int revision, next, pos;
            public HistoryEntry start;
            public List<HistoryEntry> entries = new List<HistoryEntry>();
        }

        string HistorySessionKey => "Avistry.History." + GetInstanceID();

        // A script reload keeps the layers, so it keeps the steps too. Anything that does not line up exactly is dropped.
        void SaveHistory()
        {
            if (this == null || _recipe == null) return;
            try
            {
                int skip = 0, chars = _historyStart.recipeJson?.Length ?? 0;
                foreach (var h in _history) chars += h.recipeJson.Length;
                while (chars > HistorySavedBudget && skip < _history.Count)
                {
                    chars -= (skip == 0 ? _historyStart.recipeJson : _history[skip - 1].recipeJson).Length;
                    skip++;
                }
                if (chars > HistorySavedBudget) { SessionState.EraseString(HistorySessionKey); return; }
                if (skip > 0 && _historyPos < skip - 1) { SessionState.EraseString(HistorySessionKey); return; }
                var saved = new SavedHistory { revision = _historyRevision, next = _nextHistoryRevision, pos = _historyPos - skip, start = _historyStart };
                if (skip > 0) { saved.start = _history[skip - 1]; saved.start.name = null; }
                for (int i = skip; i < _history.Count; i++) saved.entries.Add(_history[i]);
                SessionState.SetString(HistorySessionKey, JsonUtility.ToJson(saved));
            }
            catch (Exception) { }
        }

        void RestoreHistory()
        {
            string raw = SessionState.GetString(HistorySessionKey, "");
            SessionState.EraseString(HistorySessionKey);
            if (!string.IsNullOrEmpty(raw) && _recipe != null)
            {
                try
                {
                    var saved = JsonUtility.FromJson<SavedHistory>(raw);
                    bool inRange = saved != null && saved.pos >= -1 && saved.pos < saved.entries.Count;
                    var at = inRange ? (saved.pos < 0 ? saved.start : saved.entries[saved.pos]) : default;
                    if (inRange && at.recipeJson != null && saved.revision == _historyRevision && at.revision == _historyRevision &&
                        at.recipeJson == EditorJsonUtility.ToJson(_recipe))
                    {
                        _history.Clear();
                        _history.AddRange(saved.entries);
                        _historyStart = saved.start;
                        _historyPos = saved.pos;
                        _keepHistoryOnRebuild = true;
                        _nextHistoryRevision = Mathf.Max(saved.next, _historyRevision);
                        _historyCharacters = _historyStart.recipeJson.Length;
                        foreach (var h in _history) _historyCharacters += h.recipeJson.Length;
                        return;
                    }
                }
                catch (Exception) { }
            }
            ClearHistory();
        }

        // Stored names stay English so tests and saved lists agree; each is translated when drawn. One literal per
        // common step so the string extractor finds them.
        static string StepName(string name) => name switch
        {
            "Paint stroke" => Loc.T("Paint stroke"),
            "Erase stroke" => Loc.T("Erase stroke"),
            "Blur stroke" => Loc.T("Blur stroke"),
            "Smudge stroke" => Loc.T("Smudge stroke"),
            "Fill" => Loc.T("Fill"),
            "Fill layer mask" => Loc.T("Fill layer mask"),
            "Paint layer mask" => Loc.T("Paint layer mask"),
            "Add layer" => Loc.T("Add layer"),
            "Delete layer" => Loc.T("Delete layer"),
            "Duplicate layer" => Loc.T("Duplicate layer"),
            "Move layer" => Loc.T("Move layer"),
            "Toggle layer" => Loc.T("Toggle layer"),
            "Show layer" => Loc.T("Show layer"),
            "Rename layer" => Loc.T("Rename layer"),
            "Edit layer" => Loc.T("Edit layer"),
            "Set layer opacity" => Loc.T("Set layer opacity"),
            "Add layer mask" => Loc.T("Add layer mask"),
            "Delete layer mask" => Loc.T("Delete layer mask"),
            "Invert layer mask" => Loc.T("Invert layer mask"),
            "Clip to layer below" => Loc.T("Clip to layer below"),
            "Release clipping" => Loc.T("Release clipping"),
            "Paste layer settings" => Loc.T("Paste layer settings"),
            "Recolour" => Loc.T("Recolour"),
            "Colour Match" => Loc.T("Colour Match"),
            "Recover unsaved layers" => Loc.T("Recover unsaved layers"),
            "Restore layer" => Loc.T("Restore layer"),
            "Edit" => Loc.T("Edit"),
            _ => name,
        };

        void OnUndoRedoEvent(in UndoRedoInfo _)
        {
            RepairRecipe("undo");
            _historyPos = _history.FindIndex(entry => entry.revision == _historyRevision);
            if (_historyPos < 0 && _historyRevision != _historyStart.revision) ClearHistory();
        }

        void GoToHistory(int index)
        {
            EndStroke();
            if (_needsRebuild) Rebuild();
            index = Mathf.Clamp(index, -1, _history.Count - 1);
            if (_recipe == null || index == _historyPos) return;

            var entry = index < 0 ? _historyStart : _history[index];
            var checkpoint = CreateInstance<TextureRecipe>();
            try
            {
                EditorJsonUtility.FromJsonOverwrite(entry.recipeJson, checkpoint);
                Undo.FlushUndoRecordObjects();
                Undo.IncrementCurrentGroup();
                Undo.RecordObjects(new UnityEngine.Object[] { this, _recipe }, Loc.T("Restore Avistry layers"));
                _recipe.layers = checkpoint.layers;
            }
            finally { DestroyImmediate(checkpoint); }
            _historyRevision = entry.revision;
            _historyPos = index;
            _activeLayerId = entry.activeLayerId;
            if (_maskEditLayerId != _activeLayerId) _maskEditLayerId = null;
            RefreshEditedRecipe();
            _unsaved = _recipe.layers.Count > 0;
            AutosaveMarkDirty();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
        }

        // The step list for the History popover: one name and one list in both views. The old fold is gone, but the
        // flag stays because saved windows and tests still set it.
        void DrawHistory()
        {
            int limit = HistoryShown;
            StudioGUI.Count("paint.history");

            var list = EditorGUILayout.BeginVertical();
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(list, StudioGUI.ListBg);
            int shown = 0;
            int jump = int.MinValue;
            for (int i = _history.Count - 1; i >= 0 && shown < limit; i--, shown++)
                if (DrawHistoryRow(i, StepName(_history[i].name), i == _historyPos, i > _historyPos, shown)) jump = i;
            int older = _history.Count - limit;
            if (older == 1) GUILayout.Label(Loc.T("…and 1 older step"), StudioGUI.Hint);
            else if (older > 1) GUILayout.Label(Loc.F("…and {0} older steps", older), StudioGUI.Hint);
            string start = StepName(_historyStart.name) ?? (_history.Count == 0 ? Loc.T("Start (no steps yet)") : Loc.T("Start of this edit"));
            if (DrawHistoryRow(-1, start, _historyPos == -1, false, shown))
                jump = -1;
            EditorGUILayout.EndVertical();

            if (jump != int.MinValue && jump != _historyPos)
            {
                int target = jump;
                EditorApplication.delayCall += () => { if (this != null) GoToHistory(target); };
            }
        }

        bool DrawHistoryRow(int index, string name, bool current, bool undone, int visualIndex)
        {
            var e = Event.current;
            var r = GUILayoutUtility.GetRect(0, 20, GUILayout.ExpandWidth(true));
            if (e.type == EventType.Repaint)
            {
                if (current) EditorGUI.DrawRect(r, StudioGUI.RowActive);
                else if (visualIndex % 2 == 1) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
            }
            string tip = index < 0 ? Loc.T("Go back to before the first step") : undone ? Loc.T("Undone. Click to redo up to this step.") : current ? Loc.T("You are here") : Loc.T("Click to go back to just after this step");
            string label = (current ? "▶ " : "   ") + name + (undone ? Loc.T("  (undone)") : "");
            GUI.Label(new Rect(r.x + 6, r.y, r.width - 8, r.height), new GUIContent(label, tip), undone ? StudioGUI.RowLabelDisabled : StudioGUI.RowLabel);
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }
            return false;
        }

        internal int AutoHistoryPos => _historyPos;
        internal List<string> AutoHistoryNames()
        {
            var l = new List<string>();
            foreach (var h in _history) l.Add(h.name);
            return l;
        }
        internal void AutoGoToHistory(int index) { GoToHistory(index); AutoSettle(); }
    }
}

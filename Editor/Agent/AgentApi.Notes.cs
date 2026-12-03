using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The helper's notes: a small asset per avatar and one for the whole project, readable and editable in the Inspector.
    internal static partial class AgentApi
    {
        const int MaxNotes = 200, MaxNoteText = 400, MaxNoteAbout = 60, MaxNoteWhy = 200, MaxPinnedShown = 10, OverviewNoteChars = 1200;
        static readonly string[] s_noteTopics = { "look", "parts", "switches", "performance", "upload", "todo", "avoid", "other" };
        static readonly string[] s_noteKinds = { "decision", "failed_try", "preference", "fact" };
        static readonly string[] s_refKinds = { "switch", "piece", "layer", "part" };
        static readonly Dictionary<string, AvistryHelperNotes> s_notesCache = new Dictionary<string, AvistryHelperNotes>();

        static AvistryHelperNotes FindNotes(Transform root)
        {
            if (root == null) return null;
            var snapshot = ReadSnapshot(root);
            return snapshot == null ? FindNotesAsset(root) : snapshot.Notes();
        }

        static AvistryHelperNotes FindNotesAsset(Transform root)
        {
            string key = AvatarKeyOf(root);
            if (key == null) return null;
            if (s_notesCache.TryGetValue(key, out var cached) && cached != null) return cached;
            foreach (var guid in AssetDatabase.FindAssets("t:AvistryHelperNotes"))
            {
                var n = AssetDatabase.LoadAssetAtPath<AvistryHelperNotes>(AssetDatabase.GUIDToAssetPath(guid));
                if (n != null && n.avatarKey == key) { s_notesCache[key] = n; return n; }
            }
            s_notesCache.Remove(key);
            return null;
        }

        // The chosen avatar's notes file, for the AI helper window; null when there is no avatar or no file yet.
        internal static AvistryHelperNotes CurrentNotes(out string avatarName)
        {
            var root = CurrentRoot();
            avatarName = root != null ? root.name : null;
            return root != null ? FindNotes(root) : null;
        }

        static AvistryHelperNotes CreateNotes(Transform root)
        {
            string name = ToggleBuilder.Sanitize(root.name);
            string folder = "Assets/Avistry/" + name;
            ToggleWriterOwn.EnsureFolder(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + name + "_avistry_notes.asset");
            var n = ScriptableObject.CreateInstance<AvistryHelperNotes>();
            n.avatarKey = AvatarKeyOf(root);
            n.avatarName = root.name;
            AssetDatabase.CreateAsset(n, path);
            s_notesCache[n.avatarKey] = n;
            return n;
        }

        static Dictionary<string, object> NoteData(AvistryHelperNotes.Note n, bool project, RefCheck check)
        {
            var d = D(("note_id", n.id), ("topic", n.topic), ("text", n.text), ("about", n.about ?? ""),
                ("by", n.by), ("pinned", n.pinned), ("updated", n.updated), ("scope", project ? "project" : "avatar"));
            if (!string.IsNullOrEmpty(n.why)) d["why"] = n.why;
            if (!string.IsNullOrEmpty(n.kind)) d["note_kind"] = n.kind;
            if (!string.IsNullOrEmpty(n.refKind) && !project)
            {
                d["ref_kind"] = n.refKind;
                d["ref_id"] = n.refId;
                d["ref_label"] = n.refLabel;
                string state = check.State(n, out string now);
                d["ref_state"] = state;
                if (state == "renamed") d["ref_now"] = now;
            }
            return d;
        }

        static string NewNoteId(params List<AvistryHelperNotes.Note>[] lists)
        {
            string id;
            do id = Guid.NewGuid().ToString("N").Substring(0, 8); while (lists.Any(l => l != null && l.Any(n => n != null && n.id == id)));
            return id;
        }

        static string Today() => DateTime.UtcNow.ToString("yyyy-MM-dd");

        static AgentResult NoAvatar(string action) =>
            Fail(action, AgentResult.Codes.NoTarget, "No avatar is chosen yet.", "Use avistry_read avatars, then avistry_edit set_avatar.");

        // Checks what a note is tied to against the avatar as it is now. Made once per call: scanning is not free.
        // State is ok, renamed, gone, or unchecked (a layer or piece needs the Textures window).
        sealed class RefCheck
        {
            readonly Transform _root;
            FeatureGraph _graph;
            bool _graphDone;
            List<Renderer> _parts;

            internal RefCheck(Transform root) { _root = root; }

            FeatureGraph Graph()
            {
                if (!_graphDone) { _graphDone = true; _graph = _root == null ? null : FeatureScanner.ForRoot(_root); }
                return _graph == null || _graph.failed ? null : _graph;
            }

            internal string Resolve(string kind, string id, out string label, out string storedId)
            {
                label = null; storedId = id;
                if (string.IsNullOrEmpty(id) || _root == null) return "gone";
                switch (kind)
                {
                    case "switch":
                        var g = Graph();
                        if (g == null) return "unchecked";
                        var f = g.FindById(id);
                        label = f?.label;
                        return f == null ? "gone" : "ok";
                    case "layer":
                        var w = Window();
                        if (w == null || w.AutoRecipe == null) return "unchecked";
                        var l = w.AutoRecipe.layers.FirstOrDefault(x => x != null && x.id == id);
                        label = l?.name;
                        return l == null ? "gone" : "ok";
                    case "part":
                        _parts ??= PartsUnder(_root);
                        var r = _parts.FirstOrDefault(p => PartId(p) == id)
                            ?? _parts.FirstOrDefault(p => string.Equals(p.name, id, StringComparison.OrdinalIgnoreCase));
                        label = r?.name;
                        if (r != null) storedId = PartId(r);
                        return r == null ? "gone" : "ok";
                    case "piece":
                        var uv = Window()?.AutoMeshUV;
                        if (uv == null) return "unchecked";
                        if (!int.TryParse(id, out int n) || n < 0 || n >= uv.islandCount) return "gone";
                        label = "piece " + n;
                        return "ok";
                }
                return "unchecked";
            }

            internal string State(AvistryHelperNotes.Note n, out string now)
            {
                string s = Resolve(n.refKind, n.refId, out now, out _);
                if (s == "ok" && !string.IsNullOrEmpty(n.refLabel) && now != n.refLabel) return "renamed";
                return s;
            }

            internal IEnumerable<string> Choices(string kind)
            {
                switch (kind)
                {
                    case "switch": return Graph()?.features.Select(x => x.id);
                    case "layer": return Window()?.AutoRecipe?.layers.Where(x => x != null).Select(x => x.id);
                    case "part": return _root == null ? null : PartsUnder(_root).Select(p => p.name);
                }
                return null;
            }
        }

        static HashSet<string> Words(string s)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrEmpty(s)) return set;
            var sb = new System.Text.StringBuilder();
            foreach (char c in s.ToLowerInvariant() + " ")
            {
                if (char.IsLetterOrDigit(c)) { sb.Append(c); continue; }
                if (sb.Length >= 3) set.Add(sb.ToString());
                sb.Length = 0;
            }
            return set;
        }

        // How many of the given words the note shares, with a whole-phrase hit counting extra.
        static int Relevance(AvistryHelperNotes.Note n, HashSet<string> words, string phrase)
        {
            if (words.Count == 0 && phrase == null) return 0;
            string hay = (n.text ?? "") + " " + (n.about ?? "") + " " + (n.why ?? "") + " " + (n.topic ?? "");
            int score = Words(hay).Count(words.Contains);
            if (phrase != null && hay.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0) score += 3;
            return score;
        }

        static int NoteChars(AvistryHelperNotes.Note n) => (n.text ?? "").Length + (n.why ?? "").Length + (n.about ?? "").Length;

        static AgentResult ReadNotes(Transform root, AgentArgs a)
        {
            if (root == null) return NoAvatar(a.action);
            string topic = string.IsNullOrWhiteSpace(a.topic) ? null : a.topic.Trim().ToLowerInvariant();
            if (topic != null && topic != "handoff" && Array.IndexOf(s_noteTopics, topic) < 0)
                return Invalid(a.action, $"Unknown topic '{Scrub(a.topic)}'.", "Topics: " + string.Join(", ", s_noteTopics) + ", handoff.");
            string scope = string.IsNullOrWhiteSpace(a.scope) ? "all" : a.scope.Trim().ToLowerInvariant();
            if (scope != "all" && scope != "avatar" && scope != "project") return Invalid(a.action, "scope is avatar, project or all.");
            string q = string.IsNullOrWhiteSpace(a.query) ? null : a.query.Trim();
            var words = Words(q);
            var notes = FindNotes(root);
            var habits = FindHabits();
            var pool = new List<(AvistryHelperNotes.Note n, bool project)>();
            if (notes != null && scope != "project") pool.AddRange(notes.notes.Where(n => n != null).Select(n => (n, false)));
            if (habits != null && scope != "avatar") pool.AddRange(habits.notes.Where(n => n != null).Select(n => (n, true)));
            // Pinned notes and the handoff stay in a search: they are the person's wishes, whatever the words.
            var ranked = pool.Where(x => topic == null || x.n.topic == topic)
                .Select(x => (x.n, x.project, score: q == null ? 0 : Relevance(x.n, words, q)))
                .Where(x => q == null || x.score > 0 || x.n.pinned || x.n.topic == "handoff")
                .OrderByDescending(x => x.n.topic == "handoff").ThenByDescending(x => x.n.pinned)
                .ThenByDescending(x => x.score).ThenByDescending(x => x.n.updated ?? "").ToList();
            int cap = a.maxChars.HasValue ? Mathf.Clamp(a.maxChars.Value, 200, 20000) : int.MaxValue;
            var shown = new List<(AvistryHelperNotes.Note n, bool project, int score)>();
            long used = 0;
            foreach (var x in ranked)
            {
                if (shown.Count >= MaxNotes) break;
                used += NoteChars(x.n);
                if (used > cap && shown.Count > 0) break;
                shown.Add(x);
            }
            var check = new RefCheck(root);
            return AgentResult.Ok(a.action, D(
                ("avatar", root.name),
                ("file", notes == null ? null : AssetDatabase.GetAssetPath(notes)),
                ("count", ranked.Count),
                ("notes", shown.Select(x => (object)NoteData(x.n, x.project, check)).ToList()),
                ("truncated", ranked.Count > shown.Count)));
        }

        static object HandoffData(Transform root)
        {
            var n = FindNotes(root)?.notes.FirstOrDefault(x => x != null && x.topic == "handoff");
            return n == null ? null : D(("note_id", n.id), ("text", n.text), ("updated", n.updated));
        }

        // Pinned notes of this avatar and of the project that fit the context best, within about 1200 characters.
        static object NotesSummary(Transform root, string context)
        {
            var notes = root == null ? null : FindNotes(root);
            var habits = FindHabits();
            var live = notes == null ? new List<AvistryHelperNotes.Note>() : notes.notes.Where(n => n != null).ToList();
            var words = Words(context);
            var pinned = live.Where(n => n.pinned && n.topic != "handoff").Select(n => (n, project: false))
                .Concat(habits == null ? Enumerable.Empty<(AvistryHelperNotes.Note n, bool project)>()
                    : habits.notes.Where(n => n != null && n.pinned).Select(n => (n, project: true)))
                .OrderByDescending(x => Relevance(x.n, words, null)).ThenByDescending(x => x.n.updated ?? "").ToList();
            var check = new RefCheck(root);
            var shown = new List<object>();
            int used = 0;
            foreach (var (n, project) in pinned)
            {
                if (shown.Count >= MaxPinnedShown) break;
                int len = NoteChars(n);
                if (used + len > OverviewNoteChars && shown.Count > 0) break;
                used += len;
                var d = D(("note_id", n.id), ("topic", n.topic), ("text", n.text));
                if (project) d["scope"] = "project";
                if (!string.IsNullOrEmpty(n.why)) d["why"] = n.why;
                if (!project && !string.IsNullOrEmpty(n.refKind))
                {
                    string state = check.State(n, out string now);
                    if (state == "renamed" || state == "gone") d["ref_state"] = state;
                    if (state == "renamed") d["ref_now"] = now;
                }
                shown.Add(d);
            }
            var topics = new Dictionary<string, object>();
            foreach (var g in live.GroupBy(n => n.topic ?? "other")) topics[g.Key] = g.Count();
            return D(
                ("count", live.Count),
                ("project_count", habits == null ? 0 : habits.notes.Count(n => n != null)),
                ("file", notes == null ? null : AssetDatabase.GetAssetPath(notes)),
                ("pinned", shown),
                ("pinned_truncated", pinned.Count > shown.Count),
                ("topics", topics));
        }

        sealed class NoteIn
        {
            internal string text, topic, about, why, kind, refKind, refId, refLabel;
            internal bool clearRef;
        }

        static AgentResult CheckNote(AgentArgs a, bool required, out NoteIn n)
        {
            n = new NoteIn();
            if (a.text != null || required)
            {
                n.text = Scrub((a.text ?? "").Trim());
                if (n.text.Length == 0) return Invalid(a.action, "The note is empty.", "Say what to remember in 'text'.");
                if (n.text.Length > MaxNoteText) return Invalid(a.action, $"The note is {n.text.Length} characters; the limit is {MaxNoteText}.", "Make it shorter.");
            }
            if (a.topic != null)
            {
                n.topic = a.topic.Trim().ToLowerInvariant();
                if (Array.IndexOf(s_noteTopics, n.topic) < 0)
                    return Invalid(a.action, $"Unknown topic '{Scrub(a.topic)}'.", "Topics: " + string.Join(", ", s_noteTopics) + ".");
            }
            if (a.about != null)
            {
                n.about = Scrub(a.about.Trim());
                if (n.about.Length > MaxNoteAbout) return Invalid(a.action, $"'about' is {n.about.Length} characters; the limit is {MaxNoteAbout}.", "Use a short name.");
            }
            if (a.why != null)
            {
                n.why = Scrub(a.why.Trim());
                if (n.why.Length > MaxNoteWhy) return Invalid(a.action, $"'why' is {n.why.Length} characters; the limit is {MaxNoteWhy}.", "Make it shorter.");
            }
            if (a.noteKind != null)
            {
                n.kind = a.noteKind.Trim().ToLowerInvariant();
                if (n.kind.Length > 0 && Array.IndexOf(s_noteKinds, n.kind) < 0)
                    return Invalid(a.action, $"Unknown note_kind '{Scrub(a.noteKind)}'.", "Kinds: " + string.Join(", ", s_noteKinds) + ".");
            }
            if (a.refKind != null)
            {
                n.refKind = a.refKind.Trim().ToLowerInvariant();
                if (n.refKind.Length == 0) { n.refKind = null; n.clearRef = true; }
                else if (Array.IndexOf(s_refKinds, n.refKind) < 0)
                    return Invalid(a.action, $"Unknown ref_kind '{Scrub(a.refKind)}'.", "Kinds: " + string.Join(", ", s_refKinds) + ".");
            }
            if (a.refId != null)
            {
                n.refId = Scrub(a.refId.Trim());
                if (n.refId.Length > 200) return Invalid(a.action, "ref_id is too long.");
            }
            return null;
        }

        // Looks up what the note is tied to and keeps its current name. Fails when it is not there.
        static AgentResult ApplyRef(Transform root, string action, NoteIn n)
        {
            if (n.refKind == null) return null;
            var check = new RefCheck(root);
            string state = check.Resolve(n.refKind, n.refId, out string label, out string stored);
            if (state == "gone")
            {
                var f = Fail(action, AgentResult.Codes.NotFound, $"There is no {n.refKind} “{Clip(n.refId ?? "")}” on this avatar right now.", "Use the id from avistry_read, or leave ref_kind out for a general note.");
                f.nearest = Nearest(n.refId, check.Choices(n.refKind));
                return f;
            }
            n.refId = stored;
            n.refLabel = label;
            return null;
        }

        static void SetRef(AvistryHelperNotes.Note note, NoteIn n)
        {
            if (n.clearRef) { note.refKind = null; note.refId = null; note.refLabel = null; }
            else if (n.refKind != null) { note.refKind = n.refKind; note.refId = n.refId; note.refLabel = n.refLabel; }
        }

        static AgentResult EditRemember(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            if (root == null) return NoAvatar(a.action);
            var bad = CheckNote(a, true, out var n);
            if (bad != null) return bad;
            if ((n.refKind != null) != (n.refId != null)) return Invalid(a.action, "ref_kind and ref_id go together.", "Give both, or neither.");
            string scope = string.IsNullOrWhiteSpace(a.scope) ? "avatar" : a.scope.Trim().ToLowerInvariant();
            if (scope != "avatar" && scope != "project") return Invalid(a.action, "scope is avatar or project.");
            bool project = scope == "project";
            if (project && n.refKind != null) return Invalid(a.action, "A project note is for every avatar, so it can't be tied to one avatar's switch, piece, layer or part.", "Use scope avatar, or leave ref_kind out.");
            if ((bad = ApplyRef(root, a.action, n)) != null) return bad;
            UnityEngine.Object owner = project ? (UnityEngine.Object)FindHabits() : FindNotes(root);
            if (owner == null)
            {
                var needs = NeedsFiles(a.action, root);
                if (needs != null) return needs;
            }
            else if (NoteListOf(owner).Count >= MaxNotes)
                return Fail(a.action, AgentResult.Codes.TooLarge, $"{(project ? "The project" : "This avatar")} already has {MaxNotes} notes.", "Use forget to remove old ones first.");
            return InScope(open, "Remember a note", EditAnswers(null), () =>
            {
                UnityEngine.Object o = owner ?? (project ? (UnityEngine.Object)CreateHabits() : CreateNotes(root));
                var list = NoteListOf(o);
                Undo.RecordObject(o, "AI: Remember a note");
                var note = new AvistryHelperNotes.Note
                {
                    id = NewNoteId(FindNotes(root)?.notes, FindHabits()?.notes), topic = n.topic ?? "other", text = n.text, about = n.about ?? "",
                    by = "helper", pinned = a.pinned ?? false, updated = Today(), why = n.why, kind = string.IsNullOrEmpty(n.kind) ? null : n.kind,
                };
                SetRef(note, n);
                list.Add(note);
                EditorUtility.SetDirty(o);
                AssetDatabase.SaveAssetIfDirty(o);
                AgentLive.Touch("note", note.id, note.text);
                return Done(a.action, D(("note_id", note.id), ("scope", scope), ("count", list.Count)), project ? "Remembered a note for every avatar" : "Remembered a note");
            });
        }

        static List<AvistryHelperNotes.Note> NoteListOf(UnityEngine.Object o) =>
            o is AvistryHelperNotes an ? an.notes : ((AvistryHelperHabits)o).notes;

        // The note with this id from the avatar's notes or, failing that, the project's; owner is the asset holding it.
        static bool FindNote(Transform root, string id, out AvistryHelperNotes.Note note, out UnityEngine.Object owner, out List<AvistryHelperNotes.Note> list)
        {
            id = (id ?? "").Trim();
            var notes = FindNotes(root);
            note = notes?.notes.FirstOrDefault(x => x != null && x.id == id);
            owner = notes; list = notes?.notes;
            if (note != null) return true;
            var habits = FindHabits();
            note = habits?.notes.FirstOrDefault(x => x != null && x.id == id);
            owner = habits; list = habits?.notes;
            return note != null;
        }

        static AgentResult EditUpdateNote(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            if (root == null) return NoAvatar(a.action);
            if (string.IsNullOrWhiteSpace(a.noteId)) return Invalid(a.action, "note_id is required.", "Use avistry_read notes to find it.");
            var bad = CheckNote(a, false, out var n);
            if (bad != null) return bad;
            if (!FindNote(root, a.noteId, out var note, out var owner, out var list))
                return Fail(a.action, AgentResult.Codes.NotFound, "There is no note with that id.", "Use avistry_read notes to see the ids.");
            if (owner is AvistryHelperHabits && n.refKind != null) return Invalid(a.action, "A project note can't be tied to one avatar's switch, piece, layer or part.");
            // A new ref_id alone re-points the note at another thing of the same kind.
            if (n.refKind == null && n.refId != null && !n.clearRef) n.refKind = note.refKind;
            if ((n.refKind != null) != (n.refId != null)) return Invalid(a.action, "ref_kind and ref_id go together.", "Give both, or neither.");
            if ((bad = ApplyRef(root, a.action, n)) != null) return bad;
            return InScope(open, "Change a note", EditAnswers(null), () =>
            {
                Undo.RecordObject(owner, "AI: Change a note");
                if (n.text != null) note.text = n.text;
                if (n.topic != null) note.topic = n.topic;
                if (n.about != null) note.about = n.about;
                if (n.why != null) note.why = n.why;
                if (n.kind != null) note.kind = n.kind.Length == 0 ? null : n.kind;
                SetRef(note, n);
                if (a.pinned.HasValue) note.pinned = a.pinned.Value;
                note.updated = Today();
                EditorUtility.SetDirty(owner);
                AssetDatabase.SaveAssetIfDirty(owner);
                AgentLive.Touch("note", note.id, note.text);
                return Done(a.action, D(("note_id", note.id), ("count", list.Count)), "Changed a note");
            });
        }

        static AgentResult EditForget(AvatarTextureWindow open, Transform root, AgentArgs a)
        {
            if (root == null) return NoAvatar(a.action);
            if (string.IsNullOrWhiteSpace(a.noteId)) return Invalid(a.action, "note_id is required.", "Use avistry_read notes to find it.");
            if (!FindNote(root, a.noteId, out var note, out var owner, out var list))
                return Fail(a.action, AgentResult.Codes.NotFound, "There is no note with that id.", "Use avistry_read notes to see the ids.");
            return InScope(open, "Forget a note", EditAnswers(null), () =>
            {
                Undo.RecordObject(owner, "AI: Forget a note");
                list.Remove(note);
                EditorUtility.SetDirty(owner);
                AssetDatabase.SaveAssetIfDirty(owner);
                AgentLive.Touch("note", note.id, note.text);
                return Done(a.action, D(("count", list.Count)), "Forgot a note");
            });
        }
    }
}

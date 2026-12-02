using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Remembering the avatar: the work journal, the palette, the person's own names and the session handoff.
    internal static partial class AgentApi
    {
        const int MaxJournal = 200, MaxJournalText = 160, DefaultJournalShown = 30, MaxPalette = 64, MaxAliases = 100, MaxAliasPieces = 200, MaxWordChars = 40;

        // The notes file is the only place these live; they are never made without the avatar's file allowance.
        static AgentResult NotesFileOrNeeds(string action, Transform root, out AvistryHelperNotes existing)
        {
            existing = FindNotes(root);
            return existing == null ? NeedsFiles(action, root) : null;
        }

        // Adds one line to the avatar's work journal; called after every logged helper change. Only an existing file
        // is written, and with SetDirty alone: an Undo record would take the line back with Ctrl+Z, and the journal
        // is meant to keep saying what happened.
        static void Journal(string text)
        {
            try
            {
                var root = CurrentRoot();
                var notes = root == null ? null : FindNotes(root);
                if (notes == null) return;
                string t = Scrub((text ?? "").Replace('\r', ' ').Replace('\n', ' ')).Trim();
                if (t.Length == 0) return;
                if (t.Length > MaxJournalText) t = t.Substring(0, MaxJournalText);
                notes.journal.Add(new AvistryHelperNotes.JournalEntry { when = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm"), text = t });
                int extra = notes.journal.Count - MaxJournal;
                if (extra > 0) notes.journal.RemoveRange(0, extra);
                EditorUtility.SetDirty(notes);
            }
            catch (Exception) { }
        }

        static AgentResult ReadJournal(AgentArgs a)
        {
            var root = CurrentRoot();
            if (root == null) return NoAvatar(a.action);
            var all = FindNotes(root)?.journal ?? new List<AvistryHelperNotes.JournalEntry>();
            int max = Mathf.Clamp(a.max ?? DefaultJournalShown, 1, MaxJournal);
            var shown = Enumerable.Reverse(all).Where(e => e != null).Take(max)
                .Select(e => (object)D(("when", e.when), ("text", e.text))).ToList();
            return AgentResult.Ok(a.action, D(("avatar", root.name), ("count", all.Count), ("entries", shown), ("truncated", all.Count > shown.Count)));
        }

        static AgentResult ReadPalette(AgentArgs a)
        {
            var root = CurrentRoot();
            if (root == null) return NoAvatar(a.action);
            var list = FindNotes(root)?.palette ?? new List<AvistryHelperNotes.NamedColour>();
            return AgentResult.Ok(a.action, D(("avatar", root.name), ("count", list.Count),
                ("colours", list.Where(c => c != null).Select(c => (object)D(("name", c.name), ("colour", c.colour))).ToList())));
        }

        // A palette colour's #RRGGBB by name, or null. Called for every colour a helper call gives, so it stays cheap.
        static string PaletteColour(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try
            {
                var root = CurrentRoot();
                var palette = root == null ? null : FindNotes(root)?.palette;
                if (palette == null) return null;
                foreach (var c in palette)
                    if (c != null && string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase)) return c.colour;
            }
            catch (Exception) { }
            return null;
        }

        static AgentResult TryWord(string action, string raw, string param, out string word)
        {
            word = Scrub((raw ?? "").Trim());
            if (word.Length == 0) return Invalid(action, $"{param} is required.");
            if (word.Length > MaxWordChars) return Invalid(action, $"{param} is {word.Length} characters; the limit is {MaxWordChars}.", "Use a shorter word.");
            return null;
        }

        static AgentResult EditSaveColour(AvatarTextureWindow w, AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if ((fail = TryWord(a.action, a.name, "name", out string name)) != null) return fail;
            if (s_hex.IsMatch(name) || s_hex.IsMatch("#" + name)) return Invalid(a.action, "A colour name can't look like a colour code.", "Use a word such as \"hair\".");
            if (!TryColour(a.colour, out var c)) return Invalid(a.action, "colour must be #RRGGBB.", "For example #FF8800.");
            if ((fail = NotesFileOrNeeds(a.action, root, out var existing)) != null) return fail;
            if (existing != null && existing.palette.Count >= MaxPalette && !existing.palette.Any(x => x != null && string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase)))
                return Fail(a.action, AgentResult.Codes.TooLarge, $"The palette already has {MaxPalette} colours.", "Use forget_colour to remove one first.");
            string hex = Hex(c);
            return InScope(w, "Save a colour", EditAnswers(null), () =>
            {
                var notes = existing ?? CreateNotes(root);
                Undo.RecordObject(notes, "AI: Save a colour");
                var entry = notes.palette.FirstOrDefault(x => x != null && string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase));
                if (entry == null) notes.palette.Add(new AvistryHelperNotes.NamedColour { name = name, colour = hex });
                else { entry.name = name; entry.colour = hex; }
                EditorUtility.SetDirty(notes);
                AssetDatabase.SaveAssetIfDirty(notes);
                AgentLive.Touch("note", name, "Saved the colour " + name);
                return Done(a.action, D(("name", name), ("colour", hex), ("count", notes.palette.Count)), $"Saved the colour {name} {hex}");
            });
        }

        static AgentResult EditForgetColour(AvatarTextureWindow w, AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if ((fail = TryWord(a.action, a.name, "name", out string name)) != null) return fail;
            var notes = FindNotes(root);
            var entry = notes?.palette.FirstOrDefault(x => x != null && string.Equals(x.name, name, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
            {
                fail = Fail(a.action, AgentResult.Codes.NotFound, $"There is no saved colour called “{name}”.", "Use avistry_read palette for the names.");
                fail.nearest = Nearest(name, notes?.palette.Where(x => x != null).Select(x => x.name));
                return fail;
            }
            return InScope(w, "Forget a colour", EditAnswers(null), () =>
            {
                Undo.RecordObject(notes, "AI: Forget a colour");
                notes.palette.Remove(entry);
                EditorUtility.SetDirty(notes);
                AssetDatabase.SaveAssetIfDirty(notes);
                AgentLive.Touch("note", name, "Forgot the colour " + name);
                return Done(a.action, D(("count", notes.palette.Count)), "Forgot the colour " + entry.name);
            });
        }

        // The asset GUID of the texture the Textures window is on, so piece ids are only used for that texture.
        static string CurrentTextureGuid(AvatarTextureWindow w)
        {
            var slot = w?.AutoCurrentSlot;
            if (slot == null) return null;
            string path = !string.IsNullOrEmpty(slot.assetPath) ? slot.assetPath : slot.texture != null ? AssetDatabase.GetAssetPath(slot.texture) : null;
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.AssetPathToGUID(path);
        }

        static AgentResult EditNameThing(AvatarTextureWindow w, AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if ((fail = TryWord(a.action, a.word, "word", out string word)) != null) return fail;
            bool hasIds = a.ids != null && a.ids.Length > 0, hasPart = !string.IsNullOrWhiteSpace(a.part) || !string.IsNullOrWhiteSpace(a.partId), hasBone = !string.IsNullOrWhiteSpace(a.bone);
            if ((hasIds ? 1 : 0) + (hasPart ? 1 : 0) + (hasBone ? 1 : 0) != 1)
                return Invalid(a.action, "Give exactly one of part, ids or bone.", "For example word \"the fluffy bit\" with ids [12, 13].");
            string kind, target, texture = null;
            if (hasIds)
            {
                if (w == null) return NoWindow(a.action);
                if (a.ids.Length > MaxAliasPieces) return Fail(a.action, AgentResult.Codes.TooLarge, $"At most {MaxAliasPieces} pieces in one name.", "Name a smaller group.");
                if (!TryIds(w, a.ids, a.action, out var ids, out fail)) return fail;
                texture = CurrentTextureGuid(w);
                if (texture == null) return NoTarget(a.action);
                kind = "pieces";
                target = string.Join(",", ids.OrderBy(i => i));
            }
            else if (hasPart)
            {
                var parts = PartsUnder(root);
                var r = !string.IsNullOrEmpty(a.partId) ? parts.FirstOrDefault(p => PartId(p) == a.partId)
                    : parts.FirstOrDefault(p => string.Equals(p.name, a.part.Trim(), StringComparison.OrdinalIgnoreCase));
                if (r == null)
                {
                    fail = Fail(a.action, AgentResult.Codes.NotFound, $"No part called “{Clip(a.part ?? "")}” under this avatar.", "Use avistry_read parts for the names.");
                    fail.nearest = Nearest(a.part, parts.Select(p => p.name));
                    return fail;
                }
                kind = "part"; target = r.name;
            }
            else
            {
                string b = a.bone.Trim();
                var bones = root.GetComponentsInChildren<Transform>(true);
                var t = bones.FirstOrDefault(x => string.Equals(x.name, b, StringComparison.OrdinalIgnoreCase));
                if (t == null)
                {
                    fail = Fail(a.action, AgentResult.Codes.NotFound, $"No bone called “{Clip(b)}” under this avatar.", "Use the bone name shown by avistry_read pieces.");
                    fail.nearest = Nearest(b, bones.Select(x => x.name));
                    return fail;
                }
                kind = "bone"; target = t.name;
            }
            if ((fail = NotesFileOrNeeds(a.action, root, out var existing)) != null) return fail;
            bool Same(AvistryHelperNotes.Alias x) => x != null && string.Equals(x.word, word, StringComparison.OrdinalIgnoreCase) && x.kind == kind && (x.texture ?? "") == (texture ?? "");
            if (existing != null && existing.aliases.Count >= MaxAliases && !existing.aliases.Any(Same))
                return Fail(a.action, AgentResult.Codes.TooLarge, $"There are already {MaxAliases} names.", "Use forget_name to remove one first.");
            return InScope(w, "Name a thing", EditAnswers(null), () =>
            {
                var notes = existing ?? CreateNotes(root);
                Undo.RecordObject(notes, "AI: Name a thing");
                var entry = notes.aliases.FirstOrDefault(Same);
                if (entry == null) notes.aliases.Add(new AvistryHelperNotes.Alias { word = word, kind = kind, target = target, texture = texture });
                else { entry.word = word; entry.target = target; }
                EditorUtility.SetDirty(notes);
                AssetDatabase.SaveAssetIfDirty(notes);
                AgentLive.Touch("note", word, "Named " + word);
                return Done(a.action, D(("word", word), ("kind", kind), ("target", target), ("count", notes.aliases.Count)), $"Remembered “{word}”");
            });
        }

        static AgentResult EditForgetName(AvatarTextureWindow w, AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            if ((fail = TryWord(a.action, a.word, "word", out string word)) != null) return fail;
            var notes = FindNotes(root);
            var hits = notes?.aliases.Where(x => x != null && string.Equals(x.word, word, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits == null || hits.Count == 0)
            {
                fail = Fail(a.action, AgentResult.Codes.NotFound, $"There is no saved name “{word}”.", "Use name_thing to add one.");
                fail.nearest = Nearest(word, notes?.aliases.Where(x => x != null).Select(x => x.word));
                return fail;
            }
            return InScope(w, "Forget a name", EditAnswers(null), () =>
            {
                Undo.RecordObject(notes, "AI: Forget a name");
                foreach (var h in hits) notes.aliases.Remove(h);
                EditorUtility.SetDirty(notes);
                AssetDatabase.SaveAssetIfDirty(notes);
                AgentLive.Touch("note", word, "Forgot the name " + word);
                return Done(a.action, D(("count", notes.aliases.Count)), $"Forgot “{word}”");
            });
        }

        // The person's own words for things that appear in text, longest first: (kind part|pieces|bone, target, texture).
        // Pieces only count on the texture the Textures window is on now.
        static List<(string kind, string target, string texture)> AliasesIn(string text)
        {
            var found = new List<(string kind, string target, string texture)>();
            if (string.IsNullOrEmpty(text)) return found;
            try
            {
                var root = CurrentRoot();
                var aliases = root == null ? null : FindNotes(root)?.aliases;
                if (aliases == null || aliases.Count == 0) return found;
                string guid = null;
                bool guidRead = false;
                foreach (var x in aliases.Where(x => x != null && !string.IsNullOrEmpty(x.word)).OrderByDescending(x => x.word.Length))
                {
                    if (text.IndexOf(x.word, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (x.kind == "pieces")
                    {
                        if (!guidRead) { guidRead = true; guid = CurrentTextureGuid(Window()); }
                        if (guid == null || guid != x.texture) continue;
                    }
                    found.Add((x.kind, x.target, x.texture));
                }
            }
            catch (Exception) { }
            return found;
        }

        // One note on the avatar, "handoff", that the next session reads first. A new one replaces the old.
        static AgentResult EditHandoff(AvatarTextureWindow w, AgentArgs a)
        {
            if (!RequireAvatar(a.action, out var root, out var fail)) return fail;
            string done = Scrub((a.done ?? "").Trim()), next = Scrub((a.next ?? "").Trim());
            if (done.Length == 0 && next.Length == 0) return Invalid(a.action, "Give done, next or both.", "Say what is finished and what is left.");
            string text = (done.Length > 0 ? "Done: " + done : "") + (done.Length > 0 && next.Length > 0 ? "\n" : "") + (next.Length > 0 ? "Next: " + next : "");
            if (text.Length > MaxNoteText) return Invalid(a.action, $"The handoff is {text.Length} characters; the limit is {MaxNoteText}.", "Make done and next shorter.");
            if ((fail = NotesFileOrNeeds(a.action, root, out var existing)) != null) return fail;
            return InScope(w, "Leave a handoff", EditAnswers(null), () =>
            {
                var notes = existing ?? CreateNotes(root);
                Undo.RecordObject(notes, "AI: Leave a handoff");
                var note = notes.notes.FirstOrDefault(x => x != null && x.topic == "handoff");
                if (note == null)
                {
                    if (notes.notes.Count >= MaxNotes) return Fail(a.action, AgentResult.Codes.TooLarge, $"This avatar already has {MaxNotes} notes.", "Use forget to remove old ones first.");
                    note = new AvistryHelperNotes.Note { id = NewNoteId(notes.notes, FindHabits()?.notes), topic = "handoff", about = "", by = "helper" };
                    notes.notes.Add(note);
                }
                note.text = text;
                note.pinned = true;
                note.updated = Today();
                EditorUtility.SetDirty(notes);
                AssetDatabase.SaveAssetIfDirty(notes);
                AgentLive.Touch("note", note.id, text);
                return Done(a.action, D(("note_id", note.id)), "Left a handoff note");
            });
        }
    }
}

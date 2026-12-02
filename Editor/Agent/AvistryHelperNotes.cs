using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // Notes the AI helper keeps about one avatar, saved as "<avatar>_avistry_notes.asset". The person can read and
    // edit them in the Inspector. Editor only: nothing references it, so it never reaches the upload. It is a
    // serialised contract: never rename a field without [FormerlySerializedAs].
    internal sealed class AvistryHelperNotes : ScriptableObject
    {
        [Serializable]
        public sealed class Note
        {
            [Tooltip("Short id the AI helper uses to find this note. Leave it as it is.")]
            public string id;
            [Tooltip("What the note is about: look, parts, switches, performance, upload, todo, avoid or other.")]
            public string topic = "other";
            [TextArea(1, 4)]
            [Tooltip("The note itself, up to 400 characters.")]
            public string text;
            [Tooltip("Optional: the part, piece or switch this is about.")]
            public string about;
            [Tooltip("Who wrote it: helper or person.")]
            public string by = "person";
            [Tooltip("Pinned notes are shown to the AI helper at the start of every session.")]
            public bool pinned;
            [Tooltip("Date it was last changed (UTC, yyyy-MM-dd).")]
            public string updated;
            [Tooltip("Why this matters.")]
            public string why;
            [Tooltip("decision, failed_try, preference or fact.")]
            public string kind;
            [Tooltip("What the note is tied to: switch, piece, layer or part.")]
            public string refKind;
            [Tooltip("The id of that switch, piece, layer or part.")]
            public string refId;
            [Tooltip("Its name when the note was written, to notice a rename.")]
            public string refLabel;
        }

        [Serializable]
        public sealed class NamedColour
        {
            public string name;
            [Tooltip("#RRGGBB")]
            public string colour;
        }

        [Serializable]
        public sealed class Alias
        {
            [Tooltip("The person's own word, for example 'the fluffy bit'.")]
            public string word;
            [Tooltip("part, pieces or bone.")]
            public string kind;
            [Tooltip("The part name, bone name or piece ids (comma separated).")]
            public string target;
            [Tooltip("For pieces: the texture they belong to.")]
            public string texture;
        }

        [Serializable]
        public sealed class HandsOff
        {
            [Tooltip("piece, layer or switch.")]
            public string kind;
            [Tooltip("The piece id, layer id or switch id.")]
            public string id;
            [Tooltip("Its name, as shown to the person.")]
            public string label;
            [Tooltip("For pieces: the texture they belong to.")]
            public string texture;
        }

        [Serializable]
        public sealed class JournalEntry
        {
            [Tooltip("When (UTC, yyyy-MM-dd HH:mm).")]
            public string when;
            public string text;
        }

        [Tooltip("Which avatar these notes belong to (scene path and Hierarchy path).")]
        public string avatarKey;
        [Tooltip("The avatar's name when the file was made.")]
        public string avatarName;
        public List<Note> notes = new List<Note>();
        [Tooltip("Colours the person accepted for this avatar, by name.")]
        public List<NamedColour> palette = new List<NamedColour>();
        [Tooltip("The person's own names for parts, pieces and bones.")]
        public List<Alias> aliases = new List<Alias>();
        [Tooltip("Things the AI helper may read but never change.")]
        public List<HandsOff> handsOff = new List<HandsOff>();
        [Tooltip("A short log of what the AI helper changed, newest last.")]
        public List<JournalEntry> journal = new List<JournalEntry>();
        [Tooltip("The upload checklist as it was last time, to show what changed.")]
        public List<string> uploadLast = new List<string>();
    }
}

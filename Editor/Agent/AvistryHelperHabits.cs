using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // The helper's notes for every avatar in the project ("never touch the eyes") and the step lists the person saved
    // as macros. Saved as Assets/Avistry/avistry_helper_habits.asset. Editor only: nothing references it. It is a
    // serialised contract: never rename a field without [FormerlySerializedAs].
    internal sealed class AvistryHelperHabits : ScriptableObject
    {
        [Serializable]
        public sealed class Macro
        {
            [Tooltip("The name the helper uses to run it.")]
            public string name;
            [Tooltip("What it does, in a few words.")]
            public string summary;
            [TextArea(2, 8)]
            [Tooltip("The steps, as the helper sent them (JSON).")]
            public string steps;
            [Tooltip("Date it was saved (UTC, yyyy-MM-dd).")]
            public string updated;
        }

        public List<AvistryHelperNotes.Note> notes = new List<AvistryHelperNotes.Note>();
        public List<Macro> macros = new List<Macro>();
    }
}

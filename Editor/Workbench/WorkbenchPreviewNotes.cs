using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    [FilePath("ProjectSettings/AvistryWorkbenchPreviewNotes.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class WorkbenchPreviewNotes : ScriptableSingleton<WorkbenchPreviewNotes>
    {
        [Serializable]
        internal sealed class Note
        {
            public string avatar;
            public string text;
            public string clip;
            public string checkpoint;
            public string[] visibleParts, enabledRenderers;
            public WorkbenchPreviewRig.ShapeWeight[] shapeWeights;
            public Vector2 orbit;
            public Vector3 centre;
            public float radius, time;
            public WorkbenchPreviewRig.Pose pose;
            public WorkbenchPreviewRig.Lighting lighting;
        }

        [SerializeField] List<Note> _notes = new List<Note>();

        void OnEnable() => Undo.undoRedoPerformed += SaveAfterUndo;
        void OnDisable() => Undo.undoRedoPerformed -= SaveAfterUndo;
        void SaveAfterUndo() => Save(true);

        internal static string Key(Transform root)
        {
            if (!root || !root.gameObject.scene.IsValid() || string.IsNullOrEmpty(root.gameObject.scene.path))
                return null;
            var id = GlobalObjectId.GetGlobalObjectIdSlow(root.gameObject);
            return id.targetObjectId != 0 ? id.ToString() : null;
        }

        internal static string AssetKey(UnityEngine.Object asset)
        {
            if (!asset || !EditorUtility.IsPersistent(asset)) return null;
            return GlobalObjectId.GetGlobalObjectIdSlow(asset).ToString();
        }

        internal static T FindAsset<T>(string key) where T : UnityEngine.Object =>
            !string.IsNullOrEmpty(key) && GlobalObjectId.TryParse(key, out var id)
                ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as T : null;

        internal Note[] For(string key) =>
            string.IsNullOrEmpty(key) ? Array.Empty<Note>() : _notes.Where(note => note.avatar == key).ToArray();

        internal void Add(Note note)
        {
            Undo.RegisterCompleteObjectUndo(this, Loc.T("Save preview note"));
            _notes.Add(note);
            Save(true);
        }

        internal void Remove(Note note)
        {
            if (!_notes.Contains(note)) return;
            Undo.RegisterCompleteObjectUndo(this, Loc.T("Remove preview note"));
            _notes.Remove(note);
            Save(true);
        }
    }
}

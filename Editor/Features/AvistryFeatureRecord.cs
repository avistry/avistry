using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // One per avatar, saved next to the copies as "<avatar>_avistry_features.asset". It is a serialised contract:
    // never rename a field without [FormerlySerializedAs], never move the class without [MovedFrom].
    internal sealed class AvistryFeatureRecord : ScriptableObject
    {
        public const string Kind_Controller = "controller", Kind_Menu = "menu", Kind_Parameters = "parameters", Kind_Other = "other";

        [Serializable]
        public sealed class CopyEntry
        {
            public string kind;
            public string originalGuid;
            public string copyGuid;
            public int playableType = -1; // for controllers: which playable layer it was used on
        }

        [Serializable]
        public sealed class ControlSnapshot
        {
            public string name;
            public int type;
            public string parameter;
            public float value;
            public int style;
            public List<string> subParameters = new List<string>();
            public List<string> labelNames = new List<string>();
            public List<string> labelIconGuids = new List<string>();
            public string iconGuid;
            public string subMenuGuid;
            public string pageGuid;   // guid of the page asset it was removed from, as it was then
            public string pagePath;   // breadcrumb, for the plan dialog
            public int pageIndex;     // position in the page's control list
        }

        [Serializable]
        public sealed class ParamSnapshot
        {
            public string name;
            public int valueType;
            public float defaultValue;
            public bool saved = true;
            public bool synced = true;
            public int listIndex;
            public bool removedFromList; // reserved: serialised in saved records
        }

        [Serializable]
        public sealed class HiddenFeature
        {
            public string featureId;
            public string label;
            public List<ControlSnapshot> controls = new List<ControlSnapshot>();
            public bool hasParameter;
            public ParamSnapshot parameter = new ParamSnapshot();
        }

        [Serializable]
        public sealed class HiddenComponent
        {
            public string featureId;
            public string label;
            public string objectPath;    // hierarchy path under the avatar root
            public string typeName;      // full name of the component type
            public string json;          // EditorJsonUtility.ToJson of the component
            public int siblingIndex = -1; // reserved: serialised in saved records
        }

        public string avatarKey = "";
        public string avatarName = "";
        public List<CopyEntry> copies = new List<CopyEntry>();
        public List<HiddenFeature> hiddenFeatures = new List<HiddenFeature>();
        public List<HiddenComponent> hiddenComponents = new List<HiddenComponent>();

        internal CopyEntry FindByCopy(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            foreach (var c in copies) if (c.copyGuid == guid) return c;
            return null;
        }

        internal CopyEntry FindByOriginal(string guid, string kind = null)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            for (int i = copies.Count - 1; i >= 0; i--)
                if (copies[i].originalGuid == guid && (kind == null || copies[i].kind == kind)) return copies[i];
            return null;
        }

        internal bool IsCopy(string guid) => FindByCopy(guid) != null;

        internal void AddCopy(string kind, string originalGuid, string copyGuid, int playableType = -1)
        {
            if (FindByCopy(copyGuid) != null) return;
            copies.Add(new CopyEntry { kind = kind, originalGuid = originalGuid, copyGuid = copyGuid, playableType = playableType });
        }

        internal HiddenFeature FindHidden(string featureId)
        {
            foreach (var h in hiddenFeatures) if (h.featureId == featureId) return h;
            return null;
        }

        // Menu edits keep what Bring back needs in step. Callers record Undo on the record first.
        // A folder renamed from oldPath to newPath: every hidden item that sat inside it is now in the new path.
        internal void RenamePath(string oldPath, string newPath)
        {
            if (string.IsNullOrEmpty(oldPath)) return;
            foreach (var h in hiddenFeatures)
                foreach (var s in h.controls)
                {
                    if (s.pagePath == oldPath) s.pagePath = newPath;
                    else if (s.pagePath != null && s.pagePath.StartsWith(oldPath + "/", StringComparison.Ordinal)) s.pagePath = newPath + s.pagePath.Substring(oldPath.Length);
                }
        }

        // A control left a page at removedAt (-1: none) and another went in at insertedAt (-1: none); hidden items on
        // that page keep their place among the neighbours.
        internal void ShiftIndexes(string pageGuid, int removedAt, int insertedAt)
        {
            if (string.IsNullOrEmpty(pageGuid)) return;
            foreach (var h in hiddenFeatures)
                foreach (var s in h.controls)
                {
                    if (s.pageGuid != pageGuid) continue;
                    if (removedAt >= 0 && s.pageIndex > removedAt) s.pageIndex--;
                    if (insertedAt >= 0 && s.pageIndex >= insertedAt) s.pageIndex++;
                }
        }

        // Callers record Undo on the record before changing it; this only marks it for saving.
        internal void MarkDirty() => UnityEditor.EditorUtility.SetDirty(this);
    }
}

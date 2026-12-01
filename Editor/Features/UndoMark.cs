using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;

namespace Avistry.Textures
{
    // Unity opens a new undo group on every mouse-down, so the current group's name cannot tell whether an action is
    // still the newest step. The undo list can: the mark is its size plus its first and last names.
    internal static class UndoMark
    {
        static MethodInfo s_get;
        static bool s_tried;

        // Empty when the list cannot be read; callers then offer no Undo button.
        internal static string Now()
        {
            if (!s_tried)
            {
                s_tried = true;
                s_get = typeof(Undo).GetMethod("GetRecords", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(List<string>), typeof(List<string>) }, null);
            }
            if (s_get == null) return "";
            try
            {
                // Close the open group first so the count does not change when the next click opens a new one.
                Undo.IncrementCurrentGroup();
                var undo = new List<string>();
                var redo = new List<string>();
                s_get.Invoke(null, new object[] { undo, redo });
                if (undo.Count == 0) return "";
                return undo.Count + "|" + undo[0] + "|" + undo[undo.Count - 1];
            }
            catch (Exception) { return ""; }
        }

        internal static bool IsNewest(string mark) => mark.Length > 0 && Now() == mark;
    }
}

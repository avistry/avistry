using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Spec in, changes out. The GUI and tests call this; it owns the Undo group, the budget check and the choice of writer.
    internal static class ToggleCreator
    {
        internal sealed class Result
        {
            internal bool ok;
            internal string message = "";
            internal List<string> details = new List<string>();
            internal bool usedModularAvatar;
            internal List<string> files = new List<string>();
        }

        internal static int BitCost(ToggleSpec s) => !s.synced ? 0 : s.kind == ToggleKind.Switch ? 1 : 8;

        internal static int UsedBits(Component d) => Vrc.SyncedBits(Vrc.ReadParams(Vrc.GetParameters(d)));

        // Whether the avatar's menu has a page with room (the new control needs one slot).
        internal static bool HasRoom(Component d) => Vrc.GetMenu(d) != null && Vrc.WalkMenu(Vrc.GetMenu(d)).Any(p => !p.repeat && p.controls.Count < Vrc.MaxControlsPerPage);

        internal static string Noun(ToggleSpec s) =>
            s.kind == ToggleKind.Switch ? Loc.T("switch") : s.kind == ToggleKind.Slider ? Loc.T("slider") : Loc.T("outfit set");

        internal static bool UseModularAvatar(ToggleSpec s) => ToggleWriterMA.Available && ToggleWriterMA.Unsupported(s) == null;

        // Plain sentences for the "what will be added" dialog.
        internal static string Describe(Component d, ToggleSpec s)
        {
            var lines = new List<string>();
            string kind = s.kind == ToggleKind.Switch ? Loc.T("switch") : s.kind == ToggleKind.Slider ? Loc.T("slider") : Loc.T("pick-one set");
            lines.Add(Loc.F("Add a {0} called '{1}' that changes {2} thing(s).", kind, s.name.Trim(), s.TargetCount()));
            lines.Add(Loc.T("Your original files are not changed. Ctrl+Z removes it again."));
            if (UseModularAvatar(s)) lines.Add(Loc.F("It is added as one new object named Avistry - {0} on your avatar.", s.name.Trim()));
            else lines.Add(Loc.T("Avistry makes copies of your avatar's animation and menu files (ending in _avistry) and uses those. Your originals stay as they are."));
            if (s.AllTargets().Any(t => t.values.Count > 0)) lines.Add(Loc.T("Materials that change are copied first (ending in _ats)."));
            return string.Join("\n\n", lines);
        }

        // Builds without writing anything. Callers free the clips with Discard.
        internal static ToggleBuild Plan(Component d, ToggleSpec s)
        {
            var used = Vrc.ReadParams(Vrc.GetParameters(d)).Select(p => p.name).ToList();
            var b = ToggleBuilder.Build(s, d.transform, used);
            if (!b.Ok) return b;
            int left = Vrc.MaxSyncedBits - UsedBits(d);
            if (b.bits > 0 && b.bits > left) b.errors.Add(Loc.F("This needs {0} menu memory slots but only {1} are left. Turn off 'Shared with other players' or remove something first.", b.bits, Mathf.Max(0, left)));
            if (!UseModularAvatar(s) && !HasRoom(d)) b.errors.Add(Loc.T("Every menu page is full (8 items) or the avatar has no menu. Free one slot first."));
            return b;
        }

        internal static void Discard(ToggleBuild b)
        {
            if (b == null) return;
            foreach (var c in b.clips) if (c.clip != null && !EditorUtility.IsPersistent(c.clip)) Object.DestroyImmediate(c.clip);
        }

        internal static Result Create(Component d, ToggleSpec s)
        {
            var r = new Result();
            var b = Plan(d, s);
            if (!b.Ok) { r.message = b.errors[0]; Discard(b); return r; }
            r.details.AddRange(b.warnings);
            string name = s.name.Trim();
            string undoName = Loc.F("Add {0} {1}", Noun(s), name);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            try
            {
                if (b.materialValues.Count > 0 && !ToggleMaterials.Prepare(b.materialValues, r.details, out string matError))
                {
                    // Prepare may already have swapped in material copies; the switch was not made, so neither are they.
                    Undo.RevertAllDownToGroup(group);
                    r.message = matError;
                    return r;
                }

                string fallback = null;
                if (ToggleWriterMA.Available)
                {
                    if (ToggleWriterMA.Write(d, s, b, s.menuPage, r.details, out string maError)) { r.ok = r.usedModularAvatar = true; r.message = Loc.F("Added '{0}' with Modular Avatar.", name); }
                    else fallback = maError;
                }
                if (!r.ok)
                {
                    var w = new ToggleWriterOwn.Written();
                    if (ToggleWriterOwn.Write(d, b, s.menuPage, undoName, w, out string error))
                    {
                        r.ok = true;
                        r.message = Loc.F("Added '{0}'.", name);
                        if (fallback != null) r.details.Add(Loc.F("Avistry's own writer was used because {0}.", fallback));
                        r.details.AddRange(w.notes);
                        r.files.AddRange(w.files);
                    }
                    else r.message = error;
                }
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
                Discard(b);
                FeatureScanner.Invalidate();
            }
            return r;
        }
    }
}

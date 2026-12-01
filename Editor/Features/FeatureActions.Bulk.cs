using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Hide or bring back several switches with one question and one Undo step. Each one still goes through Hide or
    // BringBack, so the copies, the snapshots and the Bring back order work as they do one at a time.
    internal static partial class FeatureActions
    {
        const int NamesInQuestion = 12;

        static string NameList(IList<Feature> items)
        {
            var lines = items.Take(NamesInQuestion).Select(f => "• " + f.label).ToList();
            if (items.Count > NamesInQuestion) lines.Add(Loc.F("and {0} more", items.Count - NamesInQuestion));
            return string.Join("\n", lines);
        }

        // The avatar is read again before each item: the menu pages it points at change after every hide.
        static FeatureGraph Reread(Component d) { FeatureScanner.Invalidate(); return FeatureScanner.Get(d); }

        internal static Result HideMany(FeatureGraph g, IList<Feature> picked)
        {
            if (g == null) return Fail(Loc.T("No avatar is selected."));
            var items = new List<Feature>();
            var skipped = new List<string>();
            foreach (var f in picked)
            {
                if (CanHide(f, out string why)) items.Add(f);
                else if (!f.hidden) skipped.Add(f.label + ": " + why);
            }
            if (items.Count == 0) return Fail(skipped.Count > 0 ? string.Join("\n", skipped) : Loc.T("Nothing selected can be hidden."));
            string body = NameList(items) + "\n\n" + Loc.T("They stay: their animations, values and menu memory.") + "\n" + CopyNotice(g) + "\n" + Loc.T("Bring back puts each one exactly where it was.");
            if (FeatureCopies.SharedParameterUsers(g.descriptor).Count > 0) body += "\n" + Loc.T("Another avatar uses the same value list. Hide it there too before you upload both.");
            if (!StudioDialog.Ask(Loc.F("Hide {0} switches?", items.Count), body, Loc.T("Hide them"), Loc.T("Cancel"))) return Cancelled();

            var d = g.descriptor;
            int group = BeginGroup(Loc.F("Hide {0} switches", items.Count));
            int done = 0;
            var hideNotes = new List<string>();
            foreach (var f in items)
            {
                var fresh = Reread(d);
                var now = fresh?.FindById(f.id);
                if (now == null || now.hidden) continue;
                var r = Hide(fresh, now, false, false);
                if (!r.ok) { Undo.RevertAllDownToGroup(group); FeatureScanner.Invalidate(); return Fail(Loc.F("Could not hide '{0}': {1} Nothing was changed.", f.label, r.message)); }
                foreach (var n in r.notes) if (!hideNotes.Contains(n)) hideNotes.Add(n);
                done++;
            }
            Undo.SetCurrentGroupName(Loc.F("Hide {0} switches", items.Count));
            Undo.CollapseUndoOperations(group);
            var res = Finish(g, done == 1 ? Loc.T("1 switch is hidden. Bring back puts it back.") : Loc.F("{0} switches are hidden. Bring back puts them back.", done));
            res.notes.AddRange(hideNotes);
            foreach (string s in skipped) res.notes.Add(Loc.F("Skipped {0}", s));
            return res;
        }

        // Newest hidden first, so a page that Hide emptied and unlinked is linked again before the items on it come back.
        internal static Result BringBackMany(FeatureGraph g, IList<Feature> picked)
        {
            if (g == null) return Fail(Loc.T("No avatar is selected."));
            var items = picked.Where(f => f.hidden).ToList();
            if (items.Count == 0) return Fail(Loc.T("Nothing selected is hidden."));
            var order = g.record == null ? new List<string>() : g.record.hiddenFeatures.Select(h => h.featureId).ToList();
            items = items.OrderByDescending(f => order.IndexOf(f.id)).ToList();
            if (!StudioDialog.Ask(Loc.F("Bring back {0} switches?", items.Count), NameList(items) + "\n\n" + CopyNotice(g), Loc.T("Bring back"), Loc.T("Cancel"))) return Cancelled();

            var d = g.descriptor;
            int group = BeginGroup(Loc.F("Bring back {0} switches", items.Count));
            int done = 0;
            var notes = new List<string>();
            foreach (var f in items)
            {
                var fresh = Reread(d);
                var now = fresh?.FindById(f.id);
                if (now == null || !now.hidden) continue;
                var r = BringBack(fresh, now, false, false);
                if (!r.ok) { Undo.RevertAllDownToGroup(group); FeatureScanner.Invalidate(); return Fail(Loc.F("Could not bring back '{0}': {1} Nothing was changed.", f.label, r.message)); }
                notes.AddRange(r.notes);
                done++;
            }
            Undo.SetCurrentGroupName(Loc.F("Bring back {0} switches", items.Count));
            Undo.CollapseUndoOperations(group);
            var res = Finish(g, done == 1 ? Loc.T("1 switch is back in the menu.") : Loc.F("{0} switches are back in the menu.", done));
            res.notes.AddRange(notes);
            return res;
        }
    }
}

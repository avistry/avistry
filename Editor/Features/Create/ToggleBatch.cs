using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // "One switch each": the parts of one switch spec become one spec per part, planned together and made in one Undo step.
    internal static class ToggleBatch
    {
        // Each switch starts the way its part looks now, like the first part of a single switch (see FollowScene).
        internal static List<ToggleSpec> Split(ToggleSpec all)
        {
            var list = new List<ToggleSpec>();
            foreach (var o in all.targets.objects)
            {
                if (o.go == null) continue;
                var s = new ToggleSpec
                {
                    name = Vrc.Plain(o.go.name), kind = ToggleKind.Switch, presetId = all.presetId, saved = all.saved, synced = all.synced,
                    menuPage = all.menuPage, defaultOn = o.go.activeInHierarchy
                };
                s.targets.objects.Add(new ObjectTarget { go = o.go, shownWhenOn = true });
                list.Add(s);
            }
            return list;
        }

        // Plain sentences for everything that stops the batch. Nothing is written.
        internal static List<string> Plan(Component d, List<ToggleSpec> specs)
        {
            var errors = new List<string>();
            if (specs.Count == 0) { errors.Add(Loc.T("Add a part first.")); return errors; }
            foreach (var s in specs)
            {
                if (string.IsNullOrWhiteSpace(s.name)) { errors.Add(Loc.F("'{0}' has no name to use in the menu.", s.targets.objects[0].go.name)); continue; }
                var b = ToggleCreator.Plan(d, s);
                if (!b.Ok) errors.Add(s.name + ": " + b.errors[0]);
                ToggleCreator.Discard(b);
            }
            if (errors.Count > 0) return errors;
            int left = Vrc.MaxSyncedBits - ToggleCreator.UsedBits(d);
            int bits = specs.Sum(ToggleCreator.BitCost);
            if (bits > left) errors.Add(Loc.F("These switches need {0} menu memory slots but only {1} are left. Turn off 'Shared with other players' or remove something first.", bits, Mathf.Max(0, left)));
            // Modular Avatar adds items without a page limit; Avistry's own writer puts them all on one page.
            if (!ToggleCreator.UseModularAvatar(specs[0]))
            {
                var page = specs[0].menuPage != null ? specs[0].menuPage : Vrc.GetMenu(d);
                int free = page == null ? 0 : Vrc.MaxControlsPerPage - Vrc.ReadControls(page).Count;
                if (specs.Count > free) errors.Add(Loc.F("The menu page has room for {0} more items, but {1} switches were asked for. Choose a page with more room.", Mathf.Max(0, free), specs.Count));
            }
            return errors;
        }

        internal static string Describe(Component d, List<ToggleSpec> specs)
        {
            var lines = new List<string> { string.Join("\n", specs.Select(s => "• " + s.name.Trim())) };
            lines.Add(Loc.T("Your original files are not changed. Ctrl+Z removes them all again."));
            lines.Add(ToggleCreator.UseModularAvatar(specs[0]) ? Loc.T("Each one is added as a new object on your avatar, named 'Avistry - ' and the part's name.")
                : Loc.T("Avistry makes copies of your avatar's animation and menu files (ending in _avistry) and uses those. Your originals stay as they are."));
            return string.Join("\n\n", lines);
        }

        // All or nothing: one failure takes the earlier switches back out.
        internal static ToggleCreator.Result CreateAll(Component d, List<ToggleSpec> specs)
        {
            var result = new ToggleCreator.Result();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Loc.F("Add {0} switches", specs.Count));
            foreach (var s in specs)
            {
                var r = ToggleCreator.Create(d, s);
                if (!r.ok)
                {
                    Undo.RevertAllDownToGroup(group);
                    FeatureScanner.Invalidate();
                    result.message = Loc.F("Could not add '{0}': {1} Nothing was changed.", s.name, r.message);
                    return result;
                }
                result.details.AddRange(r.details);
                result.files.AddRange(r.files);
                result.usedModularAvatar |= r.usedModularAvatar;
            }
            Undo.SetCurrentGroupName(Loc.F("Add {0} switches", specs.Count));
            Undo.CollapseUndoOperations(group);
            FeatureScanner.Invalidate();
            result.ok = true;
            result.message = Loc.F("Added {0} switches.", specs.Count);
            return result;
        }
    }
}

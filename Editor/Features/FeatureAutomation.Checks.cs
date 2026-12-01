using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // Test and AI-helper entry points for the Checks and Menu tabs. FeatureAutomation is not partial, so these live
    // here. Methods that change something return null when it worked, or the reason it did not; Detail holds the text.
    internal static class FeatureAutomationChecks
    {
        internal static string Detail = "";

        static FeatureGraph Fresh(Component d)
        {
            FeatureScanner.Invalidate();
            return FeatureScanner.Get(d);
        }

        static string Done(FeatureActions.Result r)
        {
            Detail = r.Text;
            if (r.ok) return null;
            return r.cancelled ? "Cancelled." : string.IsNullOrEmpty(r.message) ? "Failed." : r.message;
        }

        // One entry per finding, in the order the Checks tab lists them within a severity: the code, repeated per finding.
        internal static string[] AutoFindingCodes(Component d)
        {
            var g = Fresh(d);
            return g == null ? new string[0] : g.findings.Select(f => f.code).ToArray();
        }

        // The label of the fix button for the index-th finding with this code, "" when it has none, null when there is no such finding.
        internal static string AutoFixLabel(Component d, string code, int index)
        {
            var g = Fresh(d);
            var list = g?.findings.Where(f => f.code == code).ToList();
            return list == null || index >= list.Count ? null : list[index].fixLabel ?? "";
        }

        internal static string AutoFixFinding(Component d, string code, int index)
        {
            var g = Fresh(d);
            var list = g?.findings.Where(f => f.code == code && f.fix != null).ToList();
            if (list == null || index < 0 || index >= list.Count) return "No such finding with a fix.";
            return Done(list[index].fix(g));
        }

        static Vrc.MenuControl ItemAt(FeatureGraph g, string pagePath, int index, out string error)
        {
            error = null;
            var page = g?.menus.FirstOrDefault(p => !p.repeat && p.path == pagePath);
            if (page == null) { error = "No such menu page."; return null; }
            if (index < 0 || index >= page.controls.Count) { error = "No such item."; return null; }
            return page.controls[index];
        }

        internal static string AutoSuggestName(Component d, string pagePath, int index)
        {
            var g = Fresh(d);
            var c = ItemAt(g, pagePath, index, out _);
            return c == null ? null : FeatureActions.SuggestName(g, c);
        }

        internal static string AutoRenameMenuItem(Component d, string pagePath, int index, string name)
        {
            var g = Fresh(d);
            var c = ItemAt(g, pagePath, index, out string error);
            return c == null ? error : Done(FeatureActions.RenameMenuItem(g, c, name));
        }

        // Same page: the item ends at position `at`. Another page: it goes in at `at` (a big number means the end).
        internal static string AutoMoveMenuItem(Component d, string pagePath, int index, string targetPath, int at)
        {
            var g = Fresh(d);
            var c = ItemAt(g, pagePath, index, out string error);
            if (c == null) return error;
            if (targetPath == pagePath) return Done(FeatureActions.MoveMenuItem(g, c, at - index));
            var target = g.menus.FirstOrDefault(p => !p.repeat && p.path == targetPath);
            return target == null ? "No such menu page." : Done(FeatureActions.MoveMenuItemToPage(g, c, target, at));
        }

        // One line per shared-slot holder, biggest first: label|bits
        internal static string[] AutoSlotUsers(Component d)
        {
            var g = Fresh(d);
            return FeatureSlotUsers.Of(g).Select(r => r.label + "|" + r.bits).ToArray();
        }
    }
}

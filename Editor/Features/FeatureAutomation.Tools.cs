using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // Test entry points for trying switches that Modular Avatar or VRCFury build at upload. Each returns null when it
    // worked or the reason it did not; Detail holds the text.
    internal static class FeatureAutomationTools
    {
        internal static string Detail = "";

        static Feature Find(Component d, string label, out FeatureGraph g)
        {
            FeatureScanner.Invalidate();
            g = FeatureScanner.Get(d);
            return g?.features.FirstOrDefault(f => f.label == label);
        }

        // The Play test the row menu runs, through the same dialog, without entering Play mode.
        internal static string AutoPlayTest(Component d, string label)
        {
            var f = Find(d, label, out var g);
            if (f == null) return "No switch named " + label + ".";
            var r = FeaturePlayTest.Run(g, f, false);
            Detail = r.Text;
            return r.ok ? null : r.cancelled ? "Cancelled." : r.message;
        }

        // Why "Try in Modular Avatar" is greyed out for this switch, or null when it can open. Never opens the window.
        internal static string AutoReactionDebuggerWhy(Component d, string label)
        {
            var f = Find(d, label, out _);
            if (f == null) return "No switch named " + label + ".";
            return FeaturePlayTest.CanOpenReactionDebugger(f, out string why) ? null : why;
        }
    }
}

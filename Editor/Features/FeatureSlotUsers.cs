using System;
using System.Collections.Generic;
using System.Linq;

namespace Avistry.Textures
{
    // Who holds the avatar's shared slots, biggest first. Reading only: the list is for the Checks tab and tests.
    internal static class FeatureSlotUsers
    {
        internal sealed class Row
        {
            internal string label = "", owner = "";
            internal int bits;
            internal bool hidden;
            internal Feature feature; // null for the rest row
        }

        internal static List<Row> Of(FeatureGraph g)
        {
            var rows = new List<Row>();
            if (g == null) return rows;
            int sum = 0;
            foreach (var f in g.features)
            {
                if (f.syncedBits <= 0) continue;
                sum += f.syncedBits - f.uploadBits; // the estimated upload part is not in the value list
                rows.Add(new Row { label = f.label, bits = f.syncedBits, hidden = f.hidden, feature = f, owner = f.ownerName.Length > 0 ? f.ownerName : Loc.T("Yours") });
            }
            // Values that no switch row owns still take their slots: unused ones, and ones a hidden switch keeps.
            if (g.syncedBits > sum) rows.Add(new Row { label = Loc.T("Values no switch uses"), bits = g.syncedBits - sum, owner = "" });
            rows.Sort((a, b) => a.bits != b.bits ? b.bits.CompareTo(a.bits) : string.Compare(a.label, b.label, StringComparison.OrdinalIgnoreCase));
            return rows;
        }
    }
}

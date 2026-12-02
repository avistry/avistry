using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // How an avatar is measured: whether swapped-in textures count and whether Android advice is built.
    internal readonly struct PerfSettings
    {
        internal const string AndroidKey = "Avistry.Perf.Android", SwapsKey = "Avistry.Perf.Swaps";

        internal readonly bool swaps, androidAdvice;

        internal PerfSettings(bool swaps, bool androidAdvice)
        {
            this.swaps = swaps;
            this.androidAdvice = androidAdvice;
        }

        // The saved switches. Android advice falls back to on, the AI helper's default; the window starts with it off until its switch is saved.
        internal static PerfSettings Saved(bool androidAdviceDefault = true) =>
            new PerfSettings(EditorPrefs.GetBool(SwapsKey, true), EditorPrefs.GetBool(AndroidKey, androidAdviceDefault));
    }

    // One count that differs between two measurements.
    internal readonly struct PerfChange
    {
        internal readonly PerfMetric metric;
        internal readonly bool mobile;
        internal readonly float before, after;

        internal PerfChange(PerfMetric metric, bool mobile, float before, float after)
        {
            this.metric = metric;
            this.mobile = mobile;
            this.before = before;
            this.after = after;
        }
    }

    // Two measurements side by side: the counts that moved, the ranks and the animator layers.
    internal sealed class PerfComparison
    {
        internal readonly List<PerfChange> changes = new List<PerfChange>();
        internal PerfRank pcBefore, pcAfter, mobileBefore, mobileAfter;
        internal int layersBefore, layersAfter;
    }

    // The one way to measure an avatar, so the Performance window, Before you upload and the AI helper agree.
    // Nothing here changes the scene or any asset.
    internal static class PerfMeasure
    {
        internal static PerfReport Measure(Transform root, PerfSettings settings)
        {
            var rep = PerfScan.Run(root);
            PerfScan.Apply(rep, settings.swaps, settings.androidAdvice);
            return rep;
        }

        internal static PerfReport Measure(Transform root) => Measure(root, PerfSettings.Saved());

        // After a switch changes, without counting the avatar again.
        internal static void Reapply(PerfReport rep, PerfSettings settings) => PerfScan.Apply(rep, settings.swaps, settings.androidAdvice);

        // Snapshot a measurement (PerfSnapshot.Of), change something, measure again and hand both here; the counts that
        // moved come back, with the ranks. The Performance window's baseline uses the same path.
        internal static PerfComparison Compare(PerfSnapshot before, PerfReport after)
        {
            var c = new PerfComparison
            {
                pcBefore = before.pcWorst, pcAfter = after.pcWorst, mobileBefore = before.mobileWorst, mobileAfter = after.mobileWorst,
                layersBefore = before.animatorLayers, layersAfter = after.animator.layers,
            };
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                for (int p = 0; p < 2; p++)
                {
                    bool q = p == 1;
                    if (q && PerfLimits.RemovedOnAndroid(m)) continue;
                    float b = before.Value(m, q), a = after.Value(m, q);
                    if (Mathf.Abs(a - b) > 0.0001f) c.changes.Add(new PerfChange(m, q, b, a));
                }
            }
            return c;
        }
    }
}

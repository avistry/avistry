using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks. They call the same code the Performance window calls; the window never uses them.
    internal static class PerfAutomation
    {
        // Counts the avatar and fills in ranks and advice, as a refresh in the window does.
        internal static PerfReport AutoPerfReport(Transform root, bool androidAdvice = true, bool includeSwaps = true)
        {
            return PerfMeasure.Measure(root, new PerfSettings(includeSwaps, androidAdvice));
        }

        // Texture memory with every Max Size capped; reads import settings only, changes no file.
        internal static PerfTextures.WhatIf AutoPerfWhatIf(Transform root, int cap, bool includeSwaps = true)
        {
            var rep = AutoPerfReport(root, false, includeSwaps);
            return PerfTextures.Simulate(rep.textures, includeSwaps, cap);
        }

        // The Select button on a rank row: selects the objects holding the counted components.
        internal static int AutoPerfSelect(Transform root, PerfMetric metric) => AutoPerfReport(root, false).SelectComponents(metric);

        // Sets the "Aim for" goal and returns the one it replaces, so a test can put it back.
        internal static PerfRank AutoPerfSetGoal(PerfRank goal)
        {
            var old = PerfLimits.Goal;
            PerfLimits.Goal = goal;
            return old;
        }

        // The advice cards the window would show, rebuilt for the current goal.
        internal static System.Collections.Generic.List<PerfAdviceItem> AutoPerfAdvice(PerfReport rep, bool androidAdvice = false) => PerfAdvice.Build(rep, androidAdvice);

        // Select model files on the Read/Write card.
        internal static int AutoPerfSelectModels(PerfReport rep) => PerfAdvice.SelectModelFiles(rep);

        // Add on a mesh, slot, bone or PhysBone card, dialog included (answer it with StudioDialog.Override).
        internal static Component AutoPerfAddOptimiser(Transform root, out string code, out string message) =>
            PerfAdvice.AddOptimiser(root != null ? root.gameObject : null, out code, out message);

        // Cap at upload instead in a texture row's menu, dialog included.
        internal static Component AutoPerfAddMaxTextureSize(Transform root, int cap, out string code, out string message) =>
            PerfAdvice.CapTexturesAtUpload(root != null ? root.gameObject : null, cap, out code, out message);
    }
}

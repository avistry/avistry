using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // System, avatar or generated (plan 3.4). Structure decides first (behaviours, masks, weight 0, plumbing), then
    // the tool that wrote the layer, then names. Weak hints such as folders never decide.
    internal sealed partial class FeatureBuilder
    {
        void Classify(Feature f)
        {
            if (f.builtAtUpload) return; // components set their own owner

            string structural = null;
            foreach (var ln in f.layers)
            {
                var b = ln.behaviours;
                if (b.Contains(Vrc.BehaviourKind.PlayAudio) || b.Contains(Vrc.BehaviourKind.PoseSpace))
                    structural = structural ?? FeatureRules.SystemOfLayer(ln.name) ?? Loc.T("Emotes and poses");
                // A menu switch whose "on" state also enables another layer is the user's own feature, not plumbing.
                else if (b.Contains(Vrc.BehaviourKind.Tracking) || b.Contains(Vrc.BehaviourKind.Locomotion) || (b.Contains(Vrc.BehaviourKind.LayerControl) && f.controls.Count == 0))
                    structural = structural ?? FeatureRules.SystemOfLayer(ln.name) ?? Loc.T("Tracking and layers");
                // A weight-0 layer behind a menu item is the user's own broken switch (Checks says so), not plumbing.
                else if (ln.hasMask || (ln.index > 0 && ln.weight <= 0.001f && !ln.synced && f.controls.Count == 0))
                    structural = structural ?? FeatureRules.SystemOfLayer(ln.name) ?? Loc.T("Masked layers");
                else if (ln.index == 0)
                    structural = structural ?? Loc.T("Locomotion");
            }
            if (_plumbing.Contains(f)) structural = structural ?? Loc.T("Internal logic");
            if (structural != null) { f.owner = OwnerKind.System; f.ownerName = structural; return; }

            foreach (var ln in f.layers)
            {
                string tool = FeatureRules.GeneratedTool(ln.name);
                if (tool != null) { f.owner = OwnerKind.Generated; f.ownerName = tool; return; }
            }

            string sys = null;
            foreach (var p in f.paramNames) { sys = FeatureRules.SystemOfParam(p); if (sys != null) break; }
            if (sys == null) foreach (var ln in f.layers) { sys = FeatureRules.SystemOfLayer(ln.name); if (sys != null) break; }
            if (sys == null) sys = FeatureRules.SystemOfMenu(f.MenuPath);
            if (sys != null) { f.owner = OwnerKind.System; f.ownerName = sys; return; }

            // No menu item and nothing but built-in or physics parameters: internal reaction logic.
            if (f.controls.Count == 0 && f.kind == FeatureKind.Internal && f.layers.Count > 0 && f.layers.All(ReadsOnlySystemParams))
            {
                f.owner = OwnerKind.System;
                f.ownerName = Loc.T("Internal logic");
                return;
            }
            f.owner = OwnerKind.Avatar;
            f.ownerName = "";
        }

        static bool ReadsOnlySystemParams(LayerNode ln)
        {
            foreach (var p in ln.consumes)
                if (!FeatureRules.IsPlumbing(p) && FeatureRules.SystemOfParam(p) == null) return false;
            return true;
        }
    }
}

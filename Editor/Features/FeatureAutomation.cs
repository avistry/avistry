using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Test and AI-helper entry points for Animations & Toggles. Each does what the window does, through the same code.
    // Methods that change something return null when it worked, or the reason it did not; Detail holds the full text.
    // Hide, Remove and Create change the avatar, so they are Request-kind actions if the helper ever gets them.
    internal static class FeatureAutomation
    {
        internal static string Detail = "";

        static FeatureGraph Fresh(Component d)
        {
            FeatureScanner.Invalidate();
            return FeatureScanner.Get(d);
        }

        static string Done(FeatureActions.Result r, bool cancelledIsOk = false)
        {
            Detail = r.Text;
            if (r.ok || (cancelledIsOk && r.cancelled)) return null;
            return r.cancelled ? "Cancelled." : string.IsNullOrEmpty(r.message) ? "Failed." : r.message;
        }

        internal static Component AutoDescriptor(GameObject root) => root == null ? null : Vrc.DescriptorOn(root.transform);

        internal static string AutoFeaturesScan(Component d)
        {
            var g = Fresh(d);
            if (g == null) return "no avatar";
            if (g.failed) return "failed";
            return $"features={g.features.Count} findings={g.findings.Count} controllers={g.controllers.Count} menus={g.menus.Count} " +
                   $"params={g.parameters.Count} bits={g.syncedBits} components={g.hasComponents} ms={g.scanMs}";
        }

        // One line per top-level feature: id|kind|owner|primaryParam|menuPath|label|hidden|options|bits
        internal static string[] AutoFeatureList(Component d)
        {
            var g = FeatureScanner.Get(d);
            if (g == null) return new string[0];
            return g.features.Select(f => string.Join("|", f.id, f.kind, f.owner, f.primaryParam, f.MenuPath, f.label,
                f.hidden ? "hidden" : "shown", f.options.Count, f.syncedBits)).ToArray();
        }

        internal static string[] AutoFindings(Component d)
        {
            var g = FeatureScanner.Get(d);
            return g == null ? new string[0] : g.findings.Select(x => x.severity + "|" + x.code + "|" + x.text).ToArray();
        }

        // One line per note: kind|property|menuPath|label
        internal static string[] AutoMaterialAnimationNotes(Renderer r, int slot) =>
            AnimationIndex.NotesFor(r, slot).Select(n => string.Join("|", n.kind, n.property, n.menuPath, n.featureLabel)).ToArray();

        internal static string AutoHideFeature(Component d, string featureId)
        {
            var g = Fresh(d);
            var f = g?.FindById(featureId);
            if (f == null) return "No such feature.";
            if (!FeatureActions.CanHide(f, out string why)) return why;
            return Done(FeatureActions.Hide(g, f));
        }

        internal static string AutoRestoreFeature(Component d, string featureId)
        {
            var g = Fresh(d);
            var f = g?.FindById(featureId);
            if (f == null) return "No such feature.";
            return Done(FeatureActions.BringBack(g, f));
        }

        // apply=false answers the plan dialog with Cancel (a dry run); the plan text goes to PlanText.
        internal static string PlanText = "";

        internal static string AutoRemoveFeature(Component d, string featureId, bool apply)
        {
            var g = Fresh(d);
            var f = g?.FindById(featureId);
            if (f == null) return "No such feature.";
            if (!FeatureActions.CanRemove(f, out string why)) return why;
            var previous = StudioDialog.Override;
            PlanText = "";
            StudioDialog.Override = q => { PlanText = q.message ?? ""; return apply ? 0 : 1; };
            try { return Done(FeatureActions.Remove(g, f), !apply); }
            finally { StudioDialog.Override = previous; }
        }

        // kind: "switch", "slider" (scales the object between off and on) or "pickone" (shows one of the objects).
        internal static object AutoNewSpec(string kind, string name, GameObject[] objects, bool synced)
        {
            var s = new ToggleSpec { name = name, synced = synced };
            if (kind == "pickone")
            {
                s.kind = ToggleKind.PickOne;
                foreach (var go in objects)
                {
                    var o = new ToggleOption { name = go.name };
                    o.targets.objects.Add(new ObjectTarget { go = go, shownWhenOn = true });
                    s.options.Add(o);
                }
                return s;
            }
            s.kind = kind == "slider" ? ToggleKind.Slider : ToggleKind.Switch;
            foreach (var go in objects)
            {
                if (s.kind == ToggleKind.Switch) s.targets.objects.Add(new ObjectTarget { go = go, shownWhenOn = true });
                else s.targets.scales.Add(new ScaleTarget { target = go.transform, off = Vector3.zero, on = Vector3.one });
            }
            return s;
        }

        // cost=bits this spec needs, used=bits in use now, room=a menu page has a free slot
        internal static string AutoToggleBudget(Component d, object spec)
        {
            var s = (ToggleSpec)spec;
            return $"cost={ToggleCreator.BitCost(s)} used={ToggleCreator.UsedBits(d)} room={ToggleCreator.HasRoom(d)}";
        }

        internal static string[] AutoPlanToggle(Component d, object spec)
        {
            var b = ToggleCreator.Plan(d, (ToggleSpec)spec);
            var lines = b.errors.Select(e => "error|" + e).Concat(b.warnings.Select(w => "warning|" + w)).ToArray();
            ToggleCreator.Discard(b);
            return lines;
        }

        internal static string AutoCreateToggle(Component d, object spec)
        {
            var r = ToggleCreator.Create(d, (ToggleSpec)spec);
            Detail = r.message + (r.details.Count > 0 ? "\n" + string.Join("\n", r.details) : "");
            return r.ok ? null : r.message;
        }

        internal static string[] AutoCopies(Component d) =>
            FeatureCopies.ListCopies(d).Select(c => c.kind + "|" + c.copyPath + "|" + c.originalPath + "|" + (c.inUse ? "inUse" : "idle")).ToArray();
    }
}

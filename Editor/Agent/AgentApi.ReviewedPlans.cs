using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        internal sealed class ReviewedPlan
        {
            public Transform root;
            public Component descriptor;
            public ReviewedStep[] entries;
            public string label, undo;
            public AgentArgs[] steps;
            public bool rolledBack;
        }

        internal sealed class ReviewedStep
        {
            public string title;
            public string parameter;
            public object[] address;
            public Object parametersAsset, menuAsset;
            public ScenePartChange sceneChange;
            public (string asset, int index, string field)[] targets;
            public PlanValue[] values;

            public bool HasChange => values.Any(value => !Equals(value.before, value.after));
            public IEnumerable<string> Rows => new[] { title }.Concat(values.Select(value =>
                Loc.F("{0}  {1} → {2}", value.label, ValueText(value.before), ValueText(value.after))));
        }

        internal readonly struct PlanValue
        {
            internal readonly string label;
            internal readonly object before, after;

            internal PlanValue(string label, object before, object after)
            {
                this.label = label;
                this.before = before;
                this.after = after;
            }
        }

        static readonly FieldInfo[] s_planFields = typeof(AgentArgs).GetFields(BindingFlags.Instance | BindingFlags.Public);
        static ReviewedPlan s_lastReviewed;

        static AgentArgs ClonePlanStep(AgentArgs step)
        {
            var copy = new AgentArgs { stepsJson = step.stepsJson };
            foreach (var field in s_planFields)
            {
                object value = field.GetValue(step);
                field.SetValue(copy, value is Array array ? array.Clone() : value);
            }
            return copy;
        }

        static bool SupportsExactReview(AgentArgs step)
        {
            string action = step.action.Trim();
            if (action != "switch_settings" && action != "rename_menu_item" && !IsAvatarSceneEdit(action)) return false;
            return string.IsNullOrEmpty(step.idsFrom) && !s_planFields.Any(field =>
                (field.Name != "stepAs" && field.FieldType == typeof(string) && IsRef((string)field.GetValue(step))) ||
                (field.GetValue(step) is string[] text && text.Any(IsRef)));
        }

        static string ValueText(object value) => value switch
        {
            bool flag => flag ? Loc.T("Yes") : Loc.T("No"),
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            string text => "“" + text + "”",
            _ => ""
        };

        static AgentResult MakeReviewedPlan(AgentArgs[] steps, out ReviewedPlan plan)
        {
            plan = null;
            bool hasSceneEdits = steps.Any(step => IsAvatarSceneEdit(step.action.Trim()));
            if (!steps.All(SupportsExactReview))
                return hasSceneEdits
                    ? Invalid(PlanKind, "Avatar scene edits need literal IDs and a plan whose steps can all show exact changes.")
                    : null;
            if (!RequireAvatar(PlanKind, out var root, out var fail)) return fail;
            if (hasSceneEdits && string.IsNullOrEmpty(SceneObjectId(root)))
                return Invalid(PlanKind, "Save this avatar's scene before making a scene edit plan.");
            var descriptor = Vrc.DescriptorOn(root);
            FeatureGraph graph = null;
            if (steps.Any(step => !IsAvatarSceneEdit(step.action.Trim())))
            {
                descriptor = DescriptorOrFail(PlanKind, root, out fail);
                if (descriptor == null) return fail;
                graph = FreshGraph(descriptor);
                if (graph == null || graph.failed) return NoGraph(PlanKind);
            }

            var entries = new ReviewedStep[steps.Length];
            var targets = new HashSet<(string asset, int index, string field)>();
            for (int i = 0; i < steps.Length; i++)
            {
                fail = ReviewStep(root, graph, steps[i], out entries[i]);
                if (fail != null) { fail.action = PlanKind; return fail; }
                if (entries[i].targets.Any(target => !targets.Add(target)))
                    return Invalid(PlanKind, "More than one step edits the same value.", "Combine those edits or review them separately.");
                var sceneChange = entries[i].sceneChange;
                if (sceneChange != null && entries.Take(i).Any(earlier => OverlappingSceneEdits(earlier.sceneChange, sceneChange)))
                    return Invalid(PlanKind, "An object activation overlaps another edit on that object or one of its children.",
                        "Review those edits separately so each before-and-after value stays accurate.");
            }
            plan = new ReviewedPlan { root = root, descriptor = descriptor, entries = entries };
            return null;
        }

        static AgentResult ReviewStep(Transform root, FeatureGraph graph, AgentArgs step, out ReviewedStep entry)
        {
            entry = null;
            string action = step.action.Trim();
            if (IsAvatarSceneEdit(action))
                return ReviewAvatarSceneEdit(root, graph, step, out entry);
            if (graph == null || graph.failed) return NoGraph(PlanKind);
            if (action == "rename_menu_item")
            {
                if (string.IsNullOrWhiteSpace(step.name)) return Invalid(PlanKind, "Give name, the new menu name.");
                var control = ModItem(PlanKind, graph, step.page, step.index, out var fail);
                if (control == null) return fail;
                if (!FeatureActions.CanEditItem(graph, control, out string why)) return Invalid(PlanKind, why);
                if ((fail = MenuItemHandsOff(PlanKind, graph.root, graph.features.Where(f => f.controls.Contains(control)))) != null)
                    return fail;
                string after = Clip(step.name.Trim()).Trim();
                entry = new ReviewedStep
                {
                    title = MenuAddress(control),
                    menuAsset = control.page.asset,
                    address = ControlAddress(graph, control),
                    targets = new[] { MenuTarget(graph, control) },
                    values = new[] { new PlanValue(Loc.T("Menu name"), control.name, EffectiveName(control, after)) }
                };
                return null;
            }

            var invalid = ReadSettingsEdit(step, out var edit);
            if (invalid != null) return invalid;
            var feature = graph.FindById(step.featureId.Trim());
            if (feature == null)
                return Fail(PlanKind, AgentResult.Codes.NotFound, "No switch has that feature_id.", "Use avistry_read features.");
            invalid = MenuItemHandsOff(PlanKind, graph.root, new[] { feature });
            if (invalid != null) return invalid;
            if (!FeatureActions.CanEditSettings(feature, out string reason)) return Invalid(PlanKind, reason);
            if (edit.setName && !FeatureActions.CanRename(feature))
                return Invalid(PlanKind, "This switch has more than one menu item. Review the menu items individually.");
            var parameter = FeatureActions.SettingsEntry(feature);
            if (graph.parameters.Count(node => node.entry?.name == parameter.name) != 1)
                return Invalid(PlanKind, "This switch's value is ambiguous. Fix its parameter list before editing it.");
            var menu = edit.setName ? feature.controls[0] : null;
            Object parameterAsset = Vrc.GetParameters(graph.descriptor);
            var targets = new List<(string, int, string)> { (CanonicalAsset(graph, parameterAsset), parameter.index, "parameter") };
            var values = new List<PlanValue>();
            if (edit.setDefault) values.Add(new PlanValue(Loc.T("Default value"), parameter.defaultValue,
                Mathf.Approximately(edit.defaultValue, parameter.defaultValue) ? parameter.defaultValue : edit.defaultValue));
            if (edit.setSaved) values.Add(new PlanValue(Loc.T("Remembered"), parameter.saved, edit.saved));
            if (menu != null)
            {
                values.Add(new PlanValue(Loc.T("Menu name"), menu.name, EffectiveName(menu, edit.menuName.Trim())));
                targets.Add(MenuTarget(graph, menu));
            }
            entry = new ReviewedStep
            {
                title = Loc.F("{0} ({1})", feature.label, parameter.name),
                parameter = parameter.name,
                parametersAsset = parameterAsset,
                menuAsset = menu?.page.asset,
                targets = targets.ToArray(),
                address = SwitchAddress(graph, feature, parameter, menu),
                values = values.ToArray()
            };
            return null;
        }

        // The copied page or value list is still the same logical target inside this approved batch.
        static string CanonicalAsset(FeatureGraph graph, Object asset)
        {
            string guid = FeatureCopies.GuidOf(asset);
            return graph.record?.FindByCopy(guid)?.originalGuid ?? guid;
        }

        static (string asset, int index, string field) MenuTarget(FeatureGraph graph, Vrc.MenuControl control) =>
            (CanonicalAsset(graph, control.page.asset), control.index, "menu");

        static string MenuAddress(Vrc.MenuControl control) =>
            Loc.F("{0} · item {1}", control.page.path.Length == 0 ? Loc.T("Main menu") : control.page.path, control.index + 1);

        static string EffectiveName(Vrc.MenuControl control, string after) =>
            after == control.name || after == Vrc.Plain(control.name) ? control.name : after;

        static object[] ControlAddress(FeatureGraph graph, Vrc.MenuControl control) => new object[]
        {
            CanonicalAsset(graph, control.page.asset), control.index, control.type, control.parameter, control.value, control.style,
            CanonicalAsset(graph, control.subMenu), control.icon
        }.Concat(control.subParameters.Cast<object>()).ToArray();

        static object[] SwitchAddress(FeatureGraph graph, Feature feature, Vrc.ParamEntry parameter, Vrc.MenuControl menu) => new object[]
        {
            CanonicalAsset(graph, Vrc.GetParameters(graph.descriptor)), parameter.name, parameter.index, parameter.valueType,
            feature.primaryParam, feature.kind, feature.owner
        }.Concat(menu == null ? Array.Empty<object>() : ControlAddress(graph, menu)).ToArray();

        static AgentResult StaleReviewedPlan() => Fail(PlanKind, AgentResult.Codes.Expired,
            "The reviewed avatar, item or before value changed.", "Ask for a fresh plan.");

        static bool StillSameAvatar(ReviewedPlan review) =>
            review.root != null && CurrentRoot() == review.root && Vrc.DescriptorOn(review.root) == review.descriptor;

        static AgentResult ValidateReviewedPlan(ReviewedPlan review, AgentArgs[] steps, bool[] selected)
        {
            if (!StillSameAvatar(review)) return StaleReviewedPlan();
            FeatureGraph graph = null;
            for (int i = 0; i < steps.Length; i++)
            {
                if (!selected[i]) continue;
                if (review.entries[i].sceneChange == null) graph ??= FreshGraph(review.descriptor);
                var fail = CompareReviewedStep(review.root, graph, review.entries[i], steps[i], exactAssets: true, out _);
                if (fail != null) return fail;
            }
            return null;
        }

        static AgentResult CheckReviewedStep(ReviewedPlan review, ReviewedStep expected, AgentArgs args)
        {
            s_sceneEditApproval = default;
            if (!StillSameAvatar(review)) return StaleReviewedPlan();
            var graph = expected.sceneChange == null ? FreshGraph(review.descriptor) : null;
            var fail = CompareReviewedStep(review.root, graph, expected, args, exactAssets: false, out var current);
            if (fail == null && current.sceneChange != null)
                s_sceneEditApproval = (args, current.sceneChange);
            return fail;
        }

        static AgentResult CompareReviewedStep(Transform root, FeatureGraph graph, ReviewedStep expected, AgentArgs args,
            bool exactAssets, out ReviewedStep current)
        {
            var fail = ReviewStep(root, graph, args, out current);
            if (fail != null)
                return fail.code == AgentResult.Codes.ReadOnly || fail.code == AgentResult.Codes.Busy ? fail : StaleReviewedPlan();
            if (!current.address.SequenceEqual(expected.address) ||
                !current.values.Select(value => value.before).SequenceEqual(expected.values.Select(value => value.before)) ||
                !current.values.Select(value => value.after).SequenceEqual(expected.values.Select(value => value.after)) ||
                exactAssets && (current.parametersAsset != expected.parametersAsset || current.menuAsset != expected.menuAsset))
                return StaleReviewedPlan();
            return null;
        }

        static void RememberReviewedPlan(PendingWork work, ReviewedStep[] entries, AgentArgs[] steps, string undo)
        {
            s_lastReviewed = new ReviewedPlan
            {
                root = work.review.root, descriptor = work.review.descriptor, label = work.label, undo = undo,
                entries = entries, steps = steps
            };
            AgentLive.Repaint();
        }

        internal static ReviewedPlan LastReviewedPlan(Transform root) =>
            root && s_lastReviewed?.root == root ? s_lastReviewed : null;

        internal static bool ReviewedPlanWaiting(Transform root, out TrustCard card, out ReviewedStep[] entries)
        {
            card = null;
            entries = null;
            var work = s_pending;
            if (!root || work?.review?.root != root || AgentAccess.OpenRequest?.state != AgentAccess.RequestState.Waiting ||
                work.request != AgentAccess.OpenRequest) return false;
            card = work.card;
            entries = work.review.entries;
            return true;
        }

        internal static AgentResult ReviewedScenePreview(Transform root, out ScenePartChange[] changes)
        {
            changes = Array.Empty<ScenePartChange>();
            if (!ReviewedPlanWaiting(root, out var card, out var entries))
                return StaleReviewedPlan();
            var work = s_pending;
            var selected = entries.Select((entry, i) => entry.sceneChange != null && card.enabled[i] && card.ticks[i]).ToArray();
            if (!selected.Any(value => value))
                return Invalid(PlanKind, "Select a scene edit to preview.");
            var fail = ValidateReviewedPlan(work.review, work.steps, selected);
            if (fail != null) return fail;
            changes = entries.Where((entry, i) => selected[i]).Select(entry => entry.sceneChange).ToArray();
            return null;
        }

        internal static AgentResult RerunReviewedPlan(Transform root)
        {
            var receipt = LastReviewedPlan(root);
            if (receipt == null || !StillSameAvatar(receipt)) return StaleReviewedPlan();
            var gate = AgentAccess.Gate(PlanKind, true);
            if (gate != null) return gate;
            FeatureGraph graph = null;
            var steps = receipt.steps.Select(ClonePlanStep).ToArray();
            for (int i = 0; i < steps.Length; i++)
            {
                var expected = receipt.entries[i];
                var step = steps[i];
                if (expected.sceneChange == null)
                {
                    graph ??= FreshGraph(receipt.descriptor);
                    if (graph == null || graph.failed) return NoGraph(PlanKind);
                }
                if (expected.parameter != null)
                {
                    var matches = graph.features.Where(feature =>
                    {
                        var parameter = FeatureActions.SettingsEntry(feature);
                        if (parameter?.name != expected.parameter || step.menuName != null && !FeatureActions.CanRename(feature))
                            return false;
                        var menu = step.menuName == null ? null : feature.controls[0];
                        return SwitchAddress(graph, feature, parameter, menu).SequenceEqual(expected.address);
                    }).Take(2).ToArray();
                    if (matches.Length != 1) return StaleReviewedPlan();
                    step.featureId = matches[0].id;
                }
                var fail = ReviewStep(root, graph, step, out var current);
                if (fail != null) return fail;
                if (!current.address.SequenceEqual(expected.address)) return StaleReviewedPlan();
            }
            return Request(PlanKind, new AgentArgs { name = receipt.label, steps = steps });
        }

        internal static bool CanRollbackReviewedPlan(Transform root)
        {
            var receipt = LastReviewedPlan(root);
            return receipt != null && !receipt.rolledBack && IsTopUndo(receipt.undo);
        }

        internal static string RollbackReviewedPlan(Transform root)
        {
            var receipt = LastReviewedPlan(root);
            if (receipt == null || receipt.rolledBack) return Loc.T("There is no applied plan to take back.");
            string problem = TakeBackExact(Window(), receipt.undo);
            if (problem != null) return Loc.T(problem);
            receipt.rolledBack = true;
            string label = Loc.F("Took back the plan: {0}", receipt.label);
            AgentAccess.Log(label);
            Journal(label);
            AgentLive.Repaint();
            return null;
        }
    }
}

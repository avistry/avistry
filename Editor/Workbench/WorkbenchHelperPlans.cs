using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    /// <summary>Shows exact avatar plan rows through the AI Helper's existing approval and Undo paths.</summary>
    internal static class WorkbenchHelperPlans
    {
        internal static void Draw(Transform root)
        {
            if (AgentApi.ReviewedPlanWaiting(root, out var card, out var steps))
                DrawPending(root, card, steps);
            else if (AgentApi.LastReviewedPlan(root) is AgentApi.ReviewedPlan receipt)
                DrawReceipt(root, receipt);
            else
                StudioGUI.EmptyState(Loc.T("No reviewed plan for this avatar"),
                    Loc.T("Ask the AI Helper to plan an avatar scene edit, switch setting or menu name."));
        }

        static void DrawPending(Transform root, AgentApi.TrustCard card, AgentApi.ReviewedStep[] steps)
        {
            StudioGUI.SubHead(Loc.T("Review proposed changes"));
            for (int i = 0; i < steps.Length; i++)
            {
                var lines = steps[i].Rows.ToArray();
                using (new EditorGUI.DisabledScope(!card.enabled[i]))
                    card.ticks[i] = EditorGUILayout.ToggleLeft(lines[0], card.ticks[i], EditorStyles.boldLabel);
                foreach (string change in lines.Skip(1))
                    GUILayout.Label(change, EditorStyles.wordWrappedLabel);
                GUILayout.Space(4);
            }
            if (!card.enabled.Any(value => value))
                GUILayout.Label(Loc.T("The avatar already has these values."), StudioGUI.Hint);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool selected = card.ticks.Where((tick, i) => tick && card.enabled[i]).Any();
                bool selectedScene = steps.Where((step, i) => step.sceneChange != null && card.ticks[i] && card.enabled[i]).Any();
                using (new EditorGUI.DisabledScope(!selected || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button(Loc.T("Run selected"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        AgentApi.Answer(true, defer: true);
                using (new EditorGUI.DisabledScope(!selectedScene || EditorApplication.isPlayingOrWillChangePlaymode))
                    if (steps.Any(step => step.sceneChange != null) &&
                        GUILayout.Button(Loc.T("Preview scene edits"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += () => WorkbenchPlanPreviewWindow.Open(root);
                if (GUILayout.Button(Loc.T("Cancel"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    AgentApi.Answer(false);
            }
        }

        static void DrawReceipt(Transform root, AgentApi.ReviewedPlan receipt)
        {
            StudioGUI.SubHead(receipt.label);
            if (receipt.rolledBack)
                GUILayout.Label(Loc.T("This plan was taken back."), StudioGUI.Hint);
            foreach (var step in receipt.entries)
            {
                var lines = step.Rows.ToArray();
                GUILayout.Label(lines[0], EditorStyles.boldLabel);
                foreach (string change in lines.Skip(1))
                    GUILayout.Label(change, EditorStyles.wordWrappedLabel);
                GUILayout.Space(4);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(AgentAccess.Current < AgentAccess.Level.LookAndEdit))
                    if (GUILayout.Button(Loc.T("Review again"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += () => ReviewAgain(root, receipt);
                bool canRollback = !EditorApplication.isPlayingOrWillChangePlaymode && AgentApi.CanRollbackReviewedPlan(root);
                using (new EditorGUI.DisabledScope(!canRollback))
                    if (GUILayout.Button(Loc.T("Take back plan"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        EditorApplication.delayCall += () => TakeBack(root, receipt);
            }
            if (!receipt.rolledBack && receipt.entries.Any(entry => entry.sceneChange == null))
                GUILayout.Label(Loc.T("Undo restores the avatar. Working copies already created stay in the project."), StudioGUI.Hint);
        }

        static void ReviewAgain(Transform root, AgentApi.ReviewedPlan receipt)
        {
            if (!ReferenceEquals(receipt, AgentApi.LastReviewedPlan(root))) return;
            var result = AgentApi.RerunReviewedPlan(root);
            if (!result.ok)
                StudioDialog.Ask(Loc.T("Review again"), result.message, Loc.T("OK"));
        }

        static void TakeBack(Transform root, AgentApi.ReviewedPlan receipt)
        {
            if (!ReferenceEquals(receipt, AgentApi.LastReviewedPlan(root))) return;
            string title = Loc.T("Take back plan");
            if (!StudioDialog.Ask(title, Loc.F("Take back “{0}” in one Undo step?", receipt.label),
                Loc.T("Take back"), Loc.T("Cancel"))) return;
            string problem = AgentApi.RollbackReviewedPlan(root);
            if (problem != null) StudioDialog.Ask(title, problem, Loc.T("OK"));
        }
    }
}

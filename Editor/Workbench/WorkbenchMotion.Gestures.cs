using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion
    {
        static readonly string[] s_gestureNames = { "Neutral", "Fist", "Open hand", "Point", "Victory", "Rock and roll", "Finger gun", "Thumbs up" };
        Dictionary<(bool left, int value), AnimationClip[]> _gestures;

        void DrawGestures()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(Loc.T("Direct gesture clips"), EditorStyles.boldLabel);
                if (GUILayout.Button(Loc.T("Refresh gestures"), EditorStyles.miniButton, GUILayout.Width(110))) _gestures = null;
            }
            if (_gestures == null)
            {
                var descriptor = Vrc.DescriptorOn(_root);
                var controllers = Vrc.ReadPlayables(descriptor).Where(slot => !slot.isDefault).Select(slot => slot.controller)
                    .Append(_root.GetComponent<Animator>()?.runtimeAnimatorController).Where(controller => controller != null).Distinct();
                _gestures = GestureClips(controllers);
            }
            DrawHand(true);
            DrawHand(false);
            if (_gestures.Count == 0)
                EditorGUILayout.LabelField(Loc.T("Choose clips below to test gestures from blend trees or conditional states."), EditorStyles.wordWrappedMiniLabel);
        }

        void DrawHand(bool left)
        {
            EditorGUILayout.LabelField(left ? Loc.T("Left hand · first clip") : Loc.T("Right hand · second clip"), EditorStyles.miniBoldLabel);
            for (int i = 0; i < s_gestureNames.Length; i += 4)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                for (int value = i; value < i + 4; value++)
                {
                    _gestures.TryGetValue((left, value), out var clips);
                    var label = new GUIContent(Loc.T(s_gestureNames[value]), clips == null ? Loc.T("No direct clip found") : string.Join("\n", clips.Select(clip => clip.name)));
                    bool selected = clips != null && clips.Contains(left ? _clipA : _clipB);
                    using var disabled = new EditorGUI.DisabledScope(clips == null);
                    if (GUILayout.Toggle(selected, label, EditorStyles.miniButton) == selected || clips == null) continue;
                    if (selected) SetClip(null);
                    else if (clips.Length == 1) SetClip(clips[0]);
                    else
                    {
                        var menu = new GenericMenu();
                        foreach (var clip in clips) menu.AddItem(new GUIContent(clip.name.Replace('/', '⁄')), false, () => SetClip(clip));
                        menu.DropDown(GUILayoutUtility.GetLastRect());
                    }
                }
            }

            void SetClip(AnimationClip clip)
            {
                if (left) _clipA = clip;
                else _clipB = clip;
            }
        }

        internal static Dictionary<(bool left, int value), AnimationClip[]> GestureClips(IEnumerable<RuntimeAnimatorController> controllers)
        {
            var clips = new Dictionary<(bool, int), HashSet<AnimationClip>>();
            foreach (var runtime in controllers)
            {
                var mappings = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                var controller = runtime as AnimatorController;
                if (runtime is AnimatorOverrideController overrider)
                {
                    controller = overrider.runtimeAnimatorController as AnimatorController;
                    overrider.GetOverrides(mappings);
                }
                if (controller == null) continue;
                var seen = new HashSet<AnimatorStateMachine>();
                foreach (var layer in controller.layers) AddMachine(layer.stateMachine);

                void AddMachine(AnimatorStateMachine machine)
                {
                    if (machine == null || !seen.Add(machine)) return;
                    foreach (var transition in machine.anyStateTransitions) AddTransition(transition);
                    foreach (var child in machine.states)
                        foreach (var transition in child.state.transitions) AddTransition(transition);
                    foreach (var child in machine.stateMachines) AddMachine(child.stateMachine);
                }

                void AddTransition(AnimatorStateTransition transition)
                {
                    if (transition == null || transition.mute || transition.destinationState?.motion is not AnimationClip clip) return;
                    var conditions = transition.conditions;
                    if (conditions.Length != 1) return;
                    var condition = conditions[0];
                    if (condition.mode != AnimatorConditionMode.Equals || condition.threshold < 0 || condition.threshold > 7
                        || condition.threshold != Mathf.Floor(condition.threshold)) return;
                    bool left = condition.parameter == "GestureLeft";
                    if (!left && condition.parameter != "GestureRight") return;
                    var key = (left, (int)condition.threshold);
                    if (!clips.TryGetValue(key, out var matches)) clips.Add(key, matches = new HashSet<AnimationClip>());
                    matches.Add(mappings.FirstOrDefault(pair => pair.Key == clip).Value ?? clip);
                }
            }
            return clips.ToDictionary(pair => pair.Key, pair => pair.Value.OrderBy(clip => clip.name, StringComparer.CurrentCultureIgnoreCase).ToArray());
        }
    }
}

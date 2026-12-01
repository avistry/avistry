using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // "Try" on a row: plays the switch on the avatar through TogglePreview, without Play mode. See TogglePreview.Feature.cs.
    internal sealed partial class FeaturesView
    {
        [NonSerialized] float _tryValue = 1f;
        [NonSerialized] int _tryOption;

        static bool TryKind(Feature f) => f.kind == FeatureKind.Switch || f.kind == FeatureKind.Slider || f.kind == FeatureKind.PickOne;

        bool IsTrying(Feature f) => TogglePreview.Trying && TogglePreview.TryingId == f.id;

        // Starts with the switch on (or the slider at the end), so one click shows what it does.
        internal string StartTry(Feature f)
        {
            if (_descriptor == null) return Loc.T("No avatar found.");
            string error = TogglePreview.BeginFeature(_descriptor.transform, f);
            if (error != null)
            {
                _result = new FeatureActions.Result { message = error };
                Notify(error, MessageType.Warning);
                return error;
            }
            _tryValue = 1f;
            var entry = f.parameters.Count > 0 ? f.parameters[0].entry : null;
            _tryOption = Mathf.Max(0, f.options.FindIndex(o => entry == null || !Mathf.Approximately(o.optionValue, entry.defaultValue)));
            TogglePreview.SetFeature(_tryValue, _tryOption);
            return null;
        }

        internal void SetTry(float value, int option)
        {
            _tryValue = value;
            _tryOption = option;
            TogglePreview.SetFeature(value, option);
        }

        // The value to try, under its row. The preview note is a tooltip so the row stays one line.
        void DrawTryControls(Feature f)
        {
            BeginInset();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                var tip = Loc.T("Preview: may differ for layered or Write Defaults off switches.");
                if (f.kind == FeatureKind.Switch) _tryValue = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("On"), tip), _tryValue > 0.5f, GUILayout.Width(60)) ? 1f : 0f;
                else if (f.kind == FeatureKind.Slider) _tryValue = EditorGUILayout.Slider(new GUIContent("", tip), _tryValue, 0f, 1f);
                else _tryOption = EditorGUILayout.Popup(Mathf.Clamp(_tryOption, 0, Mathf.Max(0, f.options.Count - 1)), f.options.Select(o => o.label).ToArray());
                if (EditorGUI.EndChangeCheck()) TogglePreview.SetFeature(_tryValue, _tryOption);
            }
            EndInset();
        }

        // The newest switch with this name: the one the last Create made.
        internal static Feature CreatedFeature(FeatureGraph g, string name) => g?.features.LastOrDefault(x => !x.IsSystem && Vrc.Plain(x.label) == name);

        // The avatar the test runs on is the one this window shows; any other avatar ends it.
        void StopTryOnOtherAvatar()
        {
            if (TogglePreview.Trying && (_descriptor == null || TogglePreview.Root != _descriptor.transform)) ToggleCreatorGUI.StopAll();
        }
    }
}

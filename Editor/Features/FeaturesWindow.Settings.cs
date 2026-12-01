using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The "Settings" editor under a row: Starts on / Starts at and Remembered between worlds. The menu name is
    // changed in the Menu tab, which the name here links to.
    internal sealed partial class FeaturesView
    {
        [NonSerialized] string _settingsId;
        [NonSerialized] float _setDefault;
        [NonSerialized] bool _setSaved;

        void OpenSettings(Feature f)
        {
            var entry = FeatureActions.SettingsEntry(f);
            if (entry == null) return;
            _settingsId = f.id;
            _setDefault = entry.defaultValue;
            _setSaved = entry.saved;
        }

        // Goes to the page of the menu this item sits on.
        void ShowInMenuTab(Feature f)
        {
            _tab = (int)Tab.Menu;
            _navFocus = null;
            if (f.controls.Count > 0 && f.controls[0].page != null && f.controls[0].page.asset != null) _menuPage = f.controls[0].page.asset;
        }

        void DrawSettings(Feature f)
        {
            var entry = FeatureActions.SettingsEntry(f);
            if (entry == null) { _settingsId = null; return; }
            BeginInset();
            float oldLabel = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(190f, Mathf.Max(120f, oldLabel));
            try
            {
                if (f.kind == FeatureKind.PickOne && f.options.Count > 0)
                {
                    int cur = f.options.FindIndex(o => Mathf.Approximately(o.optionValue, _setDefault));
                    int pick = EditorGUILayout.Popup(Loc.T("Starts as"), cur, f.options.Select(o => o.label).ToArray());
                    if (pick != cur && pick >= 0) _setDefault = f.options[pick].optionValue;
                }
                else if (entry.valueType == Vrc.ParamBool) _setDefault = EditorGUILayout.Toggle(new GUIContent(Loc.T("Starts on"), Loc.T("On when the avatar loads.")), _setDefault > 0.5f) ? 1f : 0f;
                else if (entry.valueType == Vrc.ParamFloat) _setDefault = EditorGUILayout.Slider(Loc.T("Starts at"), _setDefault, 0f, 1f);
                else _setDefault = EditorGUILayout.IntField(Loc.T("Starts at"), Mathf.RoundToInt(_setDefault));
                _setSaved = EditorGUILayout.Toggle(new GUIContent(Loc.T("Remembered between worlds"), Loc.T("The choice is still there after you change world or restart VRChat.")), _setSaved);
                using (new EditorGUI.DisabledScope(true))
                    EditorGUILayout.Toggle(new GUIContent(Loc.T("Shared with other players"), Loc.T("This cannot be changed here.")), entry.synced);
                if (FeatureActions.CanRename(f))
                    StudioGUI.Link(Loc.F("Menu name: {0}", Vrc.Plain(f.controls[0].name)), () => ShowInMenuTab(f), Loc.T("Rename it in the Menu tab"), EditorStyles.miniLabel, GUILayout.ExpandWidth(false));
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(Loc.T("Cancel"), EditorStyles.miniButton, GUILayout.Width(70))) _settingsId = null;
                    if (GUILayout.Button(Loc.T("Apply"), EditorStyles.miniButton, GUILayout.Width(70)))
                    {
                        var edit = new FeatureActions.SettingsEdit { setDefault = true, defaultValue = _setDefault, setSaved = true, saved = _setSaved };
                        _settingsId = null;
                        RunAction(g => FeatureActions.EditSettings(g, f, edit));
                    }
                }
            }
            finally { EditorGUIUtility.labelWidth = oldLabel; }
            EndInset();
        }
    }
}

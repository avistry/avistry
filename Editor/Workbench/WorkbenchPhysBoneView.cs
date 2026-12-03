using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class WorkbenchPhysBoneView : IDisposable
    {
        const string OptionPrefix = "Avistry.Workbench.PhysBone.";
        static readonly string[] Fields = { "pull", "spring", "stiffness", "gravity", "immobile" };

        [Serializable]
        sealed class Settings
        {
            public float[] values;
        }

        Component _choice;
        Settings _settings;
        WorkbenchPhysBoneBenchmark _run;
        string _problem;
        Action _repaint;

        internal void Draw(Transform root, Action repaint)
        {
            _repaint = repaint;
            var type = CommunityTools.TypeOf(WorkbenchPhysBoneBenchmark.PhysBoneName);
            if (type == null)
            {
                EditorGUILayout.HelpBox(Loc.T("The VRChat SDK is needed to compare PhysBones."), MessageType.Info);
                return;
            }

            var first = _choice != null && _choice.transform.IsChildOf(root)
                ? _choice : root.GetComponentsInChildren(type, true).OfType<Component>().FirstOrDefault();
            var choice = (Component)EditorGUILayout.ObjectField(Loc.T("PhysBone"), first, type, true);
            if (choice != null && !choice.transform.IsChildOf(root)) choice = first;
            if (choice != _choice)
            {
                Dispose();
                _choice = choice;
                _settings = ReadSettings(choice);
                _problem = null;
            }

            if (_choice == null) return;
            var original = CurrentValues(_choice);
            if (_settings == null || original == null)
            {
                EditorGUILayout.HelpBox(Loc.T("These PhysBone fields are unavailable in this SDK version."), MessageType.Warning);
                return;
            }

            StudioGUI.SubHead(Loc.T("A/B PhysBone comparison"));
            EditorGUILayout.LabelField(Loc.T("A uses the current settings. B uses the values below."), EditorStyles.wordWrappedLabel);
            bool running = _run != null && _run.Running;
            if (DrawSliders(original, running)) SaveSettings();

            if (EditorApplication.isPlaying)
            {
                EditorGUILayout.LabelField(Loc.T("Both copies follow the same motion and keep their linked colliders. Peak and settling are measured at the chain tip."),
                    EditorStyles.wordWrappedLabel);
                using (new EditorGUI.DisabledScope(running || EditorApplication.isPaused))
                    if (GUILayout.Button(Loc.T("Run motion comparison"), GUILayout.ExpandWidth(false))) Start(root);
                if (running && GUILayout.Button(Loc.T("Stop comparison"), GUILayout.ExpandWidth(false))) Dispose();
            }
            else
            {
                EditorGUILayout.HelpBox(Loc.T("Enter Play Mode, then run the comparison. B values are kept for this Unity session."), MessageType.Info);
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || original.SequenceEqual(_settings.values)))
                    if (GUILayout.Button(Loc.T("Apply B settings"), GUILayout.ExpandWidth(false))) Apply();
            }

            if (_run?.Before != null)
            {
                DrawMeasurement(Loc.T("A · Current"), _run.Before);
                DrawMeasurement(Loc.T("B · Proposed"), _run.After);
            }

            string problem = _problem ?? _run?.Problem;
            if (!string.IsNullOrEmpty(problem)) EditorGUILayout.HelpBox(problem, MessageType.Warning);
        }

        bool DrawSliders(float[] original, bool running)
        {
            var labels = new[] { Loc.T("Pull"), Loc.T("Spring"), Loc.T("Stiffness"), Loc.T("Gravity"), Loc.T("Immobile") };
            using var disabled = new EditorGUI.DisabledScope(running);
            using var changed = new EditorGUI.ChangeCheckScope();
            for (int i = 0; i < Fields.Length; i++)
                _settings.values[i] = EditorGUILayout.Slider(Loc.F("{0} · A {1:0.00}", labels[i], original[i]),
                    _settings.values[i], Fields[i] == "gravity" ? -1f : 0f, 1f);
            if (!changed.changed) return false;
            Dispose();
            return true;
        }

        static void DrawMeasurement(string label, WorkbenchPhysBoneBenchmark.Measurement result)
        {
            string settle = result.settle.HasValue ? Loc.F("{0:0.00} s", result.settle.Value) : Loc.T("Still moving");
            EditorGUILayout.LabelField(label, Loc.F("Peak {0:0.0} cm · Settling {1}", result.peak * 100f, settle));
        }

        void Start(Transform root)
        {
            Dispose();
            _problem = null;
            try
            {
                var values = Fields.Select((f, index) => (f, index)).ToDictionary(pair => pair.f, pair => _settings.values[pair.index]);
                _run = new WorkbenchPhysBoneBenchmark(root, _choice, values, _repaint);
            }
            catch (Exception ex) { _problem = ex.Message; }
        }

        void Apply()
        {
            if (_choice == null || EditorUtility.IsPersistent(_choice)) return;
            string undo = Loc.T("Apply PhysBone settings");
            if (!StudioDialog.Ask(undo, Loc.T("Change the selected scene component to the B values? Ctrl+Z restores A."),
                Loc.T("Apply settings"), Loc.T("Cancel"))) return;
            using var component = new SerializedObject(_choice);
            var fields = Fields.Select(component.FindProperty).ToArray();
            if (fields.Any(field => field == null || field.propertyType != SerializedPropertyType.Float)) return;
            Undo.RecordObject(_choice, undo);
            for (int i = 0; i < fields.Length; i++) fields[i].floatValue = _settings.values[i];
            component.ApplyModifiedProperties();
            PrefabUtility.RecordPrefabInstancePropertyModifications(_choice);
        }

        void SaveSettings()
        {
            string key = Key(_choice);
            if (key != null) SessionState.SetString(key, JsonUtility.ToJson(_settings));
        }

        static string Key(Component component)
        {
            if (component == null) return null;
            var id = GlobalObjectId.GetGlobalObjectIdSlow(component);
            return id.targetObjectId != 0 ? OptionPrefix + id : null;
        }

        static Settings ReadSettings(Component choice)
        {
            var values = CurrentValues(choice);
            if (values == null) return null;
            string key = Key(choice);
            string stored = key == null ? "" : SessionState.GetString(key, "");
            if (stored.Length > 0)
            {
                try
                {
                    var options = JsonUtility.FromJson<Settings>(stored);
                    if (options?.values?.Length == values.Length && options.values.All(value => !float.IsNaN(value) && !float.IsInfinity(value)))
                        return options;
                }
                catch (ArgumentException) { }
            }
            return new Settings { values = values };
        }

        static float[] CurrentValues(Component choice)
        {
            if (choice == null) return null;
            using var data = new SerializedObject(choice);
            var fields = Fields.Select(data.FindProperty).ToArray();
            return fields.Any(field => field == null || field.propertyType != SerializedPropertyType.Float)
                ? null : fields.Select(field => field.floatValue).ToArray();
        }

        public void Dispose()
        {
            _run?.Dispose();
            _run = null;
        }
    }
}

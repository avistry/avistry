using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // Avistry's own writer: new clips, a layer appended to the FX copy, a parameter appended to the list copy and
    // a menu control appended to the menu copy. Originals are never edited; the descriptor is repointed under Undo.
    internal static class ToggleWriterOwn
    {
        internal sealed class Written
        {
            internal List<string> files = new List<string>();
            internal List<string> notes = new List<string>();
        }

        internal static bool Write(Component d, ToggleBuild b, UnityEngine.Object targetPage, string undoName, Written w, out string error)
        {
            error = null;
            if (Vrc.GetParameters(d) == null) { error = Loc.T("The avatar has no parameter list."); return false; }
            var menuRoot = Vrc.GetMenu(d);
            if (menuRoot == null) { error = Loc.T("The avatar has no menu."); return false; }
            var page = targetPage != null ? targetPage : menuRoot;
            if (Vrc.ReadControls(page).Count >= Vrc.MaxControlsPerPage) { error = Loc.T("That menu page is full (8 items). Choose another page."); return false; }

            var res = FeatureCopies.EnsureCopies(d, new[] { Vrc.LayerFx }, new[] { page }, true, undoName);
            if (!res.ok) { error = res.error; return false; }
            res.controllers.TryGetValue(Vrc.LayerFx, out var ctrl);
            if (ctrl == null) { error = Loc.T("The avatar's FX controller could not be edited."); return false; }
            var pageCopy = res.PageFor(page);
            if (res.twins.Count > 0)
                w.notes.Add(Loc.F("{0} other avatar(s) share this parameter list. The new parameter is there too, but its layer and menu item are not: repeat the step on that avatar.", res.twins.Count));
            w.files.AddRange(res.created);

            // Checked before anything is written: a type clash found later would leave a new synced parameter behind.
            var wanted = b.paramType == Vrc.ParamBool ? AnimatorControllerParameterType.Bool : b.paramType == Vrc.ParamFloat ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Int;
            var clash = ctrl.parameters.FirstOrDefault(p => p.name == b.paramName);
            if (clash != null && clash.type != wanted) { error = Loc.F("The FX controller already has '{0}' with another type.", b.paramName); return false; }

            string folder = "Assets/Avistry/" + ToggleBuilder.Sanitize(d.gameObject.name) + "/Clips";
            EnsureFolder(folder);

            if (!AppendParameter(res.parameters, b, out error)) return false;
            var clipAssets = SaveClips(b, folder, w);
            if (!AddLayer(ctrl, b, clipAssets, w, out error)) return false;
            AddMenu(pageCopy, b, d, w, out error);
            if (error != null) return false;

            foreach (var o in new[] { res.parameters, (UnityEngine.Object)ctrl, pageCopy }) if (o != null) EditorUtility.SetDirty(o);
            AssetDatabase.SaveAssets();
            return true;
        }

        static bool AppendParameter(UnityEngine.Object list, ToggleBuild b, out string error)
        {
            error = null;
            using (var so = new SerializedObject(list))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) { error = Loc.T("The parameter list could not be read."); return false; }
                for (int i = 0; i < arr.arraySize; i++)
                {
                    var existing = arr.GetArrayElementAtIndex(i);
                    if (Vrc.Str(existing, "name") != b.paramName) continue;
                    if (Vrc.Int(existing, "valueType", -1) == b.paramType) return true; // the other avatar of a PC and Quest pair got there first
                    error = Loc.F("The parameter '{0}' already exists with another type.", b.paramName);
                    return false;
                }
                int at = arr.arraySize;
                arr.InsertArrayElementAtIndex(at);
                var e = arr.GetArrayElementAtIndex(at);
                e.FindPropertyRelative("name").stringValue = b.paramName;
                e.FindPropertyRelative("valueType").intValue = b.paramType;
                e.FindPropertyRelative("saved").boolValue = b.saved;
                e.FindPropertyRelative("defaultValue").floatValue = b.paramDefault;
                e.FindPropertyRelative("networkSynced").boolValue = b.synced;
                so.ApplyModifiedProperties();
            }
            return true;
        }

        static List<AnimationClip> SaveClips(ToggleBuild b, string folder, Written w)
        {
            var saved = new List<AnimationClip>();
            foreach (var def in b.clips)
            {
                string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + def.name + ".anim");
                def.clip.name = Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(def.clip, path);
                saved.Add(AssetDatabase.LoadAssetAtPath<AnimationClip>(path));
                w.files.Add(path);
            }
            return saved;
        }

        // Write Defaults follows the majority of this controller's own states (on when it has none).
        static bool WriteDefaultsMajority(AnimatorController c, Written w)
        {
            int on = 0, off = 0;
            foreach (var layer in c.layers)
                foreach (var s in layer.stateMachine.states)
                {
                    if (s.state.motion == null) continue;
                    if (s.state.writeDefaultValues) on++; else off++;
                }
            if (on > 0 && off > 0) w.notes.Add(Loc.T("This avatar mixes Write Defaults on and off. The new clips key every property, which is safe either way."));
            return on + off == 0 || on >= off;
        }

        static bool AddLayer(AnimatorController ctrl, ToggleBuild b, List<AnimationClip> clips, Written w, out string error)
        {
            error = null;
            Undo.RegisterCompleteObjectUndo(ctrl, Loc.T("Add layer"));
            bool wd = WriteDefaultsMajority(ctrl, w);
            var type = b.paramType == Vrc.ParamBool ? AnimatorControllerParameterType.Bool : b.paramType == Vrc.ParamFloat ? AnimatorControllerParameterType.Float : AnimatorControllerParameterType.Int;
            var existing = ctrl.parameters.FirstOrDefault(p => p.name == b.paramName);
            if (existing == null)
                ctrl.AddParameter(new AnimatorControllerParameter
                {
                    name = b.paramName, type = type,
                    defaultBool = b.paramDefault > 0.5f, defaultFloat = b.paramDefault, defaultInt = Mathf.RoundToInt(b.paramDefault)
                });
            else if (existing.type != type) { error = Loc.F("The FX controller already has '{0}' with another type.", b.paramName); return false; }

            string layerName = b.layerName;
            for (int n = 2; ctrl.layers.Any(l => l.name == layerName); n++) layerName = b.layerName + " " + n;
            ctrl.AddLayer(layerName);
            var layers = ctrl.layers;
            var layer = layers[layers.Length - 1];
            layer.defaultWeight = 1f; // a new layer defaults to 0 and would do nothing
            ctrl.layers = layers;
            var sm = ctrl.layers[ctrl.layers.Length - 1].stateMachine;
            string p = b.paramName;

            AnimatorState State(string name, int row, AnimationClip clip)
            {
                var st = sm.AddState(name, new Vector3(300, 60 + row * 70, 0));
                st.motion = clip;
                st.writeDefaultValues = wd;
                return st;
            }

            switch (b.spec.kind)
            {
                case ToggleKind.Switch:
                {
                    var off = State("Off", 0, clips[0]);
                    var on = State("On", 1, clips[1]);
                    sm.defaultState = b.spec.defaultOn ? on : off;
                    Link(off, on, p, true, b.spec.fadeSeconds);
                    Link(on, off, p, false, b.spec.fadeSeconds);
                    break;
                }
                case ToggleKind.Slider:
                {
                    var st = State("Slider", 0, clips[0]);
                    st.timeParameterActive = true;
                    st.timeParameter = p;
                    sm.defaultState = st;
                    break;
                }
                default:
                {
                    var states = new List<AnimatorState>();
                    for (int i = 0; i < clips.Count; i++)
                    {
                        var st = State(b.spec.options[i].name.Trim(), i, clips[i]);
                        states.Add(st);
                        var t = sm.AddAnyStateTransition(st);
                        t.hasExitTime = false;
                        t.duration = 0f;
                        t.canTransitionToSelf = false;
                        t.AddCondition(AnimatorConditionMode.Equals, i, p);
                    }
                    sm.defaultState = states[Mathf.Clamp((int)b.paramDefault, 0, states.Count - 1)];
                    break;
                }
            }
            EditorUtility.SetDirty(ctrl);
            return true;
        }

        static void Link(AnimatorState from, AnimatorState to, string param, bool whenTrue, float fade)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = false;
            t.hasFixedDuration = true;
            t.duration = Mathf.Max(0f, fade);
            t.AddCondition(whenTrue ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, param);
        }

        static void AddMenu(UnityEngine.Object page, ToggleBuild b, Component d, Written w, out string error)
        {
            error = null;
            if (b.spec.kind != ToggleKind.PickOne) { AddControl(page, b.controls[0], null, b.spec.icon); return; }
            string folder = "Assets/Avistry/" + ToggleBuilder.Sanitize(d.gameObject.name) + "/Menus";
            EnsureFolder(folder);
            var sub = MakePage(b.subMenuName, b.controls, folder, w);
            if (sub == null) { error = Loc.T("Could not create the menu page."); return; }
            AddControl(page, new ControlDef { name = b.subMenuName, type = Vrc.SubMenu }, sub, b.spec.icon);
        }

        // Up to 8 items per page; the rest go to a "More" page.
        static UnityEngine.Object MakePage(string name, List<ControlDef> items, string folder, Written w)
        {
            var type = Vrc.FindType("VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu");
            if (type == null) return null;
            var page = ScriptableObject.CreateInstance(type);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + ToggleBuilder.Sanitize(name) + ".asset");
            AssetDatabase.CreateAsset(page, path);
            AssetDatabase.SetLabels(page, new[] { FeatureCopies.Label });
            w.files.Add(path);
            int direct = items.Count <= Vrc.MaxControlsPerPage ? items.Count : Vrc.MaxControlsPerPage - 1;
            for (int i = 0; i < direct; i++) AddControl(page, items[i], null);
            if (direct < items.Count)
            {
                var more = MakePage(name + " more", items.Skip(direct).ToList(), folder, w);
                if (more != null) AddControl(page, new ControlDef { name = Loc.T("More"), type = Vrc.SubMenu }, more);
            }
            EditorUtility.SetDirty(page);
            return page;
        }

        internal static void AddControl(UnityEngine.Object page, ControlDef c, UnityEngine.Object subMenu, Texture2D icon = null)
        {
            using (var so = new SerializedObject(page))
            {
                var arr = so.FindProperty("controls");
                int at = arr.arraySize;
                arr.InsertArrayElementAtIndex(at);
                var e = arr.GetArrayElementAtIndex(at);
                e.FindPropertyRelative("name").stringValue = c.name;
                e.FindPropertyRelative("type").intValue = c.type;
                e.FindPropertyRelative("value").floatValue = c.value;
                e.FindPropertyRelative("style").intValue = 0;
                Set(e, "icon", icon);
                Set(e, "subMenu", subMenu);
                var par = e.FindPropertyRelative("parameter");
                var parName = par?.FindPropertyRelative("name");
                bool radial = c.type == Vrc.Radial;
                if (parName != null) parName.stringValue = radial || c.type == Vrc.SubMenu ? "" : c.parameter;
                var subs = e.FindPropertyRelative("subParameters");
                if (subs != null && subs.isArray)
                {
                    subs.arraySize = radial ? 1 : 0;
                    if (radial) subs.GetArrayElementAtIndex(0).FindPropertyRelative("name").stringValue = c.parameter;
                }
                var labels = e.FindPropertyRelative("labels");
                if (labels != null && labels.isArray) labels.arraySize = 0;
                so.ApplyModifiedProperties();
            }
        }

        static void Set(SerializedProperty e, string rel, UnityEngine.Object value)
        {
            var p = e.FindPropertyRelative(rel);
            if (p != null && p.propertyType == SerializedPropertyType.ObjectReference) p.objectReferenceValue = value;
        }

        internal static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            if (string.IsNullOrEmpty(parent) || parent == folder) return;
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
    }
}

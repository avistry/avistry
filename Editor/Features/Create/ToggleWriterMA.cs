using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Modular Avatar output: one child object with a Menu Item and the reactive components that fit. MA is reached by
    // type name and SerializedObject paths only; if a field is not where we expect it, we stop with a reason and the
    // caller falls back to the own writer.
    internal static class ToggleWriterMA
    {
        const string NS = "nadena.dev.modular_avatar.core.";

        internal static bool Available => Vrc.FindType(NS + "ModularAvatarMenuItem") != null;

        // Switches that only show, hide, reshape or swap parts. Sliders, pick-one sets, sizes and material values need clips.
        internal static string Unsupported(ToggleSpec s)
        {
            if (s.kind != ToggleKind.Switch) return Loc.T("Modular Avatar's reactive components make on/off switches only");
            if (s.targets.values.Count > 0 || s.targets.scales.Count > 0) return Loc.T("Modular Avatar's reactive components cannot change material values or sizes");
            if (s.fadeSeconds > 0f) return Loc.T("Modular Avatar's reactive components cannot fade");
            return null;
        }

        internal static bool Write(Component d, ToggleSpec s, ToggleBuild b, UnityEngine.Object targetPage, List<string> notes, out string error)
        {
            error = Unsupported(s);
            if (error != null) return false;
            var tItem = Vrc.FindType(NS + "ModularAvatarMenuItem");
            if (tItem == null) { error = Loc.T("Modular Avatar is not installed"); return false; }

            var root = d.transform;
            var go = new GameObject("Avistry - " + s.name.Trim());
            Undo.RegisterCreatedObjectUndo(go, Loc.F("Add {0} {1}", ToggleCreator.Noun(s), s.name.Trim()));
            go.transform.SetParent(root, false);
            try
            {
                if (!ConfigureItem(go, tItem, s, b, notes, out error)) throw new InvalidOperationException(error);
                ConfigureInstaller(go, targetPage, notes);
                if (s.targets.objects.Count > 0 && !AddObjectToggle(go, root, s.targets.objects, out error)) throw new InvalidOperationException(error);
                if (s.targets.shapes.Count > 0 && !AddShapeChangers(go, root, s.targets.shapes, out error)) throw new InvalidOperationException(error);
                if (s.targets.swaps.Count > 0 && !AddMaterialSetter(go, root, s.targets.swaps, out error)) throw new InvalidOperationException(error);
            }
            catch (Exception e)
            {
                error = e.Message;
                Undo.ClearUndo(go);
                UnityEngine.Object.DestroyImmediate(go);
                return false;
            }
            Selection.activeGameObject = go;
            return true;
        }

        static bool ConfigureItem(GameObject go, Type tItem, ToggleSpec s, ToggleBuild b, List<string> notes, out string error)
        {
            error = null;
            var item = go.AddComponent(tItem);
            using (var so = new SerializedObject(item))
            {
                // Newer Menu Items use a separate label when they build the VRChat menu.
                bool wroteLabel = SetString(so, b.controls[0].name, "label");
                bool wroteControlName = SetString(so, b.controls[0].name, "Control.name", "PortableControl.Name", "PortableControl.name");
                if ((!wroteLabel && !wroteControlName) ||
                    !SetString(so, b.paramName, "Control.parameter.name", "PortableControl.Parameter", "PortableControl.parameter"))
                { error = Loc.T("the Modular Avatar Menu Item has fields Avistry does not know"); return false; }
                if (so.FindProperty("Control.type") != null) so.FindProperty("Control.type").intValue = Vrc.Toggle;
                else SetEnumByName(so.FindProperty("PortableControl.Type"), "Toggle");
                SetFloat(so, 1f, "Control.value", "PortableControl.Value");
                SetBool(so, s.saved, "isSaved");
                SetBool(so, s.synced, "isSynced");
                SetBool(so, s.defaultOn, "isDefault");
                if (s.icon != null)
                {
                    // Older Modular Avatar keeps the VRChat control, newer ones a portable copy of it.
                    var icon = FirstProp(so, "Control.icon", "PortableControl.Icon", "PortableControl.icon");
                    if (icon != null && icon.propertyType == SerializedPropertyType.ObjectReference) icon.objectReferenceValue = s.icon;
                    else notes.Add(Loc.T("The icon could not be set on the Modular Avatar item. Pick it on the Menu Item."));
                }
                so.ApplyModifiedProperties();
            }
            return true;
        }

        // Without an installer the item would not appear in the avatar's menu.
        static void ConfigureInstaller(GameObject go, UnityEngine.Object targetPage, List<string> notes)
        {
            var t = Vrc.FindType(NS + "ModularAvatarMenuInstaller");
            if (t == null) { notes.Add(Loc.T("Modular Avatar's Menu Installer was not found, so the item is not placed in the menu yet.")); return; }
            var inst = go.AddComponent(t);
            if (targetPage == null) return;
            using (var so = new SerializedObject(inst))
            {
                var p = so.FindProperty("installTargetMenu");
                if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) { notes.Add(Loc.T("Could not choose the menu page. Pick it on the Menu Installer.")); return; }
                p.objectReferenceValue = targetPage;
                so.ApplyModifiedProperties();
            }
        }

        static bool AddObjectToggle(GameObject go, Transform root, List<ObjectTarget> objects, out string error)
        {
            error = null;
            var t = Vrc.FindType(NS + "ModularAvatarObjectToggle");
            if (t == null) { error = Loc.T("Modular Avatar's Object Toggle was not found"); return false; }
            var comp = go.AddComponent(t);
            using (var so = new SerializedObject(comp))
            {
                var arr = FirstArray(so, "m_objects", "Objects", "objects");
                if (arr == null) { error = Loc.T("the Object Toggle list was not found"); return false; }
                foreach (var o in objects)
                {
                    if (o.go == null) continue;
                    arr.InsertArrayElementAtIndex(arr.arraySize);
                    var e = arr.GetArrayElementAtIndex(arr.arraySize - 1);
                    if (!SetRef(e.FindPropertyRelative("Object"), root, o.go.transform)) { error = Loc.T("the Object Toggle target field was not found"); return false; }
                    var active = e.FindPropertyRelative("Active");
                    if (active == null) { error = Loc.T("the Object Toggle Active field was not found"); return false; }
                    active.boolValue = o.shownWhenOn;
                }
                so.ApplyModifiedProperties();
            }
            return true;
        }

        static bool AddShapeChangers(GameObject go, Transform root, List<ShapeTarget> shapes, out string error)
        {
            error = null;
            var t = Vrc.FindType(NS + "ModularAvatarShapeChanger");
            if (t == null) { error = Loc.T("Modular Avatar's Shape Changer was not found"); return false; }
            foreach (var group in shapes.Where(x => x.renderer != null).GroupBy(x => x.renderer))
            {
                var comp = go.AddComponent(t);
                using (var so = new SerializedObject(comp))
                {
                    var target = FirstProp(so, "targetRenderer", "m_targetRenderer");
                    var arr = FirstArray(so, "m_shapes", "Shapes", "shapes");
                    if (target == null || arr == null || !SetRef(target, root, group.Key.transform)) { error = Loc.T("the Shape Changer fields were not found"); return false; }
                    foreach (var sh in group)
                    {
                        arr.InsertArrayElementAtIndex(arr.arraySize);
                        var e = arr.GetArrayElementAtIndex(arr.arraySize - 1);
                        var name = e.FindPropertyRelative("ShapeName");
                        var value = e.FindPropertyRelative("Value");
                        if (name == null || value == null) { error = Loc.T("the Shape Changer entry fields were not found"); return false; }
                        name.stringValue = sh.shape;
                        value.floatValue = sh.on;
                        SetEnumByName(e.FindPropertyRelative("ChangeType"), "Set");
                    }
                    so.ApplyModifiedProperties();
                }
            }
            return true;
        }

        static bool AddMaterialSetter(GameObject go, Transform root, List<SwapTarget> swaps, out string error)
        {
            error = null;
            var t = Vrc.FindType(NS + "ModularAvatarMaterialSetter");
            if (t == null) { error = Loc.T("Modular Avatar's Material Setter was not found"); return false; }
            var comp = go.AddComponent(t);
            using (var so = new SerializedObject(comp))
            {
                var arr = FirstArray(so, "m_objects", "Objects", "objects");
                if (arr == null) { error = Loc.T("the Material Setter list was not found"); return false; }
                foreach (var sw in swaps)
                {
                    if (sw.renderer == null || sw.on == null) continue;
                    // The setter has no off material: the scene must hold it, or off would keep the colour copy.
                    var mats = sw.renderer.sharedMaterials;
                    if (sw.off != null && sw.slot < mats.Length && mats[sw.slot] != sw.off)
                    {
                        Undo.RecordObject(sw.renderer, "Add switch");
                        mats[sw.slot] = sw.off;
                        sw.renderer.sharedMaterials = mats;
                    }
                    arr.InsertArrayElementAtIndex(arr.arraySize);
                    var e = arr.GetArrayElementAtIndex(arr.arraySize - 1);
                    var index = e.FindPropertyRelative("MaterialIndex");
                    var mat = e.FindPropertyRelative("Material");
                    if (!SetRef(e.FindPropertyRelative("Object"), root, sw.renderer.transform) || index == null || mat == null) { error = Loc.T("the Material Setter entry fields were not found"); return false; }
                    index.intValue = sw.slot;
                    mat.objectReferenceValue = sw.on;
                }
                so.ApplyModifiedProperties();
            }
            return true;
        }

        // MA's AvatarObjectReference stores a path relative to the avatar root.
        static bool SetRef(SerializedProperty reference, Transform root, Transform target)
        {
            var path = reference?.FindPropertyRelative("referencePath");
            if (path == null) return false;
            path.stringValue = AnimationUtility.CalculateTransformPath(target, root);
            var obj = reference.FindPropertyRelative("targetObject");
            if (obj != null && obj.propertyType == SerializedPropertyType.ObjectReference) obj.objectReferenceValue = target.gameObject;
            return true;
        }

        static SerializedProperty FirstProp(SerializedObject so, params string[] paths)
        {
            foreach (string p in paths) { var prop = so.FindProperty(p); if (prop != null) return prop; }
            return null;
        }

        static SerializedProperty FirstArray(SerializedObject so, params string[] paths)
        {
            var p = FirstProp(so, paths);
            return p != null && p.isArray ? p : null;
        }

        static bool SetString(SerializedObject so, string value, params string[] paths)
        {
            var p = FirstProp(so, paths);
            if (p == null || p.propertyType != SerializedPropertyType.String) return false;
            p.stringValue = value;
            return true;
        }

        static void SetFloat(SerializedObject so, float value, params string[] paths)
        {
            var p = FirstProp(so, paths);
            if (p != null && p.propertyType == SerializedPropertyType.Float) p.floatValue = value;
        }

        static void SetBool(SerializedObject so, bool value, params string[] paths)
        {
            var p = FirstProp(so, paths);
            if (p != null && p.propertyType == SerializedPropertyType.Boolean) p.boolValue = value;
        }

        static void SetEnumByName(SerializedProperty p, string name)
        {
            if (p == null || p.propertyType != SerializedPropertyType.Enum) return;
            int i = Array.IndexOf(p.enumNames, name);
            if (i >= 0) p.enumValueIndex = i;
        }
    }
}

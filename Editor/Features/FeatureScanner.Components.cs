using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Modular Avatar and VRCFury add switches at upload. We list them as component features and read them
    // defensively: any field that is missing leaves the default, and unknown shapes are only counted.
    internal sealed partial class FeatureBuilder
    {
        const string MaNamespace = "nadena.dev.modular_avatar.";
        const string MaMenuItem = "nadena.dev.modular_avatar.core.ModularAvatarMenuItem";
        const string MaObjectToggle = "nadena.dev.modular_avatar.core.ModularAvatarObjectToggle";
        const string MaShapeChanger = "nadena.dev.modular_avatar.core.ModularAvatarShapeChanger";
        const string MaAvatarRoot = "$$$AVATAR_ROOT$$$"; // AvatarObjectReference's path for the avatar root
        const string VrcFury = "VF.Model.VRCFury";
        const string FuryComponent = "VF.Component.VRCFuryComponent";
        const string FuryObjectToggle = "VF.Model.StateAction.ObjectToggleAction";

        sealed class FuryRead
        {
            internal Component component;
            internal string type, title, parameter;
            internal bool slider;
            internal int visibility;
        }

        readonly List<Feature> _compFeatures = new List<Feature>();
        readonly List<string> _physicsParams = new List<string>(); // PhysBone and contact parameter prefixes
        readonly List<string> _componentPrefixes = new List<string>(); // MA Parameters entries marked as a prefix
        // Shape keys a Shape Changer set to Delete, keyed by the part's object; the value is the Shape Changer.
        readonly Dictionary<(GameObject, string), Component> _deletedShapes = new Dictionary<(GameObject, string), Component>();
        // Kept for the upload estimate and the Merge Animator note, which run after the features are built.
        readonly List<Component> _maItems = new List<Component>(), _maParams = new List<Component>();
        readonly Dictionary<Transform, string> _maFolderNames = new Dictionary<Transform, string>();
        readonly List<FuryRead> _furies = new List<FuryRead>();
        readonly List<Component> _mergeAnimators = new List<Component>();
        int _furyOther; // VRCFury components that are not VF.Model.VRCFury, such as SPS sockets

        enum CompKind { None, MaItem, MaToggle, MaOther, Fury, Physics, MaShape, FuryOther }

        static readonly Dictionary<Type, CompKind> s_compKinds = new Dictionary<Type, CompKind>();

        static CompKind KindOf(Type t)
        {
            if (s_compKinds.TryGetValue(t, out var k)) return k;
            string n = t.FullName ?? "";
            if (n == MaMenuItem) k = CompKind.MaItem;
            else if (n == MaObjectToggle) k = CompKind.MaToggle;
            else if (n == MaShapeChanger) k = CompKind.MaShape;
            else if (n.StartsWith(MaNamespace, StringComparison.Ordinal)) k = CompKind.MaOther;
            else if (n == VrcFury) k = CompKind.Fury;
            else if (n.StartsWith("VF.", StringComparison.Ordinal) && n != "VF.Model.VRCFuryTest"
                && (Vrc.FindType(FuryComponent)?.IsAssignableFrom(t) ?? t.Assembly.GetName().Name == "VRCFury")) k = CompKind.FuryOther;
            else if (n.EndsWith(".VRCPhysBone", StringComparison.Ordinal) || n.EndsWith(".VRCContactReceiver", StringComparison.Ordinal)) k = CompKind.Physics;
            else k = CompKind.None;
            s_compKinds[t] = k;
            return k;
        }

        void ReadComponents()
        {
            var toggles = new Dictionary<GameObject, Component>();
            var shapes = new Dictionary<GameObject, List<Component>>();
            var items = _maItems;
            var furies = _furies;
            var maParams = _maParams;
            bool maOther = false;
            foreach (var c in _root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                switch (KindOf(c.GetType()))
                {
                    case CompKind.MaItem: items.Add(c); break;
                    case CompKind.MaToggle: toggles[c.gameObject] = c; break;
                    case CompKind.MaShape:
                        if (!shapes.TryGetValue(c.gameObject, out var onObject)) shapes[c.gameObject] = onObject = new List<Component>();
                        onObject.Add(c);
                        break;
                    case CompKind.MaOther:
                        maOther = true;
                        if (c.GetType().FullName == MaNamespace + "core.ModularAvatarParameters") maParams.Add(c);
                        else if (c.GetType().FullName == MaNamespace + "core.ModularAvatarMergeAnimator") _mergeAnimators.Add(c);
                        break;
                    case CompKind.Fury: furies.Add(ReadFury(c)); break;
                    case CompKind.FuryOther: if (!RemovedAtUpload(c)) _furyOther++; break;
                    case CompKind.Physics:
                        using (var so = new SerializedObject(c))
                        {
                            var prop = so.FindProperty("parameter");
                            if (prop != null && prop.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(prop.stringValue)) _physicsParams.Add(prop.stringValue);
                        }
                        break;
                }
            }
            _g.hasComponents = items.Count > 0 || furies.Count > 0 || _furyOther > 0 || maOther || toggles.Count > 0 || shapes.Count > 0;
            if (!_g.hasComponents) return;

            foreach (var list in shapes.Values) foreach (var c in list) NoteDeletedShapes(c);
            foreach (var c in items) { var f = FromMaItem(c, toggles, shapes); if (f != null) _compFeatures.Add(f); }
            foreach (var c in furies) { var f = FromFury(c); if (f != null) _compFeatures.Add(f); }
            // Remove completely must not delete a value that a component still names.
            foreach (var f in _compFeatures)
                foreach (var n in f.paramNames) if (!string.IsNullOrEmpty(n)) Param(n).usedByComponent = true;
            foreach (var c in maParams)
                using (var so = new SerializedObject(c))
                {
                    var list = so.FindProperty("parameters");
                    if (list == null || !list.isArray) continue;
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var e = list.GetArrayElementAtIndex(i);
                        var isPrefix = e.FindPropertyRelative("isPrefix");
                        var nameOrPrefix = e.FindPropertyRelative("nameOrPrefix");
                        if (isPrefix != null && isPrefix.propertyType == SerializedPropertyType.Boolean && isPrefix.boolValue && nameOrPrefix != null &&
                            nameOrPrefix.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(nameOrPrefix.stringValue))
                            _componentPrefixes.Add(nameOrPrefix.stringValue);
                        foreach (var field in new[] { "nameOrPrefix", "remapTo" })
                        {
                            var p = e.FindPropertyRelative(field);
                            if (p != null && p.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(p.stringValue)) Param(p.stringValue).usedByComponent = true;
                        }
                    }
                }
            _g.coverage.Add(Loc.T("Switches added by VRCFury or Modular Avatar are built when you upload, so they are shown but not fully checked."));
        }

        static string Hierarchy(Transform root, Transform t)
        {
            if (t == root) return "";
            return AnimationUtility.CalculateTransformPath(t, root);
        }

        static string FirstString(SerializedObject so, params string[] paths)
        {
            foreach (var path in paths)
            {
                var p = so.FindProperty(path);
                if (p != null && p.propertyType == SerializedPropertyType.String) return p.stringValue ?? "";
            }
            return null;
        }

        static int FirstInt(SerializedObject so, int fallback, params string[] paths)
        {
            foreach (var path in paths)
            {
                var p = so.FindProperty(path);
                if (p != null && (p.propertyType == SerializedPropertyType.Integer || p.propertyType == SerializedPropertyType.Enum)) return p.intValue;
            }
            return fallback;
        }

        // A value MA or VRCFury creates at upload, so it does not need to be in the value list.
        bool MadeByComponent(string param)
        {
            if (_g.paramByName.TryGetValue(param, out var node) && node.usedByComponent) return true;
            foreach (var prefix in _componentPrefixes) if (param.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        // The shape list is m_shapes in current MA; older versions stored it as Shapes.
        static SerializedProperty ShapeList(SerializedObject so)
        {
            foreach (var path in new[] { "m_shapes", "m_Shapes", "Shapes" })
            {
                var p = so.FindProperty(path);
                if (p != null && p.isArray) return p;
            }
            return null;
        }

        void NoteDeletedShapes(Component changer)
        {
            using (var so = new SerializedObject(changer))
            {
                var list = ShapeList(so);
                if (list == null) return;
                for (int i = 0; i < list.arraySize; i++)
                {
                    var e = list.GetArrayElementAtIndex(i);
                    var type = e.FindPropertyRelative("ChangeType");
                    var shape = e.FindPropertyRelative("ShapeName");
                    if (type == null || shape == null || shape.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(shape.stringValue)) continue;
                    bool delete = type.propertyType == SerializedPropertyType.Enum
                        ? type.enumValueIndex >= 0 && type.enumValueIndex < type.enumNames.Length && type.enumNames[type.enumValueIndex] == "Delete"
                        : type.propertyType == SerializedPropertyType.Integer && type.intValue == 0;
                    if (!delete) continue;
                    var target = ResolveMaReference(e.FindPropertyRelative("Object"));
                    if (target == null) continue;
                    var key = (target, shape.stringValue);
                    if (!_deletedShapes.ContainsKey(key)) _deletedShapes[key] = changer;
                }
            }
        }

        // The same order MA uses: the stored object while it is still inside this avatar, else the path from the root.
        // A reference that finds nothing (often after a rename) gives null and is skipped.
        GameObject ResolveMaReference(SerializedProperty reference)
        {
            if (reference == null) return null;
            var obj = reference.FindPropertyRelative("targetObject");
            if (obj != null && obj.propertyType == SerializedPropertyType.ObjectReference && obj.objectReferenceValue is GameObject go && go.transform.IsChildOf(_root))
                return go;
            var path = reference.FindPropertyRelative("referencePath");
            if (path == null || path.propertyType != SerializedPropertyType.String || string.IsNullOrEmpty(path.stringValue)) return null;
            if (path.stringValue == MaAvatarRoot) return _root.gameObject;
            return _root.Find(path.stringValue)?.gameObject;
        }

        Feature FromMaItem(Component c, Dictionary<GameObject, Component> toggles, Dictionary<GameObject, List<Component>> shapes)
        {
            string name, legacyName; int type; string param;
            using (var so = new SerializedObject(c))
            {
                legacyName = FirstString(so, "Control.name", "PortableControl.Name", "PortableControl.name");
                if (string.IsNullOrWhiteSpace(legacyName)) legacyName = c.gameObject.name;
                name = MaDisplayName(so, c.gameObject.name, legacyName);
                param = FirstString(so, "Control.parameter.name", "PortableControl.Parameter", "PortableControl.parameter") ?? "";
                bool portable = so.FindProperty("Control.type") == null && so.FindProperty("PortableControl.Type") != null;
                type = FirstInt(so, Vrc.Toggle, "Control.type", "PortableControl.Type");
                if (portable) type = type == 0 ? Vrc.Button : type == 1 ? Vrc.Toggle : type == 2 ? Vrc.SubMenu : type == 3 ? Vrc.TwoAxis : type == 4 ? Vrc.FourAxis : Vrc.Radial;
            }
            if (type == Vrc.SubMenu) return null; // a folder: its items are listed on their own
            var f = new Feature
            {
                kind = type == Vrc.Radial || type == Vrc.TwoAxis || type == Vrc.FourAxis ? FeatureKind.Slider : FeatureKind.Switch,
                owner = OwnerKind.Component, ownerName = "Modular Avatar", builtAtUpload = true,
                label = name.Trim(), primaryParam = param, pathOverride = MenuPathOf(c.transform, name.Trim())
            };
            if (param.Length > 0) f.paramNames.Add(param);
            f.components.Add(c);
            if (toggles.TryGetValue(c.gameObject, out var toggle))
            {
                f.components.Add(toggle);
                using (var so = new SerializedObject(toggle))
                {
                    // m_objects is the stored list; Objects is only MA's C# wrapper, kept as a fallback for older versions.
                    var objects = so.FindProperty("m_objects") ?? so.FindProperty("Objects");
                    if (objects != null && objects.isArray) f.changes.gameObjects = objects.arraySize;
                }
                f.touchesVisibility = f.changes.gameObjects > 0;
            }
            if (shapes.TryGetValue(c.gameObject, out var changers))
                foreach (var sc in changers)
                {
                    f.components.Add(sc);
                    using (var so = new SerializedObject(sc))
                    {
                        var list = ShapeList(so);
                        if (list != null) f.changes.blendshapes += list.arraySize;
                    }
                }
            // Existing records used the serialized control name before MA added a separate display label.
            f.id = "ma" + Hash(Hierarchy(_root, c.transform) + "|" + legacyName);
            return f;
        }

        static string MaDisplayName(SerializedObject so, string objectName, string legacyName)
        {
            string label = FirstString(so, "label");
            return label == null ? legacyName : string.IsNullOrWhiteSpace(label) ? objectName : label;
        }

        // Folder names come from the MA menu items above this one, the same way the player sees them.
        string MenuPathOf(Transform t, string name)
        {
            var parts = new List<string> { name };
            var itemType = Vrc.FindType(MaMenuItem);
            for (var p = t.parent; p != null && p != _root && itemType != null; p = p.parent)
            {
                if (!_maFolderNames.TryGetValue(p, out var label))
                {
                    var item = p.GetComponent(itemType);
                    if (item != null)
                    {
                        using var so = new SerializedObject(item);
                        string old = FirstString(so, "Control.name", "PortableControl.Name", "PortableControl.name");
                        label = MaDisplayName(so, p.name, string.IsNullOrWhiteSpace(old) ? p.name : old).Trim();
                    }
                    _maFolderNames[p] = label;
                }
                if (label != null) parts.Insert(0, label);
            }
            return string.Join("/", parts);
        }

        static readonly HashSet<string> s_furySystem = new HashSet<string> { "FullController", "ParameterCompressor", "ArmatureLink", "UnlimitedParameters", "MoveMenuItem" };

        FuryRead ReadFury(Component c)
        {
            using var so = new SerializedObject(c);
            var content = so.FindProperty("content");
            var read = new FuryRead { component = c, type = ManagedTypeName(content) };
            if (read.type != "Toggle") return read;
            read.title = FirstString(so, "content.name");
            read.slider = Bool(so, "content.slider", false);
            if (Bool(so, "content.useGlobalParam", false)) read.parameter = FirstString(so, "content.globalParam")?.Trim();
            var objects = new HashSet<GameObject>();
            bool separateLocal = Bool(so, "content.separateLocal", false);
            ReadFuryObjects(so.FindProperty("content.state.actions"), objects);
            if (separateLocal) ReadFuryObjects(so.FindProperty("content.localState.actions"), objects);
            if (!read.slider && Bool(so, "content.hasTransition", false))
            {
                bool simpleOut = Bool(so, "content.simpleOutTransition", true);
                ReadFuryObjects(so.FindProperty("content.transitionStateIn.actions"), objects);
                if (!simpleOut) ReadFuryObjects(so.FindProperty("content.transitionStateOut.actions"), objects);
                if (separateLocal)
                {
                    ReadFuryObjects(so.FindProperty("content.localTransitionStateIn.actions"), objects);
                    if (!simpleOut) ReadFuryObjects(so.FindProperty("content.localTransitionStateOut.actions"), objects);
                }
            }
            read.visibility = objects.Count;
            return read;
        }

        static string ManagedTypeName(SerializedProperty property, bool shortName = true)
        {
            string full = property != null && property.propertyType == SerializedPropertyType.ManagedReference ? property.managedReferenceFullTypename ?? "" : "";
            int cut = shortName ? Math.Max(full.LastIndexOf('.'), full.LastIndexOf(' ')) : full.LastIndexOf(' ');
            return cut >= 0 ? full.Substring(cut + 1) : full;
        }

        void ReadFuryObjects(SerializedProperty actions, HashSet<GameObject> objects)
        {
            if (actions == null || !actions.isArray) return;
            for (int i = 0; i < actions.arraySize; i++)
            {
                var action = actions.GetArrayElementAtIndex(i);
                if (ManagedTypeName(action, shortName: false) != FuryObjectToggle) continue;
                var target = action.FindPropertyRelative("obj");
                if (target != null && target.propertyType == SerializedPropertyType.ObjectReference &&
                    target.objectReferenceValue is GameObject go && go.transform.IsChildOf(_root))
                    objects.Add(go);
            }
        }

        Feature FromFury(FuryRead read)
        {
            var c = read.component;
            string typeName = read.type, name = read.title;
            string where = Hierarchy(_root, c.transform);
            if (typeName == "Toggle")
            {
                if (string.IsNullOrWhiteSpace(name)) name = c.gameObject.name;
                int cut = name.LastIndexOf('/');
                var f = new Feature
                {
                    kind = read.slider ? FeatureKind.Slider : FeatureKind.Switch,
                    owner = OwnerKind.Component, ownerName = "VRCFury", builtAtUpload = true,
                    label = (cut >= 0 ? name.Substring(cut + 1) : name).Trim(), pathOverride = name.Trim(),
                    primaryParam = read.parameter ?? "", touchesVisibility = read.visibility > 0
                };
                f.changes.gameObjects = read.visibility;
                f.components.Add(c);
                if (!string.IsNullOrEmpty(read.parameter)) f.paramNames.Add(read.parameter);
                f.id = "vf" + Hash(where + "|" + name);
                return f;
            }
            if (s_furySystem.Contains(typeName))
            {
                var f = new Feature
                {
                    kind = FeatureKind.Internal, owner = OwnerKind.Component, ownerName = "VRCFury", builtAtUpload = true, readOnly = true,
                    label = typeName
                };
                f.components.Add(c);
                f.id = "vf" + Hash(where + "|" + typeName);
                return f;
            }
            return null;
        }

        static string Hash(string seed)
        {
            uint h = 2166136261;
            foreach (char ch in seed) { h ^= ch; h *= 16777619; }
            return h.ToString("x8");
        }
    }
}

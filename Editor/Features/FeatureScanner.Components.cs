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
        const string VrcFury = "VF.Model.VRCFury";

        readonly List<Feature> _compFeatures = new List<Feature>();
        readonly List<string> _physicsParams = new List<string>(); // PhysBone and contact parameter prefixes

        enum CompKind { None, MaItem, MaToggle, MaOther, Fury, Physics }

        static readonly Dictionary<Type, CompKind> s_compKinds = new Dictionary<Type, CompKind>();

        static CompKind KindOf(Type t)
        {
            if (s_compKinds.TryGetValue(t, out var k)) return k;
            string n = t.FullName ?? "";
            if (n == MaMenuItem) k = CompKind.MaItem;
            else if (n == MaObjectToggle) k = CompKind.MaToggle;
            else if (n.StartsWith(MaNamespace, StringComparison.Ordinal)) k = CompKind.MaOther;
            else if (n == VrcFury) k = CompKind.Fury;
            else if (n.EndsWith(".VRCPhysBone", StringComparison.Ordinal) || n.EndsWith(".VRCContactReceiver", StringComparison.Ordinal)) k = CompKind.Physics;
            else k = CompKind.None;
            s_compKinds[t] = k;
            return k;
        }

        void ReadComponents()
        {
            var toggles = new Dictionary<GameObject, Component>();
            var items = new List<Component>();
            var furies = new List<Component>();
            var maParams = new List<Component>();
            bool maOther = false;
            foreach (var c in _root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                switch (KindOf(c.GetType()))
                {
                    case CompKind.MaItem: items.Add(c); break;
                    case CompKind.MaToggle: toggles[c.gameObject] = c; break;
                    case CompKind.MaOther:
                        maOther = true;
                        if (c.GetType().FullName == MaNamespace + "core.ModularAvatarParameters") maParams.Add(c);
                        break;
                    case CompKind.Fury: furies.Add(c); break;
                    case CompKind.Physics:
                        using (var so = new SerializedObject(c))
                        {
                            var prop = so.FindProperty("parameter");
                            if (prop != null && prop.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(prop.stringValue)) _physicsParams.Add(prop.stringValue);
                        }
                        break;
                }
            }
            _g.hasComponents = items.Count > 0 || furies.Count > 0 || maOther || toggles.Count > 0;
            if (!_g.hasComponents) return;

            foreach (var c in items) { var f = FromMaItem(c, toggles); if (f != null) _compFeatures.Add(f); }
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

        Feature FromMaItem(Component c, Dictionary<GameObject, Component> toggles)
        {
            string name; int type; string param;
            using (var so = new SerializedObject(c))
            {
                name = FirstString(so, "Control.name", "PortableControl.Name", "PortableControl.name");
                param = FirstString(so, "Control.parameter.name", "PortableControl.Parameter", "PortableControl.parameter") ?? "";
                bool portable = so.FindProperty("Control.type") == null && so.FindProperty("PortableControl.Type") != null;
                type = FirstInt(so, Vrc.Toggle, "Control.type", "PortableControl.Type");
                if (portable) type = type == 0 ? Vrc.Button : type == 1 ? Vrc.Toggle : type == 2 ? Vrc.SubMenu : type == 3 ? Vrc.TwoAxis : type == 4 ? Vrc.FourAxis : Vrc.Radial;
            }
            if (type == Vrc.SubMenu) return null; // a folder: its items are listed on their own
            if (string.IsNullOrWhiteSpace(name)) name = c.gameObject.name;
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
                    var objects = so.FindProperty("Objects");
                    if (objects != null && objects.isArray) f.changes.gameObjects = objects.arraySize;
                }
                f.touchesVisibility = f.changes.gameObjects > 0;
            }
            f.id = "ma" + Hash(Hierarchy(_root, c.transform) + "|" + name);
            return f;
        }

        // Folder names come from the MA menu items above this one, the same way the player sees them.
        string MenuPathOf(Transform t, string name)
        {
            var parts = new List<string> { name };
            var itemType = Vrc.FindType(MaMenuItem);
            for (var p = t.parent; p != null && p != _root && itemType != null; p = p.parent)
            {
                var item = p.GetComponent(itemType);
                if (item == null) continue;
                using (var so = new SerializedObject(item))
                {
                    string n = FirstString(so, "Control.name", "PortableControl.Name", "PortableControl.name");
                    parts.Insert(0, string.IsNullOrWhiteSpace(n) ? p.name : n.Trim());
                }
            }
            return string.Join("/", parts);
        }

        static readonly HashSet<string> s_furySystem = new HashSet<string> { "FullController", "ParameterCompressor", "ArmatureLink", "UnlimitedParameters", "MoveMenuItem" };

        Feature FromFury(Component c)
        {
            string typeName, name = null; bool slider = false;
            using (var so = new SerializedObject(c))
            {
                var content = so.FindProperty("content");
                string full = content != null && content.propertyType == SerializedPropertyType.ManagedReference ? content.managedReferenceFullTypename ?? "" : "";
                int cut = Math.Max(full.LastIndexOf('.'), full.LastIndexOf(' '));
                typeName = cut >= 0 ? full.Substring(cut + 1) : full;
                if (typeName == "Toggle")
                {
                    name = FirstString(so, "content.name");
                    var s = so.FindProperty("content.slider");
                    slider = s != null && s.propertyType == SerializedPropertyType.Boolean && s.boolValue;
                }
            }
            string where = Hierarchy(_root, c.transform);
            if (typeName == "Toggle")
            {
                if (string.IsNullOrWhiteSpace(name)) name = c.gameObject.name;
                int cut = name.LastIndexOf('/');
                var f = new Feature
                {
                    kind = slider ? FeatureKind.Slider : FeatureKind.Switch,
                    owner = OwnerKind.Component, ownerName = "VRCFury", builtAtUpload = true,
                    label = (cut >= 0 ? name.Substring(cut + 1) : name).Trim(), pathOverride = name.Trim()
                };
                f.components.Add(c);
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

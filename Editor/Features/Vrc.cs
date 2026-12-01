using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // Reads and writes the VRChat SDK's descriptor, menus, parameter lists and state behaviours by type name and
    // SerializedObject, so the package never references the SDK assembly.
    internal static class Vrc
    {
        internal const int Button = 101, Toggle = 102, SubMenu = 103, TwoAxis = 201, FourAxis = 202, Radial = 203;
        internal const int ParamInt = 0, ParamFloat = 1, ParamBool = 2;
        internal const int LayerBase = 0, LayerAdditive = 2, LayerGesture = 3, LayerAction = 4, LayerFx = 5;
        internal const int MaxSyncedBits = 256, MaxControlsPerPage = 8;
        const int MaxPages = 2000, MaxMenuDepth = 24;

        const string DescriptorName = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
        static readonly Dictionary<string, Type> s_types = new Dictionary<string, Type>();

        // Cached per name for the whole domain; a negative answer stays until the next domain reload.
        internal static Type FindType(string fullName)
        {
            if (s_types.TryGetValue(fullName, out var t)) return t;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { t = asm.GetType(fullName, false); } catch (Exception) { t = null; }
                if (t != null) break;
            }
            s_types[fullName] = t;
            return t;
        }

        internal static Type DescriptorType => FindType(DescriptorName);
        internal static bool Available => DescriptorType != null;

        internal static Component DescriptorOn(Transform root)
        {
            var t = DescriptorType;
            return t == null || root == null ? null : root.GetComponent(t);
        }

        internal static List<Component> FindDescriptors()
        {
            var list = new List<Component>();
            var t = DescriptorType;
            if (t == null) return list;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(t, true))
                if (o is Component c && c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c)) list.Add(c);
            return list;
        }

        internal static int Int(SerializedProperty p, string rel, int fallback = 0)
        {
            var x = p.FindPropertyRelative(rel);
            return x == null ? fallback : x.propertyType == SerializedPropertyType.Float ? (int)x.floatValue : x.intValue;
        }

        internal static float Float(SerializedProperty p, string rel, float fallback = 0)
        {
            var x = p.FindPropertyRelative(rel);
            return x == null ? fallback : x.propertyType == SerializedPropertyType.Float ? x.floatValue : x.intValue;
        }

        internal static bool Bool(SerializedProperty p, string rel, bool fallback)
        {
            var x = p.FindPropertyRelative(rel);
            return x == null ? fallback : x.boolValue;
        }

        internal static string Str(SerializedProperty p, string rel)
        {
            var x = p.FindPropertyRelative(rel);
            return x == null || x.propertyType != SerializedPropertyType.String ? "" : x.stringValue ?? "";
        }

        internal static UnityEngine.Object Obj(SerializedProperty p, string rel)
        {
            var x = p.FindPropertyRelative(rel);
            return x == null || x.propertyType != SerializedPropertyType.ObjectReference ? null : x.objectReferenceValue;
        }

        internal static UnityEngine.Object GetField(Component d, string field)
        {
            if (d == null) return null;
            using (var so = new SerializedObject(d))
            {
                var p = so.FindProperty(field);
                return p == null || p.propertyType != SerializedPropertyType.ObjectReference ? null : p.objectReferenceValue;
            }
        }

        internal static bool SetField(Component d, string field, UnityEngine.Object value)
        {
            if (d == null) return false;
            using (var so = new SerializedObject(d))
            {
                var p = so.FindProperty(field);
                if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) return false;
                p.objectReferenceValue = value;
                so.ApplyModifiedProperties();
                return true;
            }
        }

        internal static UnityEngine.Object GetMenu(Component d) => GetField(d, "expressionsMenu");
        internal static UnityEngine.Object GetParameters(Component d) => GetField(d, "expressionParameters");
        internal static bool SetMenu(Component d, UnityEngine.Object menu) => SetField(d, "expressionsMenu", menu);
        internal static bool SetParameters(Component d, UnityEngine.Object list) => SetField(d, "expressionParameters", list);

        internal struct Playable
        {
            internal bool special;
            internal int index;
            internal int type;
            internal bool isDefault;
            internal RuntimeAnimatorController controller;
            internal string Label => LayerName(type);
        }

        static readonly string[] s_layerNames = { "Base", "Deprecated", "Additive", "Gesture", "Action", "FX", "Sitting", "T-Pose", "IK Pose" };

        internal static string LayerName(int type) => type >= 0 && type < s_layerNames.Length ? s_layerNames[type] : "Layer " + type;

        internal static List<Playable> ReadPlayables(Component d)
        {
            var list = new List<Playable>();
            if (d == null) return list;
            using (var so = new SerializedObject(d))
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    var arr = so.FindProperty(pass == 0 ? "baseAnimationLayers" : "specialAnimationLayers");
                    if (arr == null || !arr.isArray) continue;
                    for (int i = 0; i < arr.arraySize; i++)
                    {
                        var e = arr.GetArrayElementAtIndex(i);
                        list.Add(new Playable
                        {
                            special = pass == 1,
                            index = i,
                            type = Int(e, "type", -1),
                            isDefault = Bool(e, "isDefault", false),
                            controller = Obj(e, "animatorController") as RuntimeAnimatorController
                        });
                    }
                }
            }
            return list;
        }

        // Undo is recorded by ApplyModifiedProperties; callers group it.
        internal static bool SetPlayableController(Component d, Playable slot, RuntimeAnimatorController controller)
        {
            using (var so = new SerializedObject(d))
            {
                var arr = so.FindProperty(slot.special ? "specialAnimationLayers" : "baseAnimationLayers");
                if (arr == null || slot.index >= arr.arraySize) return false;
                var e = arr.GetArrayElementAtIndex(slot.index);
                var c = e.FindPropertyRelative("animatorController");
                if (c == null) return false;
                c.objectReferenceValue = controller;
                var def = e.FindPropertyRelative("isDefault");
                if (def != null && controller != null) def.boolValue = false;
                so.ApplyModifiedProperties();
                return true;
            }
        }

        internal sealed class ParamEntry
        {
            internal int index;
            internal string name = "";
            internal int valueType;
            internal bool saved = true, synced = true;
            internal float defaultValue;
            internal int bitWidth; // 0 when the SDK has no such field
            internal int Bits => !synced ? 0 : bitWidth > 0 ? bitWidth : valueType == ParamBool ? 1 : 8;
            internal string TypeName => valueType == ParamBool ? "Bool" : valueType == ParamFloat ? "Float" : "Int";
        }

        internal static List<ParamEntry> ReadParams(UnityEngine.Object asset)
        {
            var list = new List<ParamEntry>();
            if (asset == null) return list;
            using (var so = new SerializedObject(asset))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) return list;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    var e = arr.GetArrayElementAtIndex(i);
                    list.Add(new ParamEntry
                    {
                        index = i,
                        name = Str(e, "name"),
                        valueType = Int(e, "valueType", ParamInt),
                        saved = Bool(e, "saved", true),
                        synced = Bool(e, "networkSynced", true),
                        defaultValue = Float(e, "defaultValue"),
                        bitWidth = Int(e, "bitWidth", 0)
                    });
                }
            }
            return list;
        }

        internal static int SyncedBits(IEnumerable<ParamEntry> list)
        {
            int bits = 0;
            foreach (var p in list) bits += p.Bits;
            return bits;
        }

        internal sealed class MenuControl
        {
            internal MenuPage page;
            internal int index;
            internal string name = "";
            internal int type;
            internal string parameter = "";
            internal float value;
            internal int style;
            internal List<string> subParameters = new List<string>();
            internal UnityEngine.Object subMenu, icon;
            internal string path = "";
            internal bool cycle; // sub-menu points back to one of its own parents

            internal bool IsAxis => type == Radial || type == TwoAxis || type == FourAxis;

            // A radial puppet's parameter is subParameters[0], not `parameter`.
            internal string PrimaryParam => IsAxis ? (subParameters.Count > 0 ? subParameters[0] : "") : type == SubMenu ? "" : parameter;

            internal IEnumerable<string> AllParams
            {
                get
                {
                    if (IsAxis) { foreach (var s in subParameters) if (!string.IsNullOrEmpty(s)) yield return s; }
                    else if (type != SubMenu && !string.IsNullOrEmpty(parameter)) yield return parameter;
                }
            }
        }

        internal sealed class MenuPage
        {
            internal UnityEngine.Object asset;
            internal string path = "";
            internal MenuPage parent;
            internal int parentControl = -1;
            internal bool repeat; // same asset already seen on an earlier path; its controls are not counted twice
            internal List<MenuControl> controls = new List<MenuControl>();
            internal string Name
            {
                get
                {
                    int cut = path.LastIndexOf('/');
                    return path.Length == 0 ? (asset != null ? asset.name : "") : cut < 0 ? path : path.Substring(cut + 1);
                }
            }
        }

        internal static List<MenuControl> ReadControls(UnityEngine.Object page)
        {
            var list = new List<MenuControl>();
            if (page == null) return list;
            using (var so = new SerializedObject(page))
            {
                var arr = so.FindProperty("controls");
                if (arr == null || !arr.isArray) return list;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    var e = arr.GetArrayElementAtIndex(i);
                    var c = new MenuControl
                    {
                        index = i,
                        name = Str(e, "name"),
                        type = Int(e, "type", Toggle),
                        value = Float(e, "value"),
                        style = Int(e, "style"),
                        subMenu = Obj(e, "subMenu"),
                        icon = Obj(e, "icon")
                    };
                    var par = e.FindPropertyRelative("parameter");
                    if (par != null) c.parameter = Str(par, "name");
                    var subs = e.FindPropertyRelative("subParameters");
                    if (subs != null && subs.isArray)
                        for (int j = 0; j < subs.arraySize; j++) c.subParameters.Add(Str(subs.GetArrayElementAtIndex(j), "name"));
                    list.Add(c);
                }
            }
            return list;
        }

        // Pages in depth-first order; a page asset reached again on another path gets its own entry marked `repeat`
        // and is not descended into, and a page that is its own ancestor is cut and flagged on the control.
        internal static List<MenuPage> WalkMenu(UnityEngine.Object root)
        {
            var pages = new List<MenuPage>();
            if (root == null) return pages;
            Visit(pages, new HashSet<int>(), new List<UnityEngine.Object>(), root, "", null, -1);
            return pages;
        }

        static readonly System.Text.RegularExpressions.Regex s_richText = new System.Text.RegularExpressions.Regex("<[^<>]*>");

        // Menu names often carry rich text ("<size=20>Underwear<br>Bikini"); paths and labels show the plain words.
        internal static string Plain(string name) => string.IsNullOrEmpty(name) ? name : s_richText.Replace(name, " ").Replace("  ", " ").Trim();

        static void Visit(List<MenuPage> pages, HashSet<int> seen, List<UnityEngine.Object> chain, UnityEngine.Object asset, string path, MenuPage parent, int parentControl)
        {
            if (pages.Count >= MaxPages || chain.Count >= MaxMenuDepth) return;
            var page = new MenuPage { asset = asset, path = path, parent = parent, parentControl = parentControl, repeat = !seen.Add(asset.GetInstanceID()) };
            pages.Add(page);
            page.controls = ReadControls(asset);
            foreach (var c in page.controls)
            {
                c.page = page;
                c.path = path.Length == 0 ? Plain(c.name) : path + "/" + Plain(c.name);
            }
            if (page.repeat) return;
            chain.Add(asset);
            foreach (var c in page.controls)
            {
                if (c.type != SubMenu || c.subMenu == null) continue;
                if (chain.Contains(c.subMenu)) { c.cycle = true; continue; }
                Visit(pages, seen, chain, c.subMenu, c.path, page, c.index);
            }
            chain.RemoveAt(chain.Count - 1);
        }

        internal enum BehaviourKind { Other, ParameterDriver, LayerControl, Tracking, Locomotion, PoseSpace, PlayAudio }

        internal static BehaviourKind KindOf(StateMachineBehaviour b)
        {
            if (b == null) return BehaviourKind.Other;
            var type = b.GetType();
            if (type.Namespace == null || !type.Namespace.StartsWith("VRC", StringComparison.Ordinal)) return BehaviourKind.Other;
            string n = type.Name;
            if (n.Contains("ParameterDriver")) return BehaviourKind.ParameterDriver;
            if (n.Contains("LayerControl")) return BehaviourKind.LayerControl;
            if (n.Contains("TrackingControl")) return BehaviourKind.Tracking;
            if (n.Contains("LocomotionControl")) return BehaviourKind.Locomotion;
            if (n.Contains("PoseSpace")) return BehaviourKind.PoseSpace;
            if (n.Contains("PlayAudio")) return BehaviourKind.PlayAudio;
            return BehaviourKind.Other;
        }

        internal const int DriverSet = 0, DriverAdd = 1, DriverRandom = 2, DriverCopy = 3;

        internal struct DriverEntry
        {
            internal int type;
            internal string name;   // the parameter written
            internal string source; // the parameter read (Copy)
            internal float value, chance;
            internal bool Writes => !string.IsNullOrEmpty(name);
        }

        internal static List<DriverEntry> ReadDriver(StateMachineBehaviour b)
        {
            var list = new List<DriverEntry>();
            if (b == null) return list;
            using (var so = new SerializedObject(b))
            {
                var arr = so.FindProperty("parameters");
                if (arr == null || !arr.isArray) return list;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    var e = arr.GetArrayElementAtIndex(i);
                    list.Add(new DriverEntry
                    {
                        type = Int(e, "type"),
                        name = Str(e, "name"),
                        source = Str(e, "source"),
                        value = Float(e, "value"),
                        chance = Float(e, "chance")
                    });
                }
            }
            return list;
        }

        internal static bool ReadLayerControl(StateMachineBehaviour b, out int playable, out int layer)
        {
            playable = -1; layer = -1;
            if (b == null) return false;
            using (var so = new SerializedObject(b))
            {
                var p = so.FindProperty("playable");
                var l = so.FindProperty("layer");
                if (l == null) return false;
                playable = p == null ? -1 : p.intValue;
                layer = l.intValue;
                return true;
            }
        }
    }
}

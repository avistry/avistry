using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class ClipDef
    {
        internal string name = "";
        internal AnimationClip clip;
    }

    internal sealed class ControlDef
    {
        internal string name = "";
        internal int type = Vrc.Toggle;
        internal string parameter = "";
        internal float value = 1f;
    }

    // What a spec turns into. Nothing here is saved yet: clips are in memory, the writers decide where they go.
    internal sealed class ToggleBuild
    {
        internal ToggleSpec spec;
        internal List<ClipDef> clips = new List<ClipDef>();   // switch: Off, On; slider: one; pick-one: one per option
        internal string layerName = "", paramName = "";
        internal int paramType = Vrc.ParamBool;
        internal float paramDefault;
        internal bool saved, synced;
        internal int bits;
        internal string subMenuName = "";                      // pick-one: the page that holds the options
        internal List<ControlDef> controls = new List<ControlDef>();
        internal List<string> errors = new List<string>(), warnings = new List<string>();
        internal List<MaterialValueTarget> materialValues = new List<MaterialValueTarget>();
        internal bool Ok => errors.Count == 0;
    }

    internal static class ToggleBuilder
    {
        sealed class Curve
        {
            internal string path, prop;
            internal Type type;
            internal float off, on;
            internal UnityEngine.Object offRef, onRef;
            internal bool isRef;
        }

        // Pure: spec in, clips and menu data out. `usedParams` are the names already in the avatar's parameter list.
        internal static ToggleBuild Build(ToggleSpec s, Transform root, ICollection<string> usedParams)
        {
            var b = new ToggleBuild { spec = s };
            if (s == null || root == null) { b.errors.Add(Loc.T("No avatar is selected.")); return b; }
            b.saved = s.saved;
            b.synced = s.synced;
            string name = (s.name ?? "").Trim();
            if (name.Length == 0) b.errors.Add(Loc.T("Give the switch a name."));
            if (s.kind == ToggleKind.PickOne ? s.options.Count < 2 : s.targets.Count == 0)
                b.errors.Add(s.kind == ToggleKind.PickOne ? Loc.T("A pick-one set needs at least two options.") : Loc.T("Choose something for the switch to change."));
            if (s.kind == ToggleKind.Slider && (s.targets.objects.Count > 0 || s.targets.swaps.Count > 0))
                b.errors.Add(Loc.T("A slider moves shapes, sizes and material values. Use a switch to show, hide or swap parts."));
            if (s.kind == ToggleKind.Slider && s.targets.Count > 0 && !s.targets.HasContinuous && b.errors.Count == 0)
                b.errors.Add(Loc.T("Choose a shape, size or material value for the slider."));
            if (s.kind == ToggleKind.PickOne)
                foreach (var o in s.options)
                    if (o.targets.Count == 0 || string.IsNullOrWhiteSpace(o.name)) { b.errors.Add(Loc.T("Every option needs a name and at least one part.")); break; }
            if (b.errors.Count > 0) return b;

            b.layerName = "Avistry: " + name;
            b.paramName = UniqueParam(name, usedParams);
            switch (s.kind)
            {
                case ToggleKind.Switch:
                    b.paramType = Vrc.ParamBool;
                    b.paramDefault = s.defaultOn ? 1f : 0f;
                    b.bits = s.synced ? 1 : 0;
                    break;
                case ToggleKind.Slider:
                    b.paramType = Vrc.ParamFloat;
                    b.paramDefault = Mathf.Clamp01(s.defaultSlider);
                    b.bits = s.synced ? 8 : 0;
                    break;
                default:
                    b.paramType = Vrc.ParamInt;
                    b.paramDefault = Mathf.Clamp(s.defaultOption, 0, s.options.Count - 1);
                    b.bits = s.synced ? 8 : 0;
                    break;
            }

            if (s.kind == ToggleKind.PickOne) BuildPickOne(b, s, root);
            else
            {
                var curves = new Dictionary<string, Curve>();
                Collect(s.targets, root, curves, b);
                if (b.errors.Count > 0) return b;
                if (s.kind == ToggleKind.Switch)
                {
                    b.clips.Add(new ClipDef { name = Sanitize(name) + "_Off", clip = MakeClip(curves.Values, false) });
                    b.clips.Add(new ClipDef { name = Sanitize(name) + "_On", clip = MakeClip(curves.Values, true) });
                    b.controls.Add(new ControlDef { name = name, type = Vrc.Toggle, parameter = b.paramName, value = 1f });
                }
                else
                {
                    b.clips.Add(new ClipDef { name = Sanitize(name) + "_Slider", clip = MakeSliderClip(curves.Values) });
                    b.controls.Add(new ControlDef { name = name, type = Vrc.Radial, parameter = b.paramName });
                }
            }
            if (b.errors.Count > 0) return b;

            var seen = new HashSet<string>();
            foreach (var t in s.AllTargets())
                foreach (var v in t.values)
                    if (v.renderer != null && seen.Add(v.renderer.GetInstanceID() + "|" + v.slot + "|" + v.property + "|" + v.component)) b.materialValues.Add(v);
            if (s.kind == ToggleKind.Switch && s.fadeSeconds > 0f && s.targets.values.Count == 0)
                b.warnings.Add(Loc.T("Fading needs a material value such as dissolve; without one the switch still changes at once."));
            return b;
        }

        static void BuildPickOne(ToggleBuild b, ToggleSpec s, Transform root)
        {
            var perOption = new List<Dictionary<string, Curve>>();
            foreach (var o in s.options)
            {
                var d = new Dictionary<string, Curve>();
                Collect(o.targets, root, d, b);
                perOption.Add(d);
            }
            if (b.errors.Count > 0) return;
            var all = new Dictionary<string, Curve>();
            foreach (var d in perOption) foreach (var kv in d) if (!all.ContainsKey(kv.Key)) all[kv.Key] = kv.Value;

            string setName = s.name.Trim();
            b.subMenuName = setName;
            for (int i = 0; i < s.options.Count; i++)
            {
                // Each clip keys every property of every option: this option's own value, otherwise the shared "off" value.
                var keyed = new List<Curve>();
                foreach (var kv in all)
                {
                    var c = kv.Value;
                    bool mine = perOption[i].TryGetValue(kv.Key, out var own);
                    keyed.Add(new Curve
                    {
                        path = c.path, prop = c.prop, type = c.type, isRef = c.isRef,
                        on = mine ? own.on : c.off, onRef = mine ? own.onRef : c.offRef
                    });
                }
                b.clips.Add(new ClipDef { name = Sanitize(setName) + "_" + Sanitize(s.options[i].name), clip = MakeClip(keyed, true) });
                b.controls.Add(new ControlDef { name = s.options[i].name.Trim(), type = Vrc.Toggle, parameter = b.paramName, value = i });
            }
        }

        static void Collect(ToggleTargets t, Transform root, Dictionary<string, Curve> into, ToggleBuild b)
        {
            void Add(Transform at, Type type, string prop, float off, float on, UnityEngine.Object offRef = null, UnityEngine.Object onRef = null, bool isRef = false)
            {
                if (at == null) return;
                if (at == root) { b.errors.Add(Loc.T("The avatar itself cannot be switched. Choose a part inside it.")); return; }
                if (!at.IsChildOf(root)) { b.errors.Add(Loc.F("'{0}' is not inside the avatar.", at.name)); return; }
                string path = AnimationUtility.CalculateTransformPath(at, root);
                string key = path + "|" + type.FullName + "|" + prop;
                if (into.ContainsKey(key)) return;
                into[key] = new Curve { path = path, type = type, prop = prop, off = off, on = on, offRef = offRef, onRef = onRef, isRef = isRef };
            }

            foreach (var o in t.objects)
                if (o.go != null) Add(o.go.transform, typeof(GameObject), "m_IsActive", o.shownWhenOn ? 0f : 1f, o.shownWhenOn ? 1f : 0f);
            foreach (var sh in t.shapes)
                if (sh.renderer != null && !string.IsNullOrEmpty(sh.shape)) Add(sh.renderer.transform, sh.renderer.GetType(), "blendShape." + sh.shape, sh.off, sh.on);
            foreach (var sc in t.scales)
            {
                if (sc.target == null) continue;
                Add(sc.target, typeof(Transform), "m_LocalScale.x", sc.off.x, sc.on.x);
                Add(sc.target, typeof(Transform), "m_LocalScale.y", sc.off.y, sc.on.y);
                Add(sc.target, typeof(Transform), "m_LocalScale.z", sc.off.z, sc.on.z);
            }
            foreach (var v in t.values)
            {
                if (v.renderer == null || string.IsNullOrEmpty(v.property)) continue;
                string prop = "material." + v.property;
                var rt = v.renderer.GetType();
                if (v.isColor)
                {
                    Add(v.renderer.transform, rt, prop + ".r", v.offColor.r, v.onColor.r);
                    Add(v.renderer.transform, rt, prop + ".g", v.offColor.g, v.onColor.g);
                    Add(v.renderer.transform, rt, prop + ".b", v.offColor.b, v.onColor.b);
                    Add(v.renderer.transform, rt, prop + ".a", v.offColor.a, v.onColor.a);
                }
                else Add(v.renderer.transform, rt, v.component.Length > 0 ? prop + "." + v.component : prop, v.offValue, v.onValue);
            }
            foreach (var sw in t.swaps)
                if (sw.renderer != null && sw.on != null && sw.off != null)
                    Add(sw.renderer.transform, sw.renderer.GetType(), "m_Materials.Array.data[" + sw.slot + "]", 0, 0, sw.off, sw.on, true);
        }

        static AnimationClip MakeClip(IEnumerable<Curve> curves, bool on)
        {
            var clip = new AnimationClip();
            foreach (var c in curves)
            {
                var binding = new EditorCurveBinding { path = c.path, type = c.type, propertyName = c.prop };
                if (c.isRef)
                    AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] { new ObjectReferenceKeyframe { time = 0f, value = on ? c.onRef : c.offRef } });
                else
                    AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Constant(0f, 1f / 60f, on ? c.on : c.off));
            }
            return clip;
        }

        // Motion-time slider: the parameter (0 to 1) picks the point on a one-second clip.
        static AnimationClip MakeSliderClip(IEnumerable<Curve> curves)
        {
            var clip = new AnimationClip();
            foreach (var c in curves)
                AnimationUtility.SetEditorCurve(clip, new EditorCurveBinding { path = c.path, type = c.type, propertyName = c.prop }, AnimationCurve.Linear(0f, c.off, 1f, c.on));
            return clip;
        }

        internal static string Sanitize(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in name ?? "")
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : ' ');
            string clean = string.Join("_", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length == 0 ? "Item" : clean;
        }

        static string UniqueParam(string name, ICollection<string> used)
        {
            string baseName = Sanitize(name);
            string candidate = baseName;
            for (int n = 2; used != null && used.Contains(candidate); n++) candidate = baseName + "_" + n;
            return candidate;
        }
    }
}

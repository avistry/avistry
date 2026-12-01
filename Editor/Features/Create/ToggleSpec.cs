using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    internal enum ToggleKind { Switch, Slider, PickOne }

    internal sealed class ObjectTarget
    {
        internal GameObject go;
        internal bool shownWhenOn = true;
    }

    internal sealed class ShapeTarget
    {
        internal SkinnedMeshRenderer renderer;
        internal string shape;
        internal float off, on = 100f;
    }

    internal sealed class ScaleTarget
    {
        internal Transform target;
        internal Vector3 off = Vector3.one, on = Vector3.one;
    }

    // One animated material value. `renderer` and `slot` find the material that must be an editable copy;
    // the binding itself covers the whole renderer (Unity's rule for material curves).
    internal sealed class MaterialValueTarget
    {
        internal Renderer renderer;
        internal int slot;
        internal string property;
        internal string component = "";      // "" for a plain float or colour, "x".."w" for one part of a vector
        internal bool isColor;
        internal float offValue, onValue;
        internal Color offColor = Color.white, onColor = Color.white;
        internal string[] switchOn = new string[0]; // shader toggles set to 1 on the copy so the value shows (for example _MainColorAdjustToggle)
        internal string label = "";
    }

    internal sealed class SwapTarget
    {
        internal Renderer renderer;
        internal int slot;
        internal Material off, on;
    }

    internal sealed class ToggleTargets
    {
        internal List<ObjectTarget> objects = new List<ObjectTarget>();
        internal List<ShapeTarget> shapes = new List<ShapeTarget>();
        internal List<ScaleTarget> scales = new List<ScaleTarget>();
        internal List<MaterialValueTarget> values = new List<MaterialValueTarget>();
        internal List<SwapTarget> swaps = new List<SwapTarget>();

        internal int Count => objects.Count + shapes.Count + scales.Count + values.Count + swaps.Count;
        internal bool HasContinuous => shapes.Count + scales.Count + values.Count > 0;
    }

    internal sealed class ToggleOption
    {
        internal string name = "";
        internal ToggleTargets targets = new ToggleTargets();
    }

    // Everything the user chose, before anything is written. ToggleBuilder turns it into clips, a parameter and menu controls.
    internal sealed class ToggleSpec
    {
        internal string name = "New switch";
        internal ToggleKind kind;
        internal bool saved = true, synced = true, defaultOn;
        internal float defaultSlider;
        internal int defaultOption;
        internal float fadeSeconds;                  // switch only: blend time between Off and On
        internal Object menuPage;                    // original menu page the control goes in; null = the top page
        internal ToggleTargets targets = new ToggleTargets();
        internal List<ToggleOption> options = new List<ToggleOption>();
        internal string presetId = "";
        internal Texture2D icon;                     // optional menu picture; not serialised, only used while writing

        internal int TargetCount()
        {
            if (kind != ToggleKind.PickOne) return targets.Count;
            int n = 0;
            foreach (var o in options) n += o.targets.Count;
            return n;
        }

        internal IEnumerable<ToggleTargets> AllTargets()
        {
            if (kind != ToggleKind.PickOne) { yield return targets; yield break; }
            foreach (var o in options) yield return o.targets;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    internal enum FeatureKind { Switch, Slider, PickOne, PickOneOption, Preset, Group, Internal }
    internal enum OwnerKind { Avatar, System, Component, Generated }
    internal enum FindingSeverity { Problem, Warning, Note }
    internal enum BindingKind { GameObjectActive, Blendshape, MaterialProperty, MaterialSwap, ComponentEnabled, Transform, Other }
    internal enum EdgeKind { Sets, Copies, Preset }
    internal enum HitState { Works, InactiveAfterLock, BreaksOnLock }

    // What a material-property curve does to one slot of its renderer.
    internal sealed class MaterialHit
    {
        internal int slot;
        internal Material material;
        internal bool locked, marked, renamed;
        internal HitState state;
    }

    internal sealed class Binding
    {
        internal ClipNode clip;
        internal string path = "", property = "";
        internal Type type;
        internal bool objectReference;
        internal BindingKind kind;
        internal AnimationIndex.NoteKind noteKind = AnimationIndex.NoteKind.Other; // for material properties and swaps
        internal string baseProperty = "";  // "_Color" for material._Color.r; without a renamed-animated suffix
        internal string suffix = "";        // renamed-animated suffix, "" for a plain curve
        internal Transform transform;       // null when the path does not exist on this avatar
        internal GameObject gameObject;
        internal Renderer renderer;
        internal UnityEngine.Object target; // renderer, else component owner, else game object
        internal MaterialHit[] materials = Array.Empty<MaterialHit>();
        internal Material[] swapTargets = Array.Empty<Material>();
        internal int swapSlot = -1;
        internal bool Resolved => transform != null;
    }

    internal sealed class ClipNode
    {
        internal AnimationClip clip;
        internal string name = "", assetPath = "";
        internal bool isSubAsset; // lives inside a controller or other container: copying the container copies it
        internal List<Binding> bindings = new List<Binding>();
    }

    internal sealed class TreeChildRef
    {
        internal LayerNode layer;
        internal BlendTree tree;
        internal int index;
        internal string kind = "";  // Direct, 1D, 2D
        internal string param = ""; // direct parameter, or the tree's blend parameter
        internal float threshold;
        internal Motion motion;
        internal List<ClipNode> clips = new List<ClipNode>();
    }

    internal struct Cond
    {
        internal string param;
        internal AnimatorConditionMode mode;
        internal float threshold;
    }

    internal sealed class StateInfo
    {
        internal string name = "";
        internal bool writeDefaults;
        internal List<ClipNode> clips = new List<ClipNode>();
        internal List<Cond> enter = new List<Cond>();
        internal List<Vrc.DriverEntry> drivers = new List<Vrc.DriverEntry>();
    }

    internal sealed class LayerNode
    {
        internal ControllerNode controller;
        internal int index;
        internal string name = "";
        internal float weight = 1f;
        internal bool hasMask, synced, hasDirect;
        internal List<StateInfo> states = new List<StateInfo>();
        internal List<Cond> conds = new List<Cond>();
        internal HashSet<string> consumes = new HashSet<string>(), reads = new HashSet<string>(), timeParams = new HashSet<string>(), treeParams = new HashSet<string>();
        internal HashSet<Vrc.BehaviourKind> behaviours = new HashSet<Vrc.BehaviourKind>();
        internal List<Vrc.DriverEntry> drivers = new List<Vrc.DriverEntry>();
        internal List<ClipNode> clips = new List<ClipNode>();               // clips outside Direct-tree children
        internal List<TreeChildRef> treeChildren = new List<TreeChildRef>();
        internal List<TreeChildRef> directChildren = new List<TreeChildRef>();
        internal int wdOn, wdOff;
        internal Feature feature;
        internal string Label => controller.label + " / " + name;
    }

    internal sealed class ControllerNode
    {
        internal Vrc.Playable playable;
        internal string label = "";
        internal AnimatorController controller;
        internal AnimatorOverrideController overrideController;
        internal List<LayerNode> layers = new List<LayerNode>();
        internal Dictionary<string, AnimatorControllerParameterType> paramTypes = new Dictionary<string, AnimatorControllerParameterType>();
        internal int wdOn, wdOff;
        internal bool WdMixed => wdOn > 0 && wdOff > 0;
    }

    internal sealed class ParamNode
    {
        internal string name = "";
        internal Vrc.ParamEntry entry;           // null when the name is not in the expression parameter list
        internal bool InList => entry != null;
        internal List<Vrc.MenuControl> menu = new List<Vrc.MenuControl>();
        internal List<LayerNode> consumers = new List<LayerNode>();
        internal List<LayerNode> writers = new List<LayerNode>();
        internal bool usedByComponent, builtin;
    }

    internal sealed class Edge
    {
        internal Feature to;
        internal string param = "";
        internal EdgeKind kind;
    }

    // Counts of distinct things a feature changes; rows say "shows 2 parts, changes colour on 1 material".
    internal sealed class Changes
    {
        internal int gameObjects, blendshapes, colour, visibility, texture, otherProps, swaps, components, transforms, other;
        internal int Total => gameObjects + blendshapes + colour + visibility + texture + otherProps + swaps + components + transforms + other;
    }

    internal sealed class Finding
    {
        internal FindingSeverity severity;
        internal string code = "";
        internal string text = "";
        internal Feature feature;
        internal Material material;
        internal UnityEngine.Object ping;
        // The parameter a parameter finding is about, so readers need not parse it out of the translated text.
        internal string param = "";
        // Which finding with this code it is, in scan order. Set once by the scanner; with the code it is the address.
        internal int nth;
        internal string Address => FindingAddress.Make(code, nth);
        // The plain meaning shown under the finding; null when the code has none.
        internal string meaning;
        // Every repair: the one-click Fix first, then window-only ones such as Mark as animated. Each runs on the current
        // graph (FeaturesView.RunAction in the window) and edits Avistry copies only.
        internal readonly List<Repair> repairs = new List<Repair>();
        internal Repair Primary => repairs.FirstOrDefault(r => r.primary);
        internal Func<FeatureGraph, FeatureActions.Result> fix => Primary?.run;
        internal string fixLabel => Primary?.label ?? "";

        internal void AddRepair(string label, Func<FeatureGraph, FeatureActions.Result> run, bool primary = true, bool inMenu = false, string tip = null, string changes = null)
        {
            repairs.Add(new Repair { label = label, run = run, primary = primary, inMenu = inMenu, tip = tip, changes = changes });
        }
    }

    internal sealed class Repair
    {
        internal string label = "";
        internal Func<FeatureGraph, FeatureActions.Result> run;
        // The one the row's Fix button and the AI helper's fix_finding run.
        internal bool primary;
        // Also listed in the row's menu.
        internal bool inMenu;
        // Button tip and the AI helper's note on what it changes; the common wording applies when null.
        internal string tip, changes;
    }

    internal sealed class Feature
    {
        internal string id = "";
        internal string label = "";
        internal FeatureKind kind;
        internal OwnerKind owner;
        internal string ownerName = "";      // "GoGo Loco", "VRCFury", "Modular Avatar", "A3C", ...
        internal string primaryParam = "";
        internal Feature parent;             // set on PickOneOption
        internal float optionValue;
        internal List<Feature> options = new List<Feature>(); // PickOneOption children; not in FeatureGraph.features
        internal List<Vrc.MenuControl> controls = new List<Vrc.MenuControl>();
        internal List<ParamNode> parameters = new List<ParamNode>();
        internal List<LayerNode> layers = new List<LayerNode>();
        internal List<TreeChildRef> treeChildren = new List<TreeChildRef>();
        internal List<ClipNode> clips = new List<ClipNode>();
        internal List<Binding> bindings = new List<Binding>();
        internal List<Edge> links = new List<Edge>();      // this feature writes or presets another one
        internal List<Edge> linkedFrom = new List<Edge>(); // others write or preset this one (dependents)
        internal List<Component> components = new List<Component>(); // MA or VRCFury components that build it
        internal Changes changes = new Changes();
        internal int syncedBits;
        internal int uploadBits;             // part of syncedBits that MA or VRCFury add at upload, estimated
        internal bool touchesColour, touchesVisibility, swapsMaterials;
        internal bool hidden;                // removed from the menu by Avistry; restorable from the record
        internal AvistryFeatureRecord.HiddenFeature hiddenEntry;
        internal bool builtAtUpload;         // MA or VRCFury: not in the project's controllers
        internal bool readOnly;              // shown, never edited by Avistry
        internal string pathOverride = "";   // menu path for features that have no menu control in the project
        internal HashSet<string> paramNames = new HashSet<string>();

        internal bool IsSystem => owner == OwnerKind.System;
        internal string MenuPath => controls.Count > 0 ? controls[0].path : pathOverride;
    }

    internal sealed class FeatureGraph
    {
        internal Component descriptor;
        internal Transform root;
        internal int version;
        internal readonly Dictionary<string, string> aliases = new Dictionary<string, string>(); // raw parameter -> the feature parameter it stands for
        internal long scanMs;
        internal bool failed;
        internal List<ParamNode> parameters = new List<ParamNode>(); // the expression parameter list, in order
        internal Dictionary<string, ParamNode> paramByName = new Dictionary<string, ParamNode>();
        internal List<Vrc.MenuPage> menus = new List<Vrc.MenuPage>();
        internal List<ControllerNode> controllers = new List<ControllerNode>();
        internal List<ClipNode> clips = new List<ClipNode>();
        internal List<Feature> features = new List<Feature>();
        internal List<Finding> findings = new List<Finding>();
        internal Finding FindFinding(string code, int nth) => findings.FirstOrDefault(f => f.code == code && f.nth == nth);
        internal Finding FindFinding(string address) => FindingAddress.TryParse(address, out var code, out int nth) ? FindFinding(code, nth) : null;
        internal List<string> coverage = new List<string>(); // what could not be read
        internal int syncedBits;
        // Estimated slots at upload: the value list plus what MA and VRCFury add. uploadAdds is per tool; uploadUnsure
        // says what was not counted, and when it is not empty the number is "about".
        internal int uploadBits;
        internal readonly List<KeyValuePair<string, int>> uploadAdds = new List<KeyValuePair<string, int>>();
        internal readonly List<string> uploadUnsure = new List<string>();
        internal bool hasComponents;                          // MA or VRCFury present: some switches are built at upload
        internal AvistryFeatureRecord record;
        internal Dictionary<Renderer, List<MaterialUse>> renderUses = new Dictionary<Renderer, List<MaterialUse>>();
        internal Dictionary<long, List<AnimationIndex.Note>> noteCache = new Dictionary<long, List<AnimationIndex.Note>>();

        internal struct MaterialUse
        {
            internal Feature feature;
            internal Binding binding;
        }

        internal Feature FindById(string id)
        {
            foreach (var f in features) if (f.id == id) return f;
            return null;
        }

        internal Feature FindByParam(string name)
        {
            foreach (var f in features) if (f.paramNames.Contains(name)) return f;
            return null;
        }

        internal ParamNode Param(string name) => name != null && paramByName.TryGetValue(name, out var p) ? p : null;
    }
}

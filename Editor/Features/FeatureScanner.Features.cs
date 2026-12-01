using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Animations;
using UnityEngine;
using NoteKind = Avistry.Textures.AnimationIndex.NoteKind;

namespace Avistry.Textures
{
    // Groups layers, tree children and menu controls into features with the rules from the corpus study:
    // R1 toggle layer, R2 pick-one, R3 slider, R4 Direct-tree children, R5 group layer, R6 preset, R7 link edges,
    // R8 menu control with no animation, R9 one parameter used by several layers is one feature.
    internal sealed partial class FeatureBuilder
    {
        readonly Dictionary<string, Feature> _byKey = new Dictionary<string, Feature>();
        readonly HashSet<Feature> _plumbing = new HashSet<Feature>();
        readonly HashSet<string> _toggleParams = new HashSet<string>();
        readonly HashSet<string> _ids = new HashSet<string>();

        static int Rank(FeatureKind k)
        {
            switch (k)
            {
                case FeatureKind.Preset: return 5;
                case FeatureKind.PickOne: return 4;
                case FeatureKind.Slider: return 3;
                case FeatureKind.Group: return 2;
                case FeatureKind.Switch: return 1;
                default: return 0;
            }
        }

        static string LayerKey(LayerNode ln) => ln.controller.playable.type + ":" + ln.index + ":" + ln.name;

        AnimatorControllerParameterType? TypeOf(LayerNode ln, string param)
            => ln.controller.paramTypes.TryGetValue(param, out var t) ? t : (AnimatorControllerParameterType?)null;

        bool IsBoolish(LayerNode ln, string p)
        {
            var t = TypeOf(ln, p);
            return t == AnimatorControllerParameterType.Bool || t == AnimatorControllerParameterType.Trigger;
        }

        Feature Place(string key, FeatureKind kind, string primary, LayerNode ln, TreeChildRef tc, IEnumerable<string> extra = null)
        {
            if (!_byKey.TryGetValue(key, out var f))
            {
                f = new Feature { kind = kind, primaryParam = primary ?? "" };
                _byKey[key] = f;
                _g.features.Add(f);
            }
            else if (Rank(kind) > Rank(f.kind)) f.kind = kind;
            if (ln != null && !f.layers.Contains(ln)) { f.layers.Add(ln); if (ln.feature == null) ln.feature = f; }
            if (tc != null && !f.treeChildren.Contains(tc)) f.treeChildren.Add(tc);
            if (!string.IsNullOrEmpty(primary)) f.paramNames.Add(primary);
            if (extra != null) foreach (var p in extra) if (!string.IsNullOrEmpty(p)) f.paramNames.Add(p);
            return f;
        }

        void BuildFeatures()
        {
            foreach (var kv in _menuByParam)
                foreach (var c in kv.Value)
                    if (c.type == Vrc.Toggle || c.type == Vrc.Button || c.IsAxis) _toggleParams.Add(Canon(kv.Key));
            foreach (var c in _g.controllers) foreach (var ln in c.layers) PlaceLayer(ln);
            foreach (var f in _compFeatures) _g.features.Add(f);
            AddMenuOnly();
            foreach (var f in _g.features.ToArray()) Finish(f);
            LinkFeatures();
        }

        void PlaceLayer(LayerNode ln)
        {
            if (ln.states.Count == 0) return;
            if (ln.clips.Count == 0 && !ln.hasDirect && ln.drivers.Count == 0 && ln.behaviours.Count == 0 && ln.conds.Count == 0) return;
            string key = LayerKey(ln);

            if (ln.hasDirect)
            {
                foreach (var tc in ln.directChildren)
                {
                    string p = Canon(tc.param);
                    if (string.IsNullOrEmpty(p) || FeatureRules.IsPlumbing(p))
                    {
                        if (tc.clips.Count == 0) continue; // a container whose children are listed on their own
                        _plumbing.Add(Place("layer:" + key + "#" + tc.tree.GetInstanceID() + ":" + tc.index, FeatureKind.Internal, null, ln, tc));
                    }
                    else Place("p:" + p, FeatureKind.Switch, p, ln, tc);
                }
                if (ln.conds.All(c => FeatureRules.IsPlumbing(Canon(c.param)))) return;
            }

            var cond = new List<string>();
            foreach (var c in ln.conds)
            {
                string p = Canon(c.param);
                if (!FeatureRules.IsPlumbing(p) && !cond.Contains(p)) cond.Add(p);
            }
            // Float parameters that drive a time or a tree only move clips; they ride along with the layer's feature.
            var floats = new List<string>();
            foreach (var raw in ln.timeParams.Concat(ln.treeParams))
            {
                string p = Canon(raw);
                if (!FeatureRules.IsPlumbing(p) && TypeOf(ln, p) == AnimatorControllerParameterType.Float && !floats.Contains(p)) floats.Add(p);
            }

            if (IsPreset(ln, cond))
            {
                string own = cond.Count > 0 ? cond[0] : null;
                Place(own != null ? "p:" + own : "layer:" + key, FeatureKind.Preset, own, ln, null);
                return;
            }

            bool anyBool = cond.Any(p => IsBoolish(ln, p));
            if (floats.Count > 0 && !anyBool)
            {
                Place("p:" + floats[0], FeatureKind.Slider, floats[0], ln, null, floats);
                return;
            }

            foreach (var p in cond)
            {
                if (TypeOf(ln, p) != AnimatorControllerParameterType.Int) continue;
                int values = ln.conds.Where(c => Canon(c.param) == p && c.mode == AnimatorConditionMode.Equals).Select(c => c.threshold).Distinct().Count();
                if (values >= 3 || MenuValues(p) >= 2)
                {
                    Place("p:" + p, FeatureKind.PickOne, p, ln, null, floats);
                    return;
                }
            }

            var bools = cond.Where(p => IsBoolish(ln, p)).ToList();
            if (bools.Count >= 3 && ln.states.Count >= 4)
            {
                // Left and right copies of one menu switch (MainL, MainR) are one feature, not two groups.
                var fromMenu = bools.Where(p => _toggleParams.Contains(p)).ToList();
                string own = fromMenu.Count == 1 ? fromMenu[0] : null;
                Place(own != null ? "p:" + own : "layer:" + key, FeatureKind.Group, own, ln, null, bools.Concat(floats));
                return;
            }

            if (cond.Count == 1)
            {
                var t = TypeOf(ln, cond[0]);
                var kind = t == AnimatorControllerParameterType.Float ? FeatureKind.Internal : FeatureKind.Switch;
                Place("p:" + cond[0], kind, cond[0], ln, null, floats);
                return;
            }
            Place("layer:" + key, FeatureKind.Internal, null, ln, null);
        }

        int MenuValues(string p)
        {
            if (!_menuByParam.TryGetValue(p, out var list)) return 0;
            return list.Where(c => c.type == Vrc.Toggle || c.type == Vrc.Button).Select(c => c.value).Distinct().Count();
        }

        // A preset layer has two or more states that each set three or more toggle parameters of other features.
        bool IsPreset(LayerNode ln, List<string> own)
        {
            int qualifying = 0;
            foreach (var s in ln.states)
            {
                var targets = new HashSet<string>();
                foreach (var d in s.drivers)
                {
                    string p = Canon(d.name);
                    if (d.Writes && !own.Contains(p) && _toggleParams.Contains(p)) targets.Add(p);
                }
                if (targets.Count >= 3) qualifying++;
            }
            return qualifying >= 2;
        }

        // R8: a menu control whose parameter no layer uses still gets a feature, so it can be listed and hidden.
        void AddMenuOnly()
        {
            var owned = new HashSet<string>();
            foreach (var f in _g.features) foreach (var p in f.paramNames) owned.Add(p);
            foreach (var page in _g.menus)
            {
                if (page.repeat) continue;
                foreach (var c in page.controls)
                {
                    if (c.type == Vrc.SubMenu) continue;
                    string p = Canon(c.PrimaryParam);
                    if (string.IsNullOrEmpty(p) || owned.Contains(p)) continue;
                    var kind = c.IsAxis ? FeatureKind.Slider : FeatureKind.Switch;
                    Place("p:" + p, kind, p, null, null);
                    owned.Add(p);
                }
            }
        }

        void Finish(Feature f)
        {
            if (f.builtAtUpload)
            {
                foreach (var name in f.paramNames) f.parameters.Add(Param(name));
                return;
            }
            foreach (var name in f.paramNames)
            {
                var node = Param(name);
                if (!f.parameters.Contains(node)) f.parameters.Add(node);
                if (_menuByParam.TryGetValue(name, out var list))
                    foreach (var c in list) if (!f.controls.Contains(c)) f.controls.Add(c);
            }
            f.controls.Sort((a, b) => ControlOrder(a).CompareTo(ControlOrder(b)));
            RefineKind(f);

            foreach (var ln in f.layers)
            {
                if (ln.hasDirect && f.treeChildren.Any(t => t.layer == ln))
                {
                    foreach (var t in f.treeChildren) if (t.layer == ln) foreach (var c in t.clips) if (!f.clips.Contains(c)) f.clips.Add(c);
                }
                else foreach (var c in ln.clips) if (!f.clips.Contains(c)) f.clips.Add(c);
            }
            Summarize(f);
            f.label = LabelFor(f);
            Classify(f);
            f.id = MakeId(f);
            if (f.kind == FeatureKind.PickOne) MakeOptions(f);
        }

        // Menu page order, then position, so the first control is the one the player sees first.
        static long ControlOrder(Vrc.MenuControl c)
        {
            int depth = 0;
            for (var p = c.page; p != null && p.parent != null; p = p.parent) depth++;
            return depth * 1000000L + c.index;
        }

        void RefineKind(Feature f)
        {
            if (f.kind == FeatureKind.Preset || f.kind == FeatureKind.Group || f.builtAtUpload) return;
            if (f.controls.Count == 0)
            {
                // No menu item: only a listed, synced parameter (set from outside the menu) keeps it a switch.
                if (!f.parameters.Any(p => p.entry != null && p.entry.synced)) f.kind = FeatureKind.Internal;
                return;
            }
            var toggles = f.controls.Where(c => c.type == Vrc.Toggle || c.type == Vrc.Button).ToList();
            bool intParam = f.parameters.Count > 0 && f.parameters[0].entry != null && f.parameters[0].entry.valueType == Vrc.ParamInt;
            if (f.controls.Any(c => c.IsAxis)) f.kind = FeatureKind.Slider;
            else if (toggles.Count >= 2 && toggles.Select(c => c.value).Distinct().Count() >= 2 && (intParam || f.kind == FeatureKind.PickOne)) f.kind = FeatureKind.PickOne;
            else if (toggles.Count > 0) f.kind = FeatureKind.Switch;
        }

        void Summarize(Feature f)
        {
            var seen = new HashSet<Binding>();
            foreach (var c in f.clips)
                foreach (var b in c.bindings)
                    if (seen.Add(b)) f.bindings.Add(b);
            var keys = new HashSet<string>();
            var ch = f.changes;
            foreach (var b in f.bindings)
            {
                string key = b.kind + "|" + b.path + "|" + (b.kind == BindingKind.MaterialProperty ? b.baseProperty + b.suffix : b.property);
                if (!keys.Add(key)) continue;
                switch (b.kind)
                {
                    case BindingKind.GameObjectActive: ch.gameObjects++; break;
                    case BindingKind.Blendshape: ch.blendshapes++; break;
                    case BindingKind.MaterialSwap: ch.swaps++; break;
                    case BindingKind.ComponentEnabled: ch.components++; break;
                    case BindingKind.Transform: ch.transforms++; break;
                    case BindingKind.MaterialProperty:
                        if (b.noteKind == NoteKind.Colour) ch.colour++;
                        else if (b.noteKind == NoteKind.Visibility) ch.visibility++;
                        else if (b.noteKind == NoteKind.Texture) ch.texture++;
                        else ch.otherProps++;
                        break;
                    default: ch.other++; break;
                }
            }
            f.touchesColour = ch.colour > 0;
            f.touchesVisibility = ch.visibility > 0 || ch.gameObjects > 0;
            f.swapsMaterials = ch.swaps > 0;
            int bits = 0;
            foreach (var p in f.parameters) if (p.entry != null) bits += p.entry.Bits;
            f.syncedBits = bits;
        }

        string LabelFor(Feature f)
        {
            string label = "";
            if (f.kind == FeatureKind.PickOne && f.controls.Count > 0)
            {
                var page = f.controls[0].page;
                if (page != null && page.parent != null && f.controls.All(c => c.page == page)) label = page.Name;
            }
            if (label.Trim().Length == 0 && f.controls.Count > 0) label = Vrc.Plain(f.controls[0].name);
            if (label.Trim().Length == 0 && f.layers.Count > 0) label = FeatureRules.StripToolPrefix(f.layers[0].name);
            if (label.Trim().Length == 0) label = f.primaryParam;
            label = label.Trim();
            if (label.Length > 0) return label;
            string kind = f.kind == FeatureKind.Slider ? Loc.T("slider") : Loc.T("switch");
            foreach (var b in f.bindings)
                if (b.gameObject != null && b.kind == BindingKind.GameObjectActive) return Loc.F("Unnamed {0} ({1})", kind, b.gameObject.name);
            return Loc.F("Unnamed {0}", kind);
        }

        string MakeId(Feature f)
        {
            string seed = f.primaryParam + "|" + f.MenuPath + "|" + (f.layers.Count > 0 ? f.layers[0].name : f.label) + "|" + (f.components.Count > 0 ? f.components[0].GetInstanceID().ToString() : "");
            uint h = 2166136261;
            foreach (char c in seed) { h ^= c; h *= 16777619; }
            string id = "f" + h.ToString("x8");
            string unique = id;
            for (int n = 2; !_ids.Add(unique); n++) unique = id + "-" + n;
            return unique;
        }

        // One option row per menu choice of a pick-one set, with the clips of the states that choice enters.
        void MakeOptions(Feature f)
        {
            foreach (var c in f.controls)
            {
                if ((c.type != Vrc.Toggle && c.type != Vrc.Button) || Canon(c.PrimaryParam) != f.primaryParam) continue;
                var opt = new Feature
                {
                    kind = FeatureKind.PickOneOption, parent = f, optionValue = c.value, primaryParam = f.primaryParam,
                    label = string.IsNullOrWhiteSpace(c.name) ? f.label : Vrc.Plain(c.name), owner = f.owner, ownerName = f.ownerName
                };
                opt.controls.Add(c);
                opt.parameters.AddRange(f.parameters);
                opt.paramNames.UnionWith(f.paramNames);
                foreach (var ln in f.layers)
                    foreach (var s in ln.states)
                        if (s.enter.Any(e => Canon(e.param) == f.primaryParam && e.mode == AnimatorConditionMode.Equals && Mathf.Approximately(e.threshold, c.value)))
                            foreach (var clip in s.clips) if (!opt.clips.Contains(clip)) opt.clips.Add(clip);
                Summarize(opt);
                opt.syncedBits = 0; // the parameter is paid once, on the set
                opt.id = f.id + "#" + c.value.ToString("0.###");
                f.options.Add(opt);
            }
        }

        // R6 and R7: driver entries that write another feature's parameter become edges, both ways.
        void LinkFeatures()
        {
            var owner = new Dictionary<string, Feature>();
            foreach (var f in _g.features)
            {
                if (f.kind == FeatureKind.Internal) continue;
                foreach (var p in f.paramNames) if (!owner.ContainsKey(p)) owner[p] = f;
            }
            foreach (var f in _g.features)
            {
                foreach (var ln in f.layers)
                {
                    foreach (var d in ln.drivers)
                    {
                        if (!d.Writes || !owner.TryGetValue(Canon(d.name), out var to) || to == f) continue;
                        var kind = f.kind == FeatureKind.Preset ? EdgeKind.Preset : d.type == Vrc.DriverCopy ? EdgeKind.Copies : EdgeKind.Sets;
                        if (f.links.Any(e => e.to == to && e.param == d.name && e.kind == kind)) continue;
                        var edge = new Edge { to = to, param = d.name, kind = kind };
                        f.links.Add(edge);
                        to.linkedFrom.Add(new Edge { to = f, param = d.name, kind = kind });
                    }
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Avistry.Textures
{
    // Checks that look inside the animations: parts and shape keys that are gone, layers
    // that never run. Reading only; a finding that has a safe repair carries it in Finding.fix (FeatureActions.Fixes.cs).
    internal sealed partial class FeatureBuilder
    {
        // (playable layer, layer index) pairs some Layer Control behaviour switches on or off.
        readonly HashSet<long> _controlled = new HashSet<long>();
        Dictionary<string, List<Transform>> _leaves;

        static long LayerKeyOf(int playableType, int layer) => ((long)playableType << 32) | (uint)layer;

        void NoteLayerControl(StateMachineBehaviour b)
        {
            if (!Vrc.ReadLayerControl(b, out _, out int layer)) return;
            _controlled.Add(LayerKeyOf(PlayableTypeOf(b), layer));
        }

        // The SDK's own enum decides which controller a Layer Control points at, so it is matched by name; -1 when unknown.
        internal static int PlayableTypeOf(StateMachineBehaviour b)
        {
            var fi = b.GetType().GetField("playable");
            if (fi == null || !fi.FieldType.IsEnum) return -1;
            string n = Enum.GetName(fi.FieldType, fi.GetValue(b));
            for (int t = 0; t <= 8; t++)
                if (string.Equals(n, Vrc.LayerName(t), StringComparison.OrdinalIgnoreCase)) return t;
            return -1;
        }

        bool IsLayerControlled(LayerNode ln) =>
            _controlled.Contains(LayerKeyOf(ln.controller.playable.type, ln.index)) || _controlled.Contains(LayerKeyOf(-1, ln.index));

        Finding Add(FindingSeverity severity, string code, string text, Feature feature = null, UnityEngine.Object ping = null)
        {
            return AddFinding(severity, code, text, feature, ping);
        }

        // Switches built by another tool at upload or hidden by Avistry are not judged here.
        static bool Judged(Feature f) => !f.hidden && !f.builtAtUpload && f.owner != OwnerKind.System && f.owner != OwnerKind.Component;

        void CheckAnimations()
        {
            CheckMissingParts();
            CheckMissingShapes();
            CheckDeletedShapes();
            CheckMissingInController();
            CheckWeightZero();
            CheckEmptyStates();
            CheckDuplicateItems();
        }

        void CheckMissingParts()
        {
            bool twin = FeatureScanner.FindTwins(_descriptor).Count > 0;
            foreach (var f in _g.features)
            {
                if (!Judged(f)) continue;
                var paths = new List<string>();
                var clips = new List<ClipNode>();
                foreach (var b in f.bindings)
                {
                    if (b.Resolved || b.type == null) continue;
                    if (!paths.Contains(b.path)) paths.Add(b.path);
                    if (!clips.Contains(b.clip)) clips.Add(b.clip);
                }
                if (paths.Count == 0) continue;
                string text = paths.Count == 1
                    ? Loc.F("'{0}' animates '{1}', which is not on this avatar.", f.label, paths[0])
                    : Loc.F("'{0}' animates {1} parts that are not on this avatar, for example '{2}'.", f.label, paths.Count, paths[0]);
                // Modular Avatar and VRCFury can add objects at upload, and a twin avatar may have dropped parts on purpose, so there it is a warning.
                var finding = Add(_g.hasComponents || twin ? FindingSeverity.Warning : FindingSeverity.Problem, "anim.missingpart", text, f);
                var pairs = new List<KeyValuePair<string, string>>();
                foreach (var p in paths)
                {
                    string to = SuggestPath(p);
                    if (to != null) pairs.Add(new KeyValuePair<string, string>(p, to));
                }
                if (pairs.Count == 0) continue;
                var fixClips = clips.Select(c => c.clip).Where(c => c != null).ToList();
                string label = f.label;
                finding.AddRepair(pairs.Count == 1 ? Loc.F("Point it at '{0}'", LeafOf(pairs[0].Value)) : Loc.T("Point them at the closest parts"),
                    g => FeatureActions.FixMissingParts(g, label, pairs, fixClips));
            }
        }

        void CheckMissingShapes()
        {
            foreach (var f in _g.features)
            {
                if (!Judged(f)) continue;
                var gone = new List<string>();
                foreach (var b in f.bindings)
                {
                    if (b.kind != BindingKind.Blendshape || !(b.renderer is SkinnedMeshRenderer smr) || smr.sharedMesh == null) continue;
                    string shape = b.property.Substring("blendShape.".Length);
                    if (smr.sharedMesh.GetBlendShapeIndex(shape) >= 0) continue;
                    string name = smr.name + " / " + shape;
                    if (!gone.Contains(name)) gone.Add(name);
                }
                if (gone.Count == 0) continue;
                Add(FindingSeverity.Warning, "anim.missingshape", gone.Count == 1
                    ? Loc.F("'{0}' animates the shape key '{1}', which that part no longer has.", f.label, gone[0])
                    : Loc.F("'{0}' animates {1} shape keys that their parts no longer have, for example '{2}'.", f.label, gone.Count, gone[0]), f);
            }
        }

        // A Warning, not a Problem: a Shape Changer under a switched object only acts while that object is on, and MA's
        // reactive rules are not fully read here.
        void CheckDeletedShapes()
        {
            if (_deletedShapes.Count == 0) return;
            foreach (var f in _g.features)
            {
                if (!Judged(f)) continue;
                var seen = new HashSet<(GameObject, string)>();
                foreach (var b in f.bindings)
                {
                    if (b.kind != BindingKind.Blendshape || b.renderer == null || !b.property.StartsWith("blendShape.", StringComparison.Ordinal)) continue;
                    var key = (b.renderer.gameObject, b.property.Substring("blendShape.".Length));
                    if (!_deletedShapes.TryGetValue(key, out var changer) || !seen.Add(key)) continue;
                    Add(FindingSeverity.Warning, "anim.deletedshape",
                        Loc.F("'{0}' moves the shape key '{1}', which Modular Avatar deletes at upload, so it will do nothing in VRChat.", f.label, key.Item2),
                        f, changer != null ? changer.gameObject : null);
                }
            }
        }

        // Names a layer reads or writes that its controller does not declare. MA and VRCFury add values at upload.
        void CheckMissingInController()
        {
            if (_g.hasComponents) return;
            var declared = new HashSet<string>();
            foreach (var cn in _g.controllers) declared.UnionWith(cn.paramTypes.Keys);
            var seen = new HashSet<string>();
            foreach (var cn in _g.controllers)
                foreach (var ln in cn.layers)
                {
                    var strong = new HashSet<string>(ln.consumes);
                    strong.UnionWith(ln.treeParams);
                    var weak = new HashSet<string>(ln.reads);
                    foreach (var d in ln.drivers) { if (d.Writes) weak.Add(d.name); if (!string.IsNullOrEmpty(d.source)) weak.Add(d.source); }
                    foreach (var p in strong.Concat(weak.Where(w => !strong.Contains(w))))
                    {
                        if (string.IsNullOrEmpty(p) || cn.paramTypes.ContainsKey(p) || FeatureRules.IsBuiltin(p)) continue;
                        var entry = _g.Param(p)?.entry;
                        // A driver may write a value that another controller or the value list owns.
                        if (!strong.Contains(p) && (declared.Contains(p) || entry != null)) continue;
                        if (!seen.Add(cn.label + "|" + p)) continue;
                        var finding = Add(FindingSeverity.Problem, "param.notincontroller",
                            Loc.F("The {0} animations use '{1}', but the {0} controller has no value with that name.", cn.label, p), ln.feature);
                        finding.param = p;
                        if (entry == null) continue;
                        int type = cn.playable.type, valueType = entry.valueType;
                        string name = p;
                        finding.AddRepair(Loc.T("Add it to the controller"), g => FeatureActions.FixAddControllerParameter(g, type, name, valueType));
                    }
                }
        }

        // A layer that starts at weight 0 never runs unless a Layer Control turns it on. FX only: the other controllers
        // are driven by VRChat itself.
        void CheckWeightZero()
        {
            foreach (var cn in _g.controllers)
            {
                if (cn.playable.type != Vrc.LayerFx) continue;
                foreach (var ln in cn.layers)
                {
                    var f = ln.feature;
                    if (ln.index == 0 || ln.weight > 0.001f || ln.synced || f == null || !Judged(f) || f.owner != OwnerKind.Avatar || f.controls.Count == 0) continue;
                    if (IsLayerControlled(ln)) continue;
                    var finding = Add(FindingSeverity.Problem, "layer.weightzero",
                        Loc.F("The layer '{0}' starts at weight 0, so '{1}' never does anything.", ln.name, f.label), f);
                    int type = cn.playable.type, index = ln.index;
                    string name = ln.name;
                    finding.AddRepair(Loc.T("Set the weight to 1"), g => FeatureActions.FixLayerWeight(g, type, index, name));
                }
            }
        }

        void CheckEmptyStates()
        {
            foreach (var cn in _g.controllers)
                foreach (var ln in cn.layers)
                {
                    var f = ln.feature;
                    if (f == null || !Judged(f) || f.owner != OwnerKind.Avatar || f.controls.Count == 0) continue;
                    if (ln.states.Count == 0 || ln.clips.Count > 0 || ln.treeChildren.Count > 0 || ln.hasDirect || ln.drivers.Count > 0 || ln.behaviours.Count > 0) continue;
                    Add(FindingSeverity.Note, "state.empty", Loc.F("The layer '{0}' switches between states that animate nothing, so '{1}' does nothing.", ln.name, f.label), f);
                }
        }

        void CheckDuplicateItems()
        {
            foreach (var page in _g.menus)
            {
                if (page.repeat) continue;
                string where = page.path.Length == 0 ? Loc.T("the main menu") : "'" + page.path + "'";
                foreach (var grp in page.controls.GroupBy(c => Vrc.Plain(c.name)))
                {
                    if (string.IsNullOrWhiteSpace(grp.Key) || grp.Count() < 2) continue;
                    Add(FindingSeverity.Warning, "menu.duplicate", Loc.F("The menu page {0} has {1} items called '{2}'.", where, grp.Count(), grp.Key), null, page.asset);
                }
            }
        }

        // Two or more menu-item repairs that need a value type read it from the controller first, then from the item.
        int ListTypeFor(Vrc.MenuControl c, string param)
        {
            foreach (var cn in _g.controllers)
                if (cn.paramTypes.TryGetValue(param, out var t))
                    return t == AnimatorControllerParameterType.Float ? Vrc.ParamFloat : t == AnimatorControllerParameterType.Int ? Vrc.ParamInt : Vrc.ParamBool;
            if (c.IsAxis) return Vrc.ParamFloat;
            return c.type == Vrc.Toggle && !Mathf.Approximately(c.value, 1f) ? Vrc.ParamInt : Vrc.ParamBool;
        }

        // Pairs each repeated entry in the value list with its "list twice" finding; both go through the list in order.
        void AttachDuplicateFixes()
        {
            var asset = Vrc.GetParameters(_descriptor);
            if (asset == null) return;
            var repeats = new List<string>();
            var seen = new HashSet<string>();
            foreach (var e in Vrc.ReadParams(asset))
                if (e.name.Length > 0 && !seen.Add(e.name)) repeats.Add(e.name);
            int k = 0;
            foreach (var f in _g.findings)
            {
                if (f.code != "param.duplicate" || k >= repeats.Count) continue;
                string name = repeats[k++];
                f.AddRepair(Loc.T("Remove the repeat"), g => FeatureActions.FixDuplicateParameter(g, name));
            }
        }


        static string LeafOf(string path) { int cut = path.LastIndexOf('/'); return cut < 0 ? path : path.Substring(cut + 1); }

        string SuggestPath(string path)
        {
            if (path.Length == 0) return null;
            string leaf = LeafOf(path).ToLowerInvariant();
            if (_leaves == null)
            {
                _leaves = new Dictionary<string, List<Transform>>();
                foreach (var t in _root.GetComponentsInChildren<Transform>(true))
                {
                    if (t == _root) continue;
                    string key = t.name.ToLowerInvariant();
                    if (!_leaves.TryGetValue(key, out var list)) _leaves[key] = list = new List<Transform>();
                    list.Add(t);
                }
            }
            if (_leaves.TryGetValue(leaf, out var same)) return same.Count == 1 ? AnimationUtility.CalculateTransformPath(same[0], _root) : null;
            // The closest unique name within a couple of letters, for a part renamed from "Jacket" to "Jacket_v2" or "Jaket".
            int limit = Mathf.Clamp(leaf.Length / 4, 1, 3);
            string best = null;
            int bestDistance = int.MaxValue;
            bool tie = false;
            foreach (var kv in _leaves)
            {
                if (kv.Value.Count != 1) continue;
                int d = Distance(leaf, kv.Key, limit);
                if (d > limit) continue;
                if (d < bestDistance) { bestDistance = d; best = kv.Key; tie = false; }
                else if (d == bestDistance) tie = true;
            }
            return best == null || tie ? null : AnimationUtility.CalculateTransformPath(_leaves[best][0], _root);
        }

        // Edit distance, giving up as soon as it is certainly above `limit`.
        static int Distance(string a, string b, int limit)
        {
            if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    if (cur[j] < rowMin) rowMin = cur[j];
                }
                if (rowMin > limit) return limit + 1;
                var swap = prev; prev = cur; cur = swap;
            }
            return prev[b.Length];
        }
    }
}

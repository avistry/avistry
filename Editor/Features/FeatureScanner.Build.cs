using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Avistry.Textures
{
    // One scan of one avatar. Steps run in this order: parameters, menus, controllers (layers, clips, bindings),
    // components, grouping into features, findings.
    internal sealed partial class FeatureBuilder
    {
        readonly Component _descriptor;
        readonly FeatureGraph _g;
        readonly Transform _root;
        readonly Dictionary<string, List<Vrc.MenuControl>> _menuByParam = new Dictionary<string, List<Vrc.MenuControl>>();
        readonly Dictionary<string, string> _alias = new Dictionary<string, string>(); // 2nd axis parameter -> primary
        readonly Dictionary<string, int> _findingCounts = new Dictionary<string, int>();

        internal FeatureBuilder(Component descriptor, int version)
        {
            _descriptor = descriptor;
            _root = descriptor.transform;
            _g = new FeatureGraph { descriptor = descriptor, root = _root, version = version };
        }

        internal FeatureGraph Build()
        {
            var sw = Stopwatch.StartNew();
            ReadParameters();
            ReadMenus();
            ReadControllers();
            ReadComponents();
            AliasCopies();
            foreach (var kv in _alias) _g.aliases[kv.Key] = kv.Value;
            BuildFeatures();
            EstimateUploadBits();
            MakeFindings();
            AttachRecord();
            IndexRenderers();
            _g.scanMs = sw.ElapsedMilliseconds;
            return _g;
        }

        ParamNode Param(string name)
        {
            if (!_g.paramByName.TryGetValue(name, out var p))
            {
                p = new ParamNode { name = name, builtin = FeatureRules.IsBuiltin(name) };
                _g.paramByName[name] = p;
            }
            return p;
        }

        void ReadParameters()
        {
            var asset = Vrc.GetParameters(_descriptor);
            if (asset == null) { _g.coverage.Add(Loc.T("No parameter list is set on the avatar.")); return; }
            var list = Vrc.ReadParams(asset);
            foreach (var e in list)
            {
                if (e.name.Length == 0) continue;
                if (_g.paramByName.TryGetValue(e.name, out var dup) && dup.entry != null)
                {
                    AddFinding(FindingSeverity.Warning, "param.duplicate", Loc.F("The parameter '{0}' is in the list twice.", e.name), null, asset).param = e.name;
                    continue;
                }
                var node = Param(e.name);
                node.entry = e;
                _g.parameters.Add(node);
            }
            _g.syncedBits = Vrc.SyncedBits(list);
        }

        void ReadMenus()
        {
            var root = Vrc.GetMenu(_descriptor);
            if (root == null) { _g.coverage.Add(Loc.T("No menu is set on the avatar.")); return; }
            _g.menus = Vrc.WalkMenu(root);
            foreach (var page in _g.menus)
            {
                if (page.repeat) continue;
                foreach (var c in page.controls)
                {
                    var all = new List<string>(c.AllParams);
                    for (int i = 1; i < all.Count && c.IsAxis; i++) _alias[all[i]] = all[0];
                    foreach (var p in all)
                    {
                        if (!_menuByParam.TryGetValue(p, out var list)) _menuByParam[p] = list = new List<Vrc.MenuControl>();
                        if (!list.Contains(c)) list.Add(c);
                        Param(p).menu.Add(c);
                    }
                }
            }
        }

        // Smoothed copies: "Toggle/(AAP-f)Shoes" is animated from the listed "Toggle/(s-b)Shoes", so both are one feature.
        // Only controller-only floats whose bare name matches exactly one listed parameter.
        void AliasCopies()
        {
            // Keyed by the untagged full name first, then by the bare name; null marks a name two parameters share.
            var listed = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var p in _g.parameters)
                foreach (var key in new[] { FeatureRules.Untagged(p.name), FeatureRules.Bare(p.name) })
                    listed[key] = listed.ContainsKey(key) && listed[key] != p.name ? null : p.name;
            foreach (var c in _g.controllers)
                foreach (var kv in c.paramTypes)
                {
                    if (kv.Value != UnityEngine.AnimatorControllerParameterType.Float || _alias.ContainsKey(kv.Key) || FeatureRules.IsPlumbing(kv.Key)) continue;
                    if (_g.paramByName.TryGetValue(kv.Key, out var node) && node.entry != null) continue;
                    if (!listed.TryGetValue(FeatureRules.Untagged(kv.Key), out var target) || target == null) listed.TryGetValue(FeatureRules.Bare(kv.Key), out target);
                    if (target != null && target != kv.Key) _alias[kv.Key] = target;
                }
        }

        string Canon(string param) => param != null && _alias.TryGetValue(param, out var a) ? a : param;

        internal Finding AddFinding(FindingSeverity severity, string code, string text, Feature feature = null, Object ping = null, Material material = null)
        {
            _findingCounts.TryGetValue(code, out int nth);
            _findingCounts[code] = nth + 1;
            var finding = new Finding { severity = severity, code = code, text = text, feature = feature, ping = ping, material = material, nth = nth, meaning = FindingMeaning.Plain(code) };
            _g.findings.Add(finding);
            return finding;
        }

        void AttachRecord()
        {
            _g.record = FeatureCopies.FindRecord(_descriptor);
            if (_g.record == null) return;
            // After Use originals the menu is the original again; what was hidden is visible there, so it is not hidden.
            bool onCopies = _g.record.IsCopy(FeatureCopies.GuidOf(Vrc.GetMenu(_descriptor)));
            foreach (var h in _g.record.hiddenFeatures)
            {
                if (!onCopies || InLiveMenu(h)) continue;
                Feature f = _g.FindById(h.featureId);
                if (f == null && h.hasParameter)
                {
                    // Hiding removed the menu item, which is part of the id; keep the id it was hidden under.
                    foreach (var x in _g.features)
                        if (!x.hidden && x.primaryParam == h.parameter.name) { f = x; break; }
                    if (f != null) f.id = h.featureId;
                }
                if (f == null)
                {
                    f = new Feature { id = h.featureId, label = h.label, kind = FeatureKind.Switch, owner = OwnerKind.Avatar };
                    if (h.hasParameter) { f.primaryParam = h.parameter.name; f.paramNames.Add(h.parameter.name); }
                    _g.features.Add(f);
                }
                f.hidden = true;
                f.hiddenEntry = h;
            }
            foreach (var h in _g.record.hiddenComponents)
            {
                var f = _g.FindById(h.featureId);
                if (f == null)
                {
                    f = new Feature { id = h.featureId, label = h.label, kind = FeatureKind.Switch, owner = OwnerKind.Component, builtAtUpload = true };
                    _g.features.Add(f);
                }
                f.hidden = true;
            }
        }

        bool InLiveMenu(AvistryFeatureRecord.HiddenFeature h)
        {
            if (h.controls.Count == 0) return false;
            foreach (var s in h.controls)
            {
                bool found = false;
                foreach (var page in _g.menus)
                {
                    foreach (var c in page.controls)
                        if (c.name == s.name && c.type == s.type && c.parameter == (s.parameter ?? "")) { found = true; break; }
                    if (found) break;
                }
                if (!found) return false;
            }
            return true;
        }

        void IndexRenderers()
        {
            foreach (var f in _g.features)
            {
                foreach (var b in f.bindings)
                {
                    if (b.renderer == null || (b.kind != BindingKind.MaterialProperty && b.kind != BindingKind.MaterialSwap)) continue;
                    if (!_g.renderUses.TryGetValue(b.renderer, out var list)) _g.renderUses[b.renderer] = list = new List<FeatureGraph.MaterialUse>();
                    list.Add(new FeatureGraph.MaterialUse { feature = f, binding = b });
                }
            }
        }
    }
}

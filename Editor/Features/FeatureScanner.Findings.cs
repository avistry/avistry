using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using NoteKind = Avistry.Textures.AnimationIndex.NoteKind;

namespace Avistry.Textures
{
    // The checks shown at the top of the window (plan 5.3), the Poiyomi lock notes (6.2) and the PC and Quest
    // list comparison (7.5). Nothing here edits an asset; a Finding's fix stays null unless a later lane adds one.
    internal sealed partial class FeatureBuilder
    {
        void MakeFindings()
        {
            CheckSlots();
            CheckMenus();
            CheckOrphans();
            CheckIntToggles();
            CheckWriteDefaults();
            CheckPoiyomi();
            var twins = FeatureScanner.FindTwins(_descriptor);
            CheckTwins(twins);
            CheckAnimations(twins.Count > 0);
            AttachDuplicateFixes();
            foreach (var f in _g.features)
                if (f.controls.Count > 0 && f.layers.Count == 0 && f.treeChildren.Count == 0 && !f.builtAtUpload && !_g.hasComponents && f.owner != OwnerKind.System && f.kind != FeatureKind.Internal)
                    AddFinding(FindingSeverity.Note, "menu.unused", Loc.F("'{0}' is in the menu but nothing in the avatar's animations uses it.", f.label), f);
        }

        void CheckSlots()
        {
            int bits = _g.syncedBits;
            if (bits > Vrc.MaxSyncedBits)
                AddFinding(FindingSeverity.Problem, "bits.over", Loc.F("The value list uses {0} of {1} menu memory slots. VRChat only syncs {1}.", bits, Vrc.MaxSyncedBits), null, Vrc.GetParameters(_descriptor));
            else if (bits > 200)
                AddFinding(FindingSeverity.Warning, "bits.near", Loc.F("The value list uses {0} of {1} menu memory slots, close to the limit.", bits, Vrc.MaxSyncedBits), null, Vrc.GetParameters(_descriptor));
            CheckUploadBits();
        }

        void CheckMenus()
        {
            foreach (var page in _g.menus)
            {
                if (page.repeat) continue;
                string where = page.path.Length == 0 ? Loc.T("the main menu") : "'" + page.path + "'";
                if (page.controls.Count > Vrc.MaxControlsPerPage)
                    AddFinding(FindingSeverity.Problem, "menu.full", Loc.F("The menu page {0} has {1} items. VRChat shows only {2}.", where, page.controls.Count, Vrc.MaxControlsPerPage), null, page.asset);
                foreach (var c in page.controls)
                {
                    if (c.cycle) AddFinding(FindingSeverity.Warning, "menu.cycle", Loc.F("The sub-menu '{0}' leads back to a page above it.", c.path), null, page.asset);
                    if (c.type == Vrc.SubMenu)
                    {
                        if (c.subMenu == null)
                        {
                            var empty = Add(FindingSeverity.Warning, "menu.empty", Loc.F("The sub-menu '{0}' has no page.", c.path), null, page.asset);
                            var pageAsset = page.asset;
                            string name = c.name, path = c.path, param = c.parameter;
                            int index = c.index;
                            empty.AddRepair(Loc.T("Remove the folder"), g => FeatureActions.FixEmptyFolder(g, pageAsset, name, param, index, path));
                        }
                        continue;
                    }
                    string p = c.PrimaryParam;
                    if (string.IsNullOrEmpty(p)) { AddFinding(FindingSeverity.Warning, "menu.noparam", Loc.F("The menu item '{0}' has no parameter.", c.path), null, page.asset); continue; }
                    // A value MA or VRCFury creates at upload is known too; adding it to the list would make a second copy.
                    bool known = (_g.paramByName.TryGetValue(p, out var node) && node.InList) || MadeByComponent(p);
                    if (!known && !FeatureRules.IsBuiltin(p) && FeatureRules.SystemOfParam(p) != "VRChat emotes")
                    {
                        var missing = Add(FindingSeverity.Warning, "menu.missing", Loc.F("The menu item '{0}' uses '{1}', which is not in the value list.", c.path, p), null, page.asset);
                        missing.param = p;
                        int valueType = ListTypeFor(c, p);
                        string param = p;
                        missing.AddRepair(Loc.T("Add the value"), g => FeatureActions.FixAddParameter(g, param, valueType));
                    }
                }
            }
        }

        void CheckOrphans()
        {
            if (_g.hasComponents) return; // MA and VRCFury add parameters we cannot see
            var used = new HashSet<string>();
            foreach (var c in _g.controllers)
                foreach (var ln in c.layers)
                {
                    used.UnionWith(ln.consumes);
                    used.UnionWith(ln.reads);
                    foreach (var d in ln.drivers) if (d.Writes) used.Add(d.name);
                }
            foreach (var p in _g.parameters)
            {
                if (p.menu.Count > 0 || used.Contains(p.name) || p.builtin || FeatureRules.SystemOfParam(p.name) != null) continue;
                bool physics = false;
                foreach (var prefix in _physicsParams)
                    if (p.name == prefix || p.name.StartsWith(prefix + "_", System.StringComparison.Ordinal)) { physics = true; break; }
                if (physics) continue;
                AddFinding(FindingSeverity.Note, "param.unused", Loc.F("The parameter '{0}' is not used by a menu or animation.", p.name)).param = p.name;
            }
        }

        // An Int that only ever switches between two values costs 8 slots; a Bool costs 1.
        void CheckIntToggles()
        {
            foreach (var p in _g.parameters)
            {
                if (p.entry.valueType != Vrc.ParamInt || !p.entry.synced || p.menu.Count == 0) continue;
                if (p.menu.Any(c => c.type != Vrc.Toggle && c.type != Vrc.Button)) continue;
                if (p.menu.Select(c => c.value).Distinct().Count() != 1) continue;
                float v = p.menu[0].value;
                bool single = true;
                foreach (var ln in p.consumers)
                    foreach (var c in ln.conds)
                        if (c.param == p.name && c.mode == UnityEditor.Animations.AnimatorConditionMode.Equals && !Mathf.Approximately(c.threshold, 0) && !Mathf.Approximately(c.threshold, v)) single = false;
                if (single) AddFinding(FindingSeverity.Note, "param.int", Loc.F("'{0}' is a number but only has one real value. A Bool would save 7 slots.", p.name), _g.FindByParam(p.name)).param = p.name;
            }
        }

        // Reported per controller and only for layers the user could act on; system layers get no advice.
        void CheckWriteDefaults()
        {
            foreach (var c in _g.controllers)
            {
                if (!c.WdMixed) continue;
                bool majorityOn = c.wdOn >= c.wdOff;
                var names = new List<string>();
                foreach (var ln in c.layers)
                {
                    int minority = majorityOn ? ln.wdOff : ln.wdOn;
                    if (minority == 0 || ln.feature == null || ln.feature.owner == OwnerKind.System) continue;
                    names.Add(ln.name);
                }
                if (names.Count == 0) continue;
                string list = string.Join(", ", names.Take(3)) + (names.Count > 3 ? Loc.F(" (+{0} more)", names.Count - 3) : "");
                AddFinding(FindingSeverity.Note, "wd.mixed", Loc.F("The {0} controller mixes Write Defaults on and off: {1}.", c.label, list));
            }
            CheckMergeWriteDefaults();
        }

        // Animated Poiyomi settings that stop working once the material is locked, or that break when it is.
        void CheckPoiyomi()
        {
            var inactive = new Dictionary<Material, HashSet<string>>();
            var breaks = new Dictionary<Material, HashSet<string>>();
            foreach (var f in _g.features)
            {
                foreach (var b in f.bindings)
                {
                    if (b.kind != BindingKind.MaterialProperty || b.noteKind == NoteKind.Other) continue;
                    foreach (var h in b.materials)
                    {
                        if (h.material == null || h.state == HitState.Works) continue;
                        var map = h.state == HitState.InactiveAfterLock ? inactive : breaks;
                        if (!map.TryGetValue(h.material, out var set)) map[h.material] = set = new HashSet<string>();
                        set.Add(b.baseProperty);
                    }
                }
            }
            foreach (var kv in inactive)
                MarkAnimatedRepair(AddFinding(FindingSeverity.Note, "poi.inactive", kv.Value.Count == 1
                    ? Loc.F("{0}: 1 animated setting does nothing after locking ({1}).", kv.Key.name, Sample(kv.Value))
                    : Loc.F("{0}: {1} animated settings do nothing after locking ({2}).", kv.Key.name, kv.Value.Count, Sample(kv.Value)), null, kv.Key, kv.Key), false);
            foreach (var kv in breaks)
                MarkAnimatedRepair(AddFinding(FindingSeverity.Warning, "poi.breaks", kv.Value.Count == 1
                    ? Loc.F("{0}: 1 animated setting stops working when the material is locked ({1}).", kv.Key.name, Sample(kv.Value))
                    : Loc.F("{0}: {1} animated settings stop working when the material is locked ({2}).", kv.Key.name, kv.Value.Count, Sample(kv.Value)), null, kv.Key, kv.Key), true);
        }

        // Marking the settings as Animated is the Fix for a broken setting; for one that is only inactive it stays in the row's menu.
        static void MarkAnimatedRepair(Finding f, bool primary)
        {
            var mat = f.material;
            f.AddRepair(Loc.T("Mark as animated"), g => FeatureActions.FixSliders(g, mat), primary, true,
                Loc.T("Marks these settings as Animated on this material so they keep working after locking. You can undo with Ctrl+Z."),
                "Marks the settings as animated on an editable copy of the material (your original material stays as it is); one Ctrl+Z undoes it. If the material is locked, it is unlocked and locked again, and the shader files that locking makes are not removed by Undo.");
        }

        static string Sample(IEnumerable<string> names)
        {
            var list = names.OrderBy(n => n).ToList();
            return string.Join(", ", list.Take(3)) + (list.Count > 3 ? ", ..." : "");
        }

        // PC and Quest lists must match position by position, name and type [plan 7.5].
        void CheckTwins(List<Component> twins)
        {
            if (twins.Count == 0) return;
            var mine = Vrc.GetParameters(_descriptor);
            if (mine == null) return;
            var a = Vrc.ReadParams(mine);
            foreach (var other in twins)
            {
                var theirs = Vrc.GetParameters(other);
                if (theirs == null || theirs == mine) continue;
                var b = Vrc.ReadParams(theirs);
                for (int i = 0; i < System.Math.Min(a.Count, b.Count); i++)
                {
                    if (a[i].name == b[i].name && a[i].valueType == b[i].valueType) continue;
                    bool typeOnly = a[i].name == b[i].name;
                    AddFinding(typeOnly ? FindingSeverity.Problem : FindingSeverity.Warning, "twin.differs",
                        typeOnly ? Loc.F("'{0}' is a {1} here and a {2} on '{3}'. The platforms must match.", a[i].name, a[i].TypeName, b[i].TypeName, other.gameObject.name)
                                 : Loc.F("The value lists of this avatar and '{0}' differ at position {1}. Keep the order the same on PC and Quest.", other.gameObject.name, i + 1),
                        null, theirs);
                    break;
                }
            }
        }
    }
}

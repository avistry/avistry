using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPlatforms
    {
        sealed class PairReport
        {
            internal readonly List<string> differences = new List<string>();
            internal readonly List<MenuRename> names = new List<MenuRename>();
        }

        sealed class MenuRename
        {
            internal Vrc.MenuControl source, target;
            internal bool selected;
        }

        sealed class FitChange
        {
            internal string shape;
            internal Mesh sourceMesh, targetMesh;
            internal float source, target;
            internal bool selected;
        }

        PairReport _pair;
        bool _allDifferences;
        SkinnedMeshRenderer _sourceFit, _targetFit;
        readonly List<FitChange> _fit = new List<FitChange>();

        void DrawPair(Action repaint)
        {
            if (!IsSceneAvatar(_pc))
            {
                GUILayout.Label(Loc.T("The starting avatar needs a VRChat descriptor in an open scene."), StudioGUI.Hint);
                return;
            }

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField(Loc.T("PC avatar"), _pc.gameObject, typeof(GameObject), true);
            EditorGUI.BeginChangeCheck();
            var picked = (GameObject)EditorGUILayout.ObjectField(Loc.T("Quest avatar"), _quest == null ? null : _quest.gameObject,
                typeof(GameObject), true);
            if (EditorGUI.EndChangeCheck()) SelectQuest(picked == null ? null : picked.transform);
            if (_quest == null) return;

            if (GUILayout.Button(Loc.T("Compare PC and Quest")))
                Schedule(() => _pair = ComparePair(_pc, _quest), repaint);

            if (_pair != null)
            {
                StudioGUI.SubHead(Loc.F("Differences found: {0}", _pair.differences.Count));
                if (_pair.differences.Count == 0)
                    GUILayout.Label(Loc.T("Menus, parameter settings and outfit switches match in this scan."), StudioGUI.Hint);
                foreach (string line in _pair.differences.Take(_allDifferences ? int.MaxValue : 20))
                    EditorGUILayout.LabelField(line, EditorStyles.wordWrappedLabel);
                if (_pair.differences.Count > 20)
                    _allDifferences = EditorGUILayout.ToggleLeft(Loc.T("Show all differences"), _allDifferences);

                if (_pair.names.Count != 0)
                {
                    StudioGUI.SubHead(Loc.T("Copy selected switch names to Quest"));
                    foreach (var row in _pair.names)
                        row.selected = EditorGUILayout.ToggleLeft(
                            Loc.F("{0} · {1} → {2}", row.target.parameter, row.target.name, row.source.name), row.selected);
                    using (new EditorGUI.DisabledScope(!_pair.names.Any(row => row.selected)))
                        if (GUILayout.Button(Loc.T("Apply selected switch names…"))) ApproveNames(repaint);
                }
            }

            StudioGUI.SubHead(Loc.T("Copy outfit fit"));
            GUILayout.Label(Loc.T("Choose matching parts and review which blend-shape values to copy."), StudioGUI.Hint);
            EditorGUI.BeginChangeCheck();
            _sourceFit = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(Loc.T("PC outfit part"), _sourceFit,
                typeof(SkinnedMeshRenderer), true);
            _targetFit = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(Loc.T("Quest outfit part"), _targetFit,
                typeof(SkinnedMeshRenderer), true);
            if (EditorGUI.EndChangeCheck()) _fit.Clear();
            if (GUILayout.Button(Loc.T("Compare fit values"))) CompareFit();
            foreach (var row in _fit)
                row.selected = EditorGUILayout.ToggleLeft(Loc.F("{0} · {1:R} → {2:R}", row.shape, row.target, row.source), row.selected);
            using (new EditorGUI.DisabledScope(!_fit.Any(row => row.selected)))
                if (GUILayout.Button(Loc.T("Apply selected fit values…"))) ApproveFit(repaint);
        }

        static PairReport ComparePair(Transform pc, Transform quest)
        {
            if (!ValidPair(pc, quest))
                throw new InvalidOperationException(Loc.T("The PC and Quest avatars must be separate scene objects."));
            var a = Vrc.DescriptorOn(pc);
            var b = Vrc.DescriptorOn(quest);
            var result = new PairReport();
            var pcParameterAsset = Vrc.GetParameters(a);
            var questParameterAsset = Vrc.GetParameters(b);
            if ((pcParameterAsset == null) != (questParameterAsset == null))
                result.differences.Add(pcParameterAsset == null ? Loc.T("The PC avatar has no parameter list.")
                    : Loc.T("The Quest avatar has no parameter list."));
            var pcParams = Vrc.ReadParams(pcParameterAsset);
            var questParams = Vrc.ReadParams(questParameterAsset);
            for (int i = 0; i < Math.Max(pcParams.Count, questParams.Count); i++)
            {
                var left = i < pcParams.Count ? pcParams[i] : null;
                var right = i < questParams.Count ? questParams[i] : null;
                if (!SameParameter(left, right))
                    result.differences.Add(Loc.F("Parameter {0} · PC {1} · Quest {2}", i + 1, ParameterLabel(left), ParameterLabel(right)));
            }

            var pcMenus = Vrc.WalkMenu(Vrc.GetMenu(a));
            var questMenus = Vrc.WalkMenu(Vrc.GetMenu(b));
            if (pcMenus.Count == 0 ^ questMenus.Count == 0)
                result.differences.Add(pcMenus.Count == 0 ? Loc.T("The PC avatar has no expressions menu.")
                    : Loc.T("The Quest avatar has no expressions menu."));
            CompareMenuRows(result, pcMenus, questMenus);

            var pcGraph = FeatureScanner.Get(a);
            var questGraph = FeatureScanner.Get(b);
            if (pcGraph.failed || questGraph.failed)
                result.differences.Add(Loc.T("Outfit switches could not be read for one of the avatars."));
            else
                CompareOutfitRows(result, pcGraph, questGraph);

            var names = pcMenus.Where(p => !p.repeat).SelectMany(p => p.controls)
                .Where(IsNamedSwitch).GroupBy(MenuIdentity).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            foreach (var group in questMenus.Where(p => !p.repeat).SelectMany(p => p.controls).Where(IsNamedSwitch).GroupBy(MenuIdentity))
            {
                if (group.Count() != 1 || !names.TryGetValue(group.Key, out var source)) continue;
                var target = group.Single();
                if (source.name == target.name || string.IsNullOrWhiteSpace(Vrc.Plain(source.name)) || questGraph.failed
                    || !FeatureActions.CanEditItem(questGraph, target, out _)) continue;
                result.names.Add(new MenuRename { source = source, target = target });
            }
            return result;
        }

        static bool SameParameter(Vrc.ParamEntry a, Vrc.ParamEntry b) => a != null && b != null
            && a.name == b.name && a.valueType == b.valueType && a.defaultValue.Equals(b.defaultValue)
            && a.saved == b.saved && a.synced == b.synced && a.bitWidth == b.bitWidth;

        static string ParameterLabel(Vrc.ParamEntry p) => p == null ? Loc.T("missing")
            : Loc.F("{0} ({1}, default {2:R}, {3}, {4}, {5} bits, width setting {6})", p.name, p.TypeName, p.defaultValue,
                p.saved ? Loc.T("saved") : Loc.T("unsaved"), p.synced ? Loc.T("synced") : Loc.T("local"), p.Bits, p.bitWidth);

        static void CompareMenuRows(PairReport result, List<Vrc.MenuPage> pc, List<Vrc.MenuPage> quest)
        {
            var pcRows = MenuRows(pc);
            var questRows = MenuRows(quest);
            var pcPages = MenuAddresses(pc);
            var questPages = MenuAddresses(quest);
            foreach (string address in pcRows.Keys.Union(questRows.Keys))
            {
                pcRows.TryGetValue(address, out var left);
                questRows.TryGetValue(address, out var right);
                if (left == null || right == null)
                {
                    result.differences.Add(Loc.F("Menu {0} · PC {1} · Quest {2}", address,
                        left?.name ?? Loc.T("missing"), right?.name ?? Loc.T("missing")));
                    continue;
                }
                string title = Loc.F("Menu {0} · {1}", address, right.path);
                AddDifference(result, title, Loc.T("Name"), left.name, right.name);
                AddDifference(result, title, Loc.T("Control type"), ControlType(left.type), ControlType(right.type));
                AddDifference(result, title, Loc.T("Parameter"), left.parameter, right.parameter);
                AddDifference(result, title, Loc.T("Value"), left.value.ToString("R"), right.value.ToString("R"));
                AddDifference(result, title, Loc.T("Style"), left.style.ToString(), right.style.ToString());
                AddDifference(result, title, Loc.T("Icon"), AssetLabel(left.icon), AssetLabel(right.icon), left.icon != right.icon);
                if (!left.subParameters.SequenceEqual(right.subParameters))
                    AddDifference(result, title, Loc.T("Axis parameters"), ListLabel(left.subParameters),
                        ListLabel(right.subParameters), true);
                AddDifference(result, title, Loc.T("Submenu"), SubMenuAddress(left, pcPages), SubMenuAddress(right, questPages));
                CompareControlLabels(result, title, left, right);
            }
        }

        static void AddDifference(PairReport result, string title, string field, string left, string right, bool force = false)
        {
            if (force || left != right) result.differences.Add(Loc.F("{0} · {1} · PC {2} · Quest {3}", title, field, left, right));
        }

        static string ListLabel(IEnumerable<string> names) => "[" + string.Join(", ", names.Select(name => "\"" + name + "\"")) + "]";

        static string AssetLabel(Object asset)
        {
            if (asset == null) return Loc.T("none");
            string path = AssetDatabase.GetAssetPath(asset);
            return string.IsNullOrEmpty(path) ? asset.name : Loc.F("{0} ({1})", asset.name, path);
        }

        static string ControlType(int kind) => kind switch
        {
            Vrc.Button => Loc.T("Button"),
            Vrc.Toggle => Loc.T("Toggle"),
            Vrc.SubMenu => Loc.T("Submenu"),
            Vrc.TwoAxis => Loc.T("Two-axis puppet"),
            Vrc.FourAxis => Loc.T("Four-axis puppet"),
            Vrc.Radial => Loc.T("Radial puppet"),
            _ => kind.ToString(),
        };

        static void CompareControlLabels(PairReport result, string title, Vrc.MenuControl left, Vrc.MenuControl right)
        {
            using var leftMenu = new SerializedObject(left.page.asset);
            using var rightMenu = new SerializedObject(right.page.asset);
            var a = leftMenu.FindProperty("controls")?.GetArrayElementAtIndex(left.index).FindPropertyRelative("labels");
            var b = rightMenu.FindProperty("controls")?.GetArrayElementAtIndex(right.index).FindPropertyRelative("labels");
            int leftCount = a?.arraySize ?? 0;
            int rightCount = b?.arraySize ?? 0;
            for (int i = 0; i < Math.Max(leftCount, rightCount); i++)
            {
                var l = i < leftCount ? a.GetArrayElementAtIndex(i) : null;
                var r = i < rightCount ? b.GetArrayElementAtIndex(i) : null;
                AddDifference(result, title, Loc.F("Axis label {0}", i + 1), l == null ? Loc.T("missing") : Vrc.Str(l, "name"),
                    r == null ? Loc.T("missing") : Vrc.Str(r, "name"), (l == null) != (r == null));
                var li = l == null ? null : Vrc.Obj(l, "icon");
                var ri = r == null ? null : Vrc.Obj(r, "icon");
                AddDifference(result, title, Loc.F("Axis icon {0}", i + 1), AssetLabel(li), AssetLabel(ri), li != ri);
            }
        }

        static Dictionary<string, Vrc.MenuControl> MenuRows(List<Vrc.MenuPage> pages)
        {
            var rows = new Dictionary<string, Vrc.MenuControl>();
            foreach (var page in pages)
            {
                string address = PageAddress(page);
                foreach (var c in page.controls)
                    rows.Add(address + (c.index + 1).ToString(CultureInfo.InvariantCulture), c);
            }
            return rows;
        }

        static string PageAddress(Vrc.MenuPage page)
        {
            string address = "";
            for (var p = page; p.parent != null; p = p.parent)
                address = (p.parentControl + 1).ToString(CultureInfo.InvariantCulture) + "." + address;
            return address;
        }

        static Dictionary<Object, string> MenuAddresses(List<Vrc.MenuPage> menu) =>
            menu.Where(page => !page.repeat).ToDictionary(page => page.asset, PageAddress);

        static string SubMenuAddress(Vrc.MenuControl control, Dictionary<Object, string> pages)
        {
            if (control.subMenu == null) return Loc.T("none");
            if (!pages.TryGetValue(control.subMenu, out string address)) return Loc.T("outside this scan");
            return address.Length == 0 ? Loc.T("top menu") : address.TrimEnd('.');
        }

        static string MenuIdentity(Vrc.MenuControl c) =>
            c.type + "\0" + c.parameter + "\0" + c.value.ToString("R", CultureInfo.InvariantCulture) + "\0"
            + string.Join("\0", c.subParameters);

        static bool IsNamedSwitch(Vrc.MenuControl c) => c.type == Vrc.Toggle && !string.IsNullOrWhiteSpace(c.parameter);

        static void CompareOutfitRows(PairReport result, FeatureGraph pc, FeatureGraph quest)
        {
            var left = OutfitRows(pc);
            var right = OutfitRows(quest);
            foreach (string key in left.Keys.Union(right.Keys))
            {
                left.TryGetValue(key, out var pcRows);
                right.TryGetValue(key, out var questRows);
                if (pcRows == null) result.differences.Add(Loc.F("Only on Quest · {0}", ListLabel(questRows)));
                else if (questRows == null) result.differences.Add(Loc.F("Only on PC · {0}", ListLabel(pcRows)));
                else if (!pcRows.SequenceEqual(questRows))
                    result.differences.Add(Loc.F("Outfit · PC {0} · Quest {1}", ListLabel(pcRows), ListLabel(questRows)));
            }
        }

        static Dictionary<string, string[]> OutfitRows(FeatureGraph graph)
        {
            return graph.features.Where(IsOutfit)
                .GroupBy(f => f.kind + "\0" + (string.IsNullOrEmpty(f.primaryParam) ? f.MenuPath : f.primaryParam))
                .ToDictionary(group => group.Key, group => group.SelectMany(f => new[] { f.label }.Concat(f.options
                    .Select(option => Loc.F("{0} ({1:R})", option.label, option.optionValue)))).ToArray());
        }

        void ApproveNames(Action repaint)
        {
            var names = _pair.names.Where(n => n.selected).ToArray();
            if (!StudioDialog.Ask(Loc.T("Copy switch names?"),
                Loc.F("Copy {0} selected names to new Quest menu copies.", names.Length), Loc.T("Copy names"), Loc.T("Cancel"))) return;
            Schedule(() =>
            {
                var fresh = ComparePair(_pc, _quest);
                foreach (var edit in names)
                    if (!fresh.names.Any(row => row.source.name == edit.source.name && row.target.name == edit.target.name
                        && row.target.page.asset == edit.target.page.asset && row.target.index == edit.target.index
                        && MenuIdentity(row.target) == MenuIdentity(edit.target) && row.target.path == edit.target.path))
                        throw new InvalidOperationException(Loc.T("The paired menus changed. Compare the avatars again."));
                ApplyNames(Vrc.DescriptorOn(_quest), names);
                _pair = ComparePair(_pc, _quest);
                SetMessage(Loc.F("Copied {0} switch names.", names.Length));
            }, repaint);
        }

        static void ApplyNames(Component quest, MenuRename[] names)
        {
            var root = Vrc.GetMenu(quest);
            var pages = Vrc.WalkMenu(root).Where(page => !page.repeat).ToDictionary(page => page.asset);
            var edits = names.GroupBy(row => row.target.page.asset).ToDictionary(group => group.Key, group => group.ToArray());
            if (root == null || edits.Keys.Any(asset => !pages.ContainsKey(asset))
                || pages.Values.SelectMany(page => page.controls).Any(control => control.type == Vrc.SubMenu
                    && control.subMenu != null && !pages.ContainsKey(control.subMenu)))
                throw new InvalidOperationException(Loc.T("The menu structure could not be copied safely. Compare it again."));

            // Every path that reaches a renamed page must use its copy, including shared pages and cycles.
            var changed = new HashSet<Object>(edits.Keys);
            while (true)
            {
                int count = changed.Count;
                foreach (var page in pages.Values)
                    if (page.controls.Any(control => changed.Contains(control.subMenu))) changed.Add(page.asset);
                if (changed.Count == count) break;
            }

            string undo = Loc.T("Copy Quest switch names");
            Undo.IncrementCurrentGroup();
            int groupId = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undo);
            var copies = new Dictionary<Object, Object>();
            var paths = new List<string>();
            try
            {
                string folder = Exporter.SaveFolder("Quest Copies");
                foreach (var page in changed)
                {
                    if (!(page is ScriptableObject)) throw new InvalidOperationException(Loc.T("The menu page could not be copied."));
                    string stem = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(page));
                    string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + stem + "_avistry.asset");
                    var copy = Object.Instantiate(page);
                    copy.name = Path.GetFileNameWithoutExtension(path);
                    copy.hideFlags = HideFlags.None;
                    try { AssetDatabase.CreateAsset(copy, path); }
                    catch
                    {
                        if (copy != null && !EditorUtility.IsPersistent(copy)) Object.DestroyImmediate(copy);
                        throw;
                    }
                    paths.Add(path);
                    copies.Add(page, copy);
                }

                foreach (var entry in copies)
                {
                    using var serialized = new SerializedObject(entry.Value);
                    var controls = serialized.FindProperty("controls");
                    if (controls == null || !controls.isArray)
                        throw new InvalidOperationException(Loc.T("A Quest menu copy is missing its controls."));
                    for (int i = 0; i < controls.arraySize; i++)
                    {
                        var submenu = controls.GetArrayElementAtIndex(i).FindPropertyRelative("subMenu");
                        if (submenu?.objectReferenceValue != null && copies.TryGetValue(submenu.objectReferenceValue, out var copy))
                            submenu.objectReferenceValue = copy;
                    }
                    if (edits.TryGetValue(entry.Key, out var rows))
                    {
                        foreach (var row in rows)
                        {
                            var field = controls.GetArrayElementAtIndex(row.target.index).FindPropertyRelative("name");
                            if (field == null || field.stringValue != row.target.name)
                                throw new InvalidOperationException(Loc.T("The Quest menu changed. Compare it again."));
                            field.stringValue = row.source.name;
                        }
                    }
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(entry.Value);
                }

                Undo.RecordObject(quest, undo);
                if (!Vrc.SetMenu(quest, copies[root]))
                    throw new InvalidOperationException(Loc.T("The Quest avatar could not use the new menu."));
                PrefabUtility.RecordPrefabInstancePropertyModifications(quest);
                Undo.CollapseUndoOperations(groupId);
            }
            catch
            {
                Undo.RevertAllDownToGroup(groupId);
                foreach (string path in paths) AssetDatabase.DeleteAsset(path);
                throw;
            }
            finally { FeatureScanner.Invalidate(); }
        }

        static bool PartOf(SkinnedMeshRenderer part, Transform root) =>
            IsSceneAvatar(root) && part != null && part.sharedMesh != null && part.transform.IsChildOf(root)
            && !EditorUtility.IsPersistent(part) && PerfScan.FindRoot(part.gameObject, requireAvatar: true) == root;

        void CompareFit()
        {
            _fit.Clear();
            if (!ValidPair(_pc, _quest) || !PartOf(_sourceFit, _pc) || !PartOf(_targetFit, _quest))
            {
                SetMessage(Loc.T("Choose a mesh renderer from each of the paired avatars."), error: true);
                return;
            }
            var a = _sourceFit.sharedMesh;
            var b = _targetFit.sharedMesh;
            var sourceShapes = UniqueShapes(a);
            var targetShapes = UniqueShapes(b);
            foreach (var entry in sourceShapes)
            {
                if (!targetShapes.TryGetValue(entry.Key, out int index)) continue;
                float source = _sourceFit.GetBlendShapeWeight(entry.Value);
                float target = _targetFit.GetBlendShapeWeight(index);
                if (!source.Equals(target) && float.IsFinite(source) && float.IsFinite(target))
                    _fit.Add(new FitChange { shape = entry.Key, sourceMesh = a, targetMesh = b, source = source, target = target });
            }
            if (_fit.Count == 0) SetMessage(Loc.T("No different values with matching blend-shape names were found."));
        }

        static Dictionary<string, int> UniqueShapes(Mesh mesh) => Enumerable.Range(0, mesh.blendShapeCount)
            .GroupBy(mesh.GetBlendShapeName).Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());

        void ApproveFit(Action repaint)
        {
            FitChange[] changes = _fit.Where(row => row.selected).ToArray();
            if (!StudioDialog.Ask(Loc.T("Copy outfit fit values?"),
                Loc.F("Set {0} selected blend-shape values on the Quest scene object.", changes.Length),
                Loc.T("Copy fit"), Loc.T("Cancel"))) return;
            Schedule(() =>
            {
                if (!ValidPair(_pc, _quest) || !PartOf(_sourceFit, _pc) || !PartOf(_targetFit, _quest))
                    throw new InvalidOperationException(Loc.T("The selected outfits changed. Compare them again."));
                ApplyFit(_sourceFit, _targetFit, changes);
                CompareFit();
                SetMessage(Loc.F("Copied {0} outfit fit values.", changes.Length));
            }, repaint);
        }

        static void ApplyFit(SkinnedMeshRenderer source, SkinnedMeshRenderer target, FitChange[] changes)
        {
            var sourceShapes = UniqueShapes(source.sharedMesh);
            var targetShapes = UniqueShapes(target.sharedMesh);
            foreach (var change in changes)
            {
                if (source.sharedMesh != change.sourceMesh || target.sharedMesh != change.targetMesh
                    || !sourceShapes.TryGetValue(change.shape, out int from) || !targetShapes.TryGetValue(change.shape, out int to)
                    || !source.GetBlendShapeWeight(from).Equals(change.source) || !target.GetBlendShapeWeight(to).Equals(change.target))
                    throw new InvalidOperationException(Loc.T("The fit values changed. Compare them again."));
            }
            string undo = Loc.T("Copy Quest outfit fit");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undo);
            try
            {
                Undo.RecordObject(target, undo);
                foreach (var change in changes)
                    target.SetBlendShapeWeight(targetShapes[change.shape], change.source);
                PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }
    }
}

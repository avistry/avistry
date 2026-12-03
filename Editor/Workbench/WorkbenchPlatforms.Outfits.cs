using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPlatforms
    {
        const string PhysBoneType = "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone";

        sealed class OutfitScan
        {
            internal Transform root;
            internal PerfRank pc, android;
            internal readonly List<OutfitRow> rows = new List<OutfitRow>();
        }

        sealed class OutfitRow
        {
            internal string label, unavailable;
            internal int triangles;
            internal KeyValuePair<Renderer, int>[] parts;
            internal Component[] physBones;
            internal Texture[] textures;
            internal bool open;
        }

        sealed class OutfitCosts
        {
            internal readonly Dictionary<Renderer, int> parts = new Dictionary<Renderer, int>();
            internal readonly HashSet<Component> physBones = new HashSet<Component>();
            internal readonly HashSet<Texture> textures = new HashSet<Texture>();
        }

        OutfitScan _outfits;
        bool _outfitQuest;

        void DrawOutfits(Action repaint)
        {
            if (_quest != null)
                _outfitQuest = EditorGUILayout.ToggleLeft(Loc.T("Check the paired Quest avatar"), _outfitQuest);
            var root = _outfitQuest && _quest != null ? _quest : _pc;
            if (GUILayout.Button(Loc.T("Scan outfit switches")))
                Schedule(() => _outfits = ScanOutfits(root), repaint);
            if (_outfits == null || _outfits.root != root) return;

            StudioGUI.SubHead(Loc.F("Full avatar rank estimate · PC {0} · Android {1}",
                PerfLimits.RankName(_outfits.pc), PerfLimits.RankName(_outfits.android)));
            GUILayout.Label(Loc.T("Added costs compare one switch with Off, or an outfit choice with the first choice."), StudioGUI.Hint);
            GUILayout.Label(Loc.T("Rank includes the whole avatar. Clip sampling estimates visible parts and textures."), StudioGUI.Hint);
            if (_outfits.rows.Count == 0)
                GUILayout.Label(Loc.T("No outfit switches were found."), StudioGUI.Hint);
            foreach (var row in _outfits.rows)
            {
                row.open = EditorGUILayout.Foldout(row.open, row.label, true);
                if (!row.open) continue;
                if (row.unavailable != null)
                {
                    GUILayout.Label(row.unavailable, StudioGUI.Hint);
                    continue;
                }
                GUILayout.Label(Loc.F("{0} added triangles · {1} added textures · {2} added PhysBones",
                    row.triangles, row.textures.Length, row.physBones.Length), StudioGUI.Hint);
                foreach (var part in row.parts)
                    if (part.Key != null) StudioGUI.ObjectName(Loc.F("{0} · {1} triangles", part.Key.name, part.Value),
                        part.Key, null, AnimationUtility.CalculateTransformPath(part.Key.transform, root));
                foreach (var texture in row.textures)
                    if (texture != null) StudioGUI.ObjectName(texture.name, texture, null, AssetDatabase.GetAssetPath(texture));
                foreach (var bone in row.physBones)
                    if (bone != null) StudioGUI.ObjectName(bone.gameObject.name, bone, null, Loc.T("PhysBone"));
            }
        }

        static OutfitScan ScanOutfits(Transform root)
        {
            if (root == null) throw new InvalidOperationException(Loc.T("The avatar is gone."));
            var performance = PerfScan.Run(root);
            PerfScan.Apply(performance, includeSwaps: true, androidAdvice: true);
            var result = new OutfitScan { root = root, pc = performance.pcWorst, android = performance.mobileWorst };
            var graph = FeatureScanner.ForRoot(root);
            if (graph == null || graph.failed)
                throw new InvalidOperationException(Loc.T("A readable VRChat avatar is required to scan outfit switches."));

            var byMaterial = new Dictionary<Material, PerfTexture[]>();
            foreach (var feature in graph.features.Where(IsOutfit))
            {
                string why = CannotSample(feature);
                if (why != null || (feature.kind == FeatureKind.PickOne && feature.options.Count < 2))
                {
                    result.rows.Add(new OutfitRow { label = feature.label, unavailable = why ?? Loc.T("Only one choice is available.") });
                    continue;
                }
                float rest = feature.kind == FeatureKind.PickOne ? feature.options[0].optionValue : 0f;
                var baseline = CalculateOutfitCosts(performance, TogglePreview.PickClips(feature, rest), byMaterial);
                if (feature.kind == FeatureKind.PickOne)
                {
                    foreach (var option in feature.options.Skip(1))
                    {
                        var clips = TogglePreview.PickClips(feature, option.optionValue);
                        result.rows.Add(OutfitDifference(feature.label + " / " + option.label, performance, clips, baseline, byMaterial));
                    }
                }
                else
                {
                    float value = feature.kind == FeatureKind.Switch ? TogglePreview.OnValue(feature) : 1f;
                    var clips = TogglePreview.PickClips(feature, value);
                    result.rows.Add(OutfitDifference(feature.label, performance, clips, baseline, byMaterial));
                }
            }
            return result;
        }

        static bool IsOutfit(Feature feature) => !feature.hidden && HasOutfitEffect(feature)
            && (!feature.IsSystem || IsNamedFxControl(feature));

        static bool HasOutfitEffect(Feature feature) => feature.touchesVisibility || feature.swapsMaterials
            || feature.bindings.Any(binding => binding.kind == BindingKind.ComponentEnabled
                && (binding.target is Renderer || binding.type?.FullName == PhysBoneType));

        // The shared scan classifies the first layer as locomotion, even in FX. A named FX control can still be an outfit switch.
        static bool IsNamedFxControl(Feature feature) => feature.controls.Count > 0 && feature.layers.Count > 0
            && feature.layers.All(layer => layer.controller.playable.type == Vrc.LayerFx);

        static string CannotSample(Feature feature)
        {
            if (feature.IsSystem && IsNamedFxControl(feature) && !feature.hidden && !feature.builtAtUpload
                && (feature.kind == FeatureKind.Switch || feature.kind == FeatureKind.Slider || feature.kind == FeatureKind.PickOne)
                && (HasOutfitEffect(feature) || feature.changes.blendshapes > 0)) return null;
            return TogglePreview.CannotTry(feature);
        }

        static OutfitRow OutfitDifference(string label, PerfReport performance, List<TogglePreview.ClipAt> samples,
            OutfitCosts baseline, Dictionary<Material, PerfTexture[]> byMaterial)
        {
            if (samples.Count == 0)
                return new OutfitRow { label = label, unavailable = Loc.T("No animation could be sampled for this choice.") };
            var shown = CalculateOutfitCosts(performance, samples, byMaterial);
            var parts = shown.parts.Where(pair => !baseline.parts.ContainsKey(pair.Key)).OrderByDescending(pair => pair.Value).ToArray();
            return new OutfitRow
            {
                label = label,
                triangles = parts.Sum(pair => pair.Value),
                parts = parts,
                textures = shown.textures.Except(baseline.textures).OrderBy(texture => texture.name).ToArray(),
                physBones = shown.physBones.Except(baseline.physBones).OrderBy(bone => bone.name).ToArray(),
            };
        }

        static OutfitCosts CalculateOutfitCosts(PerfReport report, IEnumerable<TogglePreview.ClipAt> clips,
            Dictionary<Material, PerfTexture[]> byMaterial)
        {
            var state = new SurfaceState(report.root, clips);
            var costs = new OutfitCosts();
            foreach (var part in report.parts)
                if (state.Shows(part.renderer)) costs.parts.Add(part.renderer, part.triangles);
            foreach (var bone in report.physBones)
                if (state.Enables(bone.component)) costs.physBones.Add(bone.component);
            foreach (var part in report.root.GetComponentsInChildren<Renderer>(true))
            {
                if (!state.Shows(part)) continue;
                foreach (var material in state.Materials(part))
                {
                    if (material == null) continue;
                    if (!byMaterial.TryGetValue(material, out var textures))
                    {
                        textures = PerfTextures.Collect(Array.Empty<Renderer>(), new HashSet<Material> { material }).ToArray();
                        byMaterial.Add(material, textures);
                    }
                    foreach (var texture in textures) costs.textures.Add(texture.texture);
                }
            }
            return costs;
        }
    }
}

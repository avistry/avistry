using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The one way a recipe change is committed: Undo record, the change, the unsaved mark, compositor invalidation and the
    // history step. It also holds the layer-setting rules that the panel, the Layer menu and the AI helper share.
    // Not yet routed through it: InsertLayer, RemoveLayer, DuplicateLayer and MoveLayer (they also record the window and
    // do not add a history step), so the layers they add are only reported inside a BeginEditReport scope.
    partial class AvatarTextureWindow
    {
        [NonSerialized] readonly List<RecipeEditReport> _openReports = new List<RecipeEditReport>();

        /// <summary>
        /// Runs <paramref name="change"/> as one recipe edit named <paramref name="undoName"/>. With
        /// <paramref name="affectsImage"/> false the preview is not re-rendered (names, folds, settings). It records into the caller's current Undo group, so two commits in
        /// one event are one Ctrl+Z step. Reports the layers
        /// the change added or re-masked; <paramref name="remask"/> names a layer whose mask the change set on purpose.
        /// </summary>
        internal RecipeEditReport CommitRecipe(string undoName, bool affectsImage, Action change, Layer remask = null)
        {
            var report = RecipeEditReport.Begin(_recipe);
            Undo.RecordObject(_recipe, undoName);
            change();
            if (remask != null)
            {
                report.NoteRemasked(remask);
                foreach (var open in _openReports) open.NoteRemasked(remask);
            }
            RefreshEditedRecipe(affectsImage);
            RecordHistory();
            return report.Finish(_recipe);
        }

        // Collects what every recipe edit between Begin and End did, however it was made.
        internal RecipeEditReport BeginEditReport()
        {
            var report = RecipeEditReport.Begin(_recipe);
            _openReports.Add(report);
            return report;
        }

        internal RecipeEditReport EndEditReport(RecipeEditReport report)
        {
            if (report == null) return null;
            _openReports.Remove(report);
            return report.Finish(_recipe);
        }

        // Null when the layer's own settings may change; otherwise why not. A merged layer keeps its rendered settings.
        static string LayerSettingsProblem(Layer layer) =>
            layer is MixedMergeLayer ? Loc.T("Separate the merged layer to change its original settings.") : null;

        // Null when the opacity may change; otherwise why not. A gradient placed on the model must not grow into pixels it shares.
        string LayerOpacityProblem(Layer layer, float value)
        {
            if (!(layer is DrawnGradientLayer gradient) || !gradient.sceneProjection || value <= layer.opacity) return null;
            var candidate = gradient.CopyPlacement();
            candidate.opacity = value;
            return PlacedGradientAppearanceProblem(gradient, candidate);
        }

        internal string AutoLayerOpacityProblem(Layer layer, float value) => LayerOpacityProblem(layer, value);

        // False when the rules refused it (the person is told) or nothing changes.
        bool SetLayerOpacity(Layer layer, float value, string undoName)
        {
            string reason = LayerOpacityProblem(layer, value);
            if (reason != null) { ShowPlacedGradientProblem(reason); return false; }
            if (Mathf.Approximately(layer.opacity, value)) return false;
            CommitRecipe(undoName, true, () => layer.opacity = value);
            return true;
        }

        // Null when the layer may take this limit; otherwise why not.
        string LayerLimitProblem(Layer layer, MaskMode mode, bool invert, List<int> pieces, List<int> faceIds, string layout)
        {
            if (!(layer is DrawnGradientLayer placed) || !placed.sceneProjection || _uv == null || _comp == null) return null;
            var candidate = placed.CopyPlacement();
            candidate.SetLimit(mode, invert, pieces, faceIds, layout);
            if (_uv.PoseChanged()) _uv.RefreshPose();
            return SceneGradientOverlapProblem(candidate, _uv.AvatarRoot());
        }

        internal string AutoLayerLimitProblem(Layer layer, MaskMode mode, bool invert, List<int> pieces, List<int> faceIds, string layout) =>
            LayerLimitProblem(layer, mode, invert, pieces, faceIds, layout);
    }
}

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The layer row's right-click menu, Alt+click on the eye (show only this layer) and double-click to rename.
    partial class AvatarTextureWindow
    {
        sealed class LayerMenuItem
        {
            public string id, path, tip, why;
            public bool enabled = true, on, separatorBefore;
            public Action run;
        }

        const string RenameControl = "AvistryLayerRename";
        static readonly int[] LayerMenuOpacities = { 25, 50, 75, 100 };

        // Solo is not saved. The map only remembers the flags to put back, and is believed only while exactly the
        // soloed layer is still visible, so an Undo or a manual eye click quietly ends it.
        [NonSerialized] Dictionary<string, bool> _soloKept;
        [NonSerialized] string _soloLayerId, _renameLayerId;
        [NonSerialized] int _renameFocusFrames;

        bool SoloActive
        {
            get
            {
                if (_soloKept == null || _recipe == null) return false;
                Layer only = null;
                foreach (var layer in _recipe.layers)
                {
                    if (layer == null || !layer.enabled) continue;
                    if (only != null) return false;
                    only = layer;
                }
                return only != null && only.id == _soloLayerId;
            }
        }

        void ToggleLayerSolo(string id)
        {
            var layers = _recipe?.layers;
            if (layers == null || !layers.Exists(l => l != null && l.id == id)) return;
            EndStroke();
            bool restore = SoloActive && _soloLayerId == id;
            string name = restore ? "Show all layers" : "Show only this layer";
            Undo.RecordObject(_recipe, name);
            if (restore)
            {
                foreach (var layer in layers)
                    if (layer != null && _soloKept.TryGetValue(layer.id, out bool was)) layer.enabled = was;
                _soloKept = null;
                _soloLayerId = null;
            }
            else
            {
                // Moving the solo to another layer keeps the flags saved by the first one.
                if (!SoloActive)
                {
                    _soloKept = new Dictionary<string, bool>();
                    foreach (var layer in layers) if (layer != null) _soloKept[layer.id] = layer.enabled;
                }
                foreach (var layer in layers) if (layer != null) layer.enabled = layer.id == id;
                _soloLayerId = id;
            }
            MarkEdited();
        }

        void BeginRenameLayer(string id)
        {
            _renameLayerId = id;
            _renameFocusFrames = 3;
            Repaint();
        }

        void RenameLayer(string id, string text)
        {
            var layer = _recipe?.layers.Find(l => l != null && l.id == id);
            text = text?.Trim();
            if (layer == null || string.IsNullOrEmpty(text) || text == layer.name) return;
            Undo.RecordObject(_recipe, "Rename layer");
            layer.name = text;
            MarkEdited();
        }

        // Drawn instead of the name label while the layer is being renamed. What is drawn follows _renameLayerId, which
        // only changes from mouse input and after the field was drawn, so Layout and Repaint agree.
        void DrawLayerRenameField(Layer layer, Rect rect, ref Action pending)
        {
            GUI.SetNextControlName(RenameControl);
            string typed = EditorGUI.DelayedTextField(rect, layer.name);
            string id = layer.id;
            if (typed != layer.name)
            {
                pending = () => RenameLayer(id, typed);
                _renameLayerId = null;
                return;
            }
            if (Event.current.type != EventType.Repaint) return;
            if (_renameFocusFrames > 0) { EditorGUI.FocusTextInControl(RenameControl); _renameFocusFrames--; Repaint(); }
            else if (GUI.GetNameOfFocusedControl() != RenameControl) { _renameLayerId = null; Repaint(); }
        }

        void ShowLayerRowMenu(Layer layer)
        {
            var menu = new GenericMenu();
            FillLayerMenu(menu, layer);
            menu.ShowAsContext();
        }

        // The one layer menu: the Layer ⋯ in the header, the ⋯ on a row and the right-click all show this.
        void FillLayerMenu(GenericMenu menu, Layer layer)
        {
            if (layer == null || _recipe == null) return;
            string id = layer.id;
            if (layer is MixedMergeLayer mixed)
            {
                foreach (var item in LayerMenuItems(layer))
                {
                    if (item.id != "moveUp" && item.id != "moveDown" && item.id != "delete") continue;
                    AddLayerMenuItem(menu, item);
                }
                menu.AddSeparator("");
                menu.AddItem(new GUIContent(Loc.T("Separate layers"), Loc.T("Restore the editable layers this merge was made from.")), false, () =>
                {
                    if (this != null && _recipe != null && _recipe.layers.Contains(mixed)) SeparateMixedMerge(mixed);
                });
                return;
            }
            string clipType = EditorPrefs.GetString(LayerClipTypePref, "");
            string clipJson = EditorPrefs.GetString(LayerClipJsonPref, "");
            bool hasClip = clipType.Length > 0 && clipJson.Length > 0;
            bool sameType = hasClip && clipType == layer.GetType().Name;
            foreach (var item in LayerMenuItems(layer))
            {
                if (item.separatorBefore) menu.AddSeparator("");
                AddLayerMenuItem(menu, item);
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent(Loc.T("Copy settings"), Loc.T("Copy appearance settings to reuse on another layer of the same kind.")), false, () => CopyLayerSettings(id));
            if (sameType)
                menu.AddItem(new GUIContent(Loc.T("Paste settings"), Loc.T("Reuse the copied appearance. This layer keeps its placement, paint, masks, piece limits and channels.")), false, () => PasteLayerSettings(id));
            else
                menu.AddDisabledItem(new GUIContent(hasClip
                    ? Loc.F("Paste settings (copied a {0} layer; this is a {1} layer)", ClipTypeLabel(clipType), layer.TypeName)
                    : Loc.T("Paste settings (copy a layer's settings first)")));
        }

        static void AddLayerMenuItem(GenericMenu menu, LayerMenuItem item)
        {
            var run = item.run;
            if (item.enabled) menu.AddItem(new GUIContent(item.path, item.tip), item.on, () => run());
            else StudioGUI.AddItem(menu, item.path, false, item.why, null, item.on);
        }

        // Each entry looks the layer up again by id when it runs, and stops if the texture or the layers changed since
        // the menu opened.
        List<LayerMenuItem> LayerMenuItems(Layer layer)
        {
            var items = new List<LayerMenuItem>();
            string id = layer.id;
            var preview = _comp;
            var recipe = _recipe;
            int at = _recipe.layers.IndexOf(layer);

            LayerMenuItem Add(string key, string path, Action<int> act, bool enabled = true, bool on = false, string tip = null, bool separator = false, string why = null)
            {
                var item = new LayerMenuItem { id = key, path = path, tip = tip, why = why, enabled = enabled, on = on, separatorBefore = separator };
                item.run = () =>
                {
                    if (this == null) return;
                    if (_needsRebuild || _comp != preview || _recipe != recipe)
                    {
                        Toast(Loc.T("The texture or layers changed. Open the menu again."), MessageType.Info);
                        return;
                    }
                    int i = _recipe.layers.FindIndex(l => l != null && l.id == id);
                    if (i >= 0) act(i);
                };
                items.Add(item);
                return item;
            }

            Add("rename", Loc.T("Rename"), i => BeginRenameLayer(id), !(layer is MixedMergeLayer), tip: Loc.T("Or double-click the name."),
                why: Loc.T("A merged layer keeps its name"));
            Add("moveUp", Loc.T("Move up"), i => MoveLayer(i, 1), at >= 0 && CanMoveLayer(at, 1), tip: Loc.T("Move up (in front)"), why: Loc.T("Already in front"));
            Add("moveDown", Loc.T("Move down"), i => MoveLayer(i, -1), at >= 0 && CanMoveLayer(at, -1), tip: Loc.T("Move down (behind)"), why: Loc.T("Already at the back"));
            Add("duplicate", Loc.T("Duplicate"), i => DuplicateLayer(i), !(layer is MixedMergeLayer), why: Loc.T("A merged layer can't be duplicated"));
            Add("delete", Loc.T("Delete"), i => RemoveLayerConfirmed(i), tip: Loc.T("Ctrl+Z restores it."));
            if (layer is MixedMergeLayer) return items;

            bool belowIsPaint = at > 0 && _recipe.layers[at - 1] is PaintLayer;
            bool mergeable = layer is PaintLayer && belowIsPaint;
            Add("mergeDown", Loc.T("Merge down"), i => MergePaintDown(id), mergeable,
                tip: Loc.T("Combine this Paint layer with the Paint layer directly below."), separator: true,
                why: layer is PaintLayer ? Loc.T("Needs a Paint layer below") : Loc.T("Paint layers only"));
            bool canGroup = false;
            string groupLabel = Loc.T("Group with layer below");
            if (at > 0)
            {
                var (first, last) = LayerGroupBounds(_recipe.layers, at);
                if (first > 0 && _recipe.layers[first - 1] != null)
                {
                    canGroup = true;
                    int count = last - LayerGroupBounds(_recipe.layers, first - 1).first + 1;
                    if (count != 2) groupLabel = Loc.F("Group {0} neighbouring layers", count);
                }
            }
            Add("group", groupLabel, i => GroupWithLayerBelow(id), canGroup,
                tip: Loc.T("Keep these layers together in the list. Each layer keeps its settings, mask and blend."), why: Loc.T("Needs a layer below"));
            Add("combine", Loc.T("Combine…") + "/" + Loc.T("Preview merge from base…"), i => { _activeLayerId = id; StartMixedMergePreview(id); },
                at > 0 && _mixedMergePreview == null,
                tip: Loc.T("Render from the bottom layer through the selected layer. Layers above stay editable."),
                why: at > 0 ? Loc.T("A merge preview is open") : Loc.T("Needs a layer below"));

            bool canClip = at >= 0 && (layer.clipToBelow || ClipBaseOf(at) != null);
            Add("clip", Loc.T("Clip to layer below"), i => SetClipToBelow(_recipe.layers[i], !_recipe.layers[i].clipToBelow), canClip, layer.clipToBelow,
                Loc.T("Only show this layer where the layer under it shows."), true, Loc.T("Needs a layer below"));

            bool hasPieces = layer.maskMode == MaskMode.SelectedIslands && layer.islands != null && layer.islands.Count > 0;
            bool hasFaces = layer.maskMode == MaskMode.SelectedFaces && HasCurrentFaceLimit(layer);
            if (hasPieces || hasFaces)
                Add("selectPieces", Loc.T("Select its pieces"), i =>
                {
                    var target = _recipe.layers[i];
                    if (hasFaces) ApplyFaceSelection(target.faces, SelectOp.Replace);
                    else SetSelection(target.islands.FindAll(IsCurrentPiece));
                }, tip: Loc.T("Select the pieces this layer is limited to."), separator: true);
            bool hasSelection = _selection.Count > 0 || HasFaceSelection;
            Add("limitToSelection", Loc.T("Only on selected pieces"), i => CaptureSelection(_recipe.layers[i]), hasSelection, false,
                Loc.T("Limit this layer to the pieces selected now."), !hasPieces && !hasFaces, Loc.T("Select pieces first"));
            if (layer.maskMode != MaskMode.WholeTexture)
                Add("showEverywhere", Loc.T("Show on the whole texture"), i => AffectEverything(_recipe.layers[i]),
                    tip: Loc.T("Remove the piece limit from this layer."));

            foreach (int percent in LayerMenuOpacities)
            {
                int value = percent;
                Add("opacity" + value, Loc.T("Opacity") + "/" + value + "%", i => SetLayerOpacityFromMenu(_recipe.layers[i], value / 100f),
                    on: Mathf.Approximately(layer.opacity, value / 100f), separator: value == LayerMenuOpacities[0]);
            }
            if (Advanced && !layer.hasPaintMask)
            {
                Add("maskShow", Loc.T("Add mask") + "/" + Loc.T("Show everything (paint to hide parts)"), i => BeginMaskEditing(_recipe.layers[i], false), separator: true);
                Add("maskHide", Loc.T("Add mask") + "/" + Loc.T("Hide everything (paint to reveal parts)"), i => BeginMaskEditing(_recipe.layers[i], true));
            }
            if (Advanced && layer is PaintLayer paint && paint.strokes.Count > 0)
                Add("clearPaint", Loc.T("Clear all paint"), i =>
                {
                    if (!(_recipe.layers[i] is PaintLayer target)) return;
                    int cleared = target.strokes.Count;
                    ClearPaint(target);
                    ToastLayerUndo(Loc.F("Cleared {0} stroke(s) from “{1}”.", cleared, target.name));
                }, tip: Loc.T("Remove every brush stroke from this layer. Ctrl+Z restores them."), separator: true);
            return items;
        }

        void SetLayerOpacityFromMenu(Layer layer, float value)
        {
            if (layer is DrawnGradientLayer gradient && gradient.sceneProjection && value > layer.opacity)
            {
                var candidate = gradient.CopyPlacement();
                candidate.opacity = value;
                if (!ValidatePlacedGradientAppearance(gradient, candidate)) return;
            }
            if (Mathf.Approximately(layer.opacity, value)) return;
            Undo.RecordObject(_recipe, "Set layer opacity");
            layer.opacity = value;
            LearnLater(LearnEvents.LayerOpacity);
            MarkEdited();
        }
    }
}

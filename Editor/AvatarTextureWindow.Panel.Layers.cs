using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        static string LayerTypeLabel(string label) => label switch
        {
            "Paint (brush strokes)" => Loc.T("Paint (brush strokes)"),
            "Gradient Map (recolour, keeps shading)" => Loc.T("Gradient Map (recolour, keeps shading)"),
            "Colour Match (take another material's colours, keeps detail)" => Loc.T("Colour Match (take another material's colours, keeps detail)"),
            "Hue / Saturation / Lightness" => Loc.T("Hue / Saturation / Lightness"),
            "Recolour part (hue on some pieces, like 2 · Recolour › One piece at a time)" => Loc.T("Recolour part (hue on some pieces, like Recolour › Pieces)"),
            "Ombré Gradient (top → bottom)" => Loc.T("Ombré Gradient (top → bottom)"),
            "Gradient (line, circle or ellipse; drag it with the Gradient tool)" => Loc.T("Gradient (line, circle or ellipse; drag it with the Gradient tool)"),
            "Image ∕ sticker (place a picture on the texture)" => Loc.T("Image ∕ sticker (place a picture on the texture)"),
            "Solid Colour (tint)" => Loc.T("Solid Colour (tint)"),
            "Levels" => Loc.T("Levels"),
            "Correction/Brightness ∕ Contrast" => Loc.T("Brightness ∕ Contrast"),
            "Correction/Colour Balance" => Loc.T("Colour Balance"),
            "Correction/Tone Curve" => Loc.T("Tone Curve"),
            "Correction/Posterization" => Loc.T("Posterization"),
            "Correction/Invert colours" => Loc.T("Invert colours"),
            "Correction/Binarization (threshold)" => Loc.T("Binarization (threshold)"),
            _ => label,
        };

        static string LayerPresetLabel(string path) => path switch
        {
            "Colour/Recolour (keeps shading)" => Loc.T("Colour") + "/" + Loc.T("Recolour (keeps shading)"),
            "Colour/Desaturate" => Loc.T("Colour") + "/" + Loc.T("Desaturate"),
            "Colour/Pastel" => Loc.T("Colour") + "/" + Loc.T("Pastel"),
            "Colour/Vivid" => Loc.T("Colour") + "/" + Loc.T("Vivid"),
            "Colour/Warm tint" => Loc.T("Colour") + "/" + Loc.T("Warm tint"),
            "Colour/Cool tint" => Loc.T("Colour") + "/" + Loc.T("Cool tint"),
            "Colour/Hue shift +60°" => Loc.T("Colour") + "/" + Loc.T("Hue shift +60°"),
            "Tone/Brighten" => Loc.T("Tone") + "/" + Loc.T("Brighten"),
            "Tone/Darken" => Loc.T("Tone") + "/" + Loc.T("Darken"),
            "Tone/More contrast" => Loc.T("Tone") + "/" + Loc.T("More contrast"),
            "Tone/Faded (lift blacks)" => Loc.T("Tone") + "/" + Loc.T("Faded (lift blacks)"),
            "Mask textures/Invert" => Loc.T("Mask textures") + "/" + Loc.T("Invert"),
            "Mask textures/Stronger" => Loc.T("Mask textures") + "/" + Loc.T("Stronger"),
            "Mask textures/Weaker" => Loc.T("Mask textures") + "/" + Loc.T("Weaker"),
            "Mask textures/Softer edges" => Loc.T("Mask textures") + "/" + Loc.T("Softer edges"),
            "Hair/Ombré tips" => Loc.T("Hair") + "/" + Loc.T("Ombré tips"),
            "Hair/Dark roots" => Loc.T("Hair") + "/" + Loc.T("Dark roots"),
            "Hair/Bleached tips" => Loc.T("Hair") + "/" + Loc.T("Bleached tips"),
            "Hair/Two-tone (split colour)" => Loc.T("Hair") + "/" + Loc.T("Two-tone (split colour)"),
            "Hair/Galaxy" => Loc.T("Hair") + "/" + Loc.T("Galaxy"),
            "Hair/Pastel recolour" => Loc.T("Hair") + "/" + Loc.T("Pastel recolour"),
            _ => path,
        };

        void DrawLayersTab()
        {
            DrawLayerList();
            DrawSelectedLayerSettings();
        }

        void DrawSelectedLayerSettings()
        {
            if ((_revealSelectedGradient || _layerSettingsToReveal != null) && Event.current.type == EventType.Repaint)
            {
                if (_revealSelectedGradient || _activeLayerId == _layerSettingsToReveal)
                {
                    _panelScroll.y = GUILayoutUtility.GetLastRect().yMax;
                    Repaint();
                }
                _revealSelectedGradient = false;
                _layerSettingsToReveal = null;
            }
            if (_recipe.layers.Count == 0) return;
            Action pending = null;
            if (ActiveLayer != null) DrawActiveLayerSettings(ref pending);
            DrawMixedMergeDraft(ref pending);
            pending?.Invoke();
        }

        // Header, the open Tool card of this tab, the list and, when it is empty, one line and the way out of it.
        void DrawLayerList()
        {
            Action pending = null;
            DrawLayersHeader(ref pending);
            if (_tab == Tab.Layers) DrawToolCardSlot(Tab.Layers);
            if (SoloActive) StudioGUI.HintLine(Loc.T("Showing only one layer."), Loc.T("Alt+click its eye again to show them all."));
            if (_recipe.layers.Count == 0)
            {
                DrawEmptyLayers(ref pending);
                pending?.Invoke();
                return;
            }
            var list = EditorGUILayout.BeginVertical();
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(list, StudioGUI.ListBg);
            DrawGroupedLayerRows(ref pending);
            DrawBaseRow();
            EditorGUILayout.EndVertical();
            if (_recipe.layers.Count == 1) DrawAddAnotherLayer();
            pending?.Invoke();
        }

        static GUIStyle s_layerLink;
        static GUIStyle LayerLinkStyle => s_layerLink ??= new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = StudioGUI.InfoBlue }, hover = { textColor = StudioGUI.InfoBlue }, fontStyle = FontStyle.Normal };

        void DrawEmptyLayers(ref Action pending)
        {
            StudioGUI.HintLine(Loc.T("No layers yet. Painting adds one."), Loc.T("Your first brush stroke adds a Paint layer, or choose one from Add layer."));
            if (_selection.Count > 0) DrawLimitChip(PanelContentWidth, false);
            DrawAddLayerButton();
            if (!TabAvailable(Tab.Colour, out _)) return;
            var link = new GUIContent(Loc.T("Recolour instead"), Loc.T("Change the colours of a part without making layers by hand"));
            if (GUILayout.Button(link, LayerLinkStyle, GUILayout.ExpandWidth(false))) pending = () => SetTab(Tab.Colour);
        }

        void DrawAddAnotherLayer()
        {
            StudioGUI.HintLine(Loc.T("Add another layer to change the colours or paint more."));
            DrawAddLayerButton();
        }

        void DrawAddLayerButton() =>
            StudioGUI.MenuButton(new GUIContent(Loc.T("Add layer"), Loc.T("Add a layer above the selected one")), FillAddLayerMenu, null, GUILayout.ExpandWidth(false));

        void ShowAddLayerMenu() => BuildAddLayerMenu().ShowAsContext();

        GenericMenu BuildAddLayerMenu()
        {
            var menu = new GenericMenu();
            FillAddLayerMenu(menu);
            return menu;
        }

        void FillAddLayerMenu(GenericMenu menu)
        {
            var preview = _comp;
            var targetLayers = _recipe.layers;
            void RunOnTarget(Action action)
            {
                if (this == null) return;
                if (_needsRebuild || preview != _comp || !ReferenceEquals(_recipe?.layers, targetLayers))
                {
                    Toast(Loc.T("The texture or edit has changed. Open Add layer again."), MessageType.Info);
                    return;
                }
                action();
            }

            void AddType(string label, Func<Layer> create, Layer sample)
            {
                var content = new GUIContent(NoSubmenu(LayerTypeLabel(label)));
                if (sample is ColourMatchLayer)
                {
                    if (CanAddColourMatchLayer(out var why))
                        menu.AddItem(content, false, () => RunOnTarget(() => AddLayerFromMenu(AddColourMatchLayer)));
                    else menu.AddDisabledItem(new GUIContent(Loc.T("Colour Match (colour textures only)"), why));
                    return;
                }

                menu.AddItem(content, false, () => RunOnTarget(() => AddLayerFromMenu(() =>
                {
                    InsertLayer(create());
                    if (sample is PaintLayer) SetTab(Tab.Paint);
                })));
            }

            var types = TextureRecipe.LayerTypes.Select(type => (type.label, type.create, sample: type.create())).ToArray();
            bool IsContent(Layer layer) => layer is PaintLayer || layer is DrawnGradientLayer || layer is ImageLayer;
            foreach (var (label, create, sample) in types.Where(type => IsContent(type.sample)))
                AddType(label, create, sample);
            menu.AddSeparator("");
            foreach (var (label, create, sample) in types.Where(type => !IsContent(type.sample)))
                if (Advanced || sample is GradientMapLayer || sample is HslLayer || sample is SolidColorLayer ||
                    sample is ColourMatchLayer || sample is BrightnessContrastLayer)
                    AddType(label, create, sample);

            if (Advanced)
            {
                menu.AddSeparator("");
                if (CurrentSlot != null && CurrentSlot.role == TextureRole.Color)
                {
                    Action bake = OnMapTarget(CurrentSlot, BakeAmbientOcclusion);
                    menu.AddItem(new GUIContent(Loc.T("Ambient occlusion (bake shading in creases)")), false, () => RunOnTarget(bake));
                }
                else menu.AddDisabledItem(new GUIContent(Loc.T("Ambient occlusion (colour textures only)")));

                menu.AddSeparator("");
                menu.AddItem(new GUIContent(Loc.T("Templates…"), Loc.T("Choose a ready-made template or save your reusable layers.")), false,
                    () => RunOnTarget(() => { _templatesRequested = true; Repaint(); }));
                if (_material != null && EmptyMasks().Count > 0)
                    menu.AddItem(new GUIContent(Loc.T("Shader mask texture…"), Loc.T("Add a mask texture for a shader effect, then paint it. For a layer mask, use Layer ⋯ › Add mask.")), false,
                        () => RunOnTarget(() => OpenToolCard(ToolCard.Mask)));
                if (_material != null && Decals().Count > 0)
                    menu.AddItem(new GUIContent(Loc.T("From shader decal…"), Loc.T("Flatten a decal the shader draws into an Image layer.")), false,
                        () => RunOnTarget(() => OpenToolCard(ToolCard.Decals)));
            }
        }

        void AddLayerFromMenu(Action add)
        {
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Add layer");
            add();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
        }

        void RemoveLayerConfirmed(int i)
        {
            var layers = _recipe.layers;
            if (i < 0 || i >= layers.Count) return;
            var l = layers[i];
            string below = i > 0 ? layers[i - 1]?.id : null;
            string above = i + 1 < layers.Count ? layers[i + 1]?.id : null;
            var renderer = _renderer;
            var material = _material;
            var texture = CurrentSlot?.texture;
            RemoveLayer(i);
            // Strokes and merged source layers are not kept for Restore layer, so these take Unity's Undo instead.
            if (l is PaintLayer || l is MixedMergeLayer)
            {
                ToastLayerUndo(Msg.M10Deleted(l.name));
                return;
            }
            Toast(Msg.M10Deleted(l.name), MessageType.Info, 6f, Loc.T("Restore layer"), () =>
            {
                if (_needsRebuild || _renderer != renderer || _material != material || CurrentSlot?.texture != texture ||
                    !ReferenceEquals(_recipe.layers, layers))
                {
                    Toast(Loc.T("This layer is no longer available to restore."), MessageType.Info);
                    return;
                }
                RestoreDeletedLayer(l, i, below, above);
            });
        }

        void RestoreDeletedLayer(Layer layer, int index, string below, string above)
        {
            var layers = _recipe.layers;
            if (layers.Exists(item => item?.id == layer.id)) return;
            EndStroke();
            int lower = below == null ? -1 : layers.FindIndex(item => item?.id == below);
            int upper = above == null ? -1 : layers.FindIndex(item => item?.id == above);
            int insertion = lower >= 0 ? lower + 1 : upper >= 0 ? upper : Mathf.Min(index, layers.Count);
            string undoName = Loc.T("Restore layer");
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            Undo.RecordObject(_recipe, undoName);
            Undo.RecordObject(this, undoName);
            var belowLayer = insertion > 0 ? layers[insertion - 1] : null;
            var aboveLayer = insertion < layers.Count ? layers[insertion] : null;
            if (SameLayerGroup(belowLayer, aboveLayer)) CopyLayerGroup(belowLayer, layer);
            else if (!SameLayerGroup(layer, belowLayer) && !SameLayerGroup(layer, aboveLayer)) CopyLayerGroup(null, layer);
            layers.Insert(insertion, layer);
            _activeLayerId = layer.id;
            MarkEdited();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
        }

        // [eye][type chip][name][opacity %][⋯]. Clicking selects only; the eye, the paint-mask shortcut and ⋯ keep their
        // own hit areas. The blend name is in the tooltip, and ⋯ is the same menu as right-click.
        void DrawLayerRow(int i, int visualIndex, ref Action pending, float indent = 0f)
        {
            var l = _recipe.layers[i];
            if (l == null) return;
            var e = Event.current;
            var r = GUILayoutUtility.GetRect(0, 24, GUILayout.ExpandWidth(true));
            r.xMin += indent;
            bool active = l.id == _activeLayerId;
            if (e.type == EventType.Repaint)
            {
                if (active) EditorGUI.DrawRect(r, StudioGUI.RowActive);
                else if (visualIndex % 2 == 1) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
            }

            var eye = new Rect(r.x + 4, r.y + 3, 18, 18);
            var chip = new Rect(eye.xMax + 4, r.y + 6, 12, 12);
            var layer = l;
            var overflow = new Rect(r.xMax - 24f, r.y, 24f, r.height);
            float maskW = l.hasPaintMask ? 22f : 0f;
            string fullInfo = l is MixedMergeLayer ? l.TypeName :
                (l is PaintLayer p ? (p.strokes.Count == 1 ? Loc.T("1 stroke") : Loc.F("{0} strokes", p.strokes.Count)) + " · " : "") + $"{l.blend} {l.opacity * 100f:0}%";
            var blockedBy = BlockedClipBase(l, i);
            // Opacity shows only when it is not 100%; the scope and recolour markers are in the tooltip.
            string flags = blockedBy != null ? "⚠ " : "";
            string info = flags + (l is MixedMergeLayer || l.opacity >= 0.995f ? "" : $"{l.opacity * 100f:0}%");
            float infoW = info.Length == 0 ? 0f : Mathf.Min(StudioGUI.MiniRight.CalcSize(new GUIContent(info)).x + 4f, r.width * 0.5f);
            var infoRect = new Rect(overflow.x - maskW - infoW, r.y, infoW, r.height);
            bool byHelper = AgentLive.Marked("layer", l.id);
            bool locked = LayerHandsOff(l);
            float aiW = (byHelper ? 22f : 0f) + (locked ? 30f : 0f);
            var nameRect = new Rect(chip.xMax + 6, r.y, Mathf.Max(20, infoRect.x - 4 - aiW - (chip.xMax + 6)), r.height);
            if (byHelper) StudioGUI.AiChip(new Rect(infoRect.x - aiW, r.y + 6f, 18f, 12f));
            if (locked) DrawHandsOffChip(new Rect(infoRect.x - (locked ? 28f : 0f), r.y + 6f, 26f, 12f));

            var eyeIcon = StudioGUI.Icon(l.enabled ? "scenevis_visible_hover" : "scenevis_hidden_hover", l.enabled ? "" : "–", l.enabled ? Loc.T("Hide layer") : Loc.T("Show layer"));
            eyeIcon = new GUIContent(eyeIcon) { tooltip = eyeIcon.tooltip + "\n" + Loc.T("Alt+click: show only this layer") };
            if (GUI.Button(eye, eyeIcon, GUIStyle.none))
            {
                if (e.alt) pending = () => ToggleLayerSolo(layer.id);
                else pending = () => { Undo.RecordObject(_recipe, "Toggle layer"); layer.enabled = !layer.enabled; MarkEdited(); };
            }

            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(chip, StudioGUI.HeaderLine);
                EditorGUI.DrawRect(new Rect(chip.x + 1, chip.y + 1, chip.width - 2, chip.height - 2), StudioGUI.LayerChip(l));
            }
            string clipTip = blockedBy != null ? " · " + ClipBlockedText(blockedBy)
                : l.clipToBelow ? " · " + Loc.T("clipped to the layer below") : "";
            if (_renameLayerId == l.id && !(l is MixedMergeLayer))
                DrawLayerRenameField(l, new Rect(nameRect.x, nameRect.y + 2f, nameRect.width, nameRect.height - 4f), ref pending);
            else
            {
                string rowTip = l is MixedMergeLayer ? l.TypeName
                    : l.TypeName + clipTip + "\n" + fullInfo + "\n" + Loc.T("Double-click to rename. ⋯ or right-click for more.");
                GUI.Label(nameRect, new GUIContent(StudioGUI.Fit((l.clipToBelow ? "↳ " : "") + LayerDisplayName(l), StudioGUI.RowLabel, nameRect.width), rowTip),
                    l.enabled && blockedBy == null ? StudioGUI.RowLabel : StudioGUI.RowLabelDisabled);
            }
            string scope = l.maskMode == MaskMode.SelectedFaces ? Loc.F("Limited to {0} face(s)", l.faces?.Count ?? 0)
                : l.maskMode == MaskMode.SelectedIslands ? Loc.F("Only shows on {0} piece(s)", l.islands.Count) : Loc.T("Whole texture");
            string infoTip = scope + (l.hasPaintMask ? " · " + Loc.T("has a painted layer mask") : "") + (l is RecolourPartLayer ? " · " + Loc.T("Made in Recolour › Pieces; edit it there") : "");
            if (info.Length > 0) GUI.Label(infoRect, new GUIContent(info, infoTip + clipTip + " · " + fullInfo), StudioGUI.MiniRight);
            if (l.hasPaintMask) DrawLayerMaskShortcut(l, new Rect(overflow.x - maskW + 1f, r.y + 3, 20, 18), ref pending);
            StudioGUI.OverflowButton(overflow, menu => { _activeLayerId = layer.id; FillLayerMenu(menu, layer); AddLayerHandsOffItem(menu, layer); });

            HandleLayerDrag(l, r, ref pending);
            if (e.type == EventType.MouseDown && e.button == 0 && e.clickCount == 2 && nameRect.Contains(e.mousePosition) && !(l is MixedMergeLayer))
            {
                _activeLayerId = l.id;
                BeginRenameLayer(l.id);
                e.Use();
            }
            else if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition))
            {
                _activeLayerId = l.id;
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseDown && e.button == 1 && r.Contains(e.mousePosition))
            {
                _activeLayerId = l.id;
                e.Use();
                var rowMenu = new GenericMenu();
                FillLayerMenu(rowMenu, l);
                AddLayerHandsOffItem(rowMenu, l);
                rowMenu.ShowAsContext();
                Repaint();
            }
        }

        const string LayerClipTypePref = "AvatarTextureStudio.LayerClip.Type";
        const string LayerClipJsonPref = "AvatarTextureStudio.LayerClip.Json";

        static string ClipTypeLabel(string typeName) => typeName.EndsWith("Layer") ? typeName.Substring(0, typeName.Length - 5) : typeName;

        void CopyLayerSettings(string id)
        {
            var layer = _recipe.layers.Find(x => x != null && x.id == id);
            if (layer == null) return;
            EditorPrefs.SetString(LayerClipTypePref, layer.GetType().Name);
            var copy = (Layer)Activator.CreateInstance(layer.GetType());
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(layer), copy);
            copy.maskStrokes = new List<PaintStroke>();
            CopyLayerGroup(null, copy);
            if (copy is PaintLayer cp) cp.strokes = new List<PaintStroke>();
            string json = JsonUtility.ToJson(copy);
            EditorPrefs.SetString(LayerClipJsonPref, json);
            _advancedLayerSource = (json, _renderer != null ? _renderer.name : null);
            Toast(Loc.F("Copied the settings of “{0}”. Right-click another {1} layer to paste them.", layer.name, layer.TypeName), MessageType.Info, 4f);
        }

        void PasteLayerSettings(string id)
        {
            int i = _recipe.layers.FindIndex(x => x != null && x.id == id);
            if (i < 0) return;
            var target = _recipe.layers[i];
            string json = EditorPrefs.GetString(LayerClipJsonPref, "");
            if (EditorPrefs.GetString(LayerClipTypePref, "") != target.GetType().Name || json.Length == 0) return;
            var merged = ReadCopiedLayer(json, target.GetType());
            if (merged == null) { Toast(Loc.T("Couldn't read the copied settings. Copy them again."), MessageType.Warning, 5f); return; }
            ApplyCopiedLayerSettings(target, merged, true, true);
        }

        static Layer ReadCopiedLayer(string json, Type type)
        {
            if (string.IsNullOrEmpty(json) || type == null || type.IsAbstract || !type.IsSubclassOf(typeof(Layer))) return null;
            try { return JsonUtility.FromJson(json, type) as Layer; }
            catch (ArgumentException) { return null; }
        }

        void ApplyCopiedLayerSettings(Layer target, Layer copied, bool typeSettings, bool appearance)
        {
            if (target is MixedMergeLayer) return;
            int i = _recipe?.layers.IndexOf(target) ?? -1;
            if (_needsRebuild || i < 0 || target.GetType() != copied.GetType() || (!typeSettings && !appearance)) return;

            EndStroke();
            if (typeSettings) KeepLayerScope(target, copied);
            const string undoName = "Paste layer settings";
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            Undo.RecordObjects(new UnityEngine.Object[] { _recipe, this }, undoName);
            if (typeSettings)
            {
                if (!appearance)
                {
                    copied.opacity = target.opacity;
                    copied.blend = target.blend;
                    copied.additionalBlends = target.additionalBlends;
                }
                _recipe.layers[i] = copied;
            }
            else
            {
                target.opacity = copied.opacity;
                target.blend = copied.blend;
                target.additionalBlends = copied.additionalBlends;
            }
            _activeLayerId = target.id;
            MarkEdited();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Toast(Loc.F("Pasted the copied settings onto “{0}”. Ctrl+Z undoes it.", target.name), MessageType.Info, 4f, Undo.GetCurrentGroup());
        }

        static void KeepLayerScope(Layer target, Layer merged)
        {
            merged.id = target.id;
            merged.name = target.name;
            merged.enabled = target.enabled;
            merged.clipToBelow = target.clipToBelow;
            CopyLayerGroup(target, merged);
            merged.expanded = target.expanded;
            merged.maskMode = target.maskMode;
            merged.islands = target.islands;
            merged.faces = target.faces;
            merged.faceLayout = target.faceLayout;
            merged.invertMask = target.invertMask;
            merged.hasPaintMask = target.hasPaintMask;
            merged.paintMaskStartsHidden = target.paintMaskStartsHidden;
            merged.maskStrokes = target.maskStrokes;
            merged.chR = target.chR;
            merged.chG = target.chG;
            merged.chB = target.chB;
            merged.chA = target.chA;

            switch (target)
            {
                case PaintLayer paint:
                    ((PaintLayer)merged).strokes = paint.strokes;
                    break;
                case DrawnGradientLayer gradient:
                    var placed = (DrawnGradientLayer)merged;
                    placed.start = gradient.start;
                    placed.end = gradient.end;
                    placed.sceneProjection = gradient.sceneProjection;
                    placed.sceneStart = gradient.sceneStart;
                    placed.sceneEnd = gradient.sceneEnd;
                    placed.sceneNormal = gradient.sceneNormal;
                    placed.sceneAxis = gradient.sceneAxis;
                    placed.sceneAcross = gradient.sceneAcross;
                    break;
                case ImageLayer image:
                    var picture = (ImageLayer)merged;
                    picture.image = image.image;
                    picture.mask = image.mask;
                    picture.missingPackImage = image.missingPackImage;
                    picture.missingPackMask = image.missingPackMask;
                    picture.maskChannel = image.maskChannel;
                    picture.position = image.position;
                    picture.size = image.size;
                    picture.rotation = image.rotation;
                    picture.tiled = image.tiled;
                    picture.copy = image.copy;
                    picture.imageST = image.imageST;
                    picture.generated = image.generated;
                    picture.flattenedFrom = image.flattenedFrom;
                    picture.offFloats = image.offFloats;
                    picture.offKeywords = image.offKeywords;
                    break;
                case ColourMatchLayer match:
                    var sameSource = (ColourMatchLayer)merged;
                    sameSource.source = match.source;
                    sameSource.sourceTexture = match.sourceTexture;
                    sameSource.useTexture = match.useTexture;
                    sameSource.from = match.from;
                    sameSource.to = match.to;
                    break;
                case RecolourPartLayer part:
                    var recoloured = (RecolourPartLayer)merged;
                    bool modeChanged = recoloured.partMode != part.partMode;
                    bool tintChanged = recoloured.IsTint &&
                        (recoloured.tintColour != part.tintColour || !Mathf.Approximately(recoloured.tintStrength, part.tintStrength));
                    recoloured.modeChosen = part.modeChosen || modeChanged || tintChanged;
                    recoloured.autoTinted = !modeChanged && part.autoTinted;
                    recoloured.swatch = part.swatch;
                    break;
            }
        }

        void EditPartInColour(RecolourPartLayer part)
        {
            if (part == null) return;
            SetTab(Tab.Colour);
            if (_tab != Tab.Colour) return;
            if (!ByPart) EnterByPart();
            SelectPart(part);
        }

        void DrawBaseRow()
        {
            var r = GUILayoutUtility.GetRect(0, 24, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), StudioGUI.HeaderLine);
            var tex = CurrentSlot?.texture;
            if (tex != null) GUI.DrawTexture(new Rect(r.x + 26, r.y + 5, 14, 14), tex, ScaleMode.ScaleToFit);
            var baseRect = new Rect(r.x + 46, r.y, r.width - 50, r.height);
            string tip = Loc.T("The source texture (original, never changed).");
            GUI.Label(baseRect, new GUIContent(Loc.T("Original texture"), tex != null ? tex.name + "\n" + tip : tip), StudioGUI.RowLabelDisabled);
        }

        [SerializeField] bool _foldLayerWhere;
        [SerializeField] string _layerLimitTargetId;
        [SerializeField] bool _layerLimitUsesFaces;

        // One card for the selected layer. Collapsed it still shows Blend and Opacity; a click on a row never opens it.
        void DrawActiveLayerSettings(ref Action pending)
        {
            int i = ActiveIndex;
            var layer = _recipe.layers[i];
            if (layer is MixedMergeLayer mixed)
            {
                DrawMixedMergeSettings(mixed, ref pending);
                return;
            }
            StudioGUI.Card(ref _openLayerSettings, LayerDisplayName(layer), "", "layer");
            StudioGUI.Count("layers.settingsJump", GUILayoutUtility.GetLastRect());
            var blockedBy = BlockedClipBase(layer, i);
            if (blockedBy != null)
            {
                StudioGUI.Count("layers.releaseClipping");
                if (StudioGUI.Banner(StudioGUI.BannerKind.Problem, ClipBlockedText(blockedBy), Loc.T("Release clipping")))
                    pending = () => SetClipToBelow(layer, false);
            }
            DrawBlendOpacityRow(layer);
            if (_openLayerSettings)
            {
                DrawLayerBody(i, layer, ref pending);
                DrawMaskAndLimit(i, layer, ref pending);
            }
            StudioGUI.EndCard();
        }

        [NonSerialized] Vector2 _blendScroll;

        static string BlendLabel(BlendMode mode) => ObjectNames.NicifyVariableName(mode.ToString());

        void DrawBlendOpacityRow(Layer layer)
        {
            float o = layer.opacity;
            bool changed;
            {
                var row = GUILayoutUtility.GetRect(0, 24f, GUILayout.ExpandWidth(true));
                int extra = layer.additionalBlends?.Count ?? 0;
                var blend = new GUIContent(BlendLabel(layer.blend) + (extra > 0 ? " +" + extra : ""),
                    Loc.T("How this layer mixes with what's below (Normal, Multiply, Color…)"));
                float blendW = Mathf.Min(104f, PanelContentWidth * 0.34f);
                var lb = new Rect(row.x, row.y + 3f, 46f, 18f);
                GUI.Label(lb, Loc.T("Blend"), EditorStyles.miniLabel);
                var br = new Rect(lb.xMax, row.y + 2f, blendW, 20f);
                StudioGUI.Count("layers.blend", br);
                if (EditorGUI.DropdownButton(br, blend, FocusType.Keyboard, EditorStyles.miniPullDown))
                {
                    string id = layer.id;
                    StudioGUI.Popover(br, new Vector2(Advanced ? 300f : 200f, Advanced ? 360f : 120f), area => DrawBlendPopover(id), this);
                }
                var ol = new Rect(br.xMax + 6f, row.y + 3f, 48f, 18f);
                GUI.Label(ol, Loc.T("Opacity"), EditorStyles.miniLabel);
                var rect = new Rect(ol.xMax, row.y + 3f, Mathf.Max(40f, row.xMax - ol.xMax), 18f);
                StudioGUI.Count("layers.opacity", rect);
                EditorGUI.BeginChangeCheck();
                o = EditorGUI.Slider(rect, GUIContent.none, layer.opacity * 100f, 0f, 100f) / 100f;
                changed = EditorGUI.EndChangeCheck();
                StudioGUI.TipOver(rect, layer is ColourMatchLayer ? Loc.T("Match strength: mix this match with the layers below.") : Loc.T("Layer opacity"));
            }
            if (!changed) return;
            if (SetLayerOpacity(layer, o, "Edit layer")) LearnLater(LearnEvents.LayerOpacity);
        }

        void SetLayerBlend(Layer layer, BlendMode mode)
        {
            if (layer.blend == mode) return;
            Undo.RecordObject(_recipe, "Edit layer");
            LearnLater(LearnEvents.LayerBlend);
            layer.blend = mode;
            MarkEdited();
        }

        // The Blend popup: the blend itself and, with More options, the extra blends that run after it.
        void DrawBlendPopover(string layerId)
        {
            var layer = _recipe?.layers.Find(x => x != null && x.id == layerId);
            if (layer == null)
            {
                GUILayout.Label(Loc.T("This layer is no longer available."), EditorStyles.miniLabel);
                return;
            }
            _blendScroll = EditorGUILayout.BeginScrollView(_blendScroll);
            var modes = AllBlendModes;
            if (!Advanced)
            {
                var list = new List<BlendMode>(SimpleBlendModes);
                if (!list.Contains(layer.blend)) list.Add(layer.blend);
                modes = list.ToArray();
            }
            int columns = Advanced ? 2 : 1;
            for (int n = 0; n < modes.Length; n += columns)
            {
                using (new EditorGUILayout.HorizontalScope())
                    for (int c = 0; c < columns; c++)
                    {
                        if (n + c >= modes.Length) { GUILayout.FlexibleSpace(); continue; }
                        var mode = modes[n + c];
                        bool on = layer.blend == mode;
                        if (GUILayout.Toggle(on, BlendLabel(mode), EditorStyles.miniButton) && !on) SetLayerBlend(layer, mode);
                    }
            }
            if (Advanced) DrawAdditionalBlends(layer);
            EditorGUILayout.EndScrollView();
        }

        void DrawLayerBody(int i, Layer layer, ref Action pending)
        {
            if (layer is RecolourPartLayer partLayer)
            {
                StudioGUI.HintLine(Loc.T("Made in Recolour › Pieces."), Loc.T("This layer was made in Recolour › Pieces. Edit it there."));
                StudioGUI.Count("layers.editPart");
                if (GUILayout.Button(new GUIContent(Loc.T("Edit in Recolour"), Loc.T("Opens Recolour › Pieces with this part chosen")), EditorStyles.miniButton))
                    pending = () => EditPartInColour(partLayer);
            }
            else if (layer is PaintLayer pl)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent(Loc.F("{0} stroke(s)", pl.strokes.Count), Loc.T("Ctrl+Z undoes the last stroke")), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (_tool != Tool.Paint) StudioGUI.Count("layers.paintOn");
                    if (_tool != Tool.Paint && GUILayout.Button(StudioGUI.Icon("Grid.PaintTool", Loc.T(" Paint"), Loc.T("Paint on this layer (B)")), EditorStyles.miniButton))
                        pending = () => SetTab(Tab.Paint);
                }
            }
            else if (layer is ColourMatchLayer cml) DrawColourMatchSettings(cml, ref pending);
            else if (layer is HslLayer hl) DrawHslSettings(hl, ref pending);
            else if (layer is DrawnGradientLayer gradient) DrawSelectedGradientSettings(gradient);
            else
            {
                if (SelectedImage == layer)
                    StudioGUI.HintLine(Loc.T("Drag the dot, a corner or the circle on the texture."),
                        Loc.T("On the texture, drag the middle dot to move, a corner to resize, or the circle to rotate. Hold Shift to keep the proportions while resizing."));
                StudioGUI.Count("layers.fields");
                DrawTypeSpecificFields(i, layer);
            }
        }

        // Closed unless asked for. It belongs to More options; in the simple view only a hint that opens it shows it.
        void DrawMaskAndLimit(int i, Layer layer, ref Action pending)
        {
            if (!Advanced && !_foldLayerWhere) return;

            var inUse = new List<string>();
            if (layer.maskMode == MaskMode.SelectedIslands) inUse.Add(layer.invertMask ? Loc.T("all but some pieces") : Loc.T("some pieces"));
            if (layer.maskMode == MaskMode.SelectedFaces) inUse.Add(layer.invertMask ? Loc.T("all but some faces") : Loc.T("some faces"));
            if (layer.hasPaintMask) inUse.Add(Loc.T("mask"));
            if (layer.clipToBelow) inUse.Add(Loc.T("clipped"));
            if (!layer.chR || !layer.chG || !layer.chB || layer.chA) inUse.Add(Loc.T("channels"));
            string title = inUse.Count == 0 ? Loc.T("Mask and limit") : Loc.F("Mask and limit: {0}", string.Join(", ", inUse));
            InfoRow("layers.showsOn", "island", () => _foldLayerWhere = StudioGUI.Foldout(_foldLayerWhere, new GUIContent(title,
                Loc.T("Limit this layer to selected pieces or faces, paint a mask, or clip it to the layer below."))));
            if (!_foldLayerWhere) return;

            DrawLayerLimit(layer, ref pending);
            if (layer is PaintLayer paint && layer.maskMode == MaskMode.WholeTexture) DrawPaintLayerLimitActions(paint);
            DrawLayerMaskControls(layer, ref pending);
            DrawClipControls(i, layer, ref pending);
            DrawChannelSwitches(layer, ref pending);
        }

        void DrawLayerLimit(Layer layer, ref Action pending)
        {
            EditorGUI.BeginChangeCheck();
            StudioGUI.Count("layers.limit");
            var m = (MaskMode)StudioGUI.Segmented((int)layer.maskMode, new[]
            {
                new GUIContent(Loc.T("Everything"), Loc.T("Shows on the whole texture")),
                new GUIContent(Loc.T("Some pieces"), Loc.T("Shows only on chosen pieces")),
                new GUIContent(Loc.T("Some faces"), Loc.T("Shows only on chosen faces")),
            }, null, 20f);
            bool hasCurrentPieces = _selection.Exists(IsCurrentPiece);
            int savedPieceCount = layer.islands.Count(IsCurrentPiece);
            if (m == MaskMode.SelectedIslands && layer.maskMode != m && savedPieceCount == 0 && !hasCurrentPieces)
            {
                m = layer.maskMode;
                pending = () => PickPiecesForLayer(layer);
            }
            bool savedFaces = HasCurrentFaceLimit(layer);
            if (m == MaskMode.SelectedFaces && layer.maskMode != m && !savedFaces && !HasFaceSelection)
            {
                m = layer.maskMode;
                pending = () => PickFacesForLayer(layer);
            }
            bool inv = m == layer.maskMode ? layer.invertMask : m == MaskMode.SelectedIslands && LayerLimitExcludesSelection(layer);
            if (m == MaskMode.SelectedIslands)
            {
                StudioGUI.Count("layers.useSelection");
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Loc.F("{0} piece(s)", savedPieceCount), EditorStyles.miniLabel, GUILayout.MinWidth(10));
                    GUILayout.FlexibleSpace();
                    var use = hasCurrentPieces
                        ? new GUIContent(inv ? ExcludeSelectionLabel(false) : Loc.T("Use selection"), Loc.T("Replace with the pieces selected now"))
                        : new GUIContent(Loc.T("Pick pieces…"));
                    if (GUILayout.Button(use, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        pending = () => UsePiecesForLayer(layer);
                }
                StudioGUI.Count("layers.invertLimit");
                inv = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Everything except them"), inv
                    ? Loc.T("This layer shows everywhere except on these pieces, whatever you paint.")
                    : Loc.T("This layer only shows on these pieces, whatever you paint.")), inv);
            }
            else if (m == MaskMode.SelectedFaces)
            {
                StudioGUI.Count("layers.useSelection");
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Loc.F("{0} face(s)", savedFaces ? layer.faces.Count : 0), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    bool hasFaces = HasSelectionForLayerLimit(true);
                    if (GUILayout.Button(hasFaces ? (inv ? ExcludeSelectionLabel(true) : Loc.T("Use selection")) : Loc.T("Pick faces…"),
                        EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        pending = () =>
                        {
                            if (hasFaces) CaptureLayerLimitSelection(layer, true, LayerLimitExcludesSelection(layer));
                            else PickFacesForLayer(layer);
                        };
                }
                if (!savedFaces)
                    StudioGUI.HintLine(Loc.T("This face limit does not match the current UV mesh."), Loc.T("Pick new faces or choose Everything."));
                StudioGUI.Count("layers.invertLimit");
                inv = EditorGUILayout.ToggleLeft(Loc.T("Everything except them"), inv);
            }
            if (EditorGUI.EndChangeCheck() && (m != layer.maskMode || inv != layer.invertMask))
            {
                bool useSelection = m != layer.maskMode && (m == MaskMode.SelectedIslands && savedPieceCount == 0 ||
                    m == MaskMode.SelectedFaces && !savedFaces);
                if (TryPlanLayerLimit(layer, m, inv, useSelection, out var apply))
                    CommitLayerLimit(layer, apply, "Edit layer");
            }
        }

        // Show me / Learn reveals: open the Layers tab, then whatever fold or Tool card holds the control.
        partial void RevealInLayersCore(string id, ref bool handled)
        {
            if (string.IsNullOrEmpty(id)) return;
            switch (id)
            {
                case "masks.add":
                case "masks.rows":
                case "masks.foldout":
                    OpenToolCard(ToolCard.Mask);
                    handled = true;
                    return;
                case "maps.decalFlatten":
                case "maps.decalsFoldout":
                    OpenToolCard(ToolCard.Decals);
                    handled = true;
                    return;
            }
            bool always = id == "layers.list" || id == "layers.start" || id == "layers.toolbar" || id == "paint.gradientMap" ||
                id == "paint.templates" || id == "layers.blend" || id == "layers.opacity" || id == "layers.mergeDown" ||
                id == "layers.groupDown" || id == "layers.mixedMergePreview" || id == "layers.combine" || id == "layers.groupHeader" ||
                id == "layers.ungroup" || id == "layers.maskShortcut";
            bool inMaskAndLimit = id == "layers.showsOn" || id == "layers.limit" || id == "layers.useSelection" || id == "layers.invertLimit" ||
                id == "layers.clip" || id == "layers.hideMask" || id == "layers.releaseClipping" || id == "masks.channels" || id == "masks.turnAllOn";
            bool inCard = id == "layers.settingsJump" || id == "layers.fields" || id == "layers.editPart" || id == "layers.paintOn" ||
                id.StartsWith("layers.hsl", StringComparison.Ordinal) || id.StartsWith("layers.match", StringComparison.Ordinal) ||
                id.StartsWith("layers.mixedMerge", StringComparison.Ordinal);
            if (!always && !inMaskAndLimit && !inCard) return;

            if (_tab != Tab.Layers) SetTab(Tab.Layers);
            if (always) { handled = true; return; }
            if (ActiveLayer == null) { handled = true; return; }
            _openLayerSettings = true;
            if (inMaskAndLimit) _foldLayerWhere = true;
            _layerSettingsToReveal = _activeLayerId;
            handled = true;
        }

        void UsePiecesForLayer(Layer layer)
        {
            if (HasSelectionForLayerLimit(false)) CaptureLayerLimitSelection(layer, false, LayerLimitExcludesSelection(layer));
            else PickPiecesForLayer(layer);
        }

        bool IsCurrentPiece(int id) => _uv != null && id >= 0 && id < _uv.islandCount;

        void PickPiecesForLayer(Layer layer) => PickLayerLimit(layer, FaceSelectionTool ? SelectMode.Click : _selectMode);

        void PickFacesForLayer(Layer layer) => PickLayerLimit(layer, SelectMode.Face);

        void PickLayerLimit(Layer layer, SelectMode mode)
        {
            if (_uv == null)
            {
                Toast(Loc.T("This part has no UV data, so pieces can't be selected."), MessageType.Info);
                return;
            }
            if (_needsRebuild || _recipe == null || !_recipe.layers.Contains(layer)) return;
            bool faces = mode == SelectMode.Face;
            ChangeSceneBar(faces ? Loc.T("Pick faces") : Loc.T("Pick pieces"), () =>
            {
                SetTab(Tab.Select);
                if (_tab != Tab.Select) return;
                _openSelectionTools = true;
                _layerLimitTargetId = layer.id;
                _layerLimitUsesFaces = faces;
                SetSelectMode(mode);
            });
        }

        void OpenPaintLayers()
        {
            SetTab(Tab.Layers);
            if (_tab == Tab.Layers) return;
            SetTab(Tab.Paint);
            if (_tab != Tab.Paint) return;
            _revealLayerList = true;
        }

        Layer ClipBaseOf(int i)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                var l = _recipe.layers[j];
                if (l != null && !l.clipToBelow) return l;
            }
            return null;
        }

        bool ClipBaseShowsNothing(Layer layer)
        {
            if (!layer.enabled || layer.opacity <= 0f || layer is ImageLayer image && image.image == null) return true;
            string liveLayerId = _comp?.LiveStroke != null ? _comp.LiveLayerId : null;
            if (layer is PaintLayer paint && (paint.strokes?.Count ?? 0) == 0 && liveLayerId != layer.id) return true;
            if (layer.hasPaintMask && layer.paintMaskStartsHidden && (layer.maskStrokes?.Count ?? 0) == 0 &&
                liveLayerId != Compositor.MaskKey(layer.id)) return true;
            if (layer.maskMode == MaskMode.SelectedFaces && !HasCurrentFaceLimit(layer)) return true;
            return _uv != null && layer.maskMode == MaskMode.SelectedIslands && !layer.invertMask && layer.islands?.Exists(IsCurrentPiece) != true;
        }

        Layer BlockedClipBase(Layer layer, int i)
        {
            if (!layer.enabled || layer.opacity <= 0f || !layer.clipToBelow) return null;
            var clipBase = ClipBaseOf(i);
            return clipBase != null && ClipBaseShowsNothing(clipBase) ? clipBase : null;
        }

        static string ClipBlockedText(Layer clipBase) => Loc.F("“{0}” currently shows nothing, so this clipped layer is hidden.", clipBase.name);

        List<MaterialWriter.ImportIssue> _issuesSource, _issuesShown;
        bool _issuesAdvanced;
        int _issuesFixable;

        List<MaterialWriter.ImportIssue> VisibleImportIssues(TextureSlot slot, out int fixable)
        {
            var src = MaterialWriter.ImportIssues(slot);
            if (!ReferenceEquals(src, _issuesSource) || _issuesAdvanced != Advanced || _issuesShown == null)
            {
                _issuesSource = src;
                _issuesAdvanced = Advanced;
                _issuesShown = src.Where(x => !x.advancedOnly || Advanced).ToList();
                _issuesFixable = _issuesShown.Count(x => x.fix != null);
            }
            fixable = _issuesFixable;
            return _issuesShown;
        }

        static readonly BlendMode[] SimpleBlendModes ={ BlendMode.Normal, BlendMode.Multiply, BlendMode.Color };
        static readonly Dictionary<BlendMode, (BlendMode[] modes, string[] names)> s_simpleBlendLists = new Dictionary<BlendMode, (BlendMode[], string[])>();

        static BlendMode BlendPopup(GUIContent label, BlendMode current, float width = -1f)
        {
            if (StudioMode.Advanced)
                return SteppedChoice(label, current, AllBlendModes, (rect, value) => (BlendMode)EditorGUI.EnumPopup(rect, value), width);
            if (!s_simpleBlendLists.TryGetValue(current, out var lists))
            {
                var modes = new List<BlendMode>(SimpleBlendModes);
                if (!modes.Contains(current)) modes.Add(current);
                lists = (modes.ToArray(), modes.Select(m => ObjectNames.NicifyVariableName(m.ToString())).ToArray());
                s_simpleBlendLists[current] = lists;
            }
            return SteppedChoice(label, current, lists.modes,
                (rect, value) => lists.modes[EditorGUI.Popup(rect, Array.IndexOf(lists.modes, value), lists.names)], width);
        }

        void DrawClipControls(int i, Layer layer, ref Action pending)
        {
            var baseLayer = ClipBaseOf(i);
            StudioGUI.Count("layers.clip");
            string why = layer.clipToBelow && BlockedClipBase(layer, i) == null
                ? (baseLayer == null ? Loc.T("Nothing below to clip to, so it's shown normally.") : Loc.F("Shows only where “{0}” shows.", baseLayer.name))
                : baseLayer == null ? Loc.T("The bottom layer can't be clipped: there's nothing below it.") : null;
            using (new EditorGUI.DisabledScope(baseLayer == null && !layer.clipToBelow))
            {
                bool clip = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Clip to layer below"),
                    (why != null ? why + "\n" : "") + Loc.T("Only show this layer where the layer under it shows. Use it to shade or add highlights inside a base colour without going over its edges.")), layer.clipToBelow);
                if (clip != layer.clipToBelow) pending = () => SetClipToBelow(layer, clip);
            }
        }

        void DrawLayerMaskControls(Layer layer, ref Action pending)
        {
            if (layer is MixedMergeLayer) return;
            bool editing = MaskEditing && _maskEditLayerId == layer.id;
            var action = !layer.hasPaintMask ? new GUIContent(StudioGUI.Label("masks.add", "Add mask"), Loc.T("Add a mask you paint with the brush"))
                : new GUIContent(editing ? Loc.T("Painting…") : Loc.T("Paint mask"),
                    editing ? Loc.T("Stop painting the mask") : Loc.T("Paint on this layer's mask (Reveal / Hide)"));
            using (new EditorGUILayout.HorizontalScope())
            {
                var style = layer.hasPaintMask ? EditorStyles.miniButtonLeft : EditorStyles.miniPullDown;
                var button = GUILayoutUtility.GetRect(action, style, GUILayout.ExpandWidth(true));
                if (layer.hasPaintMask)
                    action.tooltip += "\n" + (layer.paintMaskStartsHidden ? Loc.F("{0} mask stroke(s) · started as hide everything.", layer.maskStrokes.Count) : Loc.F("{0} mask stroke(s) · started as show everything.", layer.maskStrokes.Count));
                StudioGUI.Count("layers.hideMask", button);
                var oldBg = GUI.backgroundColor;
                if (editing) GUI.backgroundColor = StudioGUI.Accent;
                bool pressed = GUI.Button(button, action, style);
                GUI.backgroundColor = oldBg;
                if (pressed)
                {
                    if (layer.hasPaintMask) pending = () => SetMaskEditing(layer, !editing);
                    else ShowAddLayerMaskMenu(layer);
                }
                if (layer.hasPaintMask)
                {
                    if (GUILayout.Button(new GUIContent(Loc.T("Invert"), Loc.T("Swap hidden and shown")), EditorStyles.miniButtonMid)) pending = () => InvertPaintMask(layer);
                    if (StudioGUI.DangerButton(new GUIContent(Loc.T("Delete"), Loc.T("Remove the mask: the whole layer shows again")), EditorStyles.miniButtonRight))
                    {
                        bool hadStrokes = layer.maskStrokes.Count > 0;
                        pending = () =>
                        {
                            DeletePaintMask(layer);
                            if (hadStrokes && !layer.hasPaintMask)
                                ToastLayerUndo(Loc.F("Deleted the mask of “{0}”. The whole layer shows again.", layer.name));
                            GUIUtility.ExitGUI();
                        };
                    }
                }
            }
        }

        static GUIStyle s_layerMaskShortcutStyle;

        void DrawLayerMaskShortcut(Layer layer, Rect rect, ref Action pending)
        {
            bool editing = MaskEditing && _maskEditLayerId == layer.id;
            var before = GUI.backgroundColor;
            if (editing) GUI.backgroundColor = StudioGUI.Accent;
            var tooltip = (editing ? Loc.T("Stop painting the mask") : Loc.T("Paint mask")) + "\n" + layer.name;
            s_layerMaskShortcutStyle ??= new GUIStyle(EditorStyles.miniButton)
                { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            bool pressed = GUI.Button(rect, new GUIContent("◐", tooltip), s_layerMaskShortcutStyle);
            GUI.backgroundColor = before;
            StudioGUI.Count("layers.maskShortcut", rect);
            if (pressed) pending = () => SetMaskEditing(layer, !editing);
        }

        void ShowAddLayerMaskMenu(Layer layer)
        {
            var preview = _comp;
            void AddMask(bool startHidden)
            {
                if (this != null && _comp == preview && !layer.hasPaintMask) BeginMaskEditing(layer, startHidden);
            }
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Loc.T("Show everything (paint to hide parts)")), false, () => AddMask(false));
            menu.AddItem(new GUIContent(Loc.T("Hide everything (paint to reveal parts)")), false, () => AddMask(true));
            menu.ShowAsContext();
        }

        SerializedObject _fieldsSo;

        void DrawTypeSpecificFields(int i, Layer layer)
        {
            if (layer is ImageLayer image)
            {
                string recover = Loc.T("Choose the missing artwork to enable this layer.");
                if (image.image == null && !string.IsNullOrEmpty(image.missingPackImage))
                    EditorGUILayout.HelpBox(Loc.F("“{0}” needs its image “{1}”. {2}", layer.name, image.missingPackImage, recover), MessageType.Warning);
                if (image.NeedsPackMask)
                    EditorGUILayout.HelpBox(Loc.F("“{0}” needs its mask “{1}”. {2}", layer.name, image.missingPackMask, recover), MessageType.Warning);
            }
            if (_fieldsSo == null || _fieldsSo.targetObject == null || _fieldsSo.targetObject != _recipe)
            {
                _fieldsSo?.Dispose();
                _fieldsSo = new SerializedObject(_recipe);
            }
            var so = _fieldsSo;
            so.Update();
            var lp = so.FindProperty("layers").GetArrayElementAtIndex(i);
            var it = lp.Copy();
            var end = lp.GetEndProperty();
            bool enter = true;
            while (it.NextVisible(enter) && !SerializedProperty.EqualContents(it, end))
            {
                enter = false;
                if (CommonLayerFields.Contains(it.name)) continue;
                if (it.propertyType == SerializedPropertyType.Gradient)
                {
                    var ramp = DrawGradientRamp(CopyRamp(it.gradientValue), false, preset => ApplyLayerGradientPreset(layer, preset));
                    if (ramp != null) it.gradientValue = ramp;
                }
                else EditorGUILayout.PropertyField(it, true);
            }
            if (layer is RootTipGradientLayer)
                GUILayout.Label(Loc.T("Transparent gradient keys leave the texture untouched."), StudioGUI.Hint);
            if (IsAoLayer(layer)) DrawAoLayerNote();
            if (so.ApplyModifiedProperties()) MarkEdited();
        }

        string _sharedKey;
        int _sharedOutside;
        int _sharedStamp = -1; double _sharedTime;
        static int _envStamp;
        static readonly List<Material> _matScratch = new List<Material>();

        [InitializeOnLoadMethod]
        static void HookEnvStamp()
        {
            EditorApplication.hierarchyChanged += () => _envStamp++;
            EditorApplication.projectChanged += () => _envStamp++;
            Undo.undoRedoPerformed += () => _envStamp++;
        }

        int MeshesOutsideAvatarUsingMaterial()
        {
            string key = (_material != null ? _material.GetInstanceID() : 0) + ":" + (_renderer != null ? _renderer.GetInstanceID() : 0);
            if (key != _sharedKey || _sharedStamp != _envStamp || EditorApplication.timeSinceStartup - _sharedTime > 30.0)
            {
                _sharedKey = key;
                _sharedStamp = _envStamp; _sharedTime = EditorApplication.timeSinceStartup;
                _sharedOutside = 0;
                if (_material != null && _renderer != null)
                {
                    var root = TargetResolver.AvatarRoot(_renderer);
                    foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
                    {
                        if (r == null || r.transform.root == root) continue;
                        r.GetSharedMaterials(_matScratch);
                        if (_matScratch.Contains(_material)) _sharedOutside++;
                    }
                }
            }
            return _sharedOutside;
        }

        string SharedMaterialNote()
        {
            if (_material == null || _outputMode == OutputMode.PngOnly) return null;
            var others = _users.Where(u => u.renderer != null && u.renderer != _renderer).Select(u => u.renderer.name).Distinct().ToList();
            string who = others.Count == 0 ? null : (others.Count <= 3 ? string.Join(", ", others) : Loc.F("{0} and {1} more", string.Join(", ", others.Take(3)), others.Count - 3));
            if (_outputMode == OutputMode.DuplicateMaterial)
            {
                if (who == null) return null;
                return Loc.F("“{0}” is also used by {1} on this avatar. They switch to the new material copy too, so they stay in step. Other avatars keep the original.", _material.name, who);
            }
            int outside = MeshesOutsideAvatarUsingMaterial();
            return Msg.M5SharedMaterial(_material.name, _renderer != null ? _renderer.name : "", others.Count + outside);
        }

        static void NoteWithFix(StudioGUI.Check state, string text, string buttonLabel, Action fix, string controlId)
        {
            StudioGUI.CheckRow(state, text);
            StudioGUI.Count(controlId);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(buttonLabel, EditorStyles.miniButton)) fix();
            }
        }
    }
}

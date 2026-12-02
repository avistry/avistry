using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        string _predKey;
        int _predStamp = -1;
        Exporter.Result _pred;
        bool _revealLayerList;

        Exporter.Result PredictedPaths(TextureSlot slot)
        {
            string key = _outputMode + "|" + slot.assetPath + "|" + slot.texture?.GetInstanceID() + "|" + _material.GetInstanceID();
            if (key != _predKey || _predStamp != _envStamp)
            {
                _predKey = key; _predStamp = _envStamp;
                _pred = Exporter.PredictPaths(slot, _material, _outputMode);
            }
            return _pred;
        }

        [SerializeField] bool _openMoreWays;
        [System.NonSerialized] bool _saveAsColourVersion, _saveNotesOpen, _pendingDrafts, _saveViewReady;
        [System.NonSerialized] Rect _saveAnchor;

        struct SaveView
        {
            public TextureSlot slot;
            public bool hasLayers, saved;
            public int layers, visible, hidden;
            public string shared, swap;
            public bool editedCopy;
            public List<StudioGUI.Note> notes;
        }

        SaveView _sv;

        // Decided on Layout and kept for Repaint, so a click cannot change which controls the tab draws.
        void RefreshSaveView()
        {
            if (_saveViewReady && Event.current.type != EventType.Layout) return;
            _saveViewReady = true;
            var v = new SaveView { slot = CurrentSlot, notes = new List<StudioGUI.Note>() };
            v.layers = _recipe.layers.Count;
            v.hasLayers = v.layers > 0;
            foreach (var l in _recipe.layers) if (IsVisibleForSave(l)) v.visible++;
            v.hidden = v.layers - v.visible;
            v.saved = CurrentSaveState == SaveState.Saved;
            v.editedCopy = _editThatMadeTexture != null;
            v.shared = SharedMaterialNote();
            v.swap = FeatureSwapSaveNoteText();
            if (v.editedCopy)
                v.notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = Loc.T("This texture is already an edited copy; the new PNG will include both edits.") });
            if (v.swap != null) v.notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = v.swap });
            if (v.shared != null && _outputMode == OutputMode.DuplicateMaterial)
                v.notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = v.shared });
            _sv = v;
        }

        static bool IsVisibleForSave(Layer layer) => layer != null && layer.enabled && layer.opacity > 0.001f &&
            (layer is not ImageLayer image || image.image != null && !image.NeedsPackMask);

        void DrawSaveTab()
        {
            RefreshSaveView();
            var v = _sv;
            DrawToolCardSlot(Tab.Save);
            ProcessSavePopupRequest();

            if (v.slot != null && (!v.saved || v.hasLayers))
            {
                string layersText = v.hasLayers ? (v.layers == 1 ? Loc.T("1 layer") : Loc.F("{0} layers", v.layers)) : Loc.T("no layers yet");
                string tex = v.slot.texture != null ? v.slot.texture.name : null;
                var lineRect = GUILayoutUtility.GetRect(0f, EditorGUIUtility.singleLineHeight, EditorStyles.label, GUILayout.MinWidth(0f), GUILayout.ExpandWidth(true));
                string line = tex != null ? Loc.F("Editing {0} · {1}", EndEllipsize(tex, EditorStyles.label, lineRect.width - EditorStyles.label.CalcSize(new GUIContent(Loc.F("Editing {0} · {1}", "", layersText))).x), layersText) : layersText;
                GUI.Label(lineRect, new GUIContent(line, v.slot.texture != null ? tex + " (" + TextureSlot.RoleLabel(v.slot.role) + ")" : null), EditorStyles.label);
            }
            if (!v.saved || v.hasLayers) DrawSaveBanners(v);
            StudioGUI.NotesRow(ref _saveNotesOpen, v.notes);

            if (v.saved) DrawSavedCard(v);
            if (!v.saved || v.hasLayers)
            {
                if (Advanced || _outputMode != OutputMode.DuplicateMaterial || _saveAsColourVersion) DrawSaveAsRow();
                DrawSavePrimaryAction(v);
            }
            if (Advanced) DrawMoreWaysToSave(v);
        }

        // Cuts the end so the text after the name ("· N layers") always stays visible.
        static string EndEllipsize(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text) || width <= 0f || style.CalcSize(new GUIContent(text)).x <= width) return text;
            for (int keep = text.Length - 1; keep > 1; keep--)
            {
                string t = text.Substring(0, keep) + "…";
                if (style.CalcSize(new GUIContent(t)).x <= width) return t;
            }
            return text;
        }

        void DrawSaveBanners(SaveView v)
        {
            if (_saveAsColourVersion) return;
            if (!v.hasLayers)
            {
                bool go = StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Nothing to save yet. Paint something first."), Loc.T("Go to Paint"));
                StudioGUI.Count("save.goToPaint", GUILayoutUtility.GetLastRect());
                if (go) SetTab(Tab.Paint);
            }
            else if (v.visible == 0)
            {
                bool review = StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("All layers are hidden, so nothing would change."), Loc.T("Review layers"));
                StudioGUI.Count("save.reviewLayers", GUILayoutUtility.GetLastRect());
                if (review) OpenPaintLayers();
            }
            else if (v.hidden > 0)
            {
                if (StudioGUI.Banner(StudioGUI.BannerKind.Info, v.hidden == 1 ? Loc.T("1 hidden layer") : Loc.F("{0} hidden layers", v.hidden), Loc.T("Show")))
                    OpenPaintLayers();
            }
            if (v.shared != null && _outputMode == OutputMode.UpdateOriginalMaterial)
            {
                bool fix = StudioGUI.Banner(StudioGUI.BannerKind.Warning, v.shared, Msg.BtnUseCopy);
                StudioGUI.Count("save.useCopyShared", GUILayoutUtility.GetLastRect());
                if (fix) UseCopyInstead();
            }
            if (_outputMode == OutputMode.PngOnly)
            {
                bool fix = StudioGUI.Banner(StudioGUI.BannerKind.Info, Msg.M6ImageOnly(), Msg.BtnUseCopy);
                StudioGUI.Count("save.useCopyImageOnly", GUILayoutUtility.GetLastRect());
                if (fix) UseCopyInstead();
            }
        }

        static GUIContent[] SaveOutputChoices() => new[]
        {
            new GUIContent(Loc.T("PNG + material copy"), Loc.T("Creates a new PNG and a copy of the material, and puts that copy on this avatar. The original material and texture stay untouched.")),
            new GUIContent(Loc.T("PNG + update material"), Loc.T("Creates a new PNG and points the existing material at it. Every part, avatar and prefab that uses that material changes too.")),
            new GUIContent(Loc.T("PNG only"), Loc.T("Just creates the PNG; no material and nothing on the avatar changes.")),
        };

        // The dropdown names the choice in a few words; the menu keeps the full wording.
        static string[] SaveOutputShort => new[] { Loc.T("PNG and copy"), Loc.T("PNG and update"), Loc.T("PNG only") };

        void DrawSaveAsRow()
        {
            var choices = SaveOutputChoices();
            var current = _saveAsColourVersion
                ? new GUIContent(Loc.T("Colour version"), Loc.T("Saves this colour as a new material and puts it on the avatar. The original material is not changed. Ctrl+Z undoes it."))
                : new GUIContent(SaveOutputShort[(int)_outputMode], choices[(int)_outputMode].tooltip);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(Loc.T("Save as"), GUILayout.ExpandWidth(false));
                StudioGUI.MenuButton(current, FillSaveAsMenu, EditorStyles.miniPullDown, GUILayout.ExpandWidth(true));
                StudioGUI.Count("save.saveAs", GUILayoutUtility.GetLastRect());
            }
        }

        void FillSaveAsMenu(GenericMenu m)
        {
            var choices = SaveOutputChoices();
            var modes = StudioMode.Advanced ? (OutputMode[])System.Enum.GetValues(typeof(OutputMode)) : new[] { OutputMode.DuplicateMaterial, _outputMode };
            foreach (var mode in modes.Distinct())
            {
                var chosen = mode;
                m.AddItem(new GUIContent(choices[(int)mode].text), !_saveAsColourVersion && _outputMode == mode, () =>
                {
                    Undo.RecordObject(this, "Change save mode");
                    _outputMode = chosen;
                    _saveAsColourVersion = false;
                    Repaint();
                });
            }
            bool ok = RecolourChanged && !ByPart && Recolour.Supports(_material);
            StudioGUI.AddItem(m, Loc.T("Colour version"), ok, ByPart ? Loc.T("Choose a whole material first.") : Loc.T("Change a colour first"),
                () => { _saveAsColourVersion = true; Repaint(); }, _saveAsColourVersion);
        }

        void DrawSavePrimaryAction(SaveView v)
        {
            GUILayout.Space(10);
            bool version = _saveAsColourVersion;
            bool ok = version ? RecolourChanged && !ByPart : v.visible > 0;
            string why = ok ? null : version ? (ByPart ? Loc.T("Choose a whole material first.") : Loc.T("Change a colour first"))
                : v.hasLayers ? Loc.T("All layers are hidden, so nothing would change.") : Loc.T("Nothing to save yet. Paint something first.");
            string tip = null;
            if (ok && !version && v.slot != null && _material != null)
            {
                var p = PredictedPaths(v.slot);
                tip = Loc.F("Creates: {0}", System.IO.Path.GetFileName(p.pngPath)) +
                      (p.materialPath != null ? $", {System.IO.Path.GetFileName(p.materialPath)}" : "") +
                      $", {System.IO.Path.GetFileName(p.recipePath)}";
            }
            bool pressed;
            using (new EditorGUI.DisabledScope(!ok))
                pressed = StudioGUI.PrimaryButton(new GUIContent(version ? Loc.T("Save colour version") : Loc.T("Save"), tip),
                    StudioGUI.BakeButton, 34f);
            var rect = GUILayoutUtility.GetLastRect();
            StudioGUI.Count("save.save", rect);
            if (!ok) StudioGUI.TipOver(rect, why);
            if (!pressed || !ok) return;
            if (version) RunSaveColourVersion();
            else
            {
                RunBake(true);
                GUIUtility.ExitGUI();
            }
        }

        // ---- Saved ----

        void DrawSavedCard(SaveView v)
        {
            var files = LastBakeFiles;
            bool missingMaterial = !string.IsNullOrEmpty(_lastBakeMaterial) && files.material == null;
            bool missingEdit = !string.IsNullOrEmpty(_lastBakeRecipe) && files.edit == null;
            string pngName = files.png != null ? files.png.name : "";
            StudioGUI.Card(ref _openSaveResult, Loc.T("Saved"), pngName, null, null, true);
            if (_openSaveResult)
            {
                if (missingMaterial) StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("Saved material file is missing. The PNG is still available."));
                if (missingEdit) StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("Saved edit file is missing. The PNG is still available."));
                string names = AssetDatabase.GetAssetPath(files.png);
                if (files.material != null) names += "\n" + AssetDatabase.GetAssetPath(files.material);
                if (files.edit != null) names += "\n" + AssetDatabase.GetAssetPath(files.edit);
                StudioGUI.HintLine(missingMaterial ? Loc.F("Saved {0}.png.", pngName) : Msg.M1Saved(pngName, !_lastBakeClearedLayers),
                    names + (_lastBakeClearedLayers && !v.hasLayers ? "\n" + Loc.T("Your layers are now part of that texture, so the list starts empty. Ctrl+Z brings them back.") : ""));
                string quest = QuestSavedNote(files.material, files.edit != null ? files.edit.sourceMaterial : null, out bool questWarning);
                if (quest != null && (questWarning || Advanced)) GUILayout.Label(quest, StudioGUI.Hint);
                var savedEdit = files.edit;
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool upload = StudioGUI.PrimaryButton(new GUIContent(Loc.T("Before you upload…"), Loc.T("Opens the upload check for the avatar")), StudioGUI.InfoBlue, 26f);
                    StudioGUI.Count("save.uploadCheck", GUILayoutUtility.GetLastRect());
                    if (upload)
                    {
                        var editedRoot = AvistryContext.AvatarRootOf(_renderer);
                        if (editedRoot != null) AvistryContext.SetCurrentAvatar(editedRoot);
                        Shell.Navigate(AvistryContext.UploadCheck);
                    }
                    StudioGUI.MenuButton(new GUIContent(Loc.T("Keep editing") + " ▾", Loc.T("Keep this save as it is and paint new layers over it.")),
                        m => FillKeepEditingMenu(m, savedEdit, v.hasLayers), GUI.skin.button, GUILayout.ExpandWidth(false), GUILayout.Height(26f));
                    var keepRect = GUILayoutUtility.GetLastRect();
                    StudioGUI.Count("save.continueEditing", keepRect);
                    StudioGUI.Count("save.changeLayers", keepRect);
                    var more = StudioGUI.OverflowButton(m => FillSavedMenu(m, files));
                    foreach (var id in new[] { "save.useOriginal", "save.showPng", "save.showMaterial", "save.showEdit" }) StudioGUI.Count(id, more);
                    if (Event.current.type == EventType.Repaint) _saveAnchor = more;
                }
                if (!Advanced) DrawColourVersions();
            }
            StudioGUI.EndCard();
        }

        [System.NonSerialized] (ToolUsage usage, Material saved, Material original) _questNoteKey;
        [System.NonSerialized] string _questNote;
        [System.NonSerialized] bool _questNoteWarning;

        // ToolUsage hands back a new object whenever the avatar or a tool's settings change, so it is part of the key.
        string QuestSavedNote(Material saved, Material original, out bool warning)
        {
            var key = (ToolUsage.Of(TargetResolver.AvatarRoot(_renderer)), saved, original);
            if (key != _questNoteKey)
            {
                _questNoteKey = key;
                _questNote = MaterialWriter.QuestConversionNote(key.Item1, saved, original, out _questNoteWarning);
            }
            warning = _questNoteWarning;
            return _questNote;
        }

        void FillKeepEditingMenu(GenericMenu m, TextureRecipe savedEdit, bool hasLayers)
        {
            if (savedEdit != null)
                StudioGUI.AddItem(m, Loc.T("Change these layers"), !hasLayers, Loc.T("Your layers are still open in Paint."), () =>
                {
                    Undo.IncrementCurrentGroup();
                    EditorApplication.delayCall += () => { if (this != null) OpenSavedEdit(savedEdit); };
                });
            m.AddItem(new GUIContent(savedEdit != null ? Loc.T("Paint on top") : Loc.T("Continue editing")), false, () => SetTab(Tab.Paint));
        }

        void FillSavedMenu(GenericMenu m, (Texture2D png, Material material, TextureRecipe edit) files)
        {
            var edit = files.edit;
            bool canUse = CanUseOriginal(edit);
            StudioGUI.AddItem(m, Loc.T("Use the original again"), canUse, Loc.T("The original material is already on your avatar."),
                () => EditorApplication.delayCall += () => { if (this != null) UseOriginalMaterial(edit); });
            StudioGUI.AddItem(m, Loc.T("Drafts…"), true, null, () => { _pendingDrafts = true; Repaint(); });
            m.AddSeparator("");
            StudioGUI.AddItem(m, Loc.T("Show PNG in Project"), files.png != null, Loc.T("This saved file is missing from the project."),
                () => RevealLastBakeFile<Texture2D>(_lastBakePng, _lastBakePngGuid));
            StudioGUI.AddItem(m, Loc.T("Show material in Project"), files.material != null, Loc.T("This saved file is missing from the project."),
                () => RevealLastBakeFile<Material>(_lastBakeMaterial, _lastBakeMaterialGuid));
            StudioGUI.AddItem(m, Loc.T("Show saved edit in Project"), files.edit != null, Loc.T("This saved file is missing from the project."),
                () => RevealLastBakeFile<TextureRecipe>(_lastBakeRecipe, _lastBakeRecipeGuid));
        }

        // A menu item cannot open a popup itself (no GUI to anchor it), so it asks and the next Layout pass opens it.
        void ProcessSavePopupRequest()
        {
            if (!_pendingDrafts || Event.current.type != EventType.Layout) return;
            _pendingDrafts = false;
            PopupWindow.Show(_saveAnchor, new DraftChooser(this));
            GUIUtility.ExitGUI();
        }

        // ---- More ways to save ----

        void DrawMoreWaysToSave(SaveView v)
        {
            StudioGUI.Count("save.options");
            StudioGUI.Card(ref _openMoreWays, Loc.T("More ways to save"));
            if (_openMoreWays)
            {
                StudioGUI.SubHead(Loc.T("Quality"));
                StudioGUI.Count("save.dither");
                _dither = EditorGUILayout.ToggleLeft(new GUIContent(Loc.T("Dither (prevents banding in smooth gradients)")), _dither);

                StudioGUI.SubHead(Loc.T("Drafts"));
                using (new EditorGUILayout.HorizontalScope())
                {
                    bool save = StudioGUI.ButtonWhy(new GUIContent(Loc.T("Save draft…"), Loc.T("Keep your layers in this project so you can continue later.")),
                        v.hasLayers ? null : Loc.T("Nothing to save yet. Paint something first."), null);
                    var saveRect = GUILayoutUtility.GetLastRect();
                    StudioGUI.Count("save.saveLater", saveRect);
                    if (save) OpenDraftNamePopover(saveRect);
                    string last = !string.IsNullOrEmpty(_lastSavedEdit) && !_unsaved ? Loc.F("Last saved: {0}", ProjectDraftName(_lastSavedEdit)) : Loc.T("Opens the drafts saved in this project");
                    bool browse = GUILayout.Button(new GUIContent(Loc.T("Drafts…"), last));
                    var browseRect = GUILayoutUtility.GetLastRect();
                    StudioGUI.Count("drafts.browse", browseRect);
                    if (browse) PopupWindow.Show(browseRect, new DraftChooser(this));
                }

                StudioGUI.SubHead(Loc.T("Style pack"));
                DrawStylePackControls();

                StudioGUI.SubHead(Loc.T("Extra maps"));
                string mapsWhy = _comp == null || _uv == null || v.slot == null ? Loc.T("Pick a part and its texture first (Pick).") : null;
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Ambient occlusion…"), Loc.T("Bake shading from the model into a Multiply layer")), mapsWhy, null))
                    {
                        _mapTool = MapTool.Occlusion;
                        OpenToolCard(ToolCard.Maps);
                    }
                    StudioGUI.Count("save.mapAo", GUILayoutUtility.GetLastRect());
                    if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Normal map…"), Loc.T("Make a PNG for bumps and fine surface detail")), mapsWhy, null))
                    {
                        _mapTool = MapTool.Normal;
                        OpenToolCard(ToolCard.Maps);
                    }
                    StudioGUI.Count("save.mapNormal", GUILayoutUtility.GetLastRect());
                    if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Face shadow…"), Loc.T("Make a PNG for toon face shading")), mapsWhy, null))
                        OpenToolCard(ToolCard.FaceShadow);
                    StudioGUI.Count("save.mapFace", GUILayoutUtility.GetLastRect());
                }

                DrawColourVersions();
            }
            StudioGUI.EndCard();
        }

        // The draft name is asked here, so the card does not carry a name field.
        void OpenDraftNamePopover(Rect anchor)
        {
            string name = _draftName ?? DefaultDraftName();
            StudioPopover popover = null;
            popover = new StudioPopover(new Vector2(280f, 84f), _ =>
            {
                GUILayout.Label(Loc.T("Draft name"), EditorStyles.boldLabel);
                name = EditorGUILayout.TextField(name);
                if (!GUILayout.Button(Loc.T("Save draft"))) return;
                string chosen = name;
                popover.Close();
                EditorApplication.delayCall += () =>
                {
                    if (this == null) return;
                    _draftName = chosen;
                    if (SaveProjectDraft(chosen) != null) _draftName = null;
                    Repaint();
                };
            }, this);
            PopupWindow.Show(anchor, popover);
        }
    }
}

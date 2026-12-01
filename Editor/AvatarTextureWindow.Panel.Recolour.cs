using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The Recolour tab: one task card (scope, before and after, sliders, Keep changes) and, with More options, one
    // closed card at the end (Affects). Whatever is drawn is decided on Layout and kept in _rcView, so a click in the
    // same pass cannot change the number of controls.
    partial class AvatarTextureWindow
    {
        [SerializeField] bool _openAffects;
        [System.NonSerialized] Material _rcMatchFor, _rcPiecesDefaultFor;
        [System.NonSerialized] bool _rcMatchView, _rcNotesOpen, _rcOpenSettings, _rcViewReady;
        [System.NonSerialized] Vector2 _rcSettingsScroll;

        enum RecolourGrey { None, Include, Tint }

        struct RecolourView
        {
            public bool supported, outfitChoice, canPieces, canMatch, putOk;
            public string whyMatch, whyKeep, whyPut, greyText, greyAction, greyGroup;
            public int locked, unlockedByUs;
            public RecolourGrey grey;
            public int others;
            public List<StudioGUI.Note> notes;
        }

        RecolourView _rcView;

        void RefreshRecolourView(bool supported)
        {
            if (_rcViewReady && Event.current.type != EventType.Layout) return;
            _rcViewReady = true;
            var v = new RecolourView { supported = supported, notes = new List<StudioGUI.Note>() };
            v.canPieces = CanRecolourPieces;
            v.canMatch = CanAddColourMatchLayer(out v.whyMatch);
            if (supported)
            {
                v.locked = _rcEntries.Count(e => e.material != null && MaterialWriter.IsPoiyomiLocked(e.material));
                v.unlockedByUs = _rcEntries.Count(e => e.unlockedByUs && e.material != null && !MaterialWriter.IsPoiyomiLocked(e.material));
                v.outfitChoice = !ByPart && _material != null && AvatarMaterials().Count(Recolour.Supports) >= 2;
                v.whyKeep = RecolourChanged ? null : Loc.T("Change a colour first");
                v.whyPut = v.whyKeep
                    ?? (!MainSlotEdited ? Loc.T("Open the main colour texture in Pick first")
                    : !OnlyCurrentTexture(_rcEntries.Where(e => e.material != null).ToList()) ? Loc.T("Choose This texture first") : null);
                EnsureRecolourPreview();
                if (!ByPart && _rcPixels != null && _rcColourful < 0.25f && _rcEntries.Count > 0)
                {
                    var elsewhere = _rcSources.Where(s => s.group != "main" && s.colourful >= 0.1f && s.colourful > _rcColourful + 0.05f).ToList();
                    var next = elsewhere.FirstOrDefault(s => s.canShift && !GroupFlag(s.group));
                    if (next != null)
                    {
                        v.grey = RecolourGrey.Include;
                        v.greyGroup = next.group;
                        v.greyText = Loc.T("Hue barely changes this grey texture.");
                        v.greyAction = Loc.F("Include {0}", next.label.Split('·')[0].Trim().ToLowerInvariant());
                    }
                    else if (elsewhere.Count == 0 || elsewhere.All(s => !s.canShift))
                    {
                        v.grey = RecolourGrey.Tint;
                        v.greyText = Loc.F("Only {0:0}% of this texture has colour for Hue to shift.", _rcColourful * 100f);
                        v.greyAction = Loc.T("Tint…");
                    }
                }
            }
            AddFeatureNoteItems(v.notes);
            if (Advanced && supported && !ByPart) AddPoiyomiColourNoteItems(v.notes);
            if (ByPart && _uv != null && MainSlotEdited)
                v.others = _textureUsers.Count(u => u.slot.renderer != null && !IsAlsoIncluded(u));
            _rcView = v;
        }

        void DrawColourTab()
        {
            if (_rcSessionFor != _material && _material != null && Recolour.Supports(_material)) { KeepRecolourBeforeSwitch(); StartRecolourSession(); }
            _rcEntries.RemoveAll(e => e.material == null);
            FinalizeRecolourIfIdle();

            bool supported = Recolour.Supports(_material);
            if (_rcMatchView && _rcMatchFor != _material) _rcMatchView = false;
            // Without Everything the card used to open on Match; Pieces is where a beginner can recolour, so start there once per material.
            if (!supported && !ByPart && !_rcMatchView && _rcPiecesDefaultFor != _material && CanRecolourPieces)
            {
                _rcPiecesDefaultFor = _material;
                ChangeRecolourScopeCell(1);
            }
            RefreshRecolourView(supported);
            DrawRecolourBanners();
            StudioGUI.NotesRow(ref _rcNotesOpen, _rcView.notes);
            DrawRecolourCard(supported);
            if (Advanced && supported && !ByPart && !_rcMatchView) DrawAffectsCard();
        }

        void DrawRecolourBanners()
        {
            if (!_rcView.supported || ByPart) return;
            if (_rcView.locked > 0)
            {
                bool unlock;
                using (new EditorGUI.DisabledScope(!MaterialWriter.CanUnlockPoiyomi))
                    unlock = StudioGUI.Banner(StudioGUI.BannerKind.Problem, Msg.M9LockedMaterial(), Msg.BtnUnlock, "shader-lock",
                        Loc.T("Poiyomi locks them again automatically when you upload"));
                StudioGUI.Count("colour.unlock");
                if (unlock) UnlockLockedForRecolour();
            }
            else if (_rcView.unlockedByUs > 0)
            {
                int n = _rcView.unlockedByUs;
                string full = n == 1 ? Loc.T("1 material was unlocked for recolouring. Poiyomi relocks it at upload; if another optimizer stops that, " +
                                             "you'll get \"Unlocked Shaders were found\". Lock it again when you're done.")
                    : Loc.F("{0} materials were unlocked for recolouring. Poiyomi relocks them at upload; if another optimizer stops that, " +
                            "you'll get \"Unlocked Shaders were found\". Lock them again when you're done.", n);
                if (StudioGUI.Banner(StudioGUI.BannerKind.Info, n == 1 ? Loc.T("1 material was unlocked for recolouring.") : Loc.F("{0} materials were unlocked for recolouring.", n),
                        Loc.F("Lock {0} again", n), "shader-lock", full + "\n" + Loc.T("Lock In Optimized Shader (colour changes then need unlocking again)")))
                    RelockUnlocked();
            }
        }

        int RecolourScopeCell => ByPart ? 1 : (_rcMatchView || (!_rcView.supported && !_rcView.canPieces)) ? 2 : !_rcView.supported ? 1 : 0;

        void ChangeRecolourScopeCell(int cell)
        {
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                ChangeRecolourChoice(() =>
                {
                    _rcMatchView = cell == 2;
                    _rcMatchFor = _material;
                    if (cell == 1 && !ByPart) EnterByPart();
                    else if (cell != 1 && ByPart) LeaveByPart();
                });
                Repaint();
            };
        }

        void FillRecolourMenu(GenericMenu m)
        {
            bool whole = !ByPart && Recolour.Supports(_material);
            string why = whole ? Loc.T("Change a colour first") : Loc.T("Choose a whole material first.");
            bool ok = whole && RecolourChanged;
            StudioGUI.AddItem(m, Loc.T("Reset"), ok, why, () => ResetRecolour());
            StudioGUI.AddItem(m, Loc.T("Save as colour version"), ok, why, RunSaveColourVersion);
            if (ByPart)
            {
                m.AddSeparator("");
                StudioGUI.AddItem(m, Loc.T("Select on model"), _uv != null && MainSlotEdited, Loc.T("Pick the part and its texture in Pick first."),
                    () => ChangeSceneBar("Toggle recolour picking", () => _recolourInScene = !_recolourInScene), _recolourInScene);
                if (_uv != null && MainSlotEdited && _uv.parts.Count > 0) AddPartChoices(m, Loc.T("Add a part") + "/");
                else m.AddDisabledItem(new GUIContent(Loc.T("Add a part")));
            }
            if (!Advanced) return;
            bool shift = _openRecolourControls && (whole || ByPart) && !_rcMatchView;
            StudioGUI.AddItem(m, Loc.T("Match brightness when shifting"), shift, Loc.T("Choose Everything or Pieces first."),
                () => { _rcMatchBrightness = !_rcMatchBrightness; Repaint(); }, _rcMatchBrightness);
            StudioGUI.AddItem(m, Loc.T("Material settings…"), _material != null, Loc.T("Pick a material first."),
                () => { _rcOpenSettings = true; _openRecolourControls = true; Repaint(); });
        }

        void RunSaveColourVersion()
        {
            EditorApplication.delayCall += () =>
            {
                if (this == null) return;
                string why = SaveColourVersion();
                if (why != null) Toast(why, MessageType.Warning, 6f);
                else _saveAsColourVersion = false;
            };
        }

        void DrawRecolourCard(bool supported)
        {
            StudioGUI.Count("colour.reset");
            StudioGUI.Card(ref _openRecolourControls, Loc.T("Recolour"), null, "hue", FillRecolourMenu);
            if (_openRecolourControls)
            {
                var cells = new[]
                {
                    new GUIContent(Loc.T("Everything"), supported
                        ? Loc.T("Recolour everything on the selected materials, through the shader's colour settings (no new PNG)")
                        : Loc.T("This shader's colours can't be shifted here. Use Pieces or Match another material.")),
                    new GUIContent(Loc.T("Pieces"), _rcView.canPieces
                        ? Loc.T("Colour one piece of the model, then the next: each group keeps its own colour. Changes the texture (save it in Save). Click a piece to add it, click again to take it out. Shift+click adds, Ctrl+click removes.")
                        : Loc.T("Choose the main colour texture in Pick first.")),
                    new GUIContent(Loc.T("Match"), _rcView.canMatch
                        ? Loc.T("Match another material: give this texture the colours of another part of the avatar (for example hair matched to the outfit). " +
                                "It changes the texture itself, keeping its shading and detail, and saves as a new PNG.")
                        : _rcView.whyMatch),
                };
                int cell = RecolourScopeCell;
                int pick = StudioGUI.Segmented(cell, cells, new[] { supported, _rcView.canPieces, _rcView.canMatch });
                StudioGUI.Count("colour.scope", GUILayoutUtility.GetLastRect());
                StudioGUI.Count("colour.recolourPieces");
                if (pick != cell) ChangeRecolourScopeCell(pick);
                if (cell == 2 && (!supported || !_rcView.canPieces))
                    StudioGUI.HintLine(!supported ? Loc.T("Not available for this shader.") : Loc.T("Pieces is off: choose the main colour texture in Pick first."),
                        !supported ? Loc.T("This shader's colours can't be shifted here. Use Pieces or Match another material.") : null);

                if (cell == 2) DrawAddColourMatchButton();
                else
                {
                    if (cell == 0 && _rcView.outfitChoice) DrawThisTextureOrOutfit();
                    if (cell == 1) DrawPiecesList();
                    DrawRecolourAdjust();
                    if (cell == 0) DrawRecolourActions();
                }
                if (Advanced) DrawMaterialSettingsLink();
            }
            StudioGUI.EndCard();
        }

        void DrawThisTextureOrOutfit(string offWhy = null)
        {
            int current = offWhy != null ? -1 : _rcScopeChoice == (int)RecolourMaterialScope.Outfit ? 1 : _rcScopeChoice == (int)RecolourMaterialScope.SameTexture ? 0 : -1;
            int pick = StudioGUI.Segmented(current, new[]
            {
                new GUIContent(Loc.T("This texture"), Loc.T("This material and the ones that share its texture")),
                new GUIContent(Loc.T("Whole outfit"), Loc.T("Every material on the avatar except skin and eyes")),
            });
            if (offWhy != null) { StudioGUI.TipOver(GUILayoutUtility.GetLastRect(), offWhy); return; }
            StudioGUI.Count("colour.materialScope", GUILayoutUtility.GetLastRect());
            if (pick >= 0 && pick != current)
            {
                var scope = pick == 1 ? RecolourMaterialScope.Outfit : RecolourMaterialScope.SameTexture;
                EditorApplication.delayCall += () => { if (this != null) { SetRecolourMaterialScope(scope); Repaint(); } };
            }
        }

        static GUIStyle s_caption;
        static GUIStyle CaptionStyle => s_caption ??= new GUIStyle(EditorStyles.miniLabel)
        {
            alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white },
        };

        void DrawBeforeAfter(List<Color> palette, RecolourPartLayer part, RecolourSettings cur, bool oklab)
        {
            const float size = 40f, gap = 20f;
            var row = GUILayoutUtility.GetRect(0, size, GUILayout.ExpandWidth(true));
            var before = new Rect(row.x, row.y, size, size);
            var after = new Rect(before.xMax + gap, row.y, size, size);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(before, StudioGUI.CanvasBg);
                EditorGUI.DrawRect(after, StudioGUI.CanvasBg);
                GUI.DrawTexture(before, _rcThumbBefore, ScaleMode.ScaleToFit, true);
                GUI.DrawTexture(after, _rcThumbAfter != null ? _rcThumbAfter : _rcThumbBefore, ScaleMode.ScaleToFit, true);
                StudioGUI.DrawBorder(before, StudioGUI.HeaderLine, 1);
                StudioGUI.DrawBorder(after, StudioGUI.HeaderLine, 1);
                foreach (var (r, text) in new[] { (before, Loc.T("Before")), (after, Loc.T("After")) })
                {
                    var cap = new Rect(r.x, r.yMax - 12f, r.width, 12f);
                    EditorGUI.DrawRect(cap, new Color(0f, 0f, 0f, 0.5f));
                    GUI.Label(cap, text, CaptionStyle);
                }
            }
            GUI.Label(new Rect(before.xMax, row.y, gap, size), "→", ArrowStyle);
            if (palette.Count == 0) return;
            StudioGUI.Count("colour.swatches");
            // The swatches sit to the right of the thumbnails: the old colours on top, what they become below.
            float x0 = after.xMax + 10f;
            float cell = Mathf.Clamp((row.xMax - x0) / palette.Count, 8f, 20f);
            for (int i = 0; i < palette.Count; i++)
            {
                var b = new Rect(x0 + i * cell, row.y + 3f, cell - 1f, 15f);
                var a = new Rect(x0 + i * cell, row.y + 22f, cell - 1f, 15f);
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(b, palette[i]);
                    EditorGUI.DrawRect(a, part != null ? part.Preview(palette[i]) : cur.main ? Recolour.Shift(palette[i], cur, oklab) : palette[i]);
                    StudioGUI.DrawBorder(b, i == _rcSourceSwatch ? StudioGUI.Accent : StudioGUI.HeaderLine, i == _rcSourceSwatch ? 2 : 1);
                    StudioGUI.DrawBorder(a, StudioGUI.HeaderLine, 1);
                }
                EditorGUIUtility.AddCursorRect(b, MouseCursor.Link);
                if (GUI.Button(b, new GUIContent("", ByPart ? Loc.T("Main colour in this group. Click to use it for “Shift to this colour”.") : Loc.T("Main colour in this texture. Click to use it for “Shift to this colour”.")), GUIStyle.none)) _rcSourceSwatch = i;
            }
        }

        void DrawGreyBanner()
        {
            if (_rcView.grey == RecolourGrey.None) return;
            var anchor = GUILayoutUtility.GetRect(0, 0, GUILayout.ExpandWidth(true));
            if (!StudioGUI.Banner(StudioGUI.BannerKind.Info, _rcView.greyText, _rcView.greyAction, null,
                    _rcView.grey == RecolourGrey.Tint ? Loc.T("Sets the Main Color of every included material to this colour, so the grey texture shows in it. Reset puts it back, Ctrl+Z undoes.") : null)) return;
            if (_rcView.grey == RecolourGrey.Include)
            {
                string group = _rcView.greyGroup;
                Undo.RecordObject(this, "Recolour");
                SetGroupFlag(group, true);
                ApplyRecolour();
                return;
            }
            var at = new Rect(anchor.x, anchor.y, anchor.width, 24f);
            StudioGUI.Popover(at, new Vector2(300f, 62f), _ => DrawMainTintAction(), this);
        }

        void DrawRecolourAdjust()
        {
            var part = ByPart ? CurrentPart : null;
            var cur = ByPart ? (part != null ? part.Settings : new RecolourSettings()) : _rc;
            bool oklab = part != null ? part.oklab : PreviewOklab;
            // No group yet: the controls stay in place but off, so the card does not look unfinished.
            if (ByPart && part == null)
            {
                StudioGUI.HintLine(Loc.T("Pick a piece, then a group."), Loc.T("Click a piece to add it, click again to take it out. Shift+click adds, Ctrl+click removes."));
                string noGroup = Loc.T("Make a group first, then these colour it.");
                using (new EditorGUI.DisabledScope(true))
                {
                    DrawThisTextureOrOutfit(noGroup);
                    foreach (var (label, min) in new[] { (Loc.T("Hue"), -180f), (Loc.T("Saturation"), -1f), (Loc.T("Brightness"), -1f) })
                    {
                        EditorGUILayout.Slider(new GUIContent(label, noGroup), 0f, min, -min);
                        StudioGUI.TipOver(GUILayoutUtility.GetLastRect(), noGroup);
                    }
                }
                return;
            }
            EnsureRecolourPreview();
            var palette = ByPart ? PartPalette(part) : _rcPalette;
            if (_rcPixels != null) DrawBeforeAfter(palette, part, cur, oklab);
            if (!ByPart) DrawGreyBanner();

            bool tintMode = part != null && part.IsTint;
            if (part != null)
            {
                int pm = DrawRecolourChoice(false, tintMode ? 1 : 0, PanelContentWidth, false);
                StudioGUI.Count("colour.cover", GUILayoutUtility.GetLastRect());
                if (pm != (tintMode ? 1 : 0))
                {
                    bool toTint = pm == 1;
                    EditorApplication.delayCall += () =>
                    {
                        if (this == null || CurrentPart != part) return;
                        ChangeRecolourChoice(() => SetPartMode(part, toTint ? RecolourPartLayer.PartMode.Tint : RecolourPartLayer.PartMode.Shift));
                        if (toTint) LearnLater(LearnEvents.RecolourCover);
                        Repaint();
                    };
                }
            }
            if (tintMode) { DrawPartTintControls(part); return; }

            EditorGUI.BeginChangeCheck();
            float hue, sat, bri;
            Rect hueRow;
            StudioGUI.Count("colour.hue");
            hue = EditorGUILayout.Slider(new GUIContent(Loc.T("Hue"), Loc.T("Rotate every colour around the colour wheel (degrees)")), cur.hue, -180f, 180f);
            hueRow = GUILayoutUtility.GetLastRect();
            DrawHueBars(cur.hue, true, hueRow);
            StudioGUI.Count("colour.saturation");
            sat = EditorGUILayout.Slider(new GUIContent(Loc.T("Saturation"), Loc.T("−1 grey · 0 unchanged · +1 twice as vivid")), cur.saturation, -1f, 1f);
            StudioGUI.Count("colour.brightness");
            bri = EditorGUILayout.Slider(new GUIContent(Loc.T("Brightness"), Loc.T("−1 black · 0 unchanged · +1 twice as bright")), cur.brightness, -1f, 1f);
            if (EditorGUI.EndChangeCheck())
            {
                if (hue != cur.hue) LearnLater(LearnEvents.RecolourHue);
                if (ByPart) SetPartValues(part, hue, sat, bri);
                else
                {
                    Undo.RecordObject(this, "Recolour");
                    _rc.hue = hue; _rc.saturation = sat; _rc.brightness = bri;
                    ApplyRecolour();
                }
            }
            if (Advanced && (!ByPart || part != null)) DrawShiftRow(part, palette);
        }

        void DrawShiftRow(RecolourPartLayer part, List<Color> palette)
        {
            string shiftTo = Loc.T("Or shift the selected colour to");
            bool hasSource = palette.Count > 0 && _rcSourceSwatch < palette.Count;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent(Loc.T("Shift to"), shiftTo), StudioGUI.Hint, GUILayout.Width(46f));
                var src = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18));
                if (hasSource && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(src, palette[_rcSourceSwatch]);
                    StudioGUI.DrawBorder(src, StudioGUI.Accent, 1);
                }
                GUILayout.Label("→", GUILayout.Width(14));
                StudioGUI.Count("colour.shiftTo");
                _rcTarget = EditorGUILayout.ColorField(new GUIContent("", shiftTo), _rcTarget, true, false, false, GUILayout.MinWidth(35), GUILayout.ExpandWidth(true));
                using (new EditorGUI.DisabledScope(!hasSource))
                {
                    var shiftLabel = new GUIContent(Loc.T("Apply"), Loc.T("Sets hue and saturation so the selected colour (orange outline above) becomes this colour"));
                    if (GUILayout.Button(shiftLabel, GUILayout.Width(Mathf.Max(40f, GUI.skin.button.CalcSize(shiftLabel).x + 2f))))
                    {
                        if (ByPart) ShiftPartToColour(part, palette, _rcSourceSwatch, _rcTarget, _rcMatchBrightness);
                        else
                        {
                            Undo.RecordObject(this, "Recolour");
                            Recolour.Match(_rcPalette[_rcSourceSwatch], _rcTarget, _rc, _rcMatchBrightness, PreviewOklab);
                            ApplyRecolour();
                        }
                    }
                }
            }
        }

        void DrawRecolourActions()
        {
            GUILayout.Space(2);
            StudioGUI.Count("colour.keepChanges");
            string safety = Loc.T("Note: people whose VRChat Safety settings block custom shaders see a fallback that ignores these shader colour settings. " +
                                  "To change the colour for them too, press Put it in the texture, then save a PNG.");
            string keepHint = Loc.T("Changes go straight onto the materials, like editing them in the Inspector. No new texture is made. Ctrl+Z undoes; Reset puts back the starting colours.");
            using (new EditorGUILayout.HorizontalScope())
            {
                if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Keep changes"), keepHint + "\n" + safety + "\n" + Loc.T("Keep these colours and start fresh")),
                        _rcView.whyKeep, null, GUILayout.Height(26)))
                    FinishRecolour();
                var put = new GUIContent(Loc.T("Put it in the texture"),
                    Loc.T("Moves this colour into a layer, so a saved PNG carries it, also on Quest and for people who block custom shaders. The shader colours go back to how they were. Ctrl+Z undoes it."));
                if (StudioGUI.ButtonWhy(put, _rcView.whyPut, null, GUILayout.Height(26)))
                    EditorApplication.delayCall += () =>
                    {
                        if (this == null) return;
                        string why = RecolourIntoTexture(out _);
                        if (why != null) Toast(why, MessageType.Warning, 6f);
                    };
            }
            if (_rcView.whyPut != null) StudioGUI.HintLine(_rcView.whyPut);
        }

        void DrawMaterialSettingsLink()
        {
            if (_material == null) return;
            Rect r;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent(Loc.T("Material settings…"), Loc.T("Opens the material's own settings in a small window")),
                        EditorStyles.miniButton, GUILayout.ExpandWidth(false))) _rcOpenSettings = true;
                r = GUILayoutUtility.GetLastRect();
                GUILayout.FlexibleSpace();
            }
            StudioGUI.Count("recolour.materialSettings", r);
            if (_rcOpenSettings && Event.current.type == EventType.Repaint)
            {
                _rcOpenSettings = false;
                StudioGUI.Popover(r, new Vector2(340f, 440f), _ => DrawMaterialSettingsPopover(), this);
            }
        }

        void DrawMaterialSettingsPopover()
        {
            _rcSettingsScroll = EditorGUILayout.BeginScrollView(_rcSettingsScroll);
            DrawQuickMaterialBody();
            EditorGUILayout.EndScrollView();
        }

        // ---- Pieces ----

        void DrawPiecesList()
        {
            SyncPartSelection();
            if (_comp == null || _uv == null)
            {
                bool pick = StudioGUI.Banner(StudioGUI.BannerKind.Problem, _uv == null && _comp != null
                    ? Loc.T("This part has no pieces to pick, so only Everything works here.")
                    : Loc.T("Pick the part and its texture in Pick first."), _uv == null && _comp != null ? null : Msg.BtnGoToPick);
                if (pick) SetTab(Tab.Target);
                return;
            }
            if (!MainSlotEdited)
            {
                var main = MaterialMainTexture;
                bool edit = StudioGUI.Banner(StudioGUI.BannerKind.Problem, main != null
                    ? Loc.F("Groups colour the main texture (‘{0}’), but ‘{1}’ is open.", main.name, CurrentSlot?.texture?.name)
                    : Loc.T("This material has no main texture to colour."), main != null ? Loc.F("Edit ‘{0}’", main.name) : null);
                if (edit) QueuePrepareByPart();
                return;
            }

            StudioGUI.Count("colour.parts");
            System.Action pending = null;
            var parts = Parts;
            var e = Event.current;
            for (int k = parts.Count - 1; k >= 0; k--)
            {
                var p = parts[k];
                bool current = p.id == _rcPartId;
                var row = EditorGUILayout.BeginHorizontal(GUILayout.Height(22));
                if (e.type == EventType.Repaint && current) EditorGUI.DrawRect(row, StudioGUI.RowActive);
                if (e.type == EventType.MouseDown && e.button == 0 && row.Contains(e.mousePosition) && !current) { var pp = p; pending = () => SelectPart(pp); }

                var sw = GUILayoutUtility.GetRect(18, 18, GUILayout.Width(18), GUILayout.Height(20));
                sw.y += 2; sw.height = 16;
                if (e.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(sw, p.swatch);
                    StudioGUI.DrawBorder(sw, current ? StudioGUI.Accent : StudioGUI.HeaderLine, current ? 2 : 1);
                }
                if (current)
                {
                    EditorGUI.BeginChangeCheck();
                    string nm = EditorGUILayout.DelayedTextField(p.name, GUILayout.MinWidth(40));
                    if (EditorGUI.EndChangeCheck() && !string.IsNullOrWhiteSpace(nm))
                    {
                        Undo.RecordObject(_recipe, "Rename part");
                        p.name = nm.Trim();
                        MarkEdited();
                    }
                }
                else GUILayout.Label(new GUIContent(p.name, Loc.T("Click to colour this group")), p.enabled ? StudioGUI.RowLabel : StudioGUI.RowLabelDisabled, GUILayout.MinWidth(40));
                int n = p.islands.Count(i => i >= 0);
                string info = (n == 0 ? Loc.T("no pieces") : Loc.F("{0} piece{1}", n, n == 1 ? "" : "s")) + (p.IsIdentity ? " · " + Loc.T("unchanged") : p.IsTint ? " · " + Loc.T("tint") : $" · {p.hue:+0;-0;0}°");
                GUILayout.Label(info, StudioGUI.MiniRight, GUILayout.Width(Mathf.Min(110f, Mathf.Max(60f, StudioGUI.MiniRight.CalcSize(new GUIContent(info)).x + 2f))));
                var group = p;
                StudioGUI.OverflowButton(m => StudioGUI.AddItem(m, Loc.T("Delete group"), true, null, () =>
                    EditorApplication.delayCall += () => { if (this != null) { DeletePart(group); Repaint(); } }));
                EditorGUILayout.EndHorizontal();
            }
            DrawColourPartActions(PanelContentWidth, false, ref pending);

            if (_rcView.others > 0)
            {
                string text = _rcView.others == 1 ? Loc.T("1 more part uses this texture with its own material and will change too when you save.")
                    : Loc.F("{0} more parts use this texture with their own material and will change too when you save.", _rcView.others);
                if (StudioGUI.Banner(StudioGUI.BannerKind.Info, text, Loc.T("Include them"), null, Loc.T("Include them so they can be coloured too"))) QueuePrepareByPart();
            }
            if (pending != null) { EditorApplication.delayCall += () => { if (this != null) { pending(); Repaint(); } }; }
        }

        // ---- Affects (More options) ----

        static string GroupLabel(string g) => g switch
        {
            "main" => Loc.T("Main texture"),
            "shadows" => Loc.T("Shadow colours"),
            "rim" => Loc.T("Rim light"),
            "matcap" => Loc.T("Matcap tints"),
            "outline" => Loc.T("Outline"),
            "emission" => Loc.T("Emission (glow)"),
            _ => Loc.T("Backlight, reflection, glitter"),
        };

        void DrawAffectsCard()
        {
            var supported = AvatarMaterials().Where(Recolour.Supports).ToList();
            int included = supported.Count(m => _rcEntries.Any(entry => entry.material == m));
            StudioGUI.Count("colour.otherMaterials");
            StudioGUI.Card(ref _openAffects, Loc.T("Affects"), Loc.F("{0} of {1} materials", included, supported.Count), "material");
            if (_openAffects)
            {
                StudioGUI.SubHead(Loc.T("Materials"));
                DrawMaterialPicker();
                StudioGUI.SubHead(Loc.T("What also changes"));
                DrawWhatAlsoChanges();
                if (_rcEntries.Count > 0)
                {
                    StudioGUI.SubHead(Loc.T("Material tint"));
                    DrawMainTintAction();
                }
            }
            StudioGUI.EndCard();
        }

        void DrawMaterialPicker()
        {
            var all = AvatarMaterials();
            var supported = all.Where(Recolour.Supports).ToList();
            int included = supported.Count(m => _rcEntries.Any(entry => entry.material == m));
            if (included < _rcEntries.Count)
                StudioGUI.HintLine(Loc.T("Some included materials are unavailable. Choose a scope to update the list."));
            using (new EditorGUI.DisabledScope(_needsRebuild))
            {
                int scope = StudioGUI.Segmented(-1, new[]
                {
                    new GUIContent(Loc.T("Same texture"), Loc.T("This material and the avatar's materials that use the same main texture")),
                    new GUIContent(Loc.T("All supported"), Loc.T("Every Poiyomi / lilToon material on this avatar")),
                    new GUIContent(Loc.T("Only this"), Loc.T("Include only the material picked in Avistry")),
                    new GUIContent(Loc.T("Whole outfit"), Loc.T("Every material except skin and eyes (found by name and by Poiyomi's Skin lighting). You can still tick them yourself.")),
                }, null, 22f);
                StudioGUI.Count("colour.materialScope", GUILayoutUtility.GetLastRect());
                if (scope >= 0)
                    EditorApplication.delayCall += () => { if (this != null) { SetRecolourMaterialScope((RecolourMaterialScope)scope); Repaint(); } };
            }

            float h = Mathf.Min(150f, all.Count * 20f + 4f);
            _rcListScroll = EditorGUILayout.BeginScrollView(_rcListScroll, GUILayout.Height(h));
            foreach (var m in all)
            {
                bool editable = Recolour.Supports(m);
                bool on = _rcEntries.Any(e => e.material == m);
                bool locked = editable && MaterialWriter.IsPoiyomiLocked(m);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!editable || _needsRebuild))
                    {
                        bool now = EditorGUILayout.ToggleLeft(new GUIContent(m.name + (m == _material ? Loc.T("  (this)") : ""),
                            editable ? AssetDatabase.GetAssetPath(m) : Loc.T("Not a Poiyomi or lilToon material")), on, GUILayout.MinWidth(40));
                        if (now != on) SetRecolourIncluded(m, now);
                    }
                    string tag = !editable ? Loc.T("other") : (ShaderProfiles.Detect(m.shader) == ShaderFamily.Poiyomi ? "Poi" : "lil");
                    string leftOut = editable ? RecolourLeftOut(m) : null;
                    if (leftOut != null) tag = leftOut == "eyes" ? Loc.T("eyes") : Loc.T("skin");
                    if (locked) tag = Loc.T("locked");
                    var tagContent = new GUIContent(tag, locked ? Loc.T("Locked (optimised) Poiyomi material. It ignores colour changes. It is not unlocked automatically: press Unlock below (Poiyomi locks it again when you upload).") : null);
                    GUILayout.Label(tagContent, StudioGUI.MiniRight, GUILayout.Width(StudioGUI.MiniRight.CalcSize(tagContent).x + 2f));
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // One list: each colour source of the material with its toggle; the flags no source row covers follow.
        void DrawWhatAlsoChanges()
        {
            var shown = new HashSet<string>();
            foreach (var src in _rcSources.OrderByDescending(x => x.colourful))
            {
                shown.Add(src.group);
                string tone = src.colourful < 0.1f ? Loc.T("grey") : src.colourful < 0.35f ? Loc.T("a little colour") : Loc.T("colourful");
                DrawFollowRow(src.group, src.label + "  (" + tone + ")", Loc.F("{0}  ({1:0}% of this texture has real colour)", src.label, src.colourful * 100f), src.swatch, src.canShift);
            }
            foreach (var g in new[] { "main", "shadows", "rim", "matcap", "outline", "emission", "other" })
            {
                if (shown.Contains(g)) continue;
                DrawFollowRow(g, GroupLabel(g), g == "emission" ? Loc.T("Off by default: glow colours are often meant to stay as they are") : null, null, true);
            }
            var shadowNote = Recolour.ShadowNote(_material);
            if (shadowNote != null) StudioGUI.HintLine(shadowNote);
        }

        void DrawFollowRow(string group, string label, string tooltip, Color? swatch, bool canShift)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var sw = GUILayoutUtility.GetRect(16, 16, GUILayout.Width(16), GUILayout.Height(18));
                sw.y += 1; sw.height = 16;
                if (swatch.HasValue && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(sw, swatch.Value);
                    StudioGUI.DrawBorder(sw, StudioGUI.HeaderLine, 1);
                }
                var nameR = GUILayoutUtility.GetRect(40f, 18f, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true));
                GUI.Label(nameR, new GUIContent(StudioGUI.Fit(label, StudioGUI.RowLabel, nameR.width), tooltip ?? label), StudioGUI.RowLabel);
                if (canShift)
                {
                    bool on = GroupFlag(group);
                    bool now = GUILayout.Toggle(on, new GUIContent(on ? Loc.T("Included") : Loc.T("Not included"),
                        on ? Loc.T("The recolour changes this") : Loc.T("Click to let the recolour change this too")), EditorStyles.miniButton, GUILayout.Width(84));
                    if (now != on)
                    {
                        Undo.RecordObject(this, "Recolour");
                        SetGroupFlag(group, now);
                        ApplyRecolour();
                    }
                }
                else
                    GUILayout.Label(new GUIContent(Loc.T("use Layers"), Loc.T("This shader can't shift this texture's colour without baking. Recolour it in the layers in Paint instead.")),
                        StudioGUI.MiniRight, GUILayout.Width(84));
            }
        }

        // ---- Notes ----

        void AddPoiyomiColourNoteItems(List<StudioGUI.Note> into)
        {
            var m = _material;
            if (m == null || ShaderProfiles.Detect(m.shader) != ShaderFamily.Poiyomi) return;
            var e = _rcEntries.FirstOrDefault(x => x.material == m);
            float Base(string p, float fallback = 0) => e != null ? e.BaseFloat(p, fallback) : (m.HasProperty(p) ? m.GetFloat(p) : fallback);
            bool hueOn = Base("_MainColorAdjustToggle") > 0.5f && Base("_MainHueShiftToggle") > 0.5f;
            void Add(string text, string action = null, System.Action fn = null, string tip = null) =>
                into.Add(new StudioGUI.Note { text = text, tooltip = tip, state = StudioGUI.Check.Note, actionLabel = action, action = fn });

            if (hueOn && m.HasProperty("_MainHueShiftSelectOrShift") && Base("_MainHueShiftSelectOrShift", 1) < 0.5f)
                Add(Loc.T("This material uses Hue Select (every colour set to one hue), so Hue moves that single hue instead of rotating the colours."));
            if (m.HasProperty("_MainHueShiftSpeed") && Mathf.Abs(m.GetFloat("_MainHueShiftSpeed")) > 1e-4f)
                Add(Loc.T("The hue is animated (Hue Shift Speed isn't 0), so in VRChat the colours keep cycling from this starting point."));
            if (hueOn && Base("_MainHueShiftColorSpace") > 0.5f)
                Add(Loc.T("This material uses the older HSV colour space for hue shifting. Poiyomi recommends OKLab: colours stay evenly bright as the hue turns."),
                    Loc.T("Switch to OKLab"), () => SwitchToOklab(m),
                    Loc.T("Sets Color Space to OKLab for the main hue shift and the feature hue shifts that are on (Ctrl+Z undoes)"));
            var themes = Recolour.LinkedThemes(m);
            if (themes.Count > 0)
                Add(Loc.F("Some colours are linked to Global Theme Color {0}; those use the theme's colour, so the theme colour is shifted instead.", string.Join(", ", themes)));
            int al = Recolour.AudioLinkDrivenCount(m);
            if (al > 0)
                Add(al == 1 ? Loc.T("1 colour is driven by AudioLink themes and changes with music; a recolour can't move it.") : Loc.F("{0} colours are driven by AudioLink themes and change with music; a recolour can't move them.", al));
        }

        // ---- Reveal ----

        partial void RevealInColourSaveCore(string id, ref bool handled)
        {
            switch (id)
            {
                case "colour.reset":
                case "colour.keepChanges":
                case "colour.scope":
                case "colour.parts":
                case "colour.recolourPieces":
                case "colour.pickOnModel":
                case "colour.swatches":
                case "colour.cover":
                case "colour.hue":
                case "colour.saturation":
                case "colour.brightness":
                case "colour.shiftTo":
                case "colour.matchBrightness":
                case "colour.tintColour":
                case "colour.tintStrength":
                case "colour.changes":
                    _openRecolourControls = true; _rcMatchView = false; handled = true; break;
                case "colour.unlock":
                    handled = true; break;
                case "colour.copyFrom":
                case "colour.matchGoPick":
                    _openRecolourControls = true;
                    if (!ByPart) { _rcMatchView = true; _rcMatchFor = _material; }
                    handled = true; break;
                case "colour.otherMaterials":
                case "colour.materialScope":
                case "colour.mainTint":
                    if (id == "colour.materialScope" && !Advanced) _openRecolourControls = true;
                    else _openAffects = true;
                    handled = true; break;
                case "recolour.poiyomiAnimated":
                case "recolour.poiyomiClearAnimation":
                    _openPoiyomiAnimatedSettings = id == "recolour.poiyomiClearAnimation" || _openPoiyomiAnimatedSettings;
                    _openRecolourControls = true;
                    _rcOpenSettings = true;
                    handled = true; break;
                case "save.save":
                case "save.goToPaint":
                case "save.reviewLayers":
                case "save.changeLayers":
                case "save.continueEditing":
                case "save.showPng":
                case "save.showMaterial":
                case "save.showEdit":
                case "save.useOriginal":
                    _openSaveResult = true; handled = true; break;
                case "save.saveAs":
                case "save.options":
                case "save.dither":
                case "save.saveLater":
                case "save.exportStylePack":
                case "save.openStylePack":
                case "save.mapAo":
                case "save.mapNormal":
                case "save.mapFace":
                    _openMoreWays = true; handled = true; break;
                case "drafts.browse":
                    if (_tab != Tab.Save) break;
                    _openMoreWays = true; _openSaveResult = true; handled = true; break;
            }
        }
    }
}

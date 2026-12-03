using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        const int RecipePickerControl = 61710;

        [NonSerialized] bool _draftsPending, _openPickNotes;
        [NonSerialized] Rect _savedEditAnchor, _partCardAnchor;
        [NonSerialized] Renderer _pickSuggested;

        // Pick is one card. Recovery, the part, its texture and the way back to a saved edit (last row) are all that shows by default;
        // rare tools open as a Tool card below it (Part menu) and everything else is in Layers, Save or View.
        void DrawTargetTab()
        {
            var e = Event.current;
            if (e.type == EventType.Layout)
            {
                RefreshRecentParts();
                _pickSuggested = SuggestedRenderer;
            }
            HandleRecipePicked();
            ShowPendingDrafts();

            DrawRecoveryBanner();
            DrawOtherAvatarBanner();

            bool loaded = _renderer != null;
            StudioGUI.Count("pick.part");
            StudioGUI.Card(ref _openPickPart, Loc.T("Part"), loaded ? _renderer.name : null, null, loaded ? FillPartCardMenu : (Action<GenericMenu>)null, true);
            if (Event.current.type == EventType.Repaint) _partCardAnchor = GUILayoutUtility.GetLastRect();
            if (_openPickPart)
            {
                if (loaded) DrawPartCard(_pickSuggested);
                else DrawFirstPart(_pickSuggested);
                // With a part loaded the way back to a saved edit lives in the Part menu, so the card stays one row shorter.
                if (!loaded)
                {
                    GUILayout.Space(2f);
                    DrawSavedEditRow();
                }
            }
            StudioGUI.EndCard();

            if (loaded)
            {
                DrawEditedCopyBanner();
                DrawToolHintBanner();
            }
            DrawToolCardSlot(Tab.Target);
        }

        void DrawFirstPart(Renderer suggested)
        {
            DrawPartField();
            if (suggested != null)
            {
                var root = TargetResolver.AvatarRoot(suggested);
                string label = root != null && root != suggested.transform ? $"{root.name} / {suggested.name}" : suggested.name;
                StudioGUI.Count("pick.partButton");
                if (StudioGUI.PrimaryButton(new GUIContent(Loc.F("Edit {0}", label), root != null
                        ? Loc.F("Use the part selected in the Hierarchy: ‘{0}’ on the avatar ‘{1}’. Check the avatar name is the one you mean.", suggested.name, root.name)
                        : Loc.F("Use the part selected in the Hierarchy: ‘{0}’. Check the avatar name is the one you mean.", suggested.name)), StudioGUI.InfoBlue))
                    SetRendererChecked(suggested);
            }
            StudioGUI.HintLine(Loc.T("Click a part in the Hierarchy, then press the button."),
                Loc.T("Click the part you want to change (body, shirt, hair) in the Hierarchy window, then press the button. Any part of the avatar works. Or drag it onto the texture area on the left, or choose it from the list."));
        }

        void DrawPartCard(Renderer suggested)
        {
            DrawPartField();
            if (suggested != null)
            {
                StudioGUI.Count("pick.switchPart");
                if (GUILayout.Button(new GUIContent(Loc.F("Edit ‘{0}’", suggested.name), Loc.F("Edit ‘{0}’, the part selected in the Hierarchy", suggested.name)), EditorStyles.miniButton))
                    SetRendererChecked(suggested);
            }
            DrawTextureRows();
        }

        // The one Part field: a dropdown that also takes a part dragged from the Hierarchy.
        void DrawPartField()
        {
            var r = EditorGUILayout.GetControlRect(false, 20f);
            string text = _renderer != null
                ? _renderer.name + " (" + ObjectNames.NicifyVariableName(_renderer.GetType().Name) + ")"
                : Loc.T("Choose a part…");
            HandlePartDrop(r);
            var content = new GUIContent(StudioGUI.Fit(text, EditorStyles.popup, r.width - 18f), Loc.T("Lists the parts of the selected avatar, or of the open scenes when nothing is selected. You can also drag a part here."));
            StudioGUI.Count("pick.partList", r);
            if (EditorGUI.DropdownButton(r, content, FocusType.Keyboard, EditorStyles.popup))
            {
                var menu = new GenericMenu();
                FillPartMenu(menu);
                menu.DropDown(r);
            }
        }

        void HandlePartDrop(Rect r)
        {
            var e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !r.Contains(e.mousePosition)) return;
            Renderer picked = null;
            foreach (var o in DragAndDrop.objectReferences)
                if (picked == null && o != null) picked = ResolveRenderer(o);
            if (picked == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Link;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                EditorApplication.delayCall += () => { if (this != null) SetRendererChecked(picked); };
            }
            e.Use();
        }

        void FillPartCardMenu(GenericMenu menu)
        {
            bool ready = _renderer != null && _material != null;
            StudioGUI.AddItem(menu, Loc.T("Copy settings from another part…"), ready, Loc.T("Pick a part first."), () => OpenToolCard(ToolCard.CopySettings));
            StudioGUI.AddItem(menu, Loc.T("Check materials…"), _renderer != null, Loc.T("Pick a part first."), () => OpenToolCard(ToolCard.CheckMaterials));
            var edit = OriginalSourceEdit();
            StudioGUI.AddItem(menu, Loc.T("Use the original again"), CanUseOriginal(edit), Loc.T("The avatar already wears the original material."),
                () => EditorApplication.delayCall += () => { if (this != null && edit != null) UseOriginalMaterial(edit); });
            menu.AddSeparator("");
            FillSavedEditMenu(menu, Loc.T("Open a saved edit") + "/");
            menu.AddSeparator("");
            var anchor = _partCardAnchor;
            menu.AddItem(new GUIContent(Loc.T("About this part")), false, () => InfoPopup.Show(anchor, "mesh"));
            StudioGUI.AddItem(menu, Loc.T("Select in Hierarchy"), _renderer != null, Loc.T("Pick a part first."), () =>
            {
                if (_renderer == null) return;
                Selection.activeGameObject = _renderer.gameObject;
                EditorGUIUtility.PingObject(_renderer.gameObject);
            });
        }

        // Material (only with several) and Texture. The previous/next steppers are More options only.
        void DrawTextureRows()
        {
            var mats = _renderer.sharedMaterials;
            if (mats.Length > 1)
            {
                var names = mats.Select((m, i) => NoSubmenu($"{i}: {(m != null ? m.name : Loc.T("(empty)"))}")).ToArray();
                int index = Mathf.Clamp(_materialIndex, 0, names.Length - 1);
                ChoiceField(Loc.T("Material"), Loc.T("This part has several materials"), names[index], index, names.Length, "pick.surface",
                    menu =>
                    {
                        for (int i = 0; i < names.Length; i++) { int pick = i; menu.AddItem(new GUIContent(names[i]), i == _materialIndex, () => PickMaterial(pick)); }
                    }, step => PickMaterial(Mathf.Clamp(index + step, 0, names.Length - 1)));
            }

            if (_slots.Count > 0)
            {
                var slot = CurrentSlot;
                int index = Mathf.Clamp(_slotIndex, 0, _slots.Count - 1);
                string tip = Loc.T("The textures this material uses. Colour textures are the usual choice.");
                if (slot != null && slot.role == TextureRole.Mask)
                    tip += "\n" + (slot.channelInfo != null
                        ? Loc.F("Mask texture: white = effect on, black = off ({0}). Paint white or black, or choose a mask template in Paint.", slot.channelInfo)
                        : Loc.T("Mask texture: white = effect on, black = off. Paint white or black, or choose a mask template in Paint."));
                ChoiceField(Loc.T("Texture"), tip, SlotLabel(_slots[index], false), index, _slots.Count, "pick.image",
                    menu =>
                    {
                        var colour = Enumerable.Range(0, _slots.Count).Where(i => !IsMaskOrNormal(_slots[i])).ToList();
                        var other = Enumerable.Range(0, _slots.Count).Where(i => IsMaskOrNormal(_slots[i])).ToList();
                        foreach (int i in colour) { int pick = i; menu.AddItem(new GUIContent(SlotLabel(_slots[i]), _slots[i].assetPath), i == _slotIndex, () => PickSlot(pick)); }
                        if (other.Count == 0) return;
                        if (colour.Count > 0) menu.AddSeparator("");
                        menu.AddDisabledItem(new GUIContent(Loc.T("Masks and normal maps")));
                        foreach (int i in other) { int pick = i; menu.AddItem(new GUIContent(SlotLabel(_slots[i]), _slots[i].assetPath), i == _slotIndex, () => PickSlot(pick)); }
                    }, step => PickSlot(Mathf.Clamp(index + step, 0, _slots.Count - 1)), SlotLabel(_slots[index]));
            }

            var current = CurrentSlot;
            if (current == null || _comp == null) { DrawNoTextureStatus(); return; }

            if (current.role == TextureRole.Normal)
                StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("This image stores surface bumps. To paint, choose a colour or mask in the Texture list above."));
            DrawFixBanners(current);
            DrawSharedLine();
            if (Advanced) DrawPickNotes(current);
        }

        static bool IsMaskOrNormal(TextureSlot s) => s.role == TextureRole.Mask || s.role == TextureRole.Normal;

        static string SlotLabel(TextureSlot s, bool withTexture = true) => NoSubmenu(s.displayName + (s.featureOff ? Loc.T("  (feature off)") : "") + (!withTexture ? "" :
            $"  ·  {(s.texture != null ? s.texture.name : Loc.T("(missing)"))}"));

        void PickMaterial(int mi)
        {
            if (mi == _materialIndex || !ConfirmTargetChange("material")) return;
            Undo.RecordObject(this, "Change material");
            RememberSelectionBeforeSwitch();
            _materialIndex = mi; _slotIndex = 0; _slotChosenByUser = false; _selection.Clear(); ClearFaceSelection(); _needsRebuild = true;
            Learn.Did(LearnEvents.MaterialSwitched);
            Repaint();
        }

        void PickSlot(int si)
        {
            if (si == _slotIndex || !ConfirmTargetChange("texture")) return;
            Undo.RecordObject(this, "Change texture");
            ChooseSlot(si);
            Learn.Did(LearnEvents.TexturePicked);
        }

        // The label column is as wide as the longer of Material and Texture, so both dropdowns line up and get the room.
        static float ChoiceLabelWidth() =>
            Mathf.Max(EditorStyles.label.CalcSize(new GUIContent(Loc.T("Material"))).x, EditorStyles.label.CalcSize(new GUIContent(Loc.T("Texture"))).x) + 6f;

        static Rect ChoiceLabel(Rect row, GUIContent label)
        {
            float w = ChoiceLabelWidth();
            float old = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = w;
            try { return EditorGUI.PrefixLabel(row, label); }
            finally { EditorGUIUtility.labelWidth = old; }
        }

        // A labelled dropdown built from a menu. In More options the previous/next steppers return, with the arrow keys
        // and Shift+scroll they always had.
        void ChoiceField(string label, string tip, string shown, int index, int count, string controlId, Action<GenericMenu> fill, Action<int> step, string shownTip = null)
        {
            var row = EditorGUILayout.GetControlRect();
            var field = ChoiceLabel(row, new GUIContent(label, tip));
            const float arrow = 18f;
            float side = Advanced ? arrow + 2f : 0f;
            var body = new Rect(field.x + side, field.y, Mathf.Max(0f, field.width - 2f * side), field.height);
            var e = Event.current;
            string focus = "AvistryPick" + controlId;
            int direction = 0;
            if (Advanced && GUI.enabled)
                direction = ChoiceInput(row, e.type == EventType.KeyDown && GUI.GetNameOfFocusedControl() == focus, e);
            if (direction != 0) e.Use();
            GUI.SetNextControlName(focus);
            var content = new GUIContent(StudioGUI.Fit(shown, EditorStyles.popup, body.width - 18f), shownTip ?? shown);
            if (EditorGUI.DropdownButton(body, content, FocusType.Keyboard, EditorStyles.popup))
            {
                var menu = new GenericMenu();
                fill(menu);
                menu.DropDown(body);
            }
            if (Advanced)
            {
                using (new EditorGUI.DisabledScope(index <= 0))
                    if (GUI.Button(new Rect(field.x, field.y, arrow, field.height), new GUIContent("‹", Loc.T("Previous choice. Focus this field and press an arrow key, or hold Shift while scrolling here.")), EditorStyles.miniButtonLeft))
                        direction = -1;
                using (new EditorGUI.DisabledScope(index >= count - 1))
                    if (GUI.Button(new Rect(field.xMax - arrow, field.y, arrow, field.height), new GUIContent("›", Loc.T("Next choice. Focus this field and press an arrow key, or hold Shift while scrolling here.")), EditorStyles.miniButtonRight))
                        direction = 1;
            }
            StudioGUI.Count(controlId, row);
            if (direction != 0) step(direction);
        }

        // What went wrong while there is no texture yet, one Banner each.
        void DrawNoTextureStatus()
        {
            if (WaitingForPreview) return;
            if (_statusFix == StatusFix.PickAnotherMesh)
            {
                StudioGUI.Count("pick.pickAnotherMesh");
                if (StudioGUI.Banner(StudioGUI.BannerKind.Warning, SlotStatusText(), Msg.BtnPickMesh)) DrawPartListMenu();
            }
            else if (_statusFix == StatusFix.RetryPreview)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (StudioGUI.Banner(StudioGUI.BannerKind.Warning, string.IsNullOrEmpty(_status) ? SlotStatusText() : _status, Loc.T("Retry preview")))
                        RetryTexturePreview();
                    StudioGUI.OverflowButton(menu => menu.AddItem(new GUIContent(Msg.BtnOpenConsole), false, OpenConsole));
                }
                GUILayout.Space(2f);
            }
            else if (!string.IsNullOrEmpty(_status) && !CanStartUnityTexture)
                StudioGUI.Banner(StudioGUI.BannerKind.Warning, _status);
            if (CanStartUnityTexture)
            {
                bool create = StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Start with a white texture on a material copy for this part."), Loc.T("Create a texture and paint"));
                StudioGUI.Count("pick.starterTexture");
                if (create) QueueStarterTexture();
            }
        }

        // One Warning Banner per import problem with [Fix]; the settings that are only worth a look sit in the notes.
        void DrawFixBanners(TextureSlot slot)
        {
            if (slot.featureOff)
            {
                StudioGUI.Count("pick.switchFeatureOn");
                if (StudioGUI.Banner(StudioGUI.BannerKind.Problem, Msg.M23FeatureSwitchedOff(), Msg.BtnSwitchOn))
                    if (SwitchFeatureOn(slot)) _needsRebuild = true;
            }
            var issues = MaterialWriter.ImportIssues(slot).Where(x => !x.advancedOnly).ToList();
            int fixable = issues.Count(x => x.fix != null);
            string fixTip = Loc.T("Changes this texture's import settings (affects every material that uses it)");
            bool firstFix = true;
            foreach (var issue in issues)
            {
                var kind = issue.problem ? StudioGUI.BannerKind.Problem : StudioGUI.BannerKind.Warning;
                if (issue.fix == null) { StudioGUI.Banner(kind, issue.text, null, "import-settings"); continue; }
                bool clicked;
                Rect row;
                bool withAll = firstFix && fixable > 1;
                firstFix = false;
                using (var line = new EditorGUILayout.HorizontalScope())
                {
                    clicked = StudioGUI.Banner(kind, issue.text, Loc.T("Fix"), "import-settings", fixTip + "\n" + issue.fixLabel);
                    if (withAll)
                    {
                        var all = issues.Where(x => x.fix != null).ToList();
                        var rect = StudioGUI.OverflowButton(menu => menu.AddItem(new GUIContent(Loc.F("Fix all ({0})", all.Count)), false, () => FixImports(slot, all)));
                        StudioGUI.Count("pick.fixAllImport", rect);
                    }
                    row = line.rect;
                }
                GUILayout.Space(2f);
                StudioGUI.Count("pick.fixImport", row);
                if (clicked) FixImports(slot, new List<MaterialWriter.ImportIssue> { issue });
            }
        }

        void FixImports(TextureSlot slot, List<MaterialWriter.ImportIssue> list)
        {
            foreach (var x in list) x.fix?.Invoke();
            Learn.Did(LearnEvents.ImportFixed);
            _needsRebuild = true;
            Toast(Loc.F("Updated the import settings of {0}.", slot.texture.name), MessageType.Info, 3f);
        }

        // "Shared by 3 parts · Edit together": parts on the same material always change together; other materials that use
        // this texture can be added, one by one or all, from the menu.
        void DrawSharedLine()
        {
            var same = _users.Where(u => u.renderer != null).Select(u => u.renderer).Distinct().ToList();
            var others = _textureUsers.Where(u => u.slot.renderer != null).ToList();
            int total = same.Count + others.Count;
            if (total <= 1) return;
            var row = GUILayoutUtility.GetRect(0f, 20f, GUILayout.ExpandWidth(true));
            StudioGUI.Count("pick.sharedParts", row);
            string text = Loc.F("Shared by {0} parts", total);
            string tip = Loc.T("Every part of this avatar that shows this texture. Ticked parts are edited together: " +
                "their pieces are in the texture view, you can select and paint them, and saving gives them the new texture");
            float bw = 0f;
            if (others.Count > 0)
            {
                var button = new GUIContent(Loc.T("Edit together"), Loc.T("Choose which other parts are edited with this one"));
                bw = Mathf.Min(row.width * 0.55f, EditorStyles.miniPullDown.CalcSize(button).x + 6f);
                var br = new Rect(row.xMax - bw, row.y + 1f, bw, row.height - 2f);
                if (EditorGUI.DropdownButton(br, button, FocusType.Keyboard, EditorStyles.miniPullDown))
                {
                    var menu = new GenericMenu();
                    FillSharedMenu(menu, others);
                    menu.DropDown(br);
                }
            }
            GUI.Label(new Rect(row.x, row.y, row.width - bw - 4f, row.height), new GUIContent(StudioGUI.Fit(text, StudioGUI.Hint, row.width - bw - 4f), tip), StudioGUI.Hint);
            string warn = SharedUvWarning();
            if (warn != null) StudioGUI.Banner(StudioGUI.BannerKind.Warning, warn);
        }

        // The first included part whose UV set no longer matches the texture view. One line, never one per part.
        string SharedUvWarning()
        {
            foreach (var u in _textureUsers)
            {
                if (u.slot.renderer == null || !IsAlsoIncluded(u)) continue;
                var boundChannel = BoundIncludedSlot(u, CurrentSlot.texture).uvChannel;
                int? actualChannel = TargetResolver.CommonUvChannel(u.material, u.properties);
                if (boundChannel.HasValue && boundChannel != actualChannel ||
                    actualChannel.HasValue && actualChannel.Value != (boundChannel ?? CurrentSlot.uvChannel)) return IncludedUvChangedHint;
                if (!actualChannel.HasValue) return Loc.T("This part uses the texture on several UV sets. Scene tools use the UV set from the part you picked.");
                var mesh = TargetResolver.GetSharedMesh(u.slot.renderer);
                if (mesh != null && !MeshUV.HasUvChannel(mesh, actualChannel.Value))
                    return Loc.F("This part is missing UV{0}. Edit its texture from the texture view.", actualChannel.Value);
            }
            return null;
        }

        void FillSharedMenu(GenericMenu menu, List<TargetResolver.TextureUser> others)
        {
            bool all = _textureUsers.All(IsAlsoIncluded), none = !_textureUsers.Any(IsAlsoIncluded);
            StudioGUI.AddItem(menu, Loc.T("Edit all sharing parts"), !all, Loc.T("Every sharing part is already included."), () => QueueMeshesIncluded(_textureUsers, true));
            StudioGUI.AddItem(menu, Loc.T("Edit just this part"), !none, Loc.T("No other part is included."), () => QueueMeshesIncluded(_textureUsers, false));
            menu.AddSeparator("");
            foreach (var u in others)
            {
                var user = u;
                bool included = IsAlsoIncluded(user);
                menu.AddItem(new GUIContent(NoSubmenu(user.slot.renderer.name + " · " + user.material.name)), included, () => QueueMeshesIncluded(new[] { user }, !included));
            }
        }

        // The same facts as before, collapsed into one Notes row (More options only).
        void DrawPickNotes(TextureSlot slot)
        {
            var notes = new List<StudioGUI.Note>();
            string meshes = _uv != null ? string.Join(", ", _uv.parts.Select(p => p.renderer != null ? p.renderer.name : "?").Distinct()) : "";
            int parts = _uv?.parts.Count ?? 0;
            notes.Add(new StudioGUI.Note
            {
                state = StudioGUI.Check.Ok,
                text = $"{slot.texture.name} · " + Loc.F("{0}px · {1} part{2} · {3} pieces", _comp.SourceWidth, parts, parts == 1 ? "" : "s", _uv?.islandCount ?? 0),
                tooltip = slot.assetPath + "\n" + Loc.F("Used by: {0}\nShader properties: {1}\nUV set: {2}\n{3}", meshes, string.Join(", ", slot.properties), _uv?.uvChannel ?? 0, _comp.SourceNote) +
                    "\n" + Loc.F("Preview {0} × {1} px · Source {2} × {3} px", _comp.Width, _comp.Height, _comp.SourceWidth, _comp.SourceHeight),
            });
            if (slot.role == TextureRole.Mask)
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = slot.channelInfo != null
                    ? Loc.F("Mask texture: white = effect on, black = off ({0}). Paint white or black, or choose a mask template in Paint.", slot.channelInfo)
                    : Loc.T("Mask texture: white = effect on, black = off. Paint white or black, or choose a mask template in Paint.") });
            else if (slot.role != TextureRole.Normal && slot.channelInfo != null)
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = Loc.F("Channels: {0}.", slot.channelInfo) });
            if (slot.mixedRoles)
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = Loc.T("The shader uses this texture both as colour and as a mask in different places.") });
            foreach (var uvp in slot.uvProblems)
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = uvp });
            foreach (var issue in MaterialWriter.ImportIssues(slot).Where(x => x.advancedOnly))
                notes.Add(new StudioGUI.Note
                {
                    state = issue.problem ? StudioGUI.Check.Problem : StudioGUI.Check.Note, text = issue.text, actionLabel = issue.fix != null ? Loc.T("Fix") : null,
                    action = issue.fix == null ? null : (Action)(() => FixImports(slot, new List<MaterialWriter.ImportIssue> { issue })),
                });
            if (_transparencyNote != null && slot.properties.Contains("_MainTex"))
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = _transparencyNote });
            if (MaterialWriter.IsPoiyomiLocked(_material))
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = Loc.T("Locked (optimised) Poiyomi material: texture edits work; colour settings need unlocking (Recolour does it for you).") });
            var root = TargetResolver.AvatarRoot(_renderer);
            var usage = ToolUsage.Of(root);
            int cap = usage.UploadCap;
            if (cap > 0 && Mathf.Max(slot.texture.width, slot.texture.height) > cap)
                notes.Add(new StudioGUI.Note { state = StudioGUI.Check.Note, text = Loc.F("Avatar Optimizer caps this at {0} when you upload.", cap) });
            if (notes.Count == 0) return;
            // A real fold header (visible chevron, normal row height) in the field column, not the kit's caption line.
            var row = EditorGUILayout.GetControlRect(false, 22f);
            row.xMin += ChoiceLabelWidth();
            _openPickNotes = StudioGUI.Foldout(row, _openPickNotes, new GUIContent(Loc.T("Notes") + " (" + notes.Count + ")"));
            if (!_openPickNotes) return;
            foreach (var n in notes)
            {
                string mark = n.state == StudioGUI.Check.Ok ? "✓" : n.state == StudioGUI.Check.Problem ? "✕" : "!";
                var col = n.state == StudioGUI.Check.Ok ? StudioGUI.Good : n.state == StudioGUI.Check.Problem ? StudioGUI.Danger : StudioGUI.Accent;
                using (new EditorGUILayout.HorizontalScope())
                {
                    var old = GUI.contentColor;
                    GUI.contentColor = col;
                    GUILayout.Label(mark, EditorStyles.boldLabel, GUILayout.Width(16));
                    GUI.contentColor = old;
                    GUILayout.Label(new GUIContent(n.text, n.tooltip), StudioGUI.CheckLabel, GUILayout.MinWidth(20));
                    if (!string.IsNullOrEmpty(n.actionLabel) && GUILayout.Button(n.actionLabel, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        n.action?.Invoke();
                }
            }
        }

        void DrawOtherAvatarBanner()
        {
            if (Event.current.type == EventType.Layout) OtherAvatarOf(out _);
            var other = _otherNoteMine != null ? _otherNoteAvatar : null;
            if (other == null) return;
            if (StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.F("You are editing a part of {0}. Other modules show {1}.", _otherNoteMine.name, other.name),
                    Loc.T("Pick a part"), null, Loc.F("Lists the parts of ‘{0}’. Nothing changes until you choose one.", other.name)))
                DrawPartListMenu(PartsOf(other));
        }

        // One line while this texture was made by Avistry; "Use the original again" is in the Part menu.
        void DrawEditedCopyBanner()
        {
            if (_editThatMadeTexture == null || _editThatMadeTexture.sourceTexture == null || CurrentSlot == null || _comp == null) return;
            var edit = _editThatMadeTexture;
            StudioGUI.Count("pick.editedCopy");
            if (StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.F("This texture was made by Avistry from ‘{0}’.", edit.sourceTexture.name),
                    Loc.T("Change the earlier edit instead"),
                    null, Loc.F("This texture was made by Avistry from ‘{0}’. New layers go on top of that earlier edit.", edit.sourceTexture.name) + "\n" +
                    Loc.T("Switch back to the original texture and reopen the layers that made this one")))
                OpenSavedEdit(edit);
        }

        // ---- Tool hint ----

        enum ToolHint { None, Decals, FaceShadow }
        [NonSerialized] ToolHint _toolHint;
        [NonSerialized] int _toolHintCount, _toolHintLayers, _toolHintStamp = -1;
        [NonSerialized] Material _toolHintMaterial;
        [NonSerialized] Renderer _toolHintRenderer;
        [NonSerialized] TextureSlot _toolHintSlot;
        [NonSerialized] string _scrollToGroup;

        static bool NameSuggestsFace(string name) =>
            name.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 || name.Contains("顔");

        // Looked up again only when the part, material, texture or scene changes, never on every repaint.
        void RefreshToolHint()
        {
            var slot = CurrentSlot;
            if (_toolHintStamp == _envStamp && _toolHintMaterial == _material && _toolHintRenderer == _renderer && _toolHintSlot == slot &&
                _toolHintLayers == (_recipe != null ? _recipe.layers.Count : 0)) return;
            _toolHintStamp = _envStamp; _toolHintMaterial = _material; _toolHintRenderer = _renderer; _toolHintSlot = slot;
            _toolHintLayers = _recipe != null ? _recipe.layers.Count : 0;
            _toolHintCount = 0;
            _toolHint = ToolHint.None;
            if (_material == null || _renderer == null || slot == null || _comp == null || !EditingMainTexture) return;
            int flattenable = Decals().Count(d => d.layer != null && d.blocked == null &&
                !_recipe.layers.OfType<ImageLayer>().Any(l => l.flattenedFrom == d.layer.flattenedFrom));
            if (flattenable > 0) { _toolHint = ToolHint.Decals; _toolHintCount = flattenable; return; }
            var faceProp = FaceShadow.Property(_material);
            if (faceProp != null && _material.GetTexture(faceProp) == null && NameSuggestsFace(_renderer.name)) _toolHint = ToolHint.FaceShadow;
        }

        // One Banner in both views; [Show] opens the tool where it lives without turning on More options.
        void DrawToolHintBanner()
        {
            if (Event.current.type == EventType.Layout) RefreshToolHint();
            if (_toolHint == ToolHint.None) return;
            string text = _toolHint == ToolHint.FaceShadow ? Loc.T("This face can get a face shadow map")
                : _toolHintCount == 1 ? Loc.T("1 decal can be flattened into the texture") : Loc.F("{0} decals can be flattened into the texture", _toolHintCount);
            if (StudioGUI.Banner(StudioGUI.BannerKind.Info, text, Loc.T("Show"), null, Loc.T("Goes to this tool")))
                ShowToolHint();
        }

        void ShowToolHint() => OpenToolCard(_toolHint == ToolHint.Decals ? ToolCard.Decals : ToolCard.FaceShadow);

        void SetPreviewSize(int size)
        {
            string action = Loc.T("Change preview size");
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(action);
            Undo.RecordObject(this, action);
            _workSize = size;
            if (_comp == null ? _renderer != null : PreviewSizeChanged()) _needsRebuild = true;
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
        }

        bool PreviewSizeChanged()
        {
            if (_comp == null) return false;
            int sourceSize = Mathf.Max(_comp.SourceWidth, _comp.SourceHeight);
            int previewSize = _workSize > 0 ? Mathf.Min(_workSize, sourceSize) : sourceSize;
            return Mathf.Max(_comp.Width, _comp.Height) != previewSize;
        }

        int PickChoice(GUIContent label, int current, GUIContent[] options)
        {
            float previousWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(PanelContentWidth * 0.4f, EditorStyles.label.CalcSize(label).x + 10f);
            try
            {
                int selected = Mathf.Clamp(current, 0, options.Length - 1);
                return SteppedChoice(label, selected, Enumerable.Range(0, options.Length).ToArray(),
                    (rect, i) => EditorGUI.Popup(rect, i, options));
            }
            finally { EditorGUIUtility.labelWidth = previousWidth; }
        }

        // ---- Open a saved edit ----

        void DrawSavedEditRow()
        {
            var label = new GUIContent(Loc.T("Open a saved edit"), Loc.T("Saved edits are _recipe or _edit files. New ones are in Assets/Avistry/Output or Assets/Avistry/Drafts."));
            var r = GUILayoutUtility.GetRect(label, EditorStyles.miniPullDown, GUILayout.ExpandWidth(false));
            if (Event.current.type == EventType.Repaint) _savedEditAnchor = r;
            StudioGUI.Count("drafts.browse", r);
            StudioGUI.Track("pick.reopenSave", r);
            if (!EditorGUI.DropdownButton(r, label, FocusType.Keyboard, EditorStyles.miniPullDown)) return;
            var menu = new GenericMenu();
            FillSavedEditMenu(menu, "");
            menu.DropDown(r);
        }

        void FillSavedEditMenu(GenericMenu menu, string prefix)
        {
            menu.AddItem(new GUIContent(prefix + Loc.T("Drafts…")), false, () => { if (prefix.Length > 0) _savedEditAnchor = _partCardAnchor; _draftsPending = true; Repaint(); });
            menu.AddItem(new GUIContent(prefix + Loc.T("Open style pack…")), false, () =>
            {
                var path = EditorUtility.OpenFilePanel(Loc.T("Open style pack"), Application.dataPath, StylePack.Extension);
                if (!string.IsNullOrEmpty(path)) EditorApplication.delayCall += () => { if (this != null) OpenStylePack(path); };
            });
            menu.AddItem(new GUIContent(prefix + Loc.T("Pick a recipe file…")), false, () => EditorGUIUtility.ShowObjectPicker<TextureRecipe>(null, false, "", RecipePickerControl));
            AddKeptCleanupItem(menu);
        }

        // The draft list is a popup that needs the GUI position of the button, so a menu choice opens it on the next Layout.
        void ShowPendingDrafts()
        {
            if (!_draftsPending || Event.current.type != EventType.Layout) return;
            _draftsPending = false;
            UnityEditor.PopupWindow.Show(_savedEditAnchor, new DraftChooser(this));
        }

        // The recipe picked in the object picker opens like the old field's Open button did.
        void HandleRecipePicked()
        {
            var e = Event.current;
            if (e.type != EventType.ExecuteCommand || e.commandName != "ObjectSelectorClosed" || EditorGUIUtility.GetObjectPickerControlID() != RecipePickerControl) return;
            var recipe = EditorGUIUtility.GetObjectPickerObject() as TextureRecipe;
            e.Use();
            if (recipe == null || WaitingForPreview) return;
            _recipeToLoad = recipe;
            EditorApplication.delayCall += () =>
            {
                if (this == null || _recipeToLoad == null) return;
                if (_comp == null) OpenSavedEditOnLoadedSource(_recipeToLoad);
                else OpenSavedEdit(_recipeToLoad);
            };
        }

        // ---- Reveal ----

        partial void RevealInPickCore(string id, ref bool handled)
        {
            switch (id)
            {
                case "pick.partList":
                case "pick.partButton":
                case "pick.part":
                case "pick.switchPart":
                case "pick.surface":
                case "pick.image":
                case "pick.fixImport":
                case "pick.fixAllImport":
                case "pick.switchFeatureOn":
                case "pick.sharedParts":
                case "pick.pickAnotherMesh":
                case "pick.starterTexture":
                case "pick.editedCopy":
                    _openPickPart = true;
                    handled = true;
                    break;
                case "drafts.browse":
                case "pick.reopenSave":
                    handled = _tab == Tab.Target;
                    break;
            }
        }
    }
}

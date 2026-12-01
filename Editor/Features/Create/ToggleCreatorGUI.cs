using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The Create tab of the Animations & Toggles window. `descriptor` is the avatar's VRCAvatarDescriptor component.
    // Four numbered cards, the same in both views: 1 Kind, 2 Name, 3 Parts, 4 Try and create. More options adds
    // items inside them (more kinds, "More about this switch", Record by hand), never another block.
    internal static partial class ToggleCreatorGUI
    {
        sealed class State
        {
            internal int descriptorId;
            internal PresetDef preset = TogglePresets.All[0];
            internal ToggleSpec spec;
            internal Renderer renderer;
            internal int slot, shapeIndex, optionIndex;
            internal Color colour = new Color(0.9f, 0.3f, 0.3f);
            internal Material variant;
            internal string shapeFilter = "";
            internal float from, to = 100f, sizeFactor = 1.5f;
            internal bool testing, testOn;
            internal float amount;
            internal int option;
            // Every assignment counts, so the same sentence twice in a row still reaches the toast twice.
            string _message = "";
            internal int msgSeq, msgSeen;
            internal string message { get => _message; set { _message = value ?? ""; msgSeq++; } }
            internal MessageType messageType = MessageType.Info;
            internal List<string> details = new List<string>();
            internal List<string> files = new List<string>();
            internal ToggleRecorder.Report report;
            internal readonly List<(Renderer renderer, int slot)> recordSlots = new List<(Renderer, int)>();
            internal bool showRecordMaterials, recordHand;
            internal int cacheVersion = -1;
            internal List<Renderer> renderers = new List<Renderer>();
            internal string[] rendererLabels = new string[0];
            internal List<Vrc.MenuPage> pages = new List<Vrc.MenuPage>();
            internal string[] pageLabels = new string[0];
            internal int usedBits;
            internal bool focusName;
            internal Transform sizeTarget;
            // Set when the user changed the value by hand, so defaults that follow the Scene never override it.
            internal bool nameTouched, startTouched;
            internal string startHint = "";
            // "One switch each" for several parts, and the Undo step of the last Create (see FlushMessage).
            internal bool oneEach;
            internal string undoName = "";
            // The switch the last Create made and the message it showed, so Show appears only beside that message.
            internal string createdName = "", createdMessage = "";
        }

        static State s;
        const string PresetKey = "Avistry.Create.Preset";
        // The three kinds most people want are cards; every other preset is in "More kinds" in More options.
        static readonly string[] PresetOrder = { "parts", "outfit", "shape", "colour", "glow", "dissolve", "variant", "size" };
        static readonly string[] KindCards = { "parts", "outfit", "shape" };
        // The kind starts on a sensible default, so its card begins folded and the summary shows the choice.
        static bool s_cardKind = false, s_cardName = false, s_cardParts = true, s_moreAbout, s_notesOpen;
        // The card of the step that is next stays open; a card the person opens or closes keeps that until the step moves on.
        static int s_lastStep = -1;

        // A Create test is stopped when the window closes, the tab or avatar changes, a Hierarchy click happens or the
        // editor reloads: see StopAll. Trying an existing switch lives through a click: it ends only on those other events.
        [InitializeOnLoadMethod]
        static void Watch()
        {
            Selection.selectionChanged += () => { if (!TogglePreview.Trying) StopAll(); };
        }

        // Called by FeaturesWindow when it closes or leaves this tab.
        internal static void StopAll()
        {
            if (!TogglePreview.Active) return;
            TogglePreview.Stop();
            if (s != null) s.testing = false;
        }

        internal static void Draw(Component descriptor, Action rescan, FeaturesView view = null)
        {
            if (descriptor == null || !Vrc.Available)
            {
                StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.T("Select an avatar that has a VRChat Avatar Descriptor to add switches and sliders."));
                return;
            }
            EnsureSession(descriptor);
            if (s_pendingPairs != null) ApplyPendingColourSwitch(descriptor);
            var root = descriptor.transform;

            FlushMessage(rescan, view);
            DrawBusy();
            FollowStep();
            DrawKindCard();
            DrawNameCard(descriptor);
            DrawPartsCard(root);
            DrawFinishCard(descriptor, root, rescan);
        }

        static int CurrentStep()
        {
            if (string.IsNullOrWhiteSpace(s.spec.name) && !EachMode()) return 1;
            if (s.spec.TargetCount() == 0 || (s.spec.kind == ToggleKind.PickOne && s.spec.options.Any(o => o.targets.Count == 0))) return 2;
            return 3;
        }

        static void FollowStep()
        {
            int step = CurrentStep();
            if (step == s_lastStep) return;
            // Typing the first letter of a name must not close the field being typed in.
            if (s_lastStep == 1 && GUI.GetNameOfFocusedControl() == "ats_toggle_name") return;
            s_lastStep = step;
            s_cardName = step == 1; s_cardParts = step == 2;
        }

        static void EnsureSession(Component descriptor)
        {
            if (s == null || s.descriptorId != descriptor.GetInstanceID()) Reset(descriptor);
            if (s.cacheVersion != FeatureScanner.Version) Refresh(descriptor);
        }

        // "Make a switch for this" in the Hierarchy: the Create tab opens on "Hide or show clothes and props" with
        // these parts added. Work already started in that preset is kept.
        internal static void StartWithParts(Component descriptor, GameObject[] parts)
        {
            EnsureSession(descriptor);
            if (s.preset.id != "parts") ApplyPreset(TogglePresets.Find("parts"));
            s.message = "";
            foreach (var go in parts) AddPart(s.spec.targets, go, descriptor.transform);
        }

        // Recording locks the other steps, so the one line says where to end it.
        static void DrawBusy()
        {
            if (ToggleRecorder.Active)
                StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("Recording is on, so the other steps are locked. Finish it in step 3."));
        }

        static void Reset(Component descriptor)
        {
            if (ToggleRecorder.Active) ToggleRecorder.Cancel();
            TogglePreview.Stop();
            s = new State { descriptorId = descriptor.GetInstanceID() };
            s.preset = TogglePresets.Find(EditorPrefs.GetString(PresetKey, TogglePresets.All[0].id));
            s.spec = TogglePresets.NewSpec(s.preset);
        }

        // Scans once per scene or project change, never per repaint.
        static void Refresh(Component descriptor)
        {
            s.cacheVersion = FeatureScanner.Version;
            var root = descriptor.transform;
            s.renderers = root.GetComponentsInChildren<Renderer>(true).Where(r => r is MeshRenderer || r is SkinnedMeshRenderer).ToList();
            s.rendererLabels = s.renderers.Select(r => AnimationUtility.CalculateTransformPath(r.transform, root)).ToArray();
            var graph = FeatureScanner.Get(descriptor);
            s.pages = graph.menus.Where(p => !p.repeat).ToList();
            s.pageLabels = s.pages.Select(p =>
            {
                string name = p.path.Length == 0 ? Loc.T("Main menu") : p.path;
                return p.controls.Count >= Vrc.MaxControlsPerPage ? Loc.F("{0} (full)", name) : Loc.F("{0} ({1} of 8 used)", name, p.controls.Count);
            }).ToArray();
            s.usedBits = graph.syncedBits;
            if (s.renderer != null && !s.renderers.Contains(s.renderer)) s.renderer = null;
        }

        // ---- 1. Kind ------------------------------------------------------------------------------------------

        static string ShortTitle(string id)
        {
            switch (id)
            {
                case "parts": return Loc.T("Hide or show parts");
                case "outfit": return Loc.T("Outfit set");
                case "shape": return Loc.T("Shape slider");
                case "colour": return Loc.T("Colour slider");
                case "glow": return Loc.T("Glow");
                case "dissolve": return Loc.T("Fade in and out");
                case "variant": return Loc.T("Saved colour");
                default: return Loc.T("Size");
            }
        }

        // Literal Loc.T calls so the glossary scan sees the starting names; TogglePresets.NewSpec resolves the same keys.
        static string DefaultName(string id)
        {
            switch (id)
            {
                case "parts": return Loc.T("Accessory");
                case "outfit": return Loc.T("Outfit");
                case "colour": return Loc.T("Colour");
                case "glow": return Loc.T("Glow");
                case "shape": return Loc.T("Shape");
                case "dissolve": return Loc.T("Fade");
                case "variant": return Loc.T("Colours");
                default: return Loc.T("Size");
            }
        }

        static string LockedWhy() => ToggleRecorder.Active ? Loc.T("Stop recording first.") : TogglePreview.Active ? Loc.T("Stop the test first.") : null;

        static void DrawKindCard()
        {
            bool open = s_cardKind;
            StudioGUI.Card(ref open, Loc.T("1. Kind"), ShortTitle(s.preset.id), "fx-controller");
            s_cardKind = open;
            if (open)
            {
                string locked = LockedWhy();
                // Other kinds stay reachable while one is the current one (a colour version starts on "Saved colour").
                var others = StudioMode.Advanced ? PresetOrder.Skip(KindCards.Length).ToList() : new List<string>();
                if (!KindCards.Contains(s.preset.id) && !others.Contains(s.preset.id)) others.Add(s.preset.id);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var cells = KindCards.Select(id => new GUIContent(ShortTitle(id), locked ?? Loc.T(TogglePresets.Find(id).blurb))).ToArray();
                    var enabled = locked == null ? null : new[] { false, false, false };
                    int cur = Array.IndexOf(KindCards, s.preset.id);
                    int pick = StudioGUI.Segmented(cur, cells, enabled, 34f);
                    StudioGUI.Count("features.createKind");
                    if (pick != cur && pick >= 0) ChangePreset(TogglePresets.Find(KindCards[pick]));
                    if (others.Count > 0)
                    {
                        string label = Array.IndexOf(KindCards, s.preset.id) >= 0 ? Loc.T("More kinds") : ShortTitle(s.preset.id);
                        using (new EditorGUI.DisabledScope(locked != null))
                            StudioGUI.MenuButton(new GUIContent(label, Loc.T("The other kinds of switch and slider")), m =>
                            {
                                foreach (string id in others)
                                {
                                    var p = TogglePresets.Find(id);
                                    m.AddItem(new GUIContent(Loc.T(p.title)), p == s.preset, () => { if (p != s.preset) ChangePreset(p); });
                                }
                            }, EditorStyles.popup, GUILayout.Width(110), GUILayout.Height(34));
                        if (locked != null) StudioGUI.TipOver(GUILayoutUtility.GetLastRect(), locked);
                    }
                }
            }
            StudioGUI.EndCard();
        }

        // The question runs from delayCall because a modal dialog must not open inside OnGUI.
        static void ChangePreset(PresetDef p)
        {
            bool hasWork = s.spec.TargetCount() > 0 || s.spec.name != DefaultName(s.preset.id);
            if (!hasWork) { ApplyPreset(p); return; }
            EditorApplication.delayCall += () =>
            {
                if (!StudioDialog.Ask(Loc.T("Start over?"), Loc.T("Changing the type clears what you added so far. Your avatar is not touched."), Loc.T("Start over"), Loc.T("Keep working"))) return;
                ApplyPreset(p);
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            };
        }

        static void ApplyPreset(PresetDef p)
        {
            s.preset = p;
            s.spec = TogglePresets.NewSpec(p);
            s.message = "";
            s.report = null;
            s.focusName = true;
            s.nameTouched = s.startTouched = false;
            s.startHint = "";
            EditorPrefs.SetString(PresetKey, p.id);
        }

        // ---- 2. Name ------------------------------------------------------------------------------------------

        static void DrawNameCard(Component d)
        {
            var spec = s.spec;
            bool open = s_cardName;
            StudioGUI.Card(ref open, Loc.T("2. Name"), string.IsNullOrWhiteSpace(spec.name) ? Loc.T("Not named yet") : spec.name.Trim());
            s_cardName = open;
            if (open)
            {
                float oldLabel = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = Mathf.Max(oldLabel, 190f); // "Remembered between worlds" fits
                try
                {
                    string nameTip = Loc.T("This is what you will see in the VRChat menu.");
                    GUI.SetNextControlName("ats_toggle_name");
                    EditorGUI.BeginChangeCheck();
                    spec.name = EditorGUILayout.TextField(new GUIContent(Loc.T("Name"), nameTip), spec.name);
                    if (EditorGUI.EndChangeCheck()) s.nameTouched = true;
                    StudioGUI.Count("features.createName");
                    if (s.focusName) { s.focusName = false; EditorGUI.FocusTextInControl("ats_toggle_name"); }
                    DrawWhereInMenu(d, spec);
                    if (!string.IsNullOrWhiteSpace(spec.name) && NameTaken(spec))
                        StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("This menu page already has an item with that name."));
                    DrawMemoryBanner(spec);
                    if (StudioMode.Advanced) DrawMoreAbout(spec);
                }
                finally { EditorGUIUtility.labelWidth = oldLabel; }
            }
            StudioGUI.EndCard();
        }

        static void DrawWhereInMenu(Component d, ToggleSpec spec)
        {
            if (s.pages.Count == 0)
            {
                if (ToggleCreator.UseModularAvatar(spec)) StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("The avatar has no menu yet. Modular Avatar can still add the switch; otherwise add a menu first."));
                else if (StudioGUI.EmptyState(Loc.T("This avatar has no VRChat menu yet"), Loc.T("Install Modular Avatar (free) in the VRChat Creator Companion and Avistry adds the menu for you. Or create a menu in the Avatar Descriptor under Expressions."), Loc.T("Select the Avatar Descriptor")))
                    EditorApplication.delayCall += () => { Selection.activeGameObject = d.gameObject; EditorGUIUtility.PingObject(d); };
                return;
            }
            int cur = Mathf.Max(0, s.pages.FindIndex(p => p.asset == spec.menuPage));
            int pick = EditorGUILayout.Popup(new GUIContent(Loc.T("Where in menu"), Loc.T("Where it appears in your VRChat menu. Each page holds 8 items.")), cur, s.pageLabels);
            StudioGUI.Count("features.createWhere");
            if (pick != cur || spec.menuPage == null && pick == 0) spec.menuPage = pick == 0 ? null : s.pages[pick].asset;
            if (s.pages[pick].controls.Count >= Vrc.MaxControlsPerPage && !ToggleCreator.UseModularAvatar(spec))
                StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("That page is full (8 items). Choose a page that is not full."));
        }

        // The one place a full menu memory is said, with its one-click answer.
        static void DrawMemoryBanner(ToggleSpec spec)
        {
            int left = Vrc.MaxSyncedBits - s.usedBits;
            // Decided before the banner so one event never draws a different set of controls than its layout pass.
            if (ToggleCreator.BitCost(spec) <= left) return;
            if (StudioGUI.Banner(StudioGUI.BannerKind.Problem, Loc.F("Needs {0} menu memory slots and only {1} are left.", ToggleCreator.BitCost(spec), left),
                    spec.synced ? Loc.T("Do not share") : null, null, StudioGUI.MenuMemoryTip))
                spec.synced = false;
        }

        // Icon, Starts on, Fade time, Remembered, Shared and the type: one closed fold in More options.
        static void DrawMoreAbout(ToggleSpec spec)
        {
            s_moreAbout = StudioGUI.Foldout(s_moreAbout, new GUIContent(Loc.T("More about this switch")));
            if (!s_moreAbout) return;
            if (s.preset.kinds.Length > 1)
            {
                int cur = Array.IndexOf(s.preset.kinds, spec.kind);
                int pick = EditorGUILayout.Popup(Loc.T("Type"), Mathf.Max(0, cur), s.preset.kinds.Select(k => k == ToggleKind.Switch ? Loc.T("Switch (on or off)") : Loc.T("Slider (0 to 100%)")).ToArray());
                if (pick != cur) { spec.kind = s.preset.kinds[pick]; StopTest(); }
            }
            // One switch each builds fresh specs without the picture, so the field would do nothing there.
            if (!EachMode())
            {
                // Decided before the field: a pick changes the icon inside the same event.
                bool bigIcon = spec.icon != null && (spec.icon.width > 256 || spec.icon.height > 256);
                spec.icon = (Texture2D)EditorGUILayout.ObjectField(new GUIContent(Loc.T("Icon (optional)"), Loc.T("A small picture shown next to the name in your VRChat menu.")), spec.icon, typeof(Texture2D), false);
                if (bigIcon) StudioGUI.Banner(StudioGUI.BannerKind.Warning, Loc.T("This picture is bigger than 256 px. VRChat asks for 256 px or less at upload."));
            }
            if (spec.kind == ToggleKind.Switch)
            {
                EditorGUI.BeginChangeCheck();
                spec.defaultOn = EditorGUILayout.Toggle(new GUIContent(Loc.T("Starts on"), s.startHint.Length > 0 ? Loc.T("On when the avatar loads.") + "\n" + s.startHint : Loc.T("On when the avatar loads.")), spec.defaultOn);
                if (EditorGUI.EndChangeCheck()) { s.startTouched = true; s.startHint = ""; }
            }
            if (spec.kind == ToggleKind.Slider) spec.defaultSlider = EditorGUILayout.Slider(Loc.T("Starts at"), spec.defaultSlider, 0f, 1f);
            if (spec.kind == ToggleKind.Switch && s.preset.id == "dissolve") spec.fadeSeconds = EditorGUILayout.Slider(Loc.T("Fade time (seconds)"), spec.fadeSeconds, 0f, 3f);
            spec.saved = EditorGUILayout.Toggle(new GUIContent(Loc.T("Remembered between worlds"), Loc.T("The choice is still there after you change world or restart VRChat.")), spec.saved);
            spec.synced = EditorGUILayout.Toggle(new GUIContent(Loc.T("Shared with other players"), Loc.T("On: other players see it. Off: only you see it, and it uses no menu memory.")), spec.synced);
        }

        // ---- 3. Parts -----------------------------------------------------------------------------------------

        static bool HandMode() => ToggleRecorder.Active || (StudioMode.Advanced && s.recordHand && s.spec.kind != ToggleKind.PickOne);

        static void DrawPartsCard(Transform root)
        {
            int things = s.spec.TargetCount();
            string summary = things == 0 ? Loc.T("Nothing added yet") : things == 1 ? Loc.T("1 thing") : Loc.F("{0} things", things);
            bool open = s_cardParts;
            StudioGUI.Card(ref open, Loc.T("3. Parts"), summary);
            s_cardParts = open;
            if (open)
            {
                bool hand = HandMode();
                // Record by hand needs a switch or slider; an outfit set only picks parts.
                if (StudioMode.Advanced && s.spec.kind != ToggleKind.PickOne)
                {
                    string locked = ToggleRecorder.Active ? Loc.T("Finish the recording first.") : TogglePreview.Active ? Loc.T("Stop the test first.") : null;
                    var cells = new[] { new GUIContent(Loc.T("Pick parts"), locked ?? Loc.T("Choose the parts the switch changes.")), new GUIContent(Loc.T("Record by hand"), locked ?? Loc.T("Change the avatar yourself in the Scene. Avistry turns the differences into the switch.")) };
                    int pick = StudioGUI.Segmented(hand ? 1 : 0, cells, locked == null ? null : new[] { false, false }, 22f);
                    StudioGUI.Count("features.createParts");
                    if (locked == null && pick != (hand ? 1 : 0)) s.recordHand = pick == 1;
                }
                if (hand) DrawRecording(root); else DrawTargets(root);
            }
            StudioGUI.EndCard();
        }

        static void DrawRecording(Transform root)
        {
            if (ToggleRecorder.Active)
            {
                var r = EditorGUILayout.GetControlRect(false, 22);
                EditorGUI.DrawRect(r, new Color(0.75f, 0.15f, 0.15f));
                GUI.Label(r, Loc.T("  Recording. Change the avatar the way it should look when the switch is on."), EditorStyles.whiteBoldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (StudioGUI.PrimaryButton(new GUIContent(Loc.T("Stop and use")), StudioGUI.BakeButton, 24))
                    {
                        StopTest();
                        s.report = ToggleRecorder.Stop(s.spec);
                        s.message = s.report.summary.Count == 0 ? Loc.T("Nothing changed, so there is nothing to record.") : (s.report.summary.Count == 1 ? Loc.T("Recorded 1 change. Check the list below.") : Loc.F("Recorded {0} changes. Check the list below.", s.report.summary.Count));
                        s.messageType = s.report.summary.Count == 0 ? MessageType.Warning : MessageType.Info;
                        s.files.Clear();
                        s.details = s.report.notRecorded.Count == 0 ? new List<string>() : new List<string> { Loc.F("Not recorded, put back: changes to {0}. Make an editable copy of a material to record it.", string.Join(", ", s.report.notRecorded)) };
                    }
                    if (GUILayout.Button(Loc.T("Cancel"), GUILayout.Height(24))) { ToggleRecorder.Cancel(); s.message = Loc.T("Recording cancelled. The avatar is back as it was."); s.messageType = MessageType.Info; }
                }
            }
            else
            {
                StudioGUI.HintLine(Loc.T("Change the avatar in the Scene, then press Stop. Avistry turns the differences into the switch and puts everything back."));
                s.showRecordMaterials = EditorGUILayout.Foldout(s.showRecordMaterials, Loc.F("Also record material changes ({0})", s.recordSlots.Count), true);
                if (s.showRecordMaterials)
                {
                    StudioGUI.HintLine(Loc.T("Only materials listed here are recorded."), Loc.T("They become editable copies first, so your original materials stay untouched."));
                    MaterialSlotPicker();
                    if (GUILayout.Button(Loc.T("Add to recording"), GUILayout.Width(140)) && s.renderer != null && !s.recordSlots.Contains((s.renderer, s.slot))) s.recordSlots.Add((s.renderer, s.slot));
                    int remove = -1;
                    for (int i = 0; i < s.recordSlots.Count; i++)
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            var (r, slot) = s.recordSlots[i];
                            GUILayout.Label(r == null ? "?" : r.name + " / " + (TogglePresets.Mat(r, slot) != null ? TogglePresets.Mat(r, slot).name : "-"), StudioGUI.RowLabel);
                            if (GUILayout.Button("x", GUILayout.Width(22))) remove = i;
                        }
                    if (remove >= 0) s.recordSlots.RemoveAt(remove);
                }
                if (StudioGUI.ButtonWhy(Loc.T("Start recording"), TogglePreview.Active ? Loc.T("Stop the test first.") : null, GUI.skin.button, GUILayout.Height(24)))
                {
                    StopTest();
                    var notes = new List<string>();
                    string error = ToggleRecorder.Start(root, s.recordSlots, notes);
                    s.message = error ?? Loc.T("Recording started.");
                    s.messageType = error == null ? MessageType.Info : MessageType.Warning;
                    s.files.Clear();
                    s.details = notes;
                }
            }
            if (s.report != null && s.report.summary.Count > 0)
                foreach (string line in s.report.summary.Take(12)) GUILayout.Label("• " + line, StudioGUI.Mini);
        }

        // ---- 4. Try and create --------------------------------------------------------------------------------

        static void BeginTest(Transform root)
        {
            string error = TogglePreview.Begin(root, s.spec);
            s.testing = error == null;
            if (error != null) { s.message = error; s.messageType = MessageType.Warning; s.details.Clear(); s.files.Clear(); }
            else { s.amount = 0f; s.option = 0; TogglePreview.Set(0f, 0); }
        }

        static void StopTest()
        {
            if (!TogglePreview.Active) return;
            TogglePreview.Stop();
            s.testing = false;
        }

        static void DrawFinishCard(Component d, Transform root, Action rescan)
        {
            var spec = s.spec;
            bool each = EachMode();
            // One shape per event: Try/Stop flips Active mid-event, so decide the test controls once.
            bool testing = TogglePreview.Active;
            // Cheap checks only: the real plan is built on click, never per repaint.
            string why = ToggleRecorder.Active ? Loc.T("Stop recording first.")
                : TogglePreview.Active ? Loc.T("Stop the test first.")
                : string.IsNullOrWhiteSpace(spec.name) && !each ? Loc.T("Give it a name in step 2.")
                : spec.kind == ToggleKind.PickOne && spec.options.Any(o => o.targets.Count == 0) ? Loc.T("Add at least one part to each outfit.")
                : spec.TargetCount() == 0 ? Loc.T("Add something in step 3 first.")
                : null;
            string tryWhy = ToggleRecorder.Active ? Loc.T("Stop recording first.") : spec.TargetCount() == 0 ? Loc.T("Add something in step 3 first.") : null;
            int cost = ToggleCreator.BitCost(spec), left = Vrc.MaxSyncedBits - s.usedBits;

            bool open = true; // Try and Create are the main action, so this card never folds away.
            StudioGUI.Card(ref open, Loc.T("4. Try and create"), why == null ? Loc.T("Ready") : null);
            // The missing name or part is already said by the summary of its own card; only a running test or recording needs a line here.
            bool busyWhy = ToggleRecorder.Active || TogglePreview.Active;
            bool createClicked = false;
            if (open)
            {
                if (EachAvailable()) DrawEachChoice();
                if (why != null) { if (busyWhy) StudioGUI.CheckRow(StudioGUI.Check.Problem, why); }
                else if (cost > left) StudioGUI.CheckRow(StudioGUI.Check.Problem, Loc.F("Needs {0} menu memory slots and only {1} are left.", cost, left), StudioGUI.MenuMemoryTip);
                else if (each) StudioGUI.CheckRow(StudioGUI.Check.Ok, Loc.F("Ready: {0} separate switches will be added.", spec.targets.objects.Count), StudioGUI.MenuMemoryTip);
                else if (cost == 0) StudioGUI.CheckRow(StudioGUI.Check.Ok, Loc.F("Ready: {0}. It uses none of your menu memory.", spec.name.Trim()), StudioGUI.MenuMemoryTip);
                else StudioGUI.CheckRow(StudioGUI.Check.Ok, Loc.F("Ready: {0}. It uses {1} of your {2} free menu memory slots.", spec.name.Trim(), cost, left), StudioGUI.MenuMemoryTip);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (testing)
                    {
                        if (GUILayout.Button(new GUIContent(Loc.T("Stop"), Loc.T("Put your avatar back as it was.")), GUILayout.Width(90), GUILayout.Height(30))) StopTest();
                    }
                    else if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Try"), Loc.T("The test changes your avatar only for a moment. It stops by itself when you leave this tab or close the window.")), tryWhy, GUI.skin.button, GUILayout.Width(90), GUILayout.Height(30)))
                        BeginTest(root);
                    StudioGUI.Count("features.createTry");
                    var old = GUI.backgroundColor;
                    try
                    {
                        GUI.backgroundColor = StudioGUI.BakeButton;
                        createClicked = StudioGUI.ButtonWhy(new GUIContent(Loc.T("Create"), Loc.T("Nothing changes on your avatar before this, and Ctrl+Z removes it again.")), why, GUI.skin.button, GUILayout.Height(30));
                    }
                    finally { GUI.backgroundColor = old; }
                    StudioGUI.Count("features.createCreate");
                }
                if (testing) DrawTestControls();
                DrawResultNotes();
            }
            StudioGUI.EndCard();
            if (!createClicked) return;
            StopTest();
            if (each) { CreateEach(d, rescan); return; }
            var plan = ToggleCreator.Plan(d, spec);
            bool ok = plan.Ok;
            string firstError = ok ? null : plan.errors[0];
            ToggleCreator.Discard(plan);
            if (!ok) { s.message = firstError; s.messageType = MessageType.Warning; s.details.Clear(); s.files.Clear(); return; }
            string confirm = spec.kind == ToggleKind.Switch ? Loc.T("Add switch") : spec.kind == ToggleKind.Slider ? Loc.T("Add slider") : Loc.T("Add outfit set");
            bool confirmed = StudioDialog.Ask(Loc.F("Add {0} {1}", ToggleCreator.Noun(spec), spec.name.Trim()), ToggleCreator.Describe(d, spec), confirm, Loc.T("Cancel"));
            if (!confirmed) GUIUtility.ExitGUI();
            // Asset writes and a selection change must not run inside OnGUI.
            EditorApplication.delayCall += () => Finished(ToggleCreator.Create(d, spec), rescan);
            GUIUtility.ExitGUI();
        }

        // The value to try while a test is running.
        static void DrawTestControls()
        {
            EditorGUI.BeginChangeCheck();
            if (s.spec.kind == ToggleKind.Switch) s.amount = EditorGUILayout.Toggle(Loc.T("Switch on"), s.amount > 0.5f) ? 1f : 0f;
            else if (s.spec.kind == ToggleKind.Slider) s.amount = EditorGUILayout.Slider(Loc.T("Value"), s.amount, 0f, 1f);
            else s.option = EditorGUILayout.Popup(Loc.T("Option"), s.option, s.spec.options.Select(o => o.name).ToArray());
            if (EditorGUI.EndChangeCheck()) TogglePreview.Set(s.amount, s.option);
        }

        // What the last action wrote, as one closed row: details and the files it saved.
        static void DrawResultNotes()
        {
            if (s.details.Count == 0 && s.files.Count == 0) return;
            var notes = new List<StudioGUI.Note>();
            foreach (string line in s.details) notes.Add(new StudioGUI.Note { text = line, state = StudioGUI.Check.Note });
            foreach (string f in s.files)
            {
                string path = f;
                notes.Add(new StudioGUI.Note
                {
                    text = Loc.F("Saved {0}", f), state = StudioGUI.Check.Ok, actionLabel = Loc.T("Show"),
                    action = () => { var o = AssetDatabase.LoadMainAssetAtPath(path); if (o != null) StudioGUI.Reveal(o); }
                });
            }
            StudioGUI.NotesRow(ref s_notesOpen, notes, Loc.T("What was made"));
        }

        // Shows the outcome of a Create and remembers its Undo step, so the toast can take it back.
        static void Finished(ToggleCreator.Result result, Action rescan)
        {
            string gm = Loc.T("It is now in the Overview and Menu tabs. To try it before uploading, press Play with Gesture Manager installed.");
            s.message = result.message;
            s.messageType = result.ok ? MessageType.Info : MessageType.Error;
            s.details = result.details;
            s.files = result.files;
            // Show in the toast covers the common case; the Gesture Manager tip stays in the notes.
            if (result.ok) s.details.Add(gm);
            s.createdName = result.ok && !EachMode() ? s.spec.name.Trim() : "";
            s.createdMessage = s.message;
            s.cacheVersion = -1;
            s.undoName = result.ok ? UndoMark.Now() : "";
            if (result.ok)
            {
                s.spec = TogglePresets.NewSpec(s.preset);
                s.nameTouched = s.startTouched = false;
                s.startHint = "";
                s.oneEach = false;
                s.report = null;
                s.recordSlots.Clear();
                Learn.Did("features.created");
            }
            rescan?.Invoke();
        }

        // Only for the parts preset with two or more parts. Decided once per draw so Layout and Repaint agree.
        static bool EachAvailable() => s.preset.id == "parts" && s.spec.kind == ToggleKind.Switch && s.spec.targets.objects.Count >= 2;

        static bool EachMode() => s.oneEach && EachAvailable();

        static void DrawEachChoice()
        {
            int pick = EditorGUILayout.Popup(Loc.T("Switches"), s.oneEach ? 1 : 0, new[] { Loc.T("One switch for all"), Loc.T("One switch each") });
            s.oneEach = pick == 1;
        }

        static void CreateEach(Component d, Action rescan)
        {
            var specs = ToggleBatch.Split(s.spec);
            var errors = ToggleBatch.Plan(d, specs);
            if (errors.Count > 0) { s.message = errors[0]; s.messageType = MessageType.Warning; s.details = errors.Skip(1).ToList(); s.files.Clear(); return; }
            if (!StudioDialog.Ask(Loc.F("Add {0} switches", specs.Count), ToggleBatch.Describe(d, specs), Loc.T("Add switches"), Loc.T("Cancel"))) GUIUtility.ExitGUI();
            EditorApplication.delayCall += () => Finished(ToggleBatch.CreateAll(d, specs), rescan);
            GUIUtility.ExitGUI();
        }

        internal static bool AutoEachOffered() => EachAvailable();

        // A real undo or redo makes the stored step stale, so the toast must not offer Undo again.
        internal static void ForgetUndo() { if (s != null) s.undoName = ""; }

        // ---- the one message ----------------------------------------------------------------------------------

        // Every message goes to the shell toast, once. Undo is offered only while the Create is still the newest step
        // (see FeaturesView.UndoFromToast); Show jumps to the switch the Create just made.
        static void FlushMessage(Action rescan, FeaturesView view)
        {
            if (Event.current.type != EventType.Layout || view == null) return;
            if (s.message.Length == 0 || s.msgSeen == s.msgSeq) return;
            s.msgSeen = s.msgSeq;
            string undoName = s.undoName;
            bool canUndo = UndoMark.IsNewest(undoName);
            string created = s.createdName;
            bool show = created.Length > 0 && s.message == s.createdMessage && s.messageType == MessageType.Info;
            Action action = null;
            if (show) action = () => { var f = FeaturesView.CreatedFeature(FeatureScanner.Get(view.Descriptor), created); if (f != null) view.ShowFeature(f); };
            Action undo = null;
            if (canUndo) undo = () => EditorApplication.delayCall += () =>
            {
                if (!UndoMark.IsNewest(undoName)) { view.Notify(Loc.T("Something else changed since. Use Edit > Undo to step back.")); return; }
                Undo.PerformUndo();
                if (s != null) { s.undoName = ""; s.message = ""; s.cacheVersion = -1; }
                FeatureScanner.Invalidate();
                rescan?.Invoke();
            };
            view.Notify(s.message, s.messageType, show ? Loc.T("Show") : null, action, undo);
        }
    }
}

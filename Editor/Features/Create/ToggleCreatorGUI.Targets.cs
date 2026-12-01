using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static partial class ToggleCreatorGUI
    {
        static void DrawTargets(Transform root)
        {
            var spec = s.spec;
            using (new EditorGUI.DisabledScope(ToggleRecorder.Active))
            {
                switch (s.preset.id)
                {
                    case "parts": PartsPicker(spec.targets, root, "parts"); break;
                    case "outfit": OutfitEditor(root); break;
                    case "colour": case "glow": case "dissolve": MaterialPresetPicker(root); break;
                    case "variant": VariantPicker(); break;
                    case "shape": ShapePicker(); break;
                    case "size": SizePicker(root); break;
                }
                if (spec.kind != ToggleKind.PickOne) TargetList(spec.targets, root);
            }
        }

        static void Say(string text, MessageType type = MessageType.Warning)
        {
            s.message = text;
            s.messageType = type;
            s.details.Clear();
        }

        static string PathOf(Transform t, Transform root) => t == null ? "?" : AnimationUtility.CalculateTransformPath(t, root);

        static void PartsPicker(ToggleTargets t, Transform root, string id)
        {
            string dragHint = Loc.T("Drag the jacket (or any part of your avatar) from the Hierarchy into the box, or click it in the Hierarchy and press the button.");
            string why = Selection.gameObjects.Length == 0 ? Loc.T("Nothing is selected in the Hierarchy yet.") : null;
            using (new EditorGUILayout.HorizontalScope())
            {
                var go = (GameObject)EditorGUILayout.ObjectField(new GUIContent(Loc.T("Add a part"), dragHint), null, typeof(GameObject), true);
                if (go != null) AddPart(t, go, root);
                if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Add selected"), Loc.T("Add what you selected in the Hierarchy.")), why, GUI.skin.button, GUILayout.Width(100)))
                    foreach (var g in Selection.gameObjects) AddPart(t, g, root);
            }
        }

        static void AddPart(ToggleTargets t, GameObject go, Transform root)
        {
            if (go == null) return;
            if (!go.scene.IsValid() || go.transform == root || !go.transform.IsChildOf(root)) { Say(Loc.T("Choose a part inside the avatar (not the avatar itself).")); return; }
            if (t.objects.Any(o => o.go == go)) return;
            t.objects.Add(new ObjectTarget { go = go, shownWhenOn = true });
            FollowScene(t);
            StopTest();
        }

        // The new switch starts the way the avatar looks now, so it does not hide a visible part on load. Only the
        // spec changes; the avatar is not touched. A value the user set by hand is never overridden.
        static void FollowScene(ToggleTargets t)
        {
            var spec = s.spec;
            if (t != spec.targets || spec.kind != ToggleKind.Switch || s.preset.id != "parts") return;
            if (!s.nameTouched && t.objects.Count == 1 && spec.name == Loc.T(s.preset.defaultName))
            {
                string plain = Vrc.Plain(t.objects[0].go.name);
                if (!string.IsNullOrWhiteSpace(plain)) spec.name = plain;
            }
            if (s.startTouched) return;
            int visible = t.objects.Count(o => o.go != null && o.go.activeInHierarchy);
            if (visible == t.objects.Count)
            {
                foreach (var o in t.objects) o.shownWhenOn = true;
                spec.defaultOn = true;
                s.startHint = t.objects.Count == 1 ? Loc.F("Starts on, because {0} is visible now.", Vrc.Plain(t.objects[0].go.name)) : Loc.T("Starts on, because these parts are visible now.");
            }
            else if (visible == 0)
            {
                foreach (var o in t.objects) o.shownWhenOn = true;
                spec.defaultOn = false;
                s.startHint = t.objects.Count == 1 ? Loc.F("Starts off, because {0} is hidden now.", Vrc.Plain(t.objects[0].go.name)) : Loc.T("Starts off, because these parts are hidden now.");
            }
            else
            {
                foreach (var o in t.objects) o.shownWhenOn = o.go != null && o.go.activeInHierarchy;
                spec.defaultOn = true;
                s.startHint = Loc.T("Starts on, with each part as it looks now: visible ones show and hidden ones hide.");
            }
        }

        // The page the new item goes on, the same one the Create step picks (the first page when none is chosen).
        static bool NameTaken(ToggleSpec spec)
        {
            if (s.pages.Count == 0) return false;
            int at = Mathf.Max(0, s.pages.FindIndex(p => p.asset == spec.menuPage));
            string name = spec.name.Trim();
            return s.pages[at].controls.Any(c => Vrc.Plain(c.name) == name);
        }

        static void OutfitEditor(Transform root)
        {
            var spec = s.spec;
            int remove = -1;
            string optionHint = Loc.T("Add one option per outfit. Put only that outfit's clothes in it, not the body.");
            string othersHint = Loc.T("Parts that are in no option stay as they are. Parts of the other options are hidden when an option is picked.");
            for (int i = 0; i < spec.options.Count; i++)
            {
                var o = spec.options[i];
                StudioGUI.SubHead(Loc.F("Option {0}", i + 1));
                using (new EditorGUILayout.HorizontalScope())
                {
                    o.name = EditorGUILayout.TextField(Loc.T("Outfit name"), o.name);
                    if (StudioGUI.ButtonWhy("x", spec.options.Count <= 2 ? Loc.T("An outfit set needs at least two options.") : null, EditorStyles.miniButton, GUILayout.Width(22))) remove = i;
                }
                PartsPicker(o.targets, root, "option" + i);
                TargetList(o.targets, root);
            }
            if (remove >= 0) { spec.options.RemoveAt(remove); spec.defaultOption = Mathf.Clamp(spec.defaultOption, 0, spec.options.Count - 1); StopTest(); }
            if (GUILayout.Button(new GUIContent(Loc.T("Add an option"), optionHint + " " + othersHint), GUILayout.Width(140))) { spec.options.Add(new ToggleOption { name = Loc.F("Outfit {0}", spec.options.Count + 1) }); StopTest(); }
            spec.defaultOption = EditorGUILayout.Popup(new GUIContent(Loc.T("Starts as"), othersHint), Mathf.Clamp(spec.defaultOption, 0, spec.options.Count - 1), spec.options.Select(o => o.name).ToArray());
        }

        static void MaterialSlotPicker()
        {
            if (s.renderers.Count == 0) { GUILayout.Label(Loc.T("The avatar has no parts with materials."), StudioGUI.Hint); return; }
            if (s.renderer == null) { s.renderer = s.renderers[0]; s.slot = 0; }
            int ri = Mathf.Max(0, s.renderers.IndexOf(s.renderer));
            var sel = Selection.activeGameObject;
            var selRenderer = sel == null ? null : sel.GetComponent<Renderer>();
            bool canUse = selRenderer != null && s.renderers.Contains(selRenderer);
            using (new EditorGUILayout.HorizontalScope())
            {
                int pick = EditorGUILayout.Popup(Loc.T("Part"), ri, s.rendererLabels);
                if (pick != ri) { s.renderer = s.renderers[pick]; s.slot = 0; }
                if (StudioGUI.ButtonWhy(Loc.T("Use selected part"), canUse ? null : Loc.T("Click a part of your avatar in the Hierarchy first."), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                { s.renderer = selRenderer; s.slot = 0; }
            }
            var mats = s.renderer.sharedMaterials;
            if (mats.Length == 0) return;
            s.slot = Mathf.Clamp(s.slot, 0, mats.Length - 1);
            s.slot = EditorGUILayout.Popup(new GUIContent(Loc.T("Material"), Loc.T("Pick the part, then the material you want to change. Most parts have one material.")), s.slot, mats.Select((m, i) => (i + 1) + ": " + (m == null ? "-" : m.name)).ToArray());
        }

        static void MaterialPresetPicker(Transform root)
        {
            MaterialSlotPicker();
            var m = TogglePresets.Mat(s.renderer, s.slot);
            bool other = m != null && ShaderProfiles.Detect(m.shader) == ShaderFamily.Other;
            if (m != null)
            {
                string hint = s.preset.id == "colour" ? (other ? Loc.T("Choose the colour this slider ends on.") : Loc.T("The slider will cycle the colour through all hues."))
                    : s.preset.id == "glow" ? Loc.T("Uses the material's glow setting.") : null;
                if (hint != null) GUILayout.Label(new GUIContent(hint, m.shader.name), StudioGUI.Hint);
            }
            if (s.preset.id == "colour" && other) s.colour = EditorGUILayout.ColorField(Loc.T("Colour when fully on"), s.colour);
            bool listed = s.spec.targets.values.Any(v => v.renderer == s.renderer && v.slot == s.slot);
            if (!StudioGUI.ButtonWhy(Loc.T("Add this material"), listed ? Loc.T("This material is already in the list below.") : null, GUI.skin.button, GUILayout.Width(160))) return;
            string error = s.preset.id == "colour" ? TogglePresets.AddColour(s.spec.targets, s.renderer, s.slot, s.colour)
                : s.preset.id == "glow" ? TogglePresets.AddGlow(s.spec.targets, s.renderer, s.slot)
                : TogglePresets.AddDissolve(s.spec.targets, s.renderer, s.slot);
            if (error != null) Say(error);
            else { StopTest(); Say(Loc.F("Added {0}. It is listed below.", m.name), MessageType.Info); }
        }

        // The asset search behind VariantsOf is slow, so it runs again only when the material or the project changes.
        static Material s_variantFor;
        static int s_variantVersion = -1;
        static List<Material> s_variants = new List<Material>();

        static List<Material> CachedVariants(Material m)
        {
            bool stale = m != s_variantFor || s_variantVersion != FeatureScanner.Version;
            if (stale && (Event.current.type == EventType.Layout || s_variantFor == null))
            {
                s_variants = TogglePresets.VariantsOf(m);
                s_variantFor = m;
                s_variantVersion = FeatureScanner.Version;
            }
            return s_variants;
        }

        static SkinnedMeshRenderer s_shapesFor;
        static Mesh s_shapesMesh;
        static List<string> s_shapes = new List<string>();

        static List<string> CachedShapes(SkinnedMeshRenderer smr)
        {
            if ((smr != s_shapesFor || smr.sharedMesh != s_shapesMesh) && (Event.current.type == EventType.Layout || s_shapesFor == null))
            {
                s_shapes = TogglePresets.ShapesOf(smr);
                s_shapesFor = smr;
                s_shapesMesh = smr.sharedMesh;
            }
            return s_shapes;
        }

        static void VariantPicker()
        {
            MaterialSlotPicker();
            var m = TogglePresets.Mat(s.renderer, s.slot);
            if (m == null) return;
            var variants = CachedVariants(m);
            if (variants.Count == 0)
            {
                GUILayout.Label(Loc.T("You have no saved colour versions of this material yet. Open Textures, recolour it, press Save as colour version on the Recolour step, then come back here."), StudioGUI.Hint);
                if (GUILayout.Button(Loc.T("Open Textures"), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    { var part = s.renderer; var mat = m; EditorApplication.delayCall += () => AvatarTextureWindow.OpenOnRecolour(part, mat); }
                return;
            }
            int vi = Mathf.Max(0, variants.IndexOf(s.variant));
            vi = EditorGUILayout.Popup(Loc.T("Switch to"), vi, variants.Select(v => v.name).ToArray());
            s.variant = variants[vi];
            if (GUILayout.Button(Loc.T("Add this version"), GUILayout.Width(160)))
            {
                string error = TogglePresets.AddSwap(s.spec.targets, s.renderer, s.slot, s.variant);
                if (error != null) Say(error); else StopTest();
            }
        }

        static void ShapePicker()
        {
            var smrs = s.renderers.OfType<SkinnedMeshRenderer>().Where(r => r.sharedMesh != null && r.sharedMesh.blendShapeCount > 0).ToList();
            if (smrs.Count == 0) { GUILayout.Label(Loc.T("This model has no shape keys (blendshapes), so there is nothing to slide."), StudioGUI.Hint); return; }
            int ri = Mathf.Max(0, smrs.IndexOf(s.renderer as SkinnedMeshRenderer));
            int pick = EditorGUILayout.Popup(Loc.T("Part"), ri, smrs.Select(r => r.name).ToArray());
            var smr = smrs[pick];
            if (smr != s.renderer) { s.renderer = smr; s.shapeIndex = 0; }
            var all = CachedShapes(smr);
            using (new EditorGUILayout.HorizontalScope())
                s.shapeFilter = StudioGUI.SearchField("ats_shape_search", s.shapeFilter, Loc.F("Search {0} shape keys", all.Count));
            var names = all.Where(n => s.shapeFilter.Length == 0 || n.IndexOf(s.shapeFilter, System.StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (names.Count == 0) { GUILayout.Label(Loc.T("No shape matches."), StudioGUI.Hint); return; }
            s.shapeIndex = Mathf.Clamp(s.shapeIndex, 0, names.Count - 1);
            s.shapeIndex = EditorGUILayout.Popup(Loc.T("Shape"), s.shapeIndex, names.ToArray());
            if (StudioMode.Advanced)
            {
                s.from = EditorGUILayout.Slider(new GUIContent(Loc.T("Shape amount when off"), Loc.T("Shape keys go from 0 (not applied) to 100 (fully applied).")), s.from, 0f, 100f);
                s.to = EditorGUILayout.Slider(Loc.T("Shape amount when on"), s.to, 0f, 100f);
            }
            if (GUILayout.Button(Loc.T("Add this shape"), GUILayout.Width(160)))
            {
                TogglePresets.AddShape(s.spec.targets, smr, names[s.shapeIndex], s.from, s.to);
                StopTest();
                Say(Loc.T("Added. Press Try in step 4 to see it."), MessageType.Info);
            }
        }

        static void SizePicker(Transform root)
        {
            s.sizeTarget = (Transform)EditorGUILayout.ObjectField(Loc.T("Part to resize"), s.sizeTarget, typeof(Transform), true);
            s.sizeFactor = EditorGUILayout.Slider(new GUIContent(Loc.T("Size when fully on (times)"), Loc.T("Pick the part, choose how big it is when fully on, then press Add this size.")), s.sizeFactor, 0.1f, 4f);
            if (!StudioGUI.ButtonWhy(Loc.T("Add this size"), s.sizeTarget == null ? Loc.T("Pick a part first.") : null, GUI.skin.button, GUILayout.Width(160))) return;
            var target = s.sizeTarget;
            if (!target.gameObject.scene.IsValid() || target == root || !target.IsChildOf(root)) { Say(Loc.T("Choose a part inside the avatar (not the avatar itself).")); return; }
            TogglePresets.AddSize(s.spec.targets, target, s.sizeFactor);
            StopTest();
        }

        static bool Row(string label, UnityEngine.Object ping)
        {
            bool remove = false;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (ping != null) StudioGUI.ObjectName(label, ping, StudioGUI.RowLabel, null, GUILayout.MinWidth(40));
                else GUILayout.Label(label, StudioGUI.RowLabel, GUILayout.MinWidth(40));
                if (ping != null) StudioGUI.FindButton(ping, Loc.T("Highlight it in the Hierarchy"));
                remove = RemoveButton();
            }
            return remove;
        }

        static bool RemoveButton() => GUILayout.Button(new GUIContent("x", Loc.T("Remove from this switch. The part stays on your avatar.")), EditorStyles.miniButton, GUILayout.Width(22));

        // The live list of what the switch touches: find it, x to drop it, values editable in place. Rows keep the order they were added in.
        static void TargetList(ToggleTargets t, Transform root)
        {
            // The Parts card summary already says nothing is added.
            if (t.Count == 0) return;
            GUILayout.Label(t.Count == 1 ? Loc.T("This switch changes 1 thing:") : Loc.F("This switch changes {0} things:", t.Count), EditorStyles.boldLabel);
            bool hinted = false;
            EditorGUI.BeginChangeCheck();
            int remove = -1;
            for (int i = 0; i < t.objects.Count; i++)
            {
                var o = t.objects[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    StudioGUI.ObjectName(PathOf(o.go == null ? null : o.go.transform, root), o.go, StudioGUI.RowLabel, null, GUILayout.MinWidth(40));
                    bool shown = EditorGUILayout.Popup(o.shownWhenOn ? 0 : 1, new[] { Loc.T("shown when on"), Loc.T("hidden when on") }, GUILayout.Width(110)) == 0;
                    if (shown != o.shownWhenOn) { o.shownWhenOn = shown; s.startTouched = true; s.startHint = ""; }
                    StudioGUI.FindButton(o.go, Loc.T("Highlight it in the Hierarchy"));
                    if (RemoveButton()) remove = i;
                }
            }
            if (remove >= 0) t.objects.RemoveAt(remove);
            remove = -1;
            for (int i = 0; i < t.shapes.Count; i++)
            {
                var sh = t.shapes[i];
                if (StudioMode.Advanced) NumbersHint(ref hinted);
                using (new EditorGUILayout.HorizontalScope())
                {
                    StudioGUI.ObjectName(sh.renderer == null ? "?" : sh.renderer.name + ": " + sh.shape, sh.renderer, StudioGUI.RowLabel, null, GUILayout.MinWidth(40));
                    if (StudioMode.Advanced)
                    {
                        sh.off = EditorGUILayout.FloatField(sh.off, GUILayout.Width(44));
                        GUILayout.Label(">", GUILayout.Width(12));
                        sh.on = EditorGUILayout.FloatField(sh.on, GUILayout.Width(44));
                    }
                    if (RemoveButton()) remove = i;
                }
            }
            if (remove >= 0) t.shapes.RemoveAt(remove);
            remove = -1;
            for (int i = 0; i < t.scales.Count; i++)
                if (Row(Loc.F("{0}: size x{1}", PathOf(t.scales[i].target, root), Mathf.Round(t.scales[i].on.x / Mathf.Max(0.0001f, t.scales[i].off.x) * 100f) / 100f), t.scales[i].target)) remove = i;
            if (remove >= 0) t.scales.RemoveAt(remove);
            remove = -1;
            for (int i = 0; i < t.values.Count; i++)
            {
                var v = t.values[i];
                var matObj = TogglePresets.Mat(v.renderer, v.slot);
                string mat = matObj == null ? "?" : matObj.name;
                if (StudioMode.Advanced) NumbersHint(ref hinted);
                using (new EditorGUILayout.HorizontalScope())
                {
                    StudioGUI.ObjectName(mat + ": " + (v.label.Length > 0 ? v.label : v.property), matObj, StudioGUI.RowLabel, null, GUILayout.MinWidth(40));
                    if (StudioMode.Simple) { }
                    else if (v.isColor)
                    {
                        v.offColor = EditorGUILayout.ColorField(GUIContent.none, v.offColor, false, true, true, GUILayout.Width(50));
                        GUILayout.Label(">", GUILayout.Width(12));
                        v.onColor = EditorGUILayout.ColorField(GUIContent.none, v.onColor, false, true, true, GUILayout.Width(50));
                    }
                    else
                    {
                        v.offValue = EditorGUILayout.FloatField(v.offValue, GUILayout.Width(44));
                        GUILayout.Label(">", GUILayout.Width(12));
                        v.onValue = EditorGUILayout.FloatField(v.onValue, GUILayout.Width(44));
                    }
                    StudioGUI.FindButton(v.renderer, Loc.T("Highlight it in the Hierarchy"));
                    if (RemoveButton()) remove = i;
                }
            }
            if (remove >= 0) t.values.RemoveAt(remove);
            remove = -1;
            for (int i = 0; i < t.swaps.Count; i++)
                if (Row((t.swaps[i].renderer == null ? "?" : t.swaps[i].renderer.name) + ": " + (t.swaps[i].off ? t.swaps[i].off.name : Loc.T("(missing)")) + " > " + (t.swaps[i].on ? t.swaps[i].on.name : Loc.T("(missing)")), t.swaps[i].renderer)) remove = i;
            if (remove >= 0) t.swaps.RemoveAt(remove);
            if (EditorGUI.EndChangeCheck()) StopTest();
        }

        static void NumbersHint(ref bool shown)
        {
            if (shown) return;
            shown = true;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                var hint = new GUIContent(Loc.T("When off  >  When on"));
                // A wrapping style next to FlexibleSpace shrinks to its longest word, so the width is fixed.
                GUILayout.Label(hint, StudioGUI.Hint, GUILayout.Width(StudioGUI.Hint.CalcSize(hint).x + 4f));
            }
        }
    }
}

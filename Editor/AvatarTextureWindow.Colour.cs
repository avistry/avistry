using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Avistry.Textures
{
    public partial class AvatarTextureWindow
    {
        enum RecolourMaterialScope { SameTexture, AllSupported, Picked, Outfit }

        [SerializeField] RecolourSettings _rc = new RecolourSettings();
        [SerializeField] List<RecolourEntry> _rcEntries = new List<RecolourEntry>();
        [SerializeField] Color _rcTarget = new Color(0.35f, 0.55f, 1f);
        [SerializeField] bool _rcMatchBrightness;
        [SerializeField] Vector2 _rcListScroll;
        [SerializeField] Material _rcSessionFor;
        [SerializeField] Color _rcMainTint = new Color(1f, 0.35f, 0.55f);
        [SerializeField] Color _rcMainTintChoice;
        [SerializeField] bool _rcMainTintOn;
        [SerializeField] bool _openRecolourControls = true;
        [SerializeField] int _rcScopeChoice;
        readonly Dictionary<Material, string> _rcLeftOut = new Dictionary<Material, string>();
        bool _rcNeedsFinalize;

        bool RecolourChanged => _rcEntries.Count > 0 && (!_rc.IsIdentity || _rcMainTintOn);

        List<Material> AvatarMaterials()
        {
            var root = TargetResolver.AvatarRoot(_renderer);
            if (root == null) return new List<Material>();
            double now = EditorApplication.timeSinceStartup;
            if (_avMatsCache != null && _avMatsRoot == root && now - _avMatsTime < 1.0) return _avMatsCache;
            _avMatsRoot = root;
            _avMatsTime = now;
            _rcLeftOut.Clear();
            return _avMatsCache = root.GetComponentsInChildren<Renderer>(true)
                .Where(IsMeshRenderer)
                .SelectMany(r => r.sharedMaterials)
                .Where(m => m != null)
                .Distinct()
                .ToList();
        }

        List<Material> _avMatsCache;
        Transform _avMatsRoot;
        double _avMatsTime;
        static GUIStyle s_arrowStyle, s_hintCentered;
        static GUIStyle ArrowStyle => s_arrowStyle ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 16 };
        static GUIStyle HintCentered => s_hintCentered ??= new GUIStyle(StudioGUI.Hint) { alignment = TextAnchor.MiddleCenter };
        Texture _rcSampleTex;
        Hash128 _rcSampleHash;

        void StartRecolourSession()
        {
            _rcEntries.Clear();
            _rcSessionFor = _material;
            _rcScopeChoice = (int)RecolourMaterialScope.SameTexture;
            if (_material == null) return;
            var main = _material.HasProperty("_MainTex") ? _material.GetTexture("_MainTex") : null;
            foreach (var m in AvatarMaterials())
            {
                bool pick = m == _material || (main != null && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") == main);
                if (pick && Recolour.Supports(m)) { MaterialWriter.EnsureEditable(new[] { m }); _rcEntries.Add(Recolour.Capture(m)); }
            }
            _rc.hue = _rc.saturation = _rc.brightness = 0;
            _rcMainTintOn = false;
        }

        void SetRecolourIncluded(Material material, bool include)
        {
            if (include)
            {
                _avMatsCache = null;
                if (!AvatarMaterials().Contains(material)) return;
            }
            ChangeRecolourIncluded(new[] { material }, _ => include);
        }

        void SetRecolourMaterialScope(RecolourMaterialScope scope)
        {
            if (_material == null) return;
            _avMatsCache = null;
            var materials = AvatarMaterials();
            var main = _material.HasProperty("_MainTex") ? _material.GetTexture("_MainTex") : null;
            var included = new HashSet<Material>(materials.Where(m => scope switch
            {
                RecolourMaterialScope.Picked => m == _material,
                RecolourMaterialScope.SameTexture => m == _material || (main != null && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") == main),
                RecolourMaterialScope.Outfit => m == _material || RecolourLeftOut(m) == null,
                _ => true,
            }));
            ChangeRecolourIncluded(materials.Concat(_rcEntries.Select(e => e.material)), included.Contains, (int)scope);
        }

        void ChangeRecolourIncluded(IEnumerable<Material> materials, System.Func<Material, bool> include, int? scopeChoice = null)
        {
            if (_material == null || _rcSessionFor != _material ||
                !QuickTargetStillMatches(_renderer, _materialIndex, _material, _material.shader)) return;
            var enrolled = new HashSet<Material>(_rcEntries.Select(e => e.material));
            var changes = materials.Where(m => m != null).Distinct()
                .Select(m => (material: m, include: include(m) && Recolour.Supports(m)))
                .Where(change => change.include != enrolled.Contains(change.material)).ToArray();
            if (changes.Length == 0 && !_rcEntries.Any(e => e.material == null))
            {
                if (scopeChoice.HasValue && scopeChoice.Value != _rcScopeChoice)
                {
                    Undo.RecordObject(this, "Recolour materials");
                    _rcScopeChoice = scopeChoice.Value;
                    Repaint();
                }
                return;
            }

            var tint = AppliedMainTint;
            const string undo = "Recolour materials";
            WithTargetUndo(undo, () =>
            {
                Undo.RecordObjects(changes.Select(change => (Object)change.material).Append(this).ToArray(), undo);
                if (scopeChoice.HasValue) _rcScopeChoice = scopeChoice.Value;
                _rcEntries.RemoveAll(e => e.material == null);
                foreach (var (material, add) in changes)
                {
                    if (add)
                    {
                        MaterialWriter.EnsureEditable(new[] { material });
                        var entry = Recolour.Capture(material);
                        _rcEntries.Add(entry);
                        if (!MaterialWriter.IsPoiyomiLocked(material))
                        {
                            Recolour.Apply(entry, _rc, PartialMaskFor(entry));
                            if (_rcMainTintOn) Recolour.SetMainTint(entry, tint);
                        }
                    }
                    else
                    {
                        int index = _rcEntries.FindIndex(e => e.material == material);
                        var entry = _rcEntries[index];
                        if (CanRestoreRecolourScopeEntry(entry)) Recolour.Restore(entry);
                        _rcEntries.RemoveAt(index);
                    }
                }
            });
            _rcNeedsFinalize = true;
            Repaint();
            SceneView.RepaintAll();
        }

        static bool CanRestoreRecolourScopeEntry(RecolourEntry entry)
        {
            var shader = entry.material.shader;
            if (shader == null || ShaderProfiles.Detect(shader) != entry.family) return false;
            bool Matches(string name, ShaderPropertyType expected)
            {
                int index = shader.FindPropertyIndex(name);
                if (index < 0) return true;
                var actual = shader.GetPropertyType(index);
                return actual == expected || (expected == ShaderPropertyType.Float && actual == ShaderPropertyType.Range);
            }
            return entry.colorNames.All(name => Matches(name, ShaderPropertyType.Color)) &&
                entry.floatNames.All(name => Matches(name, ShaderPropertyType.Float)) &&
                entry.vectorNames.All(name => Matches(name, ShaderPropertyType.Vector)) &&
                entry.textureNames.All(name => Matches(name, ShaderPropertyType.Texture));
        }

        void ApplyRecolour()
        {
            var mats = _rcEntries.Where(e => e.material != null).Select(e => e.material).Cast<Object>().ToList();
            mats.Add(this);
            Undo.RecordObjects(mats.ToArray(), "Recolour");
            MaterialWriter.EnsureEditable(_rcEntries.Select(e => e.material));
            var tint = AppliedMainTint;
            foreach (var e in _rcEntries)
            {
                if (e.material == null || MaterialWriter.IsPoiyomiLocked(e.material)) continue;
                Recolour.Apply(e, _rc, PartialMaskFor(e));
                if (e.family == ShaderFamily.LilToon && e.material.HasProperty("_BaseColor") && e.material.HasProperty("_Color"))
                    e.material.SetColor("_BaseColor", e.material.GetColor("_Color"));
                if (_rcMainTintOn) Recolour.SetMainTint(e, tint);
                EditorUtility.SetDirty(e.material);
            }
            _rcNeedsFinalize = true;
            SceneView.RepaintAll();
        }

        void FinalizeRecolourIfIdle()
        {
            if (!_rcNeedsFinalize || GUIUtility.hotControl != 0) return;
            _rcNeedsFinalize = false;
            if (Mathf.Abs(_rc.hue) >= 0.01f) Learn.Did(LearnEvents.RecolourHue);
            if (_rcMainTintOn) Learn.Did(LearnEvents.RecolourCover);
            var mats = _rcEntries.Where(e => e.material != null && !MaterialWriter.IsPoiyomiLocked(e.material)).Select(e => e.material).ToList();
            MaterialWriter.FixPoiyomiKeywords(mats);
            MaterialWriter.AfterLilToonEdit(mats);
        }

        void ResetRecolour()
        {
            var mats = _rcEntries.Where(e => e.material != null).Select(e => e.material).Cast<Object>().ToList();
            mats.Add(this);
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.RecordObjects(mats.ToArray(), "Reset recolour");
            foreach (var e in _rcEntries) Recolour.Restore(e);
            _rc.hue = _rc.saturation = _rc.brightness = 0;
            _rcMainTintOn = false;
            _rcNeedsFinalize = true;
            SceneView.RepaintAll();
            Undo.FlushUndoRecordObjects();
            Toast(Loc.T("Colours are back to how they were when you started."), MessageType.Info, 3f, Undo.GetCurrentGroup());
        }

        void TintMainColour(Color colour)
        {
            var live = _rcEntries.Where(e => e.material != null && e.material.HasProperty("_Color") && !MaterialWriter.IsPoiyomiLocked(e.material)).ToList();
            if (live.Count == 0)
            {
                Toast(Loc.T("None of the included materials can be tinted: locked Poiyomi materials ignore colour changes until you unlock them."), MessageType.Warning, 5f);
                return;
            }
            var objs = live.Select(e => e.material).Cast<Object>().ToList();
            objs.Add(this);
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.RecordObjects(objs.ToArray(), "Tint the material");
            MaterialWriter.EnsureEditable(live.Select(e => e.material));
            _rcMainTint = new Color(colour.r, colour.g, colour.b, 1f);
            _rcMainTintChoice = _rcMainTint;
            _rcMainTintOn = true;
            foreach (var e in live) { Recolour.SetMainTint(e, _rcMainTint); EditorUtility.SetDirty(e.material); }
            _rcNeedsFinalize = true;
            SceneView.RepaintAll();
            Undo.FlushUndoRecordObjects();
            Toast(Loc.F("Main Color set on {0} material{1}. Reset puts it back.", live.Count, (live.Count == 1 ? "" : "s")), MessageType.Info, 3f, Undo.GetCurrentGroup());
        }

        string WholeChangeText()
        {
            var bits = new List<string>();
            if (Mathf.Abs(_rc.hue) >= 0.01f) bits.Add(Loc.F("hue {0:+0;-0;0}°", _rc.hue));
            if (Mathf.Abs(_rc.saturation) >= 0.001f) bits.Add(Loc.F("saturation {0:+0.##;-0.##;0}", _rc.saturation));
            if (Mathf.Abs(_rc.brightness) >= 0.001f) bits.Add(Loc.F("brightness {0:+0.##;-0.##;0}", _rc.brightness));
            if (_rcMainTintOn) bits.Add(Loc.F("Main Color #{0}", ColorUtility.ToHtmlStringRGB(AppliedMainTint)));
            return Loc.F("Everything (shader): {0}", string.Join(", ", bits));
        }

        void FinishRecolour()
        {
            FinalizeRecolourIfIdle();
            var unlocked = _rcEntries.Where(e => e.unlockedByUs && e.material != null).Select(e => e.material).ToList();
            int n = _rcEntries.Count(e => e.material != null);
            var kept = _rcEntries.Where(e => e.material != null).Select(e => e.material).ToList();
            Undo.RecordObject(this, "Finish recolour");
            _rcEntries.Clear();
            _rc.hue = _rc.saturation = _rc.brightness = 0;
            _rcMainTintOn = false;
            foreach (var m in kept) AssetDatabase.SaveAssetIfDirty(m);
            Toast(Loc.F("Recolour kept on {0} material{1}.", n, (n == 1 ? "" : "s")) +
                  (unlocked.Count > 0 ? " " + Loc.T("Poiyomi will lock them again when you upload.") : ""), MessageType.Info, 5f);
            StartRecolourSession();
        }

        void KeepRecolourBeforeSwitch()
        {
            FinalizeRecolourIfIdle();
            int n = _rcEntries.Count(e => e.material != null);
            bool changed = _rc.hue != 0 || _rc.saturation != 0 || _rc.brightness != 0 || _rcMainTintOn;
            if (n == 0 || !changed) return;
            foreach (var e in _rcEntries) if (e.material != null) AssetDatabase.SaveAssetIfDirty(e.material);
            Toast(Loc.F("Recolour kept on {0} material{1}.", n, (n == 1 ? "" : "s")), MessageType.Info, 4f);
        }

        void UnlockLockedForRecolour()
        {
            var locked = _rcEntries.Where(e => e.material != null && MaterialWriter.IsPoiyomiLocked(e.material)).ToList();
            if (locked.Count == 0) return;
            if (!ConfirmUnlock(locked.Select(e => e.material).ToList(), "recolour")) return;
            EditorUtility.DisplayProgressBar(Loc.T("Avistry"), Loc.T("Unlocking Poiyomi materials…"), 0.5f);
            try { MaterialWriter.UnlockPoiyomi(locked.Select(e => e.material)); }
            finally { EditorUtility.ClearProgressBar(); }
            foreach (var e in locked)
            {
                if (MaterialWriter.IsPoiyomiLocked(e.material)) continue;
                int i = _rcEntries.IndexOf(e);
                var fresh = Recolour.Capture(e.material);
                fresh.unlockedByUs = true;
                _rcEntries[i] = fresh;
            }
            ApplyRecolour();
            int still = _rcEntries.Count(e => e.material != null && MaterialWriter.IsPoiyomiLocked(e.material));
            if (still < locked.Count) Learn.Did(LearnEvents.ColourUnlocked);
            Toast(still == 0 ? Loc.T("Unlocked. They'll be locked again on upload.") : (still == 1 ? Loc.T("1 material couldn't be unlocked; unlock it in the Poiyomi inspector.") : Loc.F("{0} materials couldn't be unlocked; unlock them in the Poiyomi inspector.", still)),
                still == 0 ? MessageType.Info : MessageType.Warning);
        }

        const int RecolourThumbSize = 96;
        Material _rcSampleFor;
        Color[] _rcPixels;
        List<Color> _rcPalette = new List<Color>();
        float _rcColourful;
        List<Recolour.ColourSource> _rcSources = new List<Recolour.ColourSource>();
        Texture2D _rcThumbBefore, _rcThumbAfter, _rcHueBar;
        string _rcThumbKey;
        [SerializeField] int _rcSourceSwatch;

        void DestroyColourResources()
        {
            foreach (var t in new[] { _rcThumbBefore, _rcThumbAfter, _rcHueBar }) if (t != null) DestroyImmediate(t);
            _rcThumbBefore = _rcThumbAfter = _rcHueBar = null;
            _rcSampleFor = null;
            _rcThumbKey = null;
        }

        static Texture2D NewThumb(int w, int h) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };

        void EnsureRecolourPreview()
        {
            var mainNow = _material != null && _material.HasProperty("_MainTex") ? _material.GetTexture("_MainTex") : null;
            var hashNow = mainNow != null ? mainNow.imageContentsHash : default;
            if (_rcSampleFor != _material || _rcThumbBefore == null || _rcSampleTex != mainNow || _rcSampleHash != hashNow)
            {
                _rcSampleFor = _material;
                _rcSampleTex = mainNow;
                _rcSampleHash = hashNow;
                _rcPixels = Recolour.SampleMainTexture(_material, RecolourThumbSize);
                _rcPalette = Recolour.Palette(_rcPixels, 5, out _rcColourful);
                _rcSources = Recolour.ColourSources(_material);
                _rcSourceSwatch = Mathf.Max(0, _rcPalette.FindIndex(c => { Color.RGBToHSV(c, out _, out float s, out float v); return s > 0.15f && v > 0.12f; }));
                if (_rcThumbBefore == null) _rcThumbBefore = NewThumb(RecolourThumbSize, RecolourThumbSize);
                if (_rcPixels != null) { _rcThumbBefore.SetPixels(_rcPixels); _rcThumbBefore.Apply(false); }
                _rcThumbKey = null;
            }
            string key = ByPart ? "parts:" + PartsKey()
                : $"{_rc.hue:0.0}|{_rc.saturation:0.000}|{_rc.brightness:0.000}|{_rc.main}|{PreviewOklab}|{(_rc.partial ? _rcMaskKey : "")}";
            if (_rcPixels != null && key != _rcThumbKey)
            {
                _rcThumbKey = key;
                if (_rcThumbAfter == null) _rcThumbAfter = NewThumb(RecolourThumbSize, RecolourThumbSize);
                _rcThumbAfter.SetPixels(PreviewAfterPixels());
                _rcThumbAfter.Apply(false);
            }
            if (_rcHueBar == null)
            {
                _rcHueBar = new Texture2D(128, 1, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
                var bar = new Color[128];
                for (int i = 0; i < 128; i++) bar[i] = Color.HSVToRGB(i / 128f, 0.85f, 1f);
                _rcHueBar.SetPixels(bar);
                _rcHueBar.Apply(false);
            }
        }

        void DrawPartTintControls(RecolourPartLayer part, float sceneWidth = 0f)
        {
            EditorGUI.BeginChangeCheck();
            StudioGUI.Count("colour.tintColour");
            var col = EditorGUILayout.ColorField(new GUIContent(Loc.T("Colour"), Loc.T("The colour this group is given. Its own light and shadow stay.")), part.tintColour, true, false, false);
            StudioGUI.Count("colour.tintStrength");
            var strength = new GUIContent(Loc.T("Strength"), Loc.T("0 = no tint · 1 = the full colour"));
            float str = sceneWidth > 0f
                ? DrawSceneSlider(strength, part.tintStrength, 0f, 1f, sceneWidth, "scene.recolourTintStrength")
                : EditorGUILayout.Slider(strength, part.tintStrength, 0f, 1f);
            if (EditorGUI.EndChangeCheck()) { SetPartTint(part, col, str); LearnLater(LearnEvents.RecolourCover); }
            EditorGUI.BeginChangeCheck();
            StudioGUI.Count("colour.brightness");
            var brightness = new GUIContent(Loc.T("Brightness"), Loc.T("−1 darker · 0 as it is · +1 lighter"));
            float bri = sceneWidth > 0f
                ? DrawSceneSlider(brightness, part.brightness, -1f, 1f, sceneWidth, "scene.recolourBrightness")
                : EditorGUILayout.Slider(brightness, part.brightness, -1f, 1f);
            if (EditorGUI.EndChangeCheck()) SetPartValues(part, part.hue, part.saturation, bri);
        }

        Color MainTintChoice => _rcMainTintChoice.a == 0f ? _rcMainTint : _rcMainTintChoice;

        Color AppliedMainTint
        {
            get
            {
                if (!_rcMainTintOn || _rcMainTintChoice.a != 0f) return _rcMainTint;
                var entry = _rcEntries.FirstOrDefault(e => e.material != null && e.material.HasProperty("_Color") &&
                    e.colorNames.Contains("_Color") && !MaterialWriter.IsPoiyomiLocked(e.material));
                if (entry == null) return _rcMainTint;
                var colour = entry.material.GetColor("_Color");
                colour.a = 1f;
                return colour;
            }
        }

        void SetMainTintChoice(Color colour)
        {
            colour.a = 1f;
            if (colour == MainTintChoice) return;
            Undo.RecordObject(this, "Choose tint colour");
            _rcMainTint = AppliedMainTint;
            _rcMainTintChoice = colour;
        }

        void DrawMainTintAction(bool scene = false)
        {
            if (!scene) StudioGUI.Count("colour.mainTint");
            using (new EditorGUILayout.HorizontalScope())
            {
                SetMainTintChoice(EditorGUILayout.ColorField(new GUIContent("", Loc.T("Choose the colour to apply to the materials.")),
                    MainTintChoice, false, false, false, GUILayout.Width(54)));
                var apply = EditorGUILayout.GetControlRect(false, 26f, GUILayout.MinWidth(0f));
                if (DrawRecolourButton(apply, SelectGlyph.Tint, new GUIContent(Loc.T("Apply material tint"),
                        Loc.T("Sets the Main Color of every included material to this colour, so the grey texture shows in it. Reset puts it back, Ctrl+Z undoes.")), scene))
                    TintMainColour(MainTintChoice);
                if (scene) StudioGUI.Track("scene.applyMaterialTint", apply);
            }
        }

        static GUIStyle _recolourActionStyle;

        static bool DrawRecolourAction(GUIContent label, float height = 22f)
        {
            _recolourActionStyle ??= new GUIStyle(GUI.skin.button) { wordWrap = true, fixedHeight = 0f };
            return GUILayout.Button(label, _recolourActionStyle, GUILayout.MinWidth(0f), GUILayout.MinHeight(height), GUILayout.ExpandWidth(true));
        }

        void DrawHueBars(float hueShift, bool labelled, Rect slider)
        {
            var r = EditorGUILayout.GetControlRect(false, 12);
            r.xMin = slider.xMin + (labelled ? EditorGUIUtility.labelWidth + 2f : 2f);
            r.xMax = slider.xMax - EditorGUIUtility.fieldWidth - 5f;
            if (Event.current.type != EventType.Repaint || _rcHueBar == null || r.width < 10) return;
            var top = new Rect(r.x, r.y, r.width, 5);
            var bottom = new Rect(r.x, r.y + 6, r.width, 5);
            GUI.DrawTextureWithTexCoords(top, _rcHueBar, new Rect(0, 0, 1, 1));
            GUI.DrawTextureWithTexCoords(bottom, _rcHueBar, new Rect(hueShift / 360f, 0, 1, 1));
        }


        bool GroupFlag(string g) => g switch
        {
            "main" => _rc.main, "shadows" => _rc.shadows, "rim" => _rc.rim, "matcap" => _rc.matcap,
            "outline" => _rc.outline, "emission" => _rc.emission, _ => _rc.other,
        };

        void SetGroupFlag(string g, bool v)
        {
            switch (g)
            {
                case "main": _rc.main = v; break;
                case "shadows": _rc.shadows = v; break;
                case "rim": _rc.rim = v; break;
                case "matcap": _rc.matcap = v; break;
                case "outline": _rc.outline = v; break;
                case "emission": _rc.emission = v; break;
                default: _rc.other = v; break;
            }
        }

        bool PreviewOklab
        {
            get
            {
                var e = _rcEntries.FirstOrDefault(x => x.material == _material);
                if (e != null) return e.oklab;
                return _material != null && ShaderProfiles.Detect(_material.shader) == ShaderFamily.Poiyomi;
            }
        }

        void SwitchToOklab(Material m)
        {
            Undo.RecordObjects(new UnityEngine.Object[] { m, this }, "Switch to OKLab");
            int i = _rcEntries.FindIndex(x => x.material == m);
            if (i >= 0) Recolour.Restore(_rcEntries[i]);
            foreach (var p in new[] { "_MainHueShiftColorSpace", "_EmissionHueShiftColorSpace", "_EmissionHueShiftColorSpace1", "_EmissionHueShiftColorSpace2", "_EmissionHueShiftColorSpace3",
                                      "_MatcapHueShiftColorSpace", "_Matcap2HueShiftColorSpace", "_Matcap3HueShiftColorSpace", "_Matcap4HueShiftColorSpace",
                                      "_RimHueShiftColorSpace", "_Rim2HueShiftColorSpace", "_OutlineHueShiftColorSpace", "_GlitterHueShiftColorSpace",
                                      "_DecalHueShiftColorSpace", "_DecalHueShiftColorSpace1", "_DecalHueShiftColorSpace2", "_DecalHueShiftColorSpace3" })
                if (m.HasProperty(p)) m.SetFloat(p, 0);
            EditorUtility.SetDirty(m);
            if (i >= 0)
            {
                bool unlocked = _rcEntries[i].unlockedByUs;
                _rcEntries[i] = Recolour.Capture(m);
                _rcEntries[i].unlockedByUs = unlocked;
                Recolour.Apply(_rcEntries[i], _rc, PartialMaskFor(_rcEntries[i]));
            }
            _rcThumbKey = null;
            SceneView.RepaintAll();
            Toast(Loc.T("Hue shift now uses OKLab, Poiyomi's recommended colour space."), MessageType.Info, 3f);
        }

        void RelockUnlocked()
        {
            var list = _rcEntries.Where(x => x.unlockedByUs && x.material != null && !MaterialWriter.IsPoiyomiLocked(x.material)).ToList();
            if (list.Count == 0) return;
            FinalizeRecolourIfIdle();
            EditorUtility.DisplayProgressBar(Loc.T("Avistry"), Loc.T("Locking Poiyomi materials…"), 0.5f);
            try { MaterialWriter.LockPoiyomi(list.Select(x => x.material)); }
            finally { EditorUtility.ClearProgressBar(); }
            int locked = list.Count(x => MaterialWriter.IsPoiyomiLocked(x.material));
            foreach (var x in list) if (MaterialWriter.IsPoiyomiLocked(x.material)) x.unlockedByUs = false;
            Toast(locked == list.Count ? (locked == 1 ? Loc.T("Locked 1 material again.") : Loc.F("Locked {0} materials again.", locked)) : Loc.F("Locked {0} of {1}; lock the rest in the Poiyomi inspector.", locked, list.Count),
                locked == list.Count ? MessageType.Info : MessageType.Warning);
        }

        [SerializeField] Texture2D _rcMask;
        [SerializeField] string _rcMaskKey;
        float[] _rcThumbMask;
        string _rcThumbMaskKey;

        Texture CurrentMainTexture => _material != null && _material.HasProperty("_MainTex") ? _material.GetTexture("_MainTex") : null;

        Texture PartialMaskFor(RecolourEntry e)
        {
            if (!_rc.partial || _rcMask == null || e?.material == null) return null;
            var main = CurrentMainTexture;
            if (main == null || !e.material.HasProperty("_MainTex") || e.material.GetTexture("_MainTex") != main) return null;
            return Recolour.PartialBlocker(e) == null ? _rcMask : null;
        }

        void EnsurePartialMask()
        {
            if (!_rc.partial || Event.current.type != EventType.Layout || _uv == null) return;
            var pieces = _highlightedColourPart?.islands ?? _selection;
            if (pieces.Count == 0) return;
            var main = CurrentMainTexture;
            string key = RecolourMask.Key(main, pieces);
            if (key == _rcMaskKey && _rcMask != null) return;
            _rcMask = RecolourMask.Write(main, _uv, pieces);
            _rcMaskKey = key;
            _rcThumbKey = null;
            ApplyRecolour();
        }

        void ClearExistingAdjustment(RecolourEntry e)
        {
            var m = e.material;
            if (m == null) return;
            Undo.RecordObjects(new UnityEngine.Object[] { m, this }, "Clear colour adjustment");
            Recolour.Restore(e);
            if (e.family == ShaderFamily.Poiyomi)
            {
                foreach (var p in new[] { "_MainHueShift", "_Saturation", "_MainBrightness" }) if (m.HasProperty(p)) m.SetFloat(p, 0);
                if (m.HasProperty("_MainGamma")) m.SetFloat("_MainGamma", 1);
                if (m.HasProperty("_MainHueShiftToggle")) m.SetFloat("_MainHueShiftToggle", 0);
            }
            else if (e.family == ShaderFamily.LilToon)
            {
                if (m.HasProperty("_MainTexHSVG")) m.SetVector("_MainTexHSVG", new Vector4(0, 1, 1, 1));
                if (m.HasProperty("_MainGradationStrength")) m.SetFloat("_MainGradationStrength", 0);
            }
            EditorUtility.SetDirty(m);
            int i = _rcEntries.IndexOf(e);
            if (i >= 0)
            {
                bool unlocked = e.unlockedByUs;
                _rcEntries[i] = Recolour.Capture(m);
                _rcEntries[i].unlockedByUs = unlocked;
            }
            ApplyRecolour();
            Toast(Loc.F("Cleared {0}'s whole-texture colour adjustment. Ctrl+Z brings it back.", m.name), MessageType.Info, 4f, Undo.GetCurrentGroup(), m);
        }

        Color[] PreviewAfterPixels()
        {
            if (ByPart) return PartsAfterPixels();
            var shifted = Recolour.ShiftPixels(_rcPixels, _rc, PreviewOklab);
            if (!_rc.partial) return shifted;
            if (_uv == null || _selection.Count == 0 || shifted == null) return _rcPixels;
            string key = RecolourMask.Key(CurrentMainTexture, _selection);
            if (_rcThumbMask == null || _rcThumbMaskKey != key)
            {
                var bytes = _uv.RasterIslandMask(RecolourThumbSize, RecolourThumbSize, new HashSet<int>(_selection), 1);
                _rcThumbMask = bytes.Select(b => b / 255f).ToArray();
                _rcThumbMaskKey = key;
            }
            var o = new Color[shifted.Length];
            for (int i = 0; i < o.Length; i++) o[i] = Color.Lerp(_rcPixels[i], shifted[i], _rcThumbMask[i]);
            return o;
        }
    }
}

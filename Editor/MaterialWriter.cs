using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    public static class MaterialWriter
    {

        static readonly Dictionary<string, Type> TypeCache = new Dictionary<string, Type>();

        static Type FindType(string fullName)
        {
            if (TypeCache.TryGetValue(fullName, out var t)) return t;
            t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(fullName, false)).FirstOrDefault(x => x != null);
            TypeCache[fullName] = t;
            return t;
        }

        const BindingFlags AnyStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        static readonly Dictionary<(Type, string, int), MethodInfo> MethodCache = new Dictionary<(Type, string, int), MethodInfo>();

        static MethodInfo FindMethod(string typeName, string method, Func<ParameterInfo[], bool> match = null)
        {
            var t = FindType(typeName);
            if (t == null) return null;
            var key = (t, method, match == null ? -1 : 0);
            if (MethodCache.TryGetValue(key, out var mi)) return mi;
            mi = t.GetMethods(AnyStatic).FirstOrDefault(m => m.Name == method && (match == null || match(m.GetParameters())));
            MethodCache[key] = mi;
            return mi;
        }


        const string SectionPrefix = "Hidden/SectionLocked/";

        public static bool IsSectionLocked(Material m) => m != null && m.shader != null && m.shader.name.StartsWith(SectionPrefix);

        public static Shader SourceShader(Shader s)
        {
            if (s == null || !s.name.StartsWith(SectionPrefix)) return s;
            var mi = FindMethod("Thry.ThryEditor.SectionLock", "GetSourceShader", p => p.Length == 1 && p[0].ParameterType == typeof(Shader));
            try { return (mi?.Invoke(null, new object[] { s }) as Shader) ?? s; }
            catch { return s; }
        }

        public static int EnsureEditable(IEnumerable<Material> materials)
        {
            int reverted = 0;
            var revert = FindMethod("Thry.ThryEditor.SectionLock", "Revert", p => p.Length == 1 && p[0].ParameterType == typeof(Material));
            foreach (var m in materials)
            {
                if (!IsSectionLocked(m)) continue;
                try
                {
                    if (revert != null && (bool)revert.Invoke(null, new object[] { m })) { reverted++; continue; }
                }
                catch (Exception e) { Debug.LogWarning("[Avistry] Poiyomi section-lock revert failed: " + e.Message); }
                var src = SourceShader(m.shader);
                if (src != null && src != m.shader) { m.shader = src; reverted++; }
            }
            return reverted;
        }


        public static bool IsPoiyomiLocked(Material m)
        {
            if (m == null || m.shader == null) return false;
            if (ShaderProfiles.Detect(m.shader) != ShaderFamily.Poiyomi) return false;
            var mi = FindMethod(ThryOld, "IsMaterialLocked", p => p.Length == 1) ?? FindMethod(ThryNew, "IsMaterialLocked", p => p.Length == 1);
            if (mi != null)
            {
                try { return (bool)mi.Invoke(null, new object[] { m }); } catch {  }
            }
            return m.shader.name.StartsWith("Hidden/Locked/");
        }

        const string ThryOld = "Thry.ThryEditor.ShaderOptimizer", ThryNew = "Thry.ShaderOptimizer";

        static MethodInfo SetLockedMethod => FindMethod(ThryNew, "SetLockedForAllMaterials", p => p.Length == 6);

        public static bool CanUnlockPoiyomi => FindMethod(ThryOld, "UnlockMaterials", p => p.Length == 2) != null || SetLockedMethod != null;

        public static bool UnlockPoiyomi(IEnumerable<Material> materials) => CallLock("UnlockMaterials", materials);

        public static bool LockPoiyomi(IEnumerable<Material> materials) => CallLock("LockMaterials", materials);

        static bool CallLock(string method, IEnumerable<Material> materials)
        {
            var list = materials.Where(m => m != null).ToList();
            if (list.Count == 0) return true;
            var mi = FindMethod(ThryOld, method, p => p.Length == 2);
            var setLocked = mi == null ? SetLockedMethod : null;
            if (mi == null && setLocked == null) { Debug.LogWarning("[Avistry] Poiyomi's ShaderOptimizer wasn't found; lock/unlock the materials in the Poiyomi inspector."); return false; }
            try
            {
                if (mi != null)
                {
                    var progress = Enum.ToObject(mi.GetParameters()[1].ParameterType, 0);
                    return (bool)mi.Invoke(null, new object[] { list, progress });
                }
                var ps = setLocked.GetParameters();
                object mats = ps[0].ParameterType.IsAssignableFrom(typeof(List<Material>)) ? list : (object)list.ToArray();
                object state = ps[1].ParameterType.IsEnum ? Enum.ToObject(ps[1].ParameterType, method == "LockMaterials" ? 1 : 0) : Convert.ChangeType(method == "LockMaterials" ? 1 : 0, ps[1].ParameterType);
                var result = setLocked.Invoke(null, new object[] { mats, state, false, false, false, null });
                return !(result is bool ok) || ok;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        public static void FixPoiyomiKeywords(IEnumerable<Material> materials)
        {
            var list = materials.Where(m => m != null && ShaderProfiles.Detect(m.shader) == ShaderFamily.Poiyomi).ToList();
            if (list.Count == 0) return;
            var mi = FindMethod("Thry.ShaderEditor", "FixKeywords", p => p.Length == 1);
            try { mi?.Invoke(null, new object[] { list }); }
            catch (Exception e) { Debug.LogWarning("[Avistry] Couldn't sync Poiyomi keywords: " + e.Message); }
        }

        /// <summary>
        /// Lists the original in the copy's AllLockedGUIDS, so Thry keeps the original's locked shader when the copy is unlocked.
        /// </summary>
        internal static void ListAsLockedUser(Material copy, Material original)
        {
            if (copy == null || original == null) return;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(original));
            if (string.IsNullOrEmpty(guid)) return;
            string tag = copy.GetTag("AllLockedGUIDS", false, "");
            if (tag.Split(',').Contains(guid)) return;
            copy.SetOverrideTag("AllLockedGUIDS", tag.Length == 0 ? guid : tag + "," + guid);
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssetIfDirty(copy);
        }

        static readonly List<(Material copy, Material original)> s_pendingUnlock = new List<(Material, Material)>();

        /// <summary>
        /// Queues a tool-made copy of a locked Poiyomi material to be unlocked on the next editor tick; the original is
        /// never touched. Returns false when the copy is locked and Thry's optimizer is missing, so it stays locked.
        /// </summary>
        internal static bool UnlockCopyLater(Material copy, Material original)
        {
            if (copy == null || copy == original || !IsPoiyomiLocked(copy)) return true;
            if (!CanUnlockPoiyomi) return false;
            s_pendingUnlock.Add((copy, original));
            // Thry can end the GUI pass (ExitGUI) while it unlocks, and a save may finish inside OnGUI.
            EditorApplication.delayCall -= RunPendingUnlocks;
            EditorApplication.delayCall += RunPendingUnlocks;
            return true;
        }

        static void RunPendingUnlocks() => UnlockPendingCopies();

        /// <summary>Unlocks the copies queued by <see cref="UnlockCopyLater"/> now. Returns how many are unlocked.</summary>
        internal static int UnlockPendingCopies()
        {
            if (s_pendingUnlock.Count == 0) return 0;
            var pending = s_pendingUnlock.ToArray();
            s_pendingUnlock.Clear();
            var copies = new List<Material>();
            foreach (var (copy, original) in pending)
            {
                if (copy == null || copies.Contains(copy) || !IsPoiyomiLocked(copy)) continue;
                ListAsLockedUser(copy, original);
                copies.Add(copy);
            }
            if (copies.Count == 0) return 0;
            UnlockPoiyomi(copies);
            int unlocked = copies.Count(c => c != null && !IsPoiyomiLocked(c));
            if (unlocked < copies.Count)
                Debug.LogWarning("[Avistry] A saved material copy is still locked. Unlock it in the Poiyomi inspector so it keeps working on its own.");
            return unlocked;
        }


        public static void AfterLilToonEdit(IEnumerable<Material> materials)
        {
            var list = materials.Where(m => m != null && ShaderProfiles.Detect(m.shader) == ShaderFamily.LilToon).ToList();
            if (list.Count == 0) return;
            foreach (var m in list)
            {
                if (m.HasProperty("_MainTex"))
                {
                    var tex = m.GetTexture("_MainTex");
                    if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                    if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", tex);
                }
                if (m.HasProperty("_Color") && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", m.GetColor("_Color"));
                if (m.shader.name.Contains("Multi"))
                {
                    var setup = FindMethod("lilToon.lilMaterialUtils", "SetupMultiMaterial", p => p.Length == 1 && p[0].ParameterType == typeof(Material));
                    try { setup?.Invoke(null, new object[] { m }); } catch (Exception e) { Debug.LogWarning("[Avistry] lilToon multi setup failed: " + e.Message); }
                }
                EditorUtility.SetDirty(m);
            }
            EnsureLilToonFeatures(list);
        }

        static void EnsureLilToonFeatures(List<Material> materials)
        {
            var settingType = FindType("lilToonSetting");
            if (settingType == null) return;
            var load = settingType.GetMethod("LoadShaderSetting", AnyStatic);
            var fromMat = settingType.GetMethod("SetupShaderSettingFromMaterial", AnyStatic);
            var fromTextures = settingType.GetMethods(AnyStatic).FirstOrDefault(m => m.Name == "CheckTextures" && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(Material));
            var save = settingType.GetMethod("SaveShaderSetting", AnyStatic);
            var apply = settingType.GetMethods(AnyStatic).FirstOrDefault(m => m.Name == "ApplyShaderSetting" && m.GetParameters().Length == 2);
            if (load == null || fromMat == null || save == null || apply == null) return;
            try
            {
                var args = new object[] { null };
                load.Invoke(null, args);
                var setting = args[0];
                if (setting == null) return;
                string before = JsonUtility.ToJson(setting);
                foreach (var m in materials)
                {
                    var a = new object[] { m, setting };
                    fromMat.Invoke(null, a);
                    setting = a[1];
                    if (fromTextures != null)
                    {
                        var t = new object[] { setting, m };
                        fromTextures.Invoke(null, t);
                        setting = t[0];
                    }
                }
                if (JsonUtility.ToJson(setting) == before) return;
                save.Invoke(null, new[] { setting });
                apply.Invoke(null, new object[] { setting, "Avistry" });
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Avistry] Couldn't update lilToon shader settings (open a lilToon material once to refresh): " + e.Message);
            }
        }

        const BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // The main texture always holds the edit, so its tiling, scroll and colour adjustment stay as they are.
        static readonly string[] LilToonMainTexture = { "_MainTex", "_BaseMap", "_BaseColorMap" };

        // These belong to the rendering mode, which lilToon sets together with the shader variant.
        static readonly HashSet<string> LilToonModeSettings = new HashSet<string>
        {
            "_TransparentMode", "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp", "_BlendOpAlpha",
            "_ZWrite", "_ZTest", "_AlphaToMask",
        };

        static object FieldOf(object o, string name)
        {
            try { return o?.GetType().GetField(name, AnyInstance)?.GetValue(o); }
            catch { return null; }
        }

        static IEnumerable<object> Entries(object preset, string field) =>
            FieldOf(preset, field) is Array a ? a.Cast<object>().Where(e => e != null) : Enumerable.Empty<object>();

        /// <summary>
        /// lilToon's style presets in the project, or an empty list when lilToon is missing. Each comes with the reason it
        /// cannot be used on a copy, or null.
        /// </summary>
        internal static List<(ScriptableObject preset, string whyNot)> LilToonPresets()
        {
            var list = new List<(ScriptableObject, string)>();
            var load = FindMethod("lilToonPreset", "LoadPresets", p => p.Length == 0);
            try
            {
                if (load?.Invoke(null, null) is Array presets)
                    foreach (var p in presets.OfType<ScriptableObject>()) list.Add((p, LilToonPresetProblem(p)));
            }
            catch (Exception e) { Debug.LogWarning("[Avistry] Couldn't read lilToon's presets: " + e.Message); }
            return list;
        }

        // Presets that switch the shader or bring their own main texture only make sense with those, so they are not offered.
        internal static string LilToonPresetProblem(ScriptableObject preset)
        {
            if (FieldOf(preset, "shader") is Shader shader && shader != null) return Loc.T("needs another lilToon shader");
            if (Entries(preset, "textures").Any(e => LilToonMainTexture.Contains(FieldOf(e, "name") as string)))
                return Loc.T("would replace your texture");
            return null;
        }

        /// <summary>
        /// Puts a lilToon preset's colours, numbers and textures on an Avistry copy as one Undo step. It leaves out the
        /// shader, the rendering mode, the main texture and the given texture properties (the edited texture and its
        /// settings). Returns how many settings it wrote, or -1 when it refuses (not a lilToon copy, or a preset it cannot use).
        /// </summary>
        internal static int ApplyLilToonPreset(Material m, ScriptableObject preset, IEnumerable<string> keep)
        {
            if (m == null || preset == null || !Exporter.IsToolCopy(m) || ShaderProfiles.Detect(m.shader) != ShaderFamily.LilToon ||
                LilToonPresetProblem(preset) != null) return -1;
            var kept = LilToonMainTexture.Concat(keep ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrEmpty(k)).ToList();
            var shader = m.shader;
            bool Writable(string name) => !string.IsNullOrEmpty(name) && m.HasProperty(name) && !LilToonModeSettings.Contains(name) &&
                !kept.Any(k => name.StartsWith(k, StringComparison.Ordinal));

            const string action = "Apply lilToon style";
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(action);
            int group = Undo.GetCurrentGroup();
            Undo.RecordObject(m, action);
            int written = 0;
            foreach (var e in Entries(preset, "colors"))
                if (Writable(FieldOf(e, "name") as string) && FieldOf(e, "value") is Color c) { m.SetColor((string)FieldOf(e, "name"), c); written++; }
            foreach (var e in Entries(preset, "vectors"))
                if (Writable(FieldOf(e, "name") as string) && FieldOf(e, "value") is Vector4 v) { m.SetVector((string)FieldOf(e, "name"), v); written++; }
            foreach (var e in Entries(preset, "floats"))
                if (Writable(FieldOf(e, "name") as string) && FieldOf(e, "value") is float f) { m.SetFloat((string)FieldOf(e, "name"), f); written++; }
            // The edited texture can sit in more than one slot; none of them is replaced.
            var keptTextures = kept.Where(k => m.HasProperty(k)).Select(k => m.GetTexture(k)).Where(t => t != null).ToList();
            foreach (var e in Entries(preset, "textures"))
            {
                string name = FieldOf(e, "name") as string;
                if (!Writable(name) || keptTextures.Contains(m.GetTexture(name))) continue;
                m.SetTexture(name, FieldOf(e, "value") as Texture);
                if (FieldOf(e, "offset") is Vector2 offset) m.SetTextureOffset(name, offset);
                if (FieldOf(e, "scale") is Vector2 scale) m.SetTextureScale(name, scale);
                written++;
            }
            // A Multi shader switches its features with keywords; nothing above may have changed the shader itself.
            if (m.shader == shader) AfterLilToonEdit(new[] { m });
            EditorUtility.SetDirty(m);
            Undo.CollapseUndoOperations(group);
            return written;
        }

        /// <summary>
        /// The Saved card's line for an avatar whose Quest version VRCQuestTools makes at an Android build, or null.
        /// It warns when the converter has its own settings for the original material but not for the saved copy.
        /// </summary>
        internal static string QuestConversionNote(ToolUsage usage, Material saved, Material original, out bool warning)
        {
            warning = false;
            if (usage == null || saved == null || usage.Quest != ToolUsage.QuestState.Converts)
                return null;
            string note = Loc.T("Your Quest version is made from these materials when you build for Android, so this edit carries over.");
            if (original == null || original == saved) return note;
            var targets = usage.QuestMaterialTargets();
            if (!targets.Contains(original) || targets.Contains(saved)) return note;
            warning = true;
            return note + " " + Loc.T("VRCQuestTools has its own settings for the original material; add the new copy there too, or it uses the default ones.");
        }

        public struct ImportIssue
        {
            public string text;
            public bool problem;
            public string fixLabel;
            public Action fix;
            public bool advancedOnly;
        }

        static bool IsPowerOfTwo(int v) => v > 0 && (v & (v - 1)) == 0;

        public static List<ImportIssue> ImportIssues(TextureSlot slot)
        {
            if (slot == null) return new List<ImportIssue>();
            int id = slot.texture != null ? slot.texture.GetInstanceID() : 0;
            if (id == 0) return BuildImportIssues(slot);
            double now = EditorApplication.timeSinceStartup;
            int key = id * 31 + (int)slot.role * 2 + (slot.mixedRoles ? 1 : 0);
            if (s_issueCache.TryGetValue(key, out var e) && e.path == slot.assetPath && e.lang == Loc.Current)
            {
                if (now - e.time < IssueCacheSeconds) return e.list;
                var imp = AssetImporter.GetAtPath(slot.assetPath);
                int dirty = imp != null ? EditorUtility.GetDirtyCount(imp) : 0;
                var hash = imp != null ? AssetDatabase.GetAssetDependencyHash(slot.assetPath) : default;
                if (dirty == e.dirty && hash == e.hash) { e.time = now; return e.list; }
            }
            if (s_issueCache.Count > 32) s_issueCache.Clear();
            var importer = AssetImporter.GetAtPath(slot.assetPath);
            s_issueCache[key] = new IssueCacheEntry
            {
                path = slot.assetPath, lang = Loc.Current, time = now, list = BuildImportIssues(slot),
                dirty = importer != null ? EditorUtility.GetDirtyCount(importer) : 0,
                hash = importer != null ? AssetDatabase.GetAssetDependencyHash(slot.assetPath) : default,
            };
            return s_issueCache[key].list;
        }

        class IssueCacheEntry { public string path, lang; public double time; public List<ImportIssue> list; public int dirty; public Hash128 hash; }
        const double IssueCacheSeconds = 1.0;
        static readonly Dictionary<int, IssueCacheEntry> s_issueCache = new Dictionary<int, IssueCacheEntry>();

        public static void InvalidateImportIssues() => s_issueCache.Clear();

        static List<ImportIssue> BuildImportIssues(TextureSlot slot)
        {
            var list = new List<ImportIssue>();
            var role = ImportProblem(slot, out var roleFix);
            if (role != null) list.Add(new ImportIssue { text = role, problem = true, fixLabel = Loc.T("Fix import setting"), fix = roleFix });

            var importer = AssetImporter.GetAtPath(slot.assetPath) as TextureImporter;
            if (importer == null) return list;

            string ext = System.IO.Path.GetExtension(slot.assetPath).ToLowerInvariant();
            if (ext == ".jpg" || ext == ".jpeg")
                list.Add(new ImportIssue { text = Loc.T("This texture is a JPG: its compression blurs detail and it can't store transparency. PNG is recommended (saving here makes a PNG).") });

            if (importer.crunchedCompression)
                list.Add(new ImportIssue
                {
                    text = Loc.T("Crunch compression is on. It shrinks downloads but smears detail; Poiyomi's docs advise against it for avatar textures."),
                    problem = true, fixLabel = Loc.T("Turn off Crunch"),
                    fix = () => { importer.crunchedCompression = false; importer.SaveAndReimport(); InvalidateImportIssues(); },
                });

            importer.GetSourceTextureWidthAndHeight(out int w, out int h);
            if (!IsPowerOfTwo(w) || !IsPowerOfTwo(h))
                list.Add(new ImportIssue { text = Loc.F("Size {0}×{1} isn't a power of two (like 1024 or 2048), so it uses more memory and can look soft.", w, h) });

            if (importer.mipmapEnabled && importer.mipmapFilter != TextureImporterMipFilter.KaiserFilter && slot.role != TextureRole.Normal)
                list.Add(new ImportIssue
                {
                    text = Loc.T("Mipmap filter is Box. VRChat recommends Kaiser: textures stay sharper when seen from a distance."),
                    advancedOnly = true,
                    fixLabel = Loc.T("Use Kaiser"),
                    fix = () => { importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter; importer.SaveAndReimport(); InvalidateImportIssues(); },
                });
            return list;
        }

        public static string TransparencyIssue(Material m, bool hasTransparency)
        {
            if (m == null) return null;
            var family = ShaderProfiles.Detect(m.shader);
            if (family == ShaderFamily.Poiyomi && m.HasProperty("_Mode"))
            {
                int mode = Mathf.RoundToInt(m.GetFloat("_Mode"));
                if (hasTransparency && mode == 0)
                    return Loc.T("The texture has see-through areas, but the Rendering Preset is Opaque, so they show solid. If they should be see-through, set the Rendering Preset to Cutout (or Transparent) in the material.");
                if (!hasTransparency && (mode == 2 || mode == 3))
                    return Loc.T("The Rendering Preset is Transparent/Fade but the texture has no see-through areas. Opaque or Cutout looks the same and costs less.");
            }
            else if (family == ShaderFamily.LilToon)
            {
                string n = SourceShader(m.shader).name;
                bool transparent = n.Contains("Transparent"), cutout = n.Contains("Cutout");
                if (n.Contains("Multi"))
                {
                    if (!m.HasProperty("_TransparentMode")) return null;
                    int tm = Mathf.RoundToInt(m.GetFloat("_TransparentMode"));
                    transparent = tm >= 2;
                    cutout = tm == 1;
                }
                if (hasTransparency && !transparent && !cutout)
                    return Loc.T("The texture has see-through areas, but the Rendering Mode (描画モード) is Opaque, so they show solid. Switch it to Cutout or Transparent in the lilToon material if they should be see-through.");
                if (!hasTransparency && transparent)
                    return Loc.T("The Rendering Mode is Transparent but the texture has no see-through areas. Opaque or Cutout looks the same and costs less.");
            }
            return null;
        }

        public static string ImportProblem(TextureSlot slot, out Action fix)
        {
            fix = null;
            if (slot == null || slot.mixedRoles) return null;
            var importer = AssetImporter.GetAtPath(slot.assetPath) as TextureImporter;
            if (importer == null) return null;
            switch (slot.role)
            {
                case TextureRole.Mask when importer.textureType == TextureImporterType.Default && importer.sRGBTexture:
                    fix = () => { importer.sRGBTexture = false; importer.SaveAndReimport(); InvalidateImportIssues(); };
                    return Loc.T("Imported as a colour image (sRGB on), but the shader reads it as a mask, so its values come out wrong.");
                case TextureRole.Color when importer.textureType == TextureImporterType.Default && !importer.sRGBTexture:
                    fix = () => { importer.sRGBTexture = true; importer.SaveAndReimport(); InvalidateImportIssues(); };
                    return Loc.T("Imported with sRGB off, but it's a colour texture, so colours look washed out.");
                case TextureRole.Normal when importer.textureType != TextureImporterType.NormalMap:
                    fix = () => { importer.textureType = TextureImporterType.NormalMap; importer.SaveAndReimport(); InvalidateImportIssues(); };
                    return Loc.T("Not imported as a normal map, so lighting on it is wrong.");
            }
            return null;
        }
    }
}

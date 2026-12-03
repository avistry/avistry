using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Avistry.Textures
{
    /// <summary>
    /// Which community tools are on one avatar and what they will do to it at upload, read without changing anything.
    /// A value the installed version does not have, or that cannot be read, is null: never a guess.
    /// </summary>
    internal sealed class ToolUsage
    {
        internal sealed class Conflict
        {
            // Stable: "d4rk_two", "aao_and_d4rk", "d4rk_upload_off", "ndmf_apply_off", "vrcfury_upload_off", "no_vrchat_sdk",
            // "poiyomi_special_unlocked", "two_play_testers".
            internal string code;
            internal int severity; // 0 note, 1 nice to have, 2 worth fixing, 3 fix first
            internal string message; // the final wording without a switch scan; a row that counts switches asks Text with the scan it made
            internal string[] tools; // CommunityTools ids
            internal UnityEngine.Object[] select = Array.Empty<UnityEngine.Object>();
            readonly Func<Func<string, int>, string> words;

            internal Conflict(string code, int severity, Func<Func<string, int>, string> words, string[] tools, UnityEngine.Object[] select)
            {
                this.code = code; this.severity = severity; this.words = words; this.tools = tools;
                if (select != null) this.select = select;
                message = words(null);
            }

            /// <summary>The one priority every screen shows this conflict at.</summary>
            internal StudioGUI.Priority Priority =>
                severity >= 3 ? StudioGUI.Priority.FixFirst : severity == 2 ? StudioGUI.Priority.WorthFixing : StudioGUI.Priority.GoodToKnow;

            /// <summary>
            /// The wording with the number of switches a tool builds at upload (owner name, as FeatureGraph names it) added
            /// where the conflict is about missing switches. A null switchesBy counts none.
            /// </summary>
            internal string Text(Func<string, int> switchesBy) => words(switchesBy);
        }

        /// <summary>What VRCQuestTools will do with this avatar at upload.</summary>
        internal enum QuestState
        {
            NotSetUp,  // no converter on the avatar
            NdmfOff,   // converter present, but NDMF's Apply on Build is off so it will not run
            ForcedPc,  // Platform Target Settings make every upload count as PC
            Converts,  // converts at an Android upload
        }

        internal const string TraceAndOptimizeType = "Anatawa12.AvatarOptimizer.TraceAndOptimize";
        internal const string MaxTextureSizeType = "Anatawa12.AvatarOptimizer.MaxTextureSize";
        internal const string D4rkType = "d4rkAvatarOptimizer";
        internal const string QuestConverterType = "KRT.VRCQuestTools.Components.AvatarConverterSettings";
        internal const string QuestPlatformType = "KRT.VRCQuestTools.Components.PlatformTargetSettings";
        internal const string GestureManagerType = "BlackStartX.GestureManager.GestureManager";
        internal const string Av3EmulatorType = "Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator";
        const string D4rkNoComponentKey = "d4rkpl4y3r_AvatarOptimizer_DoOptimizeWithDefaultSettingsWhenNoComponent";
        const string VrcfuryUploadKey = "com.vrcfury.useInUpload";

        internal Transform root;

        internal Component aaoTraceAndOptimize;
        internal bool? aaoOptimizeBlendShape, aaoRemoveUnusedObjects, aaoOptimizePhysBone, aaoOptimizeAnimator, aaoMergeSkinnedMesh,
            aaoOptimizeTexture;
        internal Component aaoMaxTextureSize; // one on the root wins over one lower down
        internal int? aaoMaxTextureSizeValue; // pixels: 4096, 2048, 1024, 512, 256, 128 or 64
        bool _aaoHasNestedTextureCaps;

        internal Component d4rk; // the first switched-on one
        internal bool? d4rkApplyOnUpload, d4rkMergeSkinnedMeshes, d4rkMergeStaticMeshesAsSkinned,
            d4rkDeleteUnusedGameObjects, d4rkOptimizeFXLayer;
        // d4rk's machine-wide preference that optimises every upload that has no d4rk component.
        internal bool? d4rkNoComponentDefault;

        internal bool? ndmfApplyOnBuild;   // Tools > NDM Framework > Apply on Build; resets when Unity restarts
        internal bool? vrcfuryUseInUpload; // Tools > VRCFury > Enable VRCFury for uploads; resets when Unity restarts

        internal Component questConverter, questPlatformTarget;
        Component _questRootMaterialConversion;
        internal string questBuildTarget; // "Auto", "PC" or "Android"
        internal string questNdmfPhase;   // the converter's "Transforming", "Optimizing" or "Auto"

        internal bool vrchatSdk;

        // Materials on the avatar's renderers (switched off ones too, as Poiyomi's upload lock reads them) that use
        // Poiyomi's shader optimizer; null when the installed version lacks the read-only checks.
        internal List<Material> poiyomiLocked, poiyomiUnlocked;
        // Unlocked ones swapped in only by a special playable layer: Poiyomi's upload lock reads the base layers only.
        internal readonly List<(Material material, string layer)> poiyomiSpecialOnly = new List<(Material, string)>();

        internal List<Material> liltoonMaterials; // null when lilToon's own check is missing

        // Play testers in the open scenes, switched on or off.
        internal readonly List<Component> gestureManagers = new List<Component>(), av3Emulators = new List<Component>();

        internal readonly List<Conflict> conflicts = new List<Conflict>();

        readonly Dictionary<string, List<Component>> _on = new Dictionary<string, List<Component>>();
        readonly Dictionary<string, List<Component>> _off = new Dictionary<string, List<Component>>();
        List<CommunityTools.Tool> _ndmfRuns;

        static readonly ToolUsage s_empty = new ToolUsage();
        static readonly Dictionary<int, ToolUsage> s_cache = new Dictionary<int, ToolUsage>();
        static int s_changes;
        int _version = -1, _changeStamp = -1;
        bool? _ndmfSeen, _vrcfurySeen, _d4rkSeen;
        static PropertyInfo s_ndmfApplyOnBuild;
        static bool s_ndmfLooked;
        bool _diagnosticsRead;

        static ToolUsage()
        {
            // Any scene edit may add, remove or switch a tool component; a counter is cheaper than working out which.
            EditorApplication.hierarchyChanged += Bump;
            Undo.undoRedoPerformed += Bump;
            ObjectChangeEvents.changesPublished += OnChanges;
        }

        static void Bump() => s_changes++;

        static void OnChanges(ref ObjectChangeEventStream stream) => s_changes++;

        internal static void Invalidate(Transform root) => s_cache.Remove(root.GetInstanceID());

        /// <summary>The tools on this avatar, cached until the scene, the installed tools or a tool's upload switch changes.</summary>
        internal static ToolUsage Of(Transform root)
        {
            var usage = ForPerformance(root);
            if (root != null)
                try { usage.ReadDiagnostics(); }
                catch { Invalidate(root); throw; }
            return usage;
        }

        // Performance needs component settings. Reading shader locks and finding scene testers can wait for their own views.
        internal static ToolUsage ForPerformance(Transform root)
        {
            if (root == null) return s_empty;
            bool? ndmf = ReadNdmf(), vrcfury = ReadVrcfury(), d4rkDefault = ReadD4rkDefault();
            int version = CommunityTools.VersionCounter;
            int id = root.GetInstanceID();
            if (s_cache.TryGetValue(id, out var u) && u.root == root && u._version == version && u._changeStamp == s_changes
                && u._ndmfSeen == ndmf && u._vrcfurySeen == vrcfury && u._d4rkSeen == d4rkDefault)
                return u;
            if (s_cache.Count > 16) s_cache.Clear();
            u = Scan(root, ndmf, vrcfury, d4rkDefault);
            u._version = version;
            u._changeStamp = s_changes;
            s_cache[id] = u;
            return u;
        }

        /// <summary>Switched-on components of the tool in the avatar; empty when there are none.</summary>
        internal IReadOnlyList<Component> On(string id) => id != null && _on.TryGetValue(id, out var l) ? l : Array.Empty<Component>();

        /// <summary>Components of the tool that are disabled or on a hidden object; the tools skip most of them.</summary>
        internal IReadOnlyList<Component> Off(string id) => id != null && _off.TryGetValue(id, out var l) ? l : Array.Empty<Component>();

        internal bool Has(string id) => On(id).Count > 0;

        /// <summary>Ids of the tools with at least one switched-on component here.</summary>
        internal IEnumerable<string> Present => _on.Keys;

        /// <summary>The first switched-on component of that exact type (or a subclass), or null.</summary>
        internal Component First(string id, string typeName)
        {
            var t = PerfScan.TypeNamed(typeName);
            if (t == null) return null;
            foreach (var c in On(id)) if (t.IsInstanceOfType(c)) return c;
            return null;
        }

        /// <summary>
        /// Whether the tool will change this avatar at upload: its components are here and its upload switch is not off.
        /// NDMF runs Modular Avatar, Avatar Optimizer and VRCQuestTools, so its switch counts for them.
        /// </summary>
        internal bool Acts(string id) => CommunityTools.Find(id)?.Acts(this) ?? Has(id);

        /// <summary>The tools NDMF runs at upload that are on this avatar, whatever NDMF's own switch says.</summary>
        internal IReadOnlyList<CommunityTools.Tool> NdmfRuns
        {
            get
            {
                if (_ndmfRuns == null)
                {
                    _ndmfRuns = new List<CommunityTools.Tool>();
                    foreach (var t in CommunityTools.UnderNdmf) if (Has(t.Id)) _ndmfRuns.Add(t);
                }
                return _ndmfRuns;
            }
        }

        /// <summary>Whether a tool NDMF runs at upload is on this avatar.</summary>
        internal bool AnyUnderNdmf => NdmfRuns.Count > 0;

        /// <summary>
        /// Avatar Optimizer's texture cap in pixels when its Max Texture Size is on the avatar root and will run; else 0.
        /// A closer cap can override the root for a branch, so the whole-avatar estimate only uses a uniform cap.
        /// </summary>
        internal int UploadCap =>
            _aaoHasNestedTextureCaps || aaoMaxTextureSize == null || aaoMaxTextureSize.transform != root
            || !Acts(CommunityTools.Aao) ? 0 : aaoMaxTextureSizeValue ?? 0;

        /// <summary>The optimisers that will really trim this avatar at upload; a switched-off component or upload switch trims nothing.</summary>
        internal IReadOnlyList<string> UploadOptimisers
        {
            get
            {
                var list = new List<string>();
                if (aaoTraceAndOptimize != null && Acts(CommunityTools.Aao)) list.Add(CommunityTools.Aao);
                if (Acts(CommunityTools.D4rk)) list.Add(CommunityTools.D4rk);
                if (First(CommunityTools.ModularAvatar, "nadena.dev.modular_avatar.core.ModularAvatarMergeArmature") != null && Acts(CommunityTools.ModularAvatar))
                    list.Add(CommunityTools.ModularAvatar);
                return list;
            }
        }

        /// <summary>The platform Platform Target Settings force every upload to count as ("PC" or "Android"); null when they say Auto or are not here.</summary>
        internal string QuestForcedPlatform => questBuildTarget != "Auto" ? questBuildTarget : null;

        /// <summary>Whether VRCQuestTools converts this avatar at upload, and if not why.</summary>
        internal QuestState Quest =>
            questConverter == null && _questRootMaterialConversion == null ? QuestState.NotSetUp
            : !Acts(CommunityTools.QuestTools) ? QuestState.NdmfOff
            : QuestForcedPlatform == "PC" ? QuestState.ForcedPc
            : QuestState.Converts;

        /// <summary>Platform Target Settings are here but their build target cannot be read.</summary>
        internal bool QuestTargetUnreadable => questPlatformTarget != null && questBuildTarget == null;

        /// <summary>
        /// Whether VRCQuestTools converts the avatar when built now: its settings say Android, or they say Auto and the
        /// editor's build target is Android.
        /// </summary>
        internal bool QuestConvertsNow => Quest == QuestState.Converts && !QuestTargetUnreadable
            && (questBuildTarget == "Android" || EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android);

        const string QuestMaterialSettingsType = "KRT.VRCQuestTools.Components.MaterialConversionSettings";
        const string QuestComponentRemoverType = "KRT.VRCQuestTools.Components.PlatformComponentRemover";

        /// <summary>
        /// The materials VRCQuestTools has its own conversion settings for (the converter's and per-part settings'
        /// target materials); only each entry's target field is read, never the settings.
        /// </summary>
        internal HashSet<Material> QuestMaterialTargets()
        {
            var into = new HashSet<Material>();
            var perPart = PerfScan.TypeNamed(QuestMaterialSettingsType);
            foreach (var c in On(CommunityTools.QuestTools))
            {
                if (c != questConverter && !(perPart != null && perPart.IsInstanceOfType(c))) continue;
                try
                {
                    using var so = new SerializedObject(c);
                    var list = so.FindProperty("additionalMaterialConvertSettings");
                    if (list == null || !list.isArray) continue;
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var target = list.GetArrayElementAtIndex(i).FindPropertyRelative("targetMaterial");
                        if (target != null && target.propertyType == SerializedPropertyType.ObjectReference && target.objectReferenceValue is Material m)
                            into.Add(m);
                    }
                }
                catch (Exception e) { Debug.LogWarning("[Avistry] Couldn't read VRCQuestTools' material settings: " + e.Message); }
            }
            return into;
        }

        /// <summary>
        /// The avatar dynamics VRCQuestTools removes at an Android upload, from the given PhysBones, colliders and contacts.
        /// As read in VRCQuestTools 3.0's source: Platform Component Remover entries marked for Android go, and when the
        /// converter has Remove Avatar Dynamics on and any keep list filled, every PhysBone, collider and contact not on
        /// those lists goes too. Null when the converter will not run, the version differs or a field cannot be read.
        /// </summary>
        internal HashSet<UnityEngine.Object> QuestRemovedDynamics(IEnumerable<Component> physBones, IEnumerable<Component> colliders, IEnumerable<Component> contacts)
        {
            var tool = CommunityTools.Find(CommunityTools.QuestTools);
            if (root == null || tool == null || !tool.VerifiedHere || Quest != QuestState.Converts || QuestTargetUnreadable) return null;
            var removed = new HashSet<UnityEngine.Object>();
            var keep = new HashSet<UnityEngine.Object>();
            bool listed = false;
            if (questConverter != null)
            {
                using var so = new SerializedObject(questConverter);
                var dynamics = so.FindProperty("removeAvatarDynamics");
                if (dynamics == null || dynamics.propertyType != SerializedPropertyType.Boolean) return null;
                foreach (var name in new[] { "physBonesToKeep", "physBoneCollidersToKeep", "contactsToKeep" })
                {
                    var list = so.FindProperty(name);
                    if (list == null || !list.isArray) return null;
                    for (int i = 0; i < list.arraySize; i++)
                    {
                        var o = list.GetArrayElementAtIndex(i).objectReferenceValue;
                        if (o != null) { keep.Add(o); listed = true; }
                    }
                }
                if (dynamics.boolValue && listed)
                    foreach (var set in new[] { physBones, colliders, contacts })
                        foreach (var c in set) if (!keep.Contains(c)) removed.Add(c);
            }

            var removerType = PerfScan.TypeNamed(QuestComponentRemoverType);
            if (removerType != null)
                foreach (var remover in root.GetComponentsInChildren(removerType, true))
                    using (var rso = new SerializedObject(remover))
                    {
                        var items = rso.FindProperty("componentSettings");
                        if (items == null || !items.isArray) return null;
                        for (int i = 0; i < items.arraySize; i++)
                        {
                            var item = items.GetArrayElementAtIndex(i);
                            var component = item.FindPropertyRelative("component");
                            var onAndroid = item.FindPropertyRelative("removeOnAndroid");
                            if (component == null || onAndroid == null || onAndroid.propertyType != SerializedPropertyType.Boolean) return null;
                            if (onAndroid.boolValue && component.objectReferenceValue != null) removed.Add(component.objectReferenceValue);
                        }
                    }
            return removed;
        }

        static ToolUsage Scan(Transform root, bool? ndmf, bool? vrcfury, bool? d4rkDefault)
        {
            var u = new ToolUsage
            {
                root = root, ndmfApplyOnBuild = ndmf, vrcfuryUseInUpload = vrcfury, d4rkNoComponentDefault = d4rkDefault,
                _ndmfSeen = ndmf, _vrcfurySeen = vrcfury, _d4rkSeen = d4rkDefault,
            };
            foreach (var tool in CommunityTools.All)
            {
                if (tool.ComponentBase == null || !tool.Ready) continue;
                List<Component> found;
                try { found = PerfScan.All(root, tool.ComponentBase); } catch (Exception) { continue; }
                foreach (var c in found)
                {
                    var into = SwitchedOn(c, root) ? u._on : u._off;
                    if (!into.TryGetValue(tool.Id, out var list)) into[tool.Id] = list = new List<Component>();
                    list.Add(c);
                }
            }
            u.ReadAao();
            u.ReadD4rk();
            u.ReadQuest();
            u.vrchatSdk = Vrc.Available;
            return u;
        }

        void ReadDiagnostics()
        {
            if (_diagnosticsRead) return;
            ReadMaterials();
            FindTesters();
            FindConflicts();
            _diagnosticsRead = true;
        }

        // Relative to the avatar root, so an avatar that is hidden in the scene while being edited still reads right.
        static bool SwitchedOn(Component c, Transform root)
        {
            if (c is Behaviour b && !b.enabled) return false;
            for (var t = c.transform; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        void ReadAao()
        {
            aaoTraceAndOptimize = First(CommunityTools.Aao, TraceAndOptimizeType);
            if (aaoTraceAndOptimize != null)
                Read(aaoTraceAndOptimize, so =>
                {
                    aaoOptimizeBlendShape = Bool(so, "optimizeBlendShape");
                    aaoRemoveUnusedObjects = Bool(so, "removeUnusedObjects");
                    aaoOptimizePhysBone = Bool(so, "optimizePhysBone");
                    aaoOptimizeAnimator = Bool(so, "optimizeAnimator");
                    aaoMergeSkinnedMesh = Bool(so, "mergeSkinnedMesh");
                    aaoOptimizeTexture = Bool(so, "optimizeTexture");
                });

            var maxType = PerfScan.TypeNamed(MaxTextureSizeType);
            if (maxType == null) return;
            foreach (var c in On(CommunityTools.Aao))
            {
                if (!maxType.IsInstanceOfType(c)) continue;
                if (aaoMaxTextureSize == null || c.transform == root) aaoMaxTextureSize = c;
                if (c.transform != root) _aaoHasNestedTextureCaps = true;
            }
            foreach (var c in Off(CommunityTools.Aao))
                if (maxType.IsInstanceOfType(c) && c.transform != root) _aaoHasNestedTextureCaps = true;
            if (aaoMaxTextureSize != null)
                Read(aaoMaxTextureSize, so =>
                {
                    var p = so.FindProperty("maxTextureSize");
                    // An enum property's intValue is the stored value (2048), not its index in the list.
                    if (p != null && (p.propertyType == SerializedPropertyType.Enum || p.propertyType == SerializedPropertyType.Integer))
                        aaoMaxTextureSizeValue = p.intValue;
                });
        }

        void ReadD4rk()
        {
            var list = On(CommunityTools.D4rk);
            if (list.Count == 0) return;
            d4rk = list[0];
            Read(d4rk, so =>
            {
                d4rkApplyOnUpload = Bool(so, "settings.ApplyOnUpload");
                d4rkMergeSkinnedMeshes = Bool(so, "settings.MergeSkinnedMeshes");
                d4rkMergeStaticMeshesAsSkinned = Bool(so, "settings.MergeStaticMeshesAsSkinned");
                d4rkDeleteUnusedGameObjects = Bool(so, "settings.DeleteUnusedGameObjects");
                d4rkOptimizeFXLayer = Bool(so, "settings.OptimizeFXLayer");
            });
        }

        void ReadQuest()
        {
            questConverter = OnQuestRoot(QuestConverterType);
            _questRootMaterialConversion = OnQuestRoot(QuestMaterialSettingsType);
            questPlatformTarget = OnQuestRoot(QuestPlatformType);
            if (questPlatformTarget != null)
                Read(questPlatformTarget, so =>
                {
                    var p = so.FindProperty("buildTarget");
                    if (p == null || p.propertyType != SerializedPropertyType.Enum) return;
                    int i = p.enumValueIndex;
                    if (i >= 0 && i < p.enumNames.Length) questBuildTarget = p.enumNames[i];
                });
            var primary = questConverter != null ? questConverter : _questRootMaterialConversion;
            if (primary != null)
                Read(primary, so =>
                {
                    var p = so.FindProperty("ndmfPhase");
                    if (p == null || p.propertyType != SerializedPropertyType.Enum) return;
                    int i = p.enumValueIndex;
                    if (i >= 0 && i < p.enumNames.Length) questNdmfPhase = p.enumNames[i];
                });

            Component OnQuestRoot(string typeName)
            {
                var type = PerfScan.TypeNamed(typeName);
                if (type == null) return null;
                foreach (var c in On(CommunityTools.QuestTools))
                    if (c.transform == root && type.IsInstanceOfType(c)) return c;
                return null;
            }
        }

        void ReadMaterials()
        {
            bool poiyomi = CommunityTools.IsReady(CommunityTools.Poiyomi), liltoon = CommunityTools.IsReady(CommunityTools.LilToon);
            if (!poiyomi && !liltoon) return;
            var onRenderers = new HashSet<Material>();
            try
            {
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials) if (m != null) onRenderers.Add(m);
            }
            catch (Exception) { return; }

            var isLocked = poiyomi ? Method("Thry.ShaderOptimizer", "IsMaterialLocked", typeof(Material)) : null;
            var usesOptimizer = poiyomi ? Method("Thry.ShaderOptimizer", "IsShaderUsingThryOptimizer", typeof(Shader)) : null;
            var isLil = liltoon ? Method("lilToon.lilMaterialUtils", "CheckShaderIslilToon", typeof(Shader)) : null;
            if (isLocked != null && usesOptimizer != null) { poiyomiLocked = new List<Material>(); poiyomiUnlocked = new List<Material>(); }
            if (isLil != null) liltoonMaterials = new List<Material>();
            foreach (var m in onRenderers)
            {
                if (poiyomiLocked != null)
                {
                    if (Call(isLocked, m) == true) poiyomiLocked.Add(m);
                    else if (Lockable(usesOptimizer, m)) poiyomiUnlocked.Add(m);
                }
                if (liltoonMaterials != null && m.shader != null && Call(isLil, m.shader) == true) liltoonMaterials.Add(m);
            }
            if (poiyomiLocked != null) ReadSpecialSwaps(onRenderers, isLocked, usesOptimizer);
        }

        // Only asset materials whose shader is an asset are locked at upload, the same filter Poiyomi's lock uses.
        static bool Lockable(MethodInfo usesOptimizer, Material m) =>
            m.shader != null && AssetDatabase.Contains(m) && AssetDatabase.Contains(m.shader) && Call(usesOptimizer, m.shader) == true;

        void ReadSpecialSwaps(HashSet<Material> onRenderers, MethodInfo isLocked, MethodInfo usesOptimizer)
        {
            var d = Vrc.DescriptorOn(root);
            if (d == null) return;
            List<Vrc.Playable> playables;
            try { playables = Vrc.ReadPlayables(d); } catch (Exception) { return; }
            var candidates = new Dictionary<Material, string>();
            foreach (var p in playables)
            {
                if (!p.special || p.controller == null) continue;
                foreach (var m in SwappedIn(p.controller))
                    if (!onRenderers.Contains(m) && !candidates.ContainsKey(m) && Call(isLocked, m) != true && Lockable(usesOptimizer, m))
                        candidates[m] = p.Label;
            }
            if (candidates.Count == 0) return;
            // Rare, so the base layers' clips are read only when a special layer swaps in something unlocked.
            foreach (var p in playables)
                if (!p.special && p.controller != null)
                    foreach (var m in SwappedIn(p.controller)) candidates.Remove(m);
            foreach (var pair in candidates) poiyomiSpecialOnly.Add((pair.Key, pair.Value));
        }

        static HashSet<Material> SwappedIn(RuntimeAnimatorController controller)
        {
            var found = new HashSet<Material>();
            try
            {
                foreach (var clip in new HashSet<AnimationClip>(controller.animationClips))
                {
                    if (clip == null) continue;
                    foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    {
                        if (b.type == null || !typeof(Renderer).IsAssignableFrom(b.type)
                            || !b.propertyName.StartsWith("m_Materials", StringComparison.Ordinal))
                            continue;
                        foreach (var k in AnimationUtility.GetObjectReferenceCurve(clip, b))
                            if (k.value is Material m) found.Add(m);
                    }
                }
            }
            catch (Exception) { }
            return found;
        }

        void FindTesters()
        {
            foreach (var (c, id) in SceneTesters())
            {
                if (id == CommunityTools.GestureManager) gestureManagers.Add(c);
                else if (id == CommunityTools.Av3Emulator) av3Emulators.Add(c);
            }
        }

        /// <summary>Play testers in the loaded scenes, including inactive testers and ones nested under scene groups.</summary>
        internal static List<(Component tester, string id)> SceneTesters(bool readyOnly = true)
        {
            var found = new List<(Component, string)>();
            foreach (var tool in CommunityTools.All)
            {
                var type = tool.TesterType != null && (!readyOnly || tool.Ready) ? CommunityTools.TypeOf(tool.TesterType) : null;
                if (type == null || !typeof(Component).IsAssignableFrom(type)) continue;
                foreach (var item in UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
                    if (item is Component tester && IsLoadedScene(tester.gameObject.scene))
                        found.Add((tester, tool.Id));
            }
            return found;
        }

        static bool IsLoadedScene(Scene scene)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i) == scene) return scene.isLoaded;
            return false;
        }

        /// <summary>A disabled tester component, or one on a hidden object, cannot flip anything.</summary>
        internal static bool TesterSwitchedOn(Component c) => c != null && c.gameObject.activeInHierarchy && (!(c is Behaviour b) || b.enabled);

        /// <summary>Whether a switched-on Play tester of that tool (a CommunityTools id) is in the open scenes.</summary>
        internal bool HasPlayTester(string id)
        {
            var list = id == CommunityTools.GestureManager ? gestureManagers : id == CommunityTools.Av3Emulator ? av3Emulators : null;
            if (list != null) foreach (var c in list) if (TesterSwitchedOn(c)) return true;
            return false;
        }

        /// <summary>The Play tester Play-test uses: Av3Emulator first, switched on; null when none is.</summary>
        internal Component SwitchedOnPlayTester(out string id)
        {
            foreach (var c in av3Emulators) if (TesterSwitchedOn(c)) { id = CommunityTools.Av3Emulator; return c; }
            foreach (var c in gestureManagers) if (TesterSwitchedOn(c)) { id = CommunityTools.GestureManager; return c; }
            id = null;
            return null;
        }

        /// <summary>A Play tester that is in the scene but switched off, for the message that asks to switch it on; null when none.</summary>
        internal Component SwitchedOffPlayTester() =>
            av3Emulators.Count > 0 ? av3Emulators[0] : gestureManagers.Count > 0 ? gestureManagers[0] : null;

        /// <summary>The Play tester to add when the scene has none: Av3Emulator first when both are installed; null when neither is.</summary>
        internal static string PlayTesterToAdd() =>
            CommunityTools.IsReady(CommunityTools.Av3Emulator) ? CommunityTools.Av3Emulator
            : CommunityTools.IsReady(CommunityTools.GestureManager) ? CommunityTools.GestureManager : null;

        /// <summary>The root objects of every loaded scene.</summary>
        internal static List<GameObject> SceneRoots()
        {
            var list = new List<GameObject>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.IsValid() && scene.isLoaded) list.AddRange(scene.GetRootGameObjects());
            }
            return list;
        }

        static MethodInfo Method(string typeName, string name, params Type[] args)
        {
            try { return CommunityTools.TypeOf(typeName)?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null); }
            catch (Exception) { return null; }
        }

        static bool? Call(MethodInfo m, object arg)
        {
            if (m == null || m.ReturnType != typeof(bool)) return null;
            try { return (bool)m.Invoke(null, new[] { arg }); } catch (Exception) { return null; }
        }

        void FindConflicts()
        {
            var d4rks = On(CommunityTools.D4rk);
            if (d4rks.Count >= 2)
                Add("d4rk_two", 3, _ => Loc.T("Two d4rk Avatar Optimizer components are switched on. The upload stops with an error; keep one."),
                    new[] { CommunityTools.D4rk }, Objects(d4rks));

            bool d4rkRuns = d4rks.Count > 0 || d4rkNoComponentDefault == true;
            if (aaoTraceAndOptimize != null && d4rkRuns)
            {
                var both = new List<Component> { aaoTraceAndOptimize };
                both.AddRange(d4rks);
                Add("aao_and_d4rk", 2, _ => d4rks.Count > 0
                        ? Loc.T("Avatar Optimizer and d4rk Avatar Optimizer are both on this avatar. They do the same work at upload; keep one.")
                        : Loc.T("Avatar Optimizer is on this avatar, and d4rk Avatar Optimizer is set to optimise every upload. They do the same work; keep one."),
                    new[] { CommunityTools.Aao, CommunityTools.D4rk }, Objects(both));
            }

            if (d4rks.Count == 1 && d4rkApplyOnUpload == false)
                Add("d4rk_upload_off", 1, _ => Loc.T("d4rk Avatar Optimizer is on this avatar, but its Apply on upload is off, so it changes nothing at upload."),
                    new[] { CommunityTools.D4rk }, Objects(d4rks));

            if (ndmfApplyOnBuild == false && AnyUnderNdmf)
                Add("ndmf_apply_off", 3, NdmfOffWords, new[] { CommunityTools.Ndmf }, null);

            if (vrcfuryUseInUpload == false && Has(CommunityTools.VrcFury))
                Add("vrcfury_upload_off", 3, VrcfuryOffWords, new[] { CommunityTools.VrcFury }, null);

            if (!vrchatSdk)
                Add("no_vrchat_sdk", 3, _ => Loc.T("The VRChat Avatars SDK is not in this project, so this avatar cannot be uploaded and no tool's upload step runs."),
                    Array.Empty<string>(), null);

            if (poiyomiSpecialOnly.Count > 0)
            {
                var mats = new UnityEngine.Object[poiyomiSpecialOnly.Count];
                for (int i = 0; i < mats.Length; i++) mats[i] = poiyomiSpecialOnly[i].material;
                Add("poiyomi_special_unlocked", 2, _ => PoiyomiSpecialWords(), new[] { CommunityTools.Poiyomi }, mats);
            }

            var gms = SwitchedOnRoots(gestureManagers);
            var av3s = SwitchedOnRoots(av3Emulators);
            if (gms.Count > 0 && av3s.Count > 0)
            {
                gms.AddRange(av3s);
                Add("two_play_testers", 1, _ => Loc.T("Gesture Manager and Av3Emulator are both switched on in the open scenes. Keep one: both try to run your avatar in Play mode."),
                    new[] { CommunityTools.GestureManager, CommunityTools.Av3Emulator }, Objects(gms));
            }
        }

        string NdmfOffWords(Func<string, int> switchesBy)
        {
            var names = new List<string>();
            foreach (var t in NdmfRuns) names.Add(t.Name);
            string text = Loc.F("NDMF's Apply on Build is off, so {0} will not run when you upload.", string.Join(", ", names));
            int n = switchesBy?.Invoke("Modular Avatar") ?? 0;
            if (n == 1) text += " " + Loc.T("1 Modular Avatar switch will be missing.");
            else if (n > 1) text += " " + Loc.F("{0} Modular Avatar switches will be missing.", n);
            // NDMF keeps this switch in memory only; what it is after a restart is not certain, so the row does not promise.
            return text + " " + Loc.T("Turn it back on in the menu bar: Tools > NDM Framework > Apply on Build.");
        }

        static string VrcfuryOffWords(Func<string, int> switchesBy)
        {
            int n = switchesBy?.Invoke("VRCFury") ?? 0;
            string text = n == 1 ? Loc.T("Enable VRCFury for uploads is off, so VRCFury's switch will be missing from your upload.")
                : n > 1 ? Loc.F("Enable VRCFury for uploads is off, so VRCFury's {0} switches will be missing from your upload.", n)
                : Loc.T("Enable VRCFury for uploads is off, so VRCFury will not change your avatar when you upload.");
            return text + " " + Loc.T("Turn it back on in the menu bar: Tools > VRCFury > Settings > Enable VRCFury for uploads.");
        }

        // Poiyomi's upload lock reads the base animation layers only, so a material only Sitting or T-Pose swaps in
        // stays unlocked and its shader is stripped from the build.
        string PoiyomiSpecialWords()
        {
            var layers = new List<string>();
            foreach (var (_, layer) in poiyomiSpecialOnly) if (!layers.Contains(layer)) layers.Add(layer);
            string where = string.Join(", ", layers);
            int n = poiyomiSpecialOnly.Count;
            return n == 1
                ? Loc.F("An unlocked Poiyomi material is swapped in only by your {0} animations. Poiyomi does not lock it at upload, so it will show pink. Lock it in the Poiyomi inspector first.", where)
                : Loc.F("{0} unlocked Poiyomi materials are swapped in only by your {1} animations. Poiyomi does not lock them at upload, so they will show pink. Lock them in the Poiyomi inspector first.", n, where);
        }

        void Add(string code, int severity, Func<Func<string, int>, string> words, string[] tools, UnityEngine.Object[] select) => conflicts.Add(new Conflict(code, severity, words, tools, select));

        static List<Component> SwitchedOnRoots(List<Component> list)
        {
            var on = new List<Component>();
            foreach (var c in list) if (TesterSwitchedOn(c)) on.Add(c);
            return on;
        }

        static UnityEngine.Object[] Objects(IReadOnlyList<Component> list)
        {
            var objects = new UnityEngine.Object[list.Count];
            for (int i = 0; i < objects.Length; i++) objects[i] = list[i].gameObject;
            return objects;
        }

        static void Read(Component c, Action<SerializedObject> read)
        {
            try
            {
                using (var so = new SerializedObject(c)) read(so);
            }
            catch (Exception) { }
        }

        static bool? Bool(SerializedObject so, string path)
        {
            var p = so.FindProperty(path);
            return p != null && p.propertyType == SerializedPropertyType.Boolean ? p.boolValue : (bool?)null;
        }

        static bool? ReadNdmf()
        {
            if (!CommunityTools.IsReady(CommunityTools.Ndmf)) return null;
            if (!s_ndmfLooked)
            {
                s_ndmfLooked = true;
                try
                {
                    var config = CommunityTools.TypeOf("nadena.dev.ndmf.config.Config");
                    s_ndmfApplyOnBuild = config?.GetProperty("ApplyOnBuild", BindingFlags.Public | BindingFlags.Static);
                }
                catch (Exception) { }
            }
            if (s_ndmfApplyOnBuild == null || s_ndmfApplyOnBuild.PropertyType != typeof(bool)) return null;
            try { return (bool)s_ndmfApplyOnBuild.GetValue(null); } catch (Exception) { return null; }
        }

        // VRCFury's own default is on; the key only exists after someone switched it.
        static bool? ReadVrcfury() => CommunityTools.IsReady(CommunityTools.VrcFury) ? SessionState.GetBool(VrcfuryUploadKey, true) : (bool?)null;

        static bool? ReadD4rkDefault() => CommunityTools.IsReady(CommunityTools.D4rk) ? EditorPrefs.GetBool(D4rkNoComponentKey, false) : (bool?)null;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Avistry.Textures
{
    // Keeps the layers of the open edit in Library while they are unsaved, so a crash or a forced close does not lose
    // them. The next time the same part and texture open with no layers, the Panel offers them back.
    partial class AvatarTextureWindow
    {
        const double AutosaveDelay = 20.0, AutosaveMaxWait = 60.0;

        [Serializable]
        sealed class AutosaveMeta
        {
            public string renderer;
            public int materialIndex;
            public string texture;
            public long savedTicks;
            public int layerCount;
        }

        sealed class AutosaveOffer
        {
            public string name;
            public int layers;
            public DateTime savedAt;
        }

        static int s_autosaveStamp;
        static bool s_autosaveWarned;

        [NonSerialized] double _autosaveDue, _autosaveFirst;
        [NonSerialized] string _autosaveLastName, _autosavePng;
        [NonSerialized] string _autosaveEdit;
        [NonSerialized] bool _autosaveStampSet;
        [NonSerialized] AutosaveOffer _autosaveOffer;
        [NonSerialized] string _autosaveOfferKey;
        [NonSerialized] int _autosaveOfferStamp = -1;

        static string AutosaveFolder => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "Library", "Avistry", "Autosave");

        void HookAutosave()
        {
            UnhookAutosave();
            EditorApplication.update += AutosaveTick;
            AssemblyReloadEvents.beforeAssemblyReload += AutosaveFlush;
            EditorApplication.quitting += AutosaveFlush;
        }

        void UnhookAutosave()
        {
            EditorApplication.update -= AutosaveTick;
            AssemblyReloadEvents.beforeAssemblyReload -= AutosaveFlush;
            EditorApplication.quitting -= AutosaveFlush;
        }

        // Called from RecordHistory, so it must stay cheap: it only starts the countdown.
        void AutosaveMarkDirty()
        {
            // Quiet-period debounce, capped so a long painting session is still kept every minute.
            double now = EditorApplication.timeSinceStartup;
            if (_autosaveDue <= 0) _autosaveFirst = now;
            _autosaveDue = Math.Min(now + AutosaveDelay, _autosaveFirst + AutosaveMaxWait);
        }

        void AutosaveFlush()
        {
            if (this != null && _autosaveDue > 0) AutosaveWrite();
        }

        void AutosaveTick()
        {
            if (this == null) return;
            // A save, or a draft ends with a new saved file.
            bool saved = _autosaveStampSet && (_lastBakePng != _autosavePng || _lastSavedEdit != _autosaveEdit);
            _autosavePng = _lastBakePng; _autosaveEdit = _lastSavedEdit; _autosaveStampSet = true;
            if (saved) AutosaveForget();
            if (_autosaveDue > 0 && EditorApplication.timeSinceStartup >= _autosaveDue) AutosaveWrite();
        }

        // The part, the material slot and the texture file the layers belong to. A recipe only ever comes back onto
        // the same three, so it can never land on the wrong texture.
        bool AutosaveTarget(out AutosaveMeta meta)
        {
            meta = null;
            var slot = CurrentSlot;
            if (_renderer == null || _needsRebuild || _recipe == null || slot == null || slot.texture == null ||
                _recipe.sourceTexture != slot.texture) return false;
            string path = AssetDatabase.GetAssetPath(slot.texture);
            if (string.IsNullOrEmpty(path)) return false;
            string renderer = string.IsNullOrEmpty(_rendererId) ? GlobalObjectId.GetGlobalObjectIdSlow(_renderer).ToString() : _rendererId;
            meta = new AutosaveMeta { renderer = renderer, materialIndex = _materialIndex, texture = AssetDatabase.AssetPathToGUID(path) };
            return true;
        }

        static string AutosaveName(AutosaveMeta meta) => Hash128.Compute(meta.renderer + "|" + meta.materialIndex + "|" + meta.texture).ToString();

        static void AutosaveReplace(string temporary, string final)
        {
            if (File.Exists(final)) File.Delete(final);
            File.Move(temporary, final);
        }

        void AutosaveWrite()
        {
            _autosaveDue = 0;
            if (_recipe == null || !AutosaveTarget(out var meta)) return;
            // Mid-stroke the layers are not final; try again shortly.
            if (_liveStroke != null) { _autosaveDue = EditorApplication.timeSinceStartup + 2.0; return; }
            string name = AutosaveName(meta);
            // Move layers carries the layers to another part; the old part's copy no longer describes anything.
            if (_autosaveLastName != null && _autosaveLastName != name) DeleteAutosave(_autosaveLastName);
            if (_recipe.layers.Count == 0) { DeleteAutosave(name); return; }
            meta.layerCount = _recipe.layers.Count;
            meta.savedTicks = DateTime.UtcNow.Ticks;
            TextureRecipe copy = null;
            var temporaries = new List<Texture2D>();
            try
            {
                string folder = AutosaveFolder;
                Directory.CreateDirectory(folder);
                string recipePath = Path.Combine(folder, name + ".recipe"), metaPath = Path.Combine(folder, name + ".json");
                string recipeTemp = recipePath + ".tmp", metaTemp = metaPath + ".tmp";
                // A copy keeps the hidden working edit untouched. Asset references are written as GUIDs, which is
                // what lets image layers find their pictures again after a restart.
                copy = Instantiate(_recipe);
                copy.hideFlags = HideFlags.None;
                // Artwork that only lives in memory is saved beside the recipe, or its reference would dangle.
                using (var serialized = new SerializedObject(copy))
                {
                    foreach (var value in DraftLayerAssetReferences(serialized))
                    {
                        if (!(value.objectReferenceValue is Texture2D art) || EditorUtility.IsPersistent(art)) continue;
                        var keep = Instantiate(art);
                        keep.name = art.name;
                        keep.hideFlags = HideFlags.None;
                        temporaries.Add(keep);
                        value.objectReferenceValue = keep;
                    }
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                var toSave = new List<UnityEngine.Object> { copy };
                toSave.AddRange(temporaries);
                InternalEditorUtility.SaveToSerializedFileAndForget(toSave.ToArray(), recipeTemp, true);
                File.WriteAllText(metaTemp, JsonUtility.ToJson(meta));
                AutosaveReplace(recipeTemp, recipePath);
                AutosaveReplace(metaTemp, metaPath);
                _autosaveLastName = name;
                s_autosaveStamp++;
            }
            catch (Exception e)
            {
                // Best effort: a failed write must never get in the way of painting, so it is reported once.
                if (!s_autosaveWarned) Debug.LogWarning("Avistry could not keep a copy of your unsaved layers: " + e.Message);
                s_autosaveWarned = true;
            }
            finally
            {
                if (copy != null) DestroyImmediate(copy);
                foreach (var keep in temporaries) if (keep != null) DestroyImmediate(keep);
            }
        }

        static void DeleteAutosave(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                foreach (string ext in new[] { ".json", ".recipe", ".json.tmp", ".recipe.tmp" })
                {
                    string path = Path.Combine(AutosaveFolder, name + ext);
                    if (File.Exists(path)) File.Delete(path);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            s_autosaveStamp++;
        }

        // Only the kept copies of this window's own target are removed, never another part's.
        void AutosaveForget()
        {
            _autosaveDue = 0;
            DeleteAutosave(_autosaveLastName);
            _autosaveLastName = null;
            if (AutosaveTarget(out var meta)) DeleteAutosave(AutosaveName(meta));
        }

        static AutosaveOffer ReadAutosave(string name, AutosaveMeta target)
        {
            try
            {
                string metaPath = Path.Combine(AutosaveFolder, name + ".json");
                if (!File.Exists(metaPath) || !File.Exists(Path.Combine(AutosaveFolder, name + ".recipe"))) return null;
                var kept = JsonUtility.FromJson<AutosaveMeta>(File.ReadAllText(metaPath));
                if (kept == null || kept.layerCount <= 0 || kept.renderer != target.renderer ||
                    kept.materialIndex != target.materialIndex || kept.texture != target.texture) return null;
                return new AutosaveOffer { name = name, layers = kept.layerCount, savedAt = new DateTime(kept.savedTicks, DateTimeKind.Utc).ToLocalTime() };
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        // The offer needs a loaded target with no layers and no edits yet this session: a person who removed their
        // layers on purpose, or undid a recovery, is not asked again.
        void RefreshAutosaveOffer()
        {
            string key = null;
            AutosaveMeta meta = null;
            if (_comp != null && _recipe != null && _recipe.layers.Count == 0 && _history.Count == 0 && AutosaveTarget(out meta))
                key = AutosaveName(meta);
            if (key == _autosaveOfferKey && _autosaveOfferStamp == s_autosaveStamp) return;
            _autosaveOfferKey = key;
            _autosaveOfferStamp = s_autosaveStamp;
            _autosaveOffer = key != null ? ReadAutosave(key, meta) : null;
        }

        internal sealed class KeptLayers
        {
            public string name;
            public int layers, materialIndex;
            public DateTime savedAt;
            public Renderer renderer;
            public string texturePath;
        }

        // Every kept copy that has layers. Copies whose part is not in the open scenes are named in `unresolved`, so
        // they can be cleared without being offered. Reads small files only; callers cache the result.
        internal static List<KeptLayers> ListAutosaves(List<string> unresolved = null)
        {
            var list = new List<KeptLayers>();
            try
            {
                if (!Directory.Exists(AutosaveFolder)) return list;
                foreach (string metaPath in Directory.GetFiles(AutosaveFolder, "*.json"))
                {
                    string name = Path.GetFileNameWithoutExtension(metaPath);
                    if (!File.Exists(Path.Combine(AutosaveFolder, name + ".recipe"))) continue;
                    var kept = JsonUtility.FromJson<AutosaveMeta>(File.ReadAllText(metaPath));
                    if (kept == null || kept.layerCount <= 0) continue;
                    Renderer renderer = null;
                    if (GlobalObjectId.TryParse(kept.renderer, out var id))
                        renderer = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as Renderer;
                    if (renderer == null) { unresolved?.Add(name); continue; }
                    list.Add(new KeptLayers
                    {
                        name = name, layers = kept.layerCount, materialIndex = kept.materialIndex, renderer = renderer,
                        texturePath = AssetDatabase.GUIDToAssetPath(kept.texture),
                        savedAt = new DateTime(kept.savedTicks, DateTimeKind.Utc).ToLocalTime(),
                    });
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            list.Sort((a, b) => b.savedAt.CompareTo(a.savedAt));
            return list;
        }

        [NonSerialized] List<KeptLayers> _kept = new List<KeptLayers>();
        [NonSerialized] readonly List<string> _keptUnresolved = new List<string>();
        [NonSerialized] int _keptStamp = -1, _keptEnvStamp = -1;

        void RefreshKeptLayers()
        {
            if (_keptStamp == s_autosaveStamp && _keptEnvStamp == _envStamp) return;
            _keptStamp = s_autosaveStamp;
            _keptEnvStamp = _envStamp;
            _keptUnresolved.Clear();
            _kept = ListAutosaves(_keptUnresolved);
        }

        // The kept copy the Panel already offers for the loaded target is left out here.
        bool KeptIsLoadedTarget(KeptLayers k) => k.renderer == _renderer && k.materialIndex == _materialIndex;

        // Opens the part and texture a kept copy belongs to; the Recover offer then shows as usual.
        internal void OpenKeptLayers(KeptLayers kept)
        {
            if (kept == null || kept.renderer == null) return;
            var materials = kept.renderer.sharedMaterials;
            var material = kept.materialIndex >= 0 && kept.materialIndex < materials.Length ? materials[kept.materialIndex] : null;
            var texture = string.IsNullOrEmpty(kept.texturePath) ? null : AssetDatabase.LoadAssetAtPath<Texture>(kept.texturePath);
            EditPart(kept.renderer, material, texture);
        }

        // What the recovery line offers is decided on Layout, so Layout and Repaint draw the same line.
        enum RecoveryKind { None, Autosave, Kept, Draft }
        [NonSerialized] RecoveryKind _recovery;
        [NonSerialized] KeptLayers _recoveryKept;
        [NonSerialized] DraftItem _recoveryDraft;

        void RefreshRecovery()
        {
            RefreshAutosaveOffer();
            RefreshKeptLayers();
            _recoveryKept = null;
            _recoveryDraft = null;
            _recovery = RecoveryKind.None;
            if (_autosaveOffer != null) { _recovery = RecoveryKind.Autosave; return; }
            foreach (var kept in _kept)
                if (kept.renderer != null && !KeptIsLoadedTarget(kept)) { _recoveryKept = kept; _recovery = RecoveryKind.Kept; return; }
            _recoveryDraft = DraftForPart();
            if (_recoveryDraft != null) _recovery = RecoveryKind.Draft;
        }

        // The one place layers that were not saved come back: one line with Continue, and a menu for the rest.
        // Unsaved layers of this part, then of another part, then a saved draft of this part.
        void DrawRecoveryBanner()
        {
            if (Event.current.type == EventType.Layout) RefreshRecovery();
            if (_recovery == RecoveryKind.None) return;
            string text, tip;
            Action go;
            switch (_recovery)
            {
                case RecoveryKind.Autosave:
                {
                    var offer = _autosaveOffer;
                    string when = offer.savedAt.ToString(offer.savedAt.Date == DateTime.Now.Date ? "t" : "g");
                    text = offer.layers == 1 ? Loc.F("Unsaved layers from {0} (1 layer)", when) : Loc.F("Unsaved layers from {0} ({1} layers)", when, offer.layers);
                    tip = Loc.T("Put these layers back. Ctrl+Z undoes it.");
                    go = () => { if (this != null) RecoverAutosave(); };
                    break;
                }
                case RecoveryKind.Kept:
                {
                    var kept = _recoveryKept;
                    string when = kept.savedAt.ToString(kept.savedAt.Date == DateTime.Now.Date ? "t" : "g");
                    text = Loc.F("Unsaved layers from {0} on {1}", when, kept.renderer.name);
                    tip = Loc.T("Go to this part. Then you can put the layers back.");
                    go = () => { if (this != null) OpenKeptLayers(kept); };
                    break;
                }
                default:
                {
                    var edit = _recoveryDraft.edit;
                    text = Loc.T("You have a draft for this part.");
                    tip = Loc.F("Open the draft “{0}”.", _recoveryDraft.name);
                    go = () => { if (this != null) OpenProjectDraft(edit); };
                    break;
                }
            }
            bool clicked;
            Rect row;
            using (var line = new EditorGUILayout.HorizontalScope())
            {
                clicked = StudioGUI.Banner(StudioGUI.BannerKind.Info, text, Loc.T("Continue"), null, tip);
                StudioGUI.OverflowButton(FillRecoveryMenu);
                row = line.rect;
            }
            GUILayout.Space(2f);
            StudioGUI.Count("autosave.recover", row);
            if (clicked) EditorApplication.delayCall += () => go();
        }

        void FillRecoveryMenu(GenericMenu menu)
        {
            switch (_recovery)
            {
                case RecoveryKind.Autosave:
                    menu.AddItem(new GUIContent(Loc.T("Discard…")), false, DiscardAutosaveAsk);
                    break;
                case RecoveryKind.Kept:
                {
                    var kept = _recoveryKept;
                    menu.AddItem(new GUIContent(Loc.T("Discard…")), false, () => DiscardKeptAsk(kept));
                    break;
                }
            }
            menu.AddItem(new GUIContent(Loc.T("Open a draft…")), false, () => { _draftsPending = true; Repaint(); });
        }

        // Deleting the kept copy cannot be undone, so it is asked first. Automation calls DiscardAutosave directly.
        void DiscardAutosaveAsk()
        {
            if (!StudioDialog.Ask(Loc.T("Discard these layers?"), Loc.T("Delete the kept copy of these layers. This can't be undone."), Loc.T("Discard"), Msg.BtnCancel)) return;
            DiscardAutosave();
        }

        void DiscardKeptAsk(KeptLayers kept)
        {
            if (kept == null || !StudioDialog.Ask(Loc.T("Discard these layers?"), Loc.T("Delete the kept copy of these layers. This can't be undone."), Loc.T("Discard"), Msg.BtnCancel)) return;
            DeleteAutosave(kept.name);
            Repaint();
        }

        // Kept copies whose part is in no open scene can only be cleared, never offered. They sit in the saved-edit menu.
        void AddKeptCleanupItem(GenericMenu menu)
        {
            if (!Advanced || _keptUnresolved.Count == 0) return;
            menu.AddSeparator("");
            string label = _keptUnresolved.Count == 1 ? Loc.T("Discard 1 kept copy for a part that is not in the open scenes…")
                : Loc.F("Discard {0} kept copies for parts that are not in the open scenes…", _keptUnresolved.Count);
            menu.AddItem(new GUIContent(label), false, () =>
            {
                if (!StudioDialog.Ask(Loc.T("Discard these kept copies?"), Loc.T("Delete these kept copies. This can't be undone."), Loc.T("Discard"), Msg.BtnCancel)) return;
                foreach (string name in new List<string>(_keptUnresolved)) DeleteAutosave(name);
                Repaint();
            });
        }

        // The kept copy of the current target, whatever the window shows right now.
        AutosaveOffer FindAutosave()
        {
            if (_recipe == null || !AutosaveTarget(out var meta)) return null;
            return ReadAutosave(AutosaveName(meta), meta);
        }

        void DiscardAutosave()
        {
            var offer = FindAutosave();
            if (offer == null) return;
            DeleteAutosave(offer.name);
            Repaint();
        }

        // Returns null when the layers came back, or the reason they did not.
        string RecoverAutosave()
        {
            var offer = FindAutosave();
            if (offer == null) return "There is no unsaved copy for this part and texture.";
            EndStroke();
            TextureRecipe loaded = null;
            try
            {
                var objects = InternalEditorUtility.LoadSerializedFileAndForget(Path.Combine(AutosaveFolder, offer.name + ".recipe"));
                if (objects != null)
                    foreach (var o in objects)
                        if (loaded == null && o is TextureRecipe r) loaded = r;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            if (loaded == null || loaded.layers == null || loaded.layers.Count == 0)
            {
                if (loaded != null) DestroyImmediate(loaded);
                Toast(Loc.T("Couldn't read the unsaved layers. The kept copy was left in place."), MessageType.Warning);
                return "The kept copy could not be read.";
            }
            CancelGradientDrag();
            CancelImageDrag();
            CancelSceneGradient();
            const string name = "Recover unsaved layers";
            WithTargetUndo(name, () =>
            {
                Undo.RecordObject(this, name);
                Undo.RecordObject(_recipe, name);
                _recipe.layers = loaded.layers;
                RepairRecipe("recover");
                _activeLayerId = _recipe.layers.Count > 0 ? _recipe.layers[_recipe.layers.Count - 1].id : null;
                MarkEdited();
            });
            DestroyImmediate(loaded);
            int n = _recipe.layers.Count;
            Toast(n == 1 ? Loc.T("Recovered 1 unsaved layer.") : Loc.F("Recovered {0} unsaved layers.", n), MessageType.Info, 5f, Undo.GetCurrentGroup());
            if (_tab == Tab.Target) SetTab(Tab.Paint);
            return null;
        }
    }
}

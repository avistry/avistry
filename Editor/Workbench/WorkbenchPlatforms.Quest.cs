using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchPlatforms
    {
        const int QuestTextureCap = 1024;

        sealed class QuestTextureFix
        {
            internal PerfTexture texture;
            internal bool selected, canCopy, cap, stream;
            internal Hash128 importHash;
        }

        sealed class QuestQueue
        {
            internal readonly List<QuestTextureFix> textures = new List<QuestTextureFix>();
            internal readonly List<string> copies = new List<string>();
            internal PerfAndroidReport android;
            internal bool sdkShaderList;
        }

        QuestQueue _questQueue;

        void DrawQuestQueue(Action repaint)
        {
            Transform target = _quest == null ? _pc : _quest;
            GUILayout.Label(Loc.F("Checking {0} for Android", target.name), StudioGUI.Hint);
            if (GUILayout.Button(Loc.T("Scan for Quest fixes")))
                Schedule(() => _questQueue = ScanQuest(target), repaint);
            if (_questQueue == null) return;

            if (_questQueue.textures.Count == 0 && _questQueue.android.materialsNeedingQuestShader == 0)
                GUILayout.Label(Loc.T("No texture or shader fixes were found in this scan."), StudioGUI.Hint);
            foreach (var fix in _questQueue.textures)
            {
                var t = fix.texture;
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(!fix.canCopy))
                    fix.selected = EditorGUILayout.ToggleLeft(Loc.F("{0} · {1} × {2} · {3:0.##} MB",
                        t.name, t.mobileWidth > 0 ? t.mobileWidth : t.width, t.mobileHeight > 0 ? t.mobileHeight : t.height, t.mobileMb),
                        fix.selected);
                if (GUILayout.Button(Loc.T("Show"), GUILayout.ExpandWidth(false)) && t.texture != null)
                    EditorGUIUtility.PingObject(t.texture);
                EditorGUILayout.EndHorizontal();
                if (fix.cap) GUILayout.Label(Loc.F("Limit Android size to {0}px", QuestTextureCap), StudioGUI.Hint);
                if (fix.stream) GUILayout.Label(Loc.T("Enable Streaming Mip Maps"), StudioGUI.Hint);
                if (!fix.canCopy)
                    GUILayout.Label(Loc.T("This texture needs a manual import change."), StudioGUI.Hint);
            }

            using (new EditorGUI.DisabledScope(!_questQueue.textures.Any(t => t.selected)))
                if (GUILayout.Button(Loc.T("Make selected texture copies…"))) ApproveTextureCopies(target, repaint);
            foreach (string path in _questQueue.copies)
            {
                var copy = AssetDatabase.LoadMainAssetAtPath(path);
                if (copy != null) StudioGUI.ObjectName(copy.name, copy, null, path);
            }

            if (_questQueue.android.shaderGroups.Count > 0)
                StudioGUI.SubHead(_questQueue.sdkShaderList ? Loc.T("Shaders unsupported on Quest") : Loc.T("Shaders to review for Quest"));
            foreach (var group in _questQueue.android.shaderGroups)
                foreach (var material in group.materials)
                    if (material != null)
                        StudioGUI.ObjectName(Loc.F("{0} · {1}", material.name, group.shader), material, null,
                            AssetDatabase.GetAssetPath(material));
            if (_questQueue.android.RemovedTotal > 0)
                GUILayout.Label(Loc.F("Android removes {0} unsupported components.", _questQueue.android.RemovedTotal), StudioGUI.Hint);
        }

        static QuestQueue ScanQuest(Transform root)
        {
            if (root == null) throw new InvalidOperationException(Loc.T("The avatar is gone."));
            var report = PerfScan.Run(root);
            var queue = new QuestQueue { android = report.android };
            var swaps = new HashSet<Material>();
            PerfAnimator.Analyze(root, Vrc.DescriptorOn(root), swaps);
            CollectQuestShaders(root, queue, swaps);

            foreach (var t in report.textures)
            {
                var importer = AssetImporter.GetAtPath(t.path) as TextureImporter;
                int width = t.mobileWidth > 0 ? t.mobileWidth : t.width;
                int height = t.mobileHeight > 0 ? t.mobileHeight : t.height;
                bool cap = Math.Max(width, height) > QuestTextureCap;
                bool stream = importer != null && importer.mipmapEnabled && !importer.streamingMipmaps;
                if (!cap && !stream) continue;
                bool canCopy = t.texture is Texture2D && AssetDatabase.IsMainAsset(t.texture) && importer != null;
                queue.textures.Add(new QuestTextureFix
                {
                    texture = t, canCopy = canCopy, cap = cap, stream = stream,
                    importHash = canCopy ? AssetDatabase.GetAssetDependencyHash(t.path) : default,
                });
            }
            return queue;
        }

        static void CollectQuestShaders(Transform root, QuestQueue queue, HashSet<Material> swaps)
        {
            queue.sdkShaderList = PerfAndroid.HasSdkShaderList;
            var materials = new HashSet<Material>(swaps);
            foreach (var part in root.GetComponentsInChildren<Renderer>(true))
                if (!PerfAndroid.IsEditorOnly(part)) materials.UnionWith(part.sharedMaterials);
            var shaders = PerfAndroid.ScanShaders(materials);
            var android = queue.android;
            android.allowedMaterials = shaders.allowedMaterials;
            android.materialsNeedingQuestShader = shaders.materialsNeedingQuestShader;
            android.shaderGroups.Clear();
            android.shaderGroups.AddRange(shaders.shaderGroups);
            android.shaderGroups.Sort((a, b) => string.Compare(a.shader, b.shader, StringComparison.Ordinal));
        }

        void ApproveTextureCopies(Transform root, Action repaint)
        {
            var queue = _questQueue;
            var fixes = queue.textures.Where(t => t.selected && t.canCopy).ToArray();
            if (!StudioDialog.Ask(Loc.T("Make Android texture copies?"),
                Loc.F("Make {0} texture copies for you to review and assign to Quest materials.",
                    fixes.Length), Loc.T("Make copies"), Loc.T("Cancel"))) return;
            Schedule(() =>
            {
                var fresh = ScanQuest(root);
                foreach (var fix in fixes)
                    if (!fresh.textures.Any(other => other.texture.texture == fix.texture.texture && other.canCopy
                        && other.cap == fix.cap && other.stream == fix.stream && other.importHash == fix.importHash))
                        throw new InvalidOperationException(Loc.T("A source texture changed. Scan the avatar again."));
                var copies = CopyQuestTextures(fixes);
                queue.copies.AddRange(copies);
                foreach (var fix in fixes) fix.selected = false;
                SetMessage(Loc.F("Created {0} texture copies.", copies.Count));
            }, repaint);
        }

        static List<string> CopyQuestTextures(QuestTextureFix[] fixes)
        {
            string folder = Exporter.SaveFolder("Quest Copies");
            var owned = new List<string>();
            try
            {
                foreach (var fix in fixes)
                {
                    string source = AssetDatabase.GetAssetPath(fix.texture.texture);
                    if (source != fix.texture.path || AssetDatabase.GetAssetDependencyHash(source) != fix.importHash
                        || !(AssetImporter.GetAtPath(source) is TextureImporter))
                        throw new InvalidOperationException(Loc.T("A source texture changed. Scan the avatar again."));

                    string target = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + Path.GetFileNameWithoutExtension(source)
                        + "_quest" + Path.GetExtension(source));
                    if (!AssetDatabase.CopyAsset(source, target))
                        throw new InvalidOperationException(Loc.F("Could not copy {0}.", fix.texture.name));
                    owned.Add(target);
                    if (!(AssetImporter.GetAtPath(target) is TextureImporter importer))
                        throw new InvalidOperationException(Loc.F("Could not read the new texture file {0}.", target));
                    if (fix.cap)
                    {
                        var settings = importer.GetPlatformTextureSettings("Android");
                        if (!settings.overridden)
                        {
                            settings = importer.GetDefaultPlatformTextureSettings();
                            settings.name = "Android";
                        }
                        settings.maxTextureSize = Mathf.Clamp(settings.maxTextureSize, 1, QuestTextureCap);
                        settings.overridden = true;
                        importer.SetPlatformTextureSettings(settings);
                    }
                    if (fix.stream) importer.streamingMipmaps = true;
                    importer.SaveAndReimport();
                }
            }
            catch
            {
                foreach (string path in owned) AssetDatabase.DeleteAsset(path);
                throw;
            }
            return owned;
        }
    }
}

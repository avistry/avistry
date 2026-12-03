using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchAssets
    {
        internal sealed class ExportEntry
        {
            internal Texture2D texture;
            internal string name;
            internal int limit;
        }

        static readonly int[] Limits = { 0, 512, 1024, 2048, 4096 };
        readonly List<ExportEntry> _exports = new List<ExportEntry>();
        Texture2D _exportTexture;
        DefaultAsset _exportFolder;

        void DrawExports()
        {
            _exportTexture = (Texture2D)EditorGUILayout.ObjectField(Loc.T("Texture to export"), _exportTexture, typeof(Texture2D), false);
            using (new EditorGUI.DisabledScope(_exportTexture == null))
                if (GUILayout.Button(Loc.T("Add to queue"), GUILayout.ExpandWidth(false)))
                    _exports.Add(new ExportEntry { texture = _exportTexture, name = _exportTexture.name });
            _exportFolder = (DefaultAsset)EditorGUILayout.ObjectField(Loc.T("Destination folder"), _exportFolder, typeof(DefaultAsset), false);
            string folder = _exportFolder == null ? Exporter.SaveFolder("Texture Exports", false) : AssetDatabase.GetAssetPath(_exportFolder);
            bool validFolder = InAssets(folder) &&
                (_exportFolder == null || AssetDatabase.IsValidFolder(folder));
            var paths = validFolder ? ExportPaths(folder, _exports) : Array.Empty<string>();
            for (int i = 0; i < _exports.Count; i++)
            {
                var entry = _exports[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(entry.texture == null ? Loc.T("Missing texture") : entry.texture.name);
                    if (GUILayout.Button(Loc.T("Remove"), EditorStyles.miniButton, GUILayout.Width(70f)))
                    {
                        _exports.RemoveAt(i);
                        break;
                    }
                }
                entry.name = EditorGUILayout.DelayedTextField(Loc.T("PNG name"), entry.name);
                entry.limit = EditorGUILayout.IntPopup(Loc.T("Longest side"), entry.limit,
                    new[] { Loc.T("Source size"), "512", "1024", "2048", "4096" }, Limits);
                if (i < paths.Length) EditorGUILayout.SelectableLabel(paths[i], GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }

            if (!validFolder) EditorGUILayout.HelpBox(Loc.T("Choose a folder inside Assets."), MessageType.Warning);
            using (new EditorGUI.DisabledScope(!validFolder || _exports.Count == 0 || _exports.Any(entry => entry.texture == null)))
                if (GUILayout.Button(Loc.T("Review and export PNGs"), GUILayout.ExpandWidth(false)) &&
                    StudioDialog.Ask(Loc.T("Export texture queue"), string.Join("\n", paths), Loc.T("Write PNG copies"), Loc.T("Cancel")))
                {
                    if (_exportFolder == null) Exporter.SaveFolder("Texture Exports");
                    bool success = WriteExports(folder, _exports, paths);
                    _assetMessage = success ? Loc.F("Exported {0} PNG copies.", paths.Length)
                        : Loc.T("A destination changed. Review the export paths again.");
                    if (success) _exports.Clear();
                }
        }

        internal static string[] ExportPaths(string folder, IEnumerable<ExportEntry> entries)
        {
            var chosen = Directory.Exists(folder)
                ? new HashSet<string>(Directory.EnumerateFileSystemEntries(folder).Select(p => p.Replace('\\', '/')),
                    StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths = new List<string>();
            foreach (var entry in entries)
            {
                const string invalid = "<>:\"/\\|?*";
                string name = string.Concat((entry.name ?? "").Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c))
                    .Trim(' ', '.');
                if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4).TrimEnd(' ', '.');
                if (name.Length == 0) name = "Texture";
                if (name.Length > 100) name = name.Substring(0, 100);
                if (IsReservedName(name)) name = "_" + name;
                string path = folder + "/" + name + ".png";
                for (int n = 2; Taken(path, chosen); n++) path = folder + "/" + name + "_" + n + ".png";
                chosen.Add(path);
                paths.Add(path);
            }
            return paths.ToArray();
        }

        static bool IsReservedName(string name)
        {
            var stem = name.Split('.')[0].ToUpperInvariant();
            return stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] >= '0' && stem[3] <= '9';
        }

        static bool InAssets(string folder) => folder == "Assets" || folder.StartsWith("Assets/", StringComparison.Ordinal);

        static bool Taken(string path, HashSet<string> chosen) => chosen.Contains(path) || chosen.Contains(path + ".meta")
            || File.Exists(path) || File.Exists(path + ".meta")
            || Directory.Exists(path) || !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path));

        internal static bool WriteExports(string folder, IReadOnlyList<ExportEntry> entries, string[] paths)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !InAssets(folder)
                || !AssetDatabase.IsValidFolder(folder) || !ExportPaths(folder, entries).SequenceEqual(paths)) return false;

            var created = new List<string>();
            try
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    byte[] png = EncodeTexture(entries[i]);
                    using var stream = new FileStream(paths[i], FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    created.Add(paths[i]);
                    stream.Write(png, 0, png.Length);
                }
                foreach (var path in created)
                {
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                    if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
                        throw new IOException(Loc.T("Unity could not import a PNG copy."));
                }
                return true;
            }
            catch
            {
                foreach (var path in created)
                {
                    if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path))) AssetDatabase.DeleteAsset(path);
                    else File.Delete(path);
                }
                throw;
            }
        }

        static byte[] EncodeTexture(ExportEntry entry)
        {
            if (entry.texture == null) throw new InvalidOperationException(Loc.T("A queued texture is missing."));
            string path = AssetDatabase.GetAssetPath(entry.texture);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            var slot = new TextureSlot
            {
                texture = entry.texture, assetPath = path,
                importedAsSRGB = importer?.sRGBTexture ?? GraphicsFormatUtility.IsSRGBFormat(entry.texture.graphicsFormat)
            };
            var pixels = Exporter.RenderRecipe(slot, new List<Layer>(), null, false, false, out _, entry.limit);
            try
            {
                var bytes = pixels.EncodeToPNG();
                if (bytes == null || bytes.Length == 0) throw new IOException(Loc.T("Could not encode the texture as PNG."));
                return bytes;
            }
            finally { UnityEngine.Object.DestroyImmediate(pixels); }
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Lists the saved colour versions of the material on the avatar and puts one on, so versions can be compared
    // without Ctrl+Z. Nothing is saved or deleted here; Wear only changes which material the avatar uses.
    partial class AvatarTextureWindow
    {
        bool _openColourVersions;
        Material _versionsFor;
        int _versionsScan = -1;
        List<Material> _versions = new List<Material>();

        // The asset search is slow, so it runs again only when the material or the project changes (during Layout, so Repaint matches).
        List<Material> ColourVersionList()
        {
            if ((_material != _versionsFor || _versionsScan != FeatureScanner.Version) && (Event.current.type == EventType.Layout || _versionsFor == null))
            {
                _versions = BuildColourVersions();
                _versionsFor = _material;
                _versionsScan = FeatureScanner.Version;
            }
            return _versions;
        }

        // The shop original first, then Avistry's copies.
        List<Material> BuildColourVersions()
        {
            var list = TogglePresets.VariantsOf(_material);
            if (_material != null) list.Add(_material);
            // The project search matches every material with the same name and shader, also other avatars' ones. Keep the worn
            // material, Avistry's copies and what sits beside them (copies are saved next to the original).
            string Dir(Material m) => System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(m));
            list = list.Where(m => m != null).ToList();
            var copyDirs = new HashSet<string>(list.Where(Exporter.IsToolCopy).Select(Dir));
            if (_material != null) copyDirs.Add(Dir(_material));
            list = list.Where(m => m == _material || Exporter.IsToolCopy(m) || copyDirs.Contains(Dir(m))).ToList();
            return list.OrderBy(m => Exporter.IsToolCopy(m) ? 1 : 0).ThenBy(m => m.name, System.StringComparer.OrdinalIgnoreCase).ToList();
        }

        string VersionLabel(Material v)
        {
            if (!Exporter.IsToolCopy(v)) return Loc.T("original");
            // A copy that came from saving a PNG points at a new texture; a colour version keeps the original one.
            var tex = v.mainTexture;
            return tex != null && Exporter.StripAts(tex.name) != tex.name ? Loc.T("saved texture") : Loc.T("colour version");
        }

        void DrawColourVersions()
        {
            if (_material == null || _renderer == null) return;
            var versions = ColourVersionList();
            int shown = versions.Count(v => v != null);
            if (shown < 2) return;
            _openColourVersions = StudioGUI.Foldout(_openColourVersions, new GUIContent(Loc.F("Colour versions ({0})", shown)));
            if (_openColourVersions)
            {
                foreach (var v in versions)
                {
                    if (v == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        StudioGUI.ObjectName(v.name, v, null, null, GUILayout.ExpandWidth(true));
                        GUILayout.Label(VersionLabel(v), StudioGUI.Hint, GUILayout.ExpandWidth(false));
                        if (v == _material)
                            GUILayout.Label(Loc.T("on your avatar"), StudioGUI.Hint, GUILayout.ExpandWidth(false));
                        else if (StudioGUI.ButtonWhy(new GUIContent(Loc.T("Wear"), Loc.T("Put this version on your avatar in place of the one it wears now. Ctrl+Z undoes it.")),
                                     RecolourChanged ? Loc.T("Save or keep your colour change first.") : null, EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                        {
                            var pick = v;
                            EditorApplication.delayCall += () =>
                            {
                                if (this == null) return;
                                string why = WearColourVersion(pick);
                                if (why != null) Toast(why, MessageType.Warning, 6f);
                            };
                        }
                    }
                }
            }
        }

        // Returns null when the version is on, or the reason it is not.
        internal string WearColourVersion(Material version)
        {
            if (_material == null || _renderer == null || version == null || ByPart) return Loc.T("Choose a whole material first.");
            if (version == _material) return null;
            FinalizeRecolourIfIdle();
            if (RecolourChanged) return Loc.T("Save or keep your colour change first.");
            var root = TargetResolver.AvatarRoot(_renderer);
            if (root == null) return Loc.T("Choose a whole material first.");
            EndStroke();
            // Layers still open would be applied twice on a saved texture, so they are kept as a draft first.
            if (!PlanTargetChange("material", out var clearLayers)) return null;
            var from = _material;
            int swapped = 0, group = -1;
            WithTargetUndo("Wear colour version", () =>
            {
                group = Undo.GetCurrentGroup();
                clearLayers();
                swapped = SwapMaterialOnAvatar(root, from, version);
                _needsRebuild = true;
            });
            if (swapped == 0) return Loc.T("No part on this avatar used the material it wears now.");
            Repaint();
            SceneView.RepaintAll();
            Toast(Loc.F("‘{0}’ is on your avatar now.", version.name), MessageType.Info, 6f, group);
            return null;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        List<DecalReader.Decal> _decals;
        Material _decalsFor;
        int _decalsStamp;

        bool EditingMainTexture => CurrentSlot != null && CurrentSlot.properties.Contains("_MainTex");

        List<DecalReader.Decal> Decals()
        {
            bool refresh = Event.current == null || Event.current.type == EventType.Layout;
            if (_decals != null && _decalsFor == _material && !refresh) return _decals;
            int stamp = _material != null ? _material.ComputeCRC() : 0;
            if (_decals != null && _decalsFor == _material && _decalsStamp == stamp) return _decals;
            _decalsFor = _material;
            _decalsStamp = stamp;
            _decals = DecalReader.Read(_material);
            return _decals;
        }

        // The body of the Flatten decals Tool card: one line of state, then a row per decal with one Flatten button.
        void DrawDecalsGroup()
        {
            if (_material == null || Event.current == null) return;
            var decals = Decals();
            if (decals.Count == 0)
            {
                StudioGUI.HintLine(Loc.T("This material has no decals."));
                return;
            }

            bool locked = MaterialWriter.IsPoiyomiLocked(_material);
            string flattenTip = Loc.T("Decals are pictures the shader draws on top of the texture. Flattening makes one part of the texture itself.") + "\n" +
                Loc.T("Flattening adds the decal as an Image layer, placed exactly where the shader draws it. When you save, the decal is switched off on the saved material, " +
                    "so it's drawn once, from the texture. Good for fewer shader features, or to paint over a decal.");
            StudioGUI.Count("maps.decalFlatten");
            if (!EditingMainTexture)
                StudioGUI.HintLine(Loc.T("Pick the main colour texture to flatten decals."), Loc.T("Decals are drawn onto the main colour texture, so choose it in Pick first."));
            else if (locked)
            {
                StudioGUI.HintLine(Loc.T("This material is locked (optimised). Unlock it first."),
                    Loc.T("This material is locked (optimised). Unlock it first, otherwise the decal can't be switched off after saving and would show twice."));
                DrawUnlockButton(Loc.T("Poiyomi locks it again when you upload"), null, "decals");
            }
            else StudioGUI.HintLine(Loc.T("Add a decal as an Image layer where the shader draws it."), flattenTip);

            foreach (var d in decals)
            {
                bool already = d.layer != null && _recipe.layers.OfType<ImageLayer>().Any(l => l.flattenedFrom == d.layer.flattenedFrom);
                string noteTip = d.blocked != null ? Loc.F("Can't be flattened: {0}", d.blocked) : string.Join("\n", d.notes);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(new GUIContent(d.shown, string.IsNullOrEmpty(noteTip) ? null : noteTip),
                        d.blocked != null ? StudioGUI.RowLabelDisabled : StudioGUI.RowLabel, GUILayout.MinWidth(40));
                    GUILayout.FlexibleSpace();
                    using (new EditorGUI.DisabledScope(d.layer == null || already || locked || !EditingMainTexture || _comp == null))
                    {
                        var decal = d;
                        if (GUILayout.Button(new GUIContent(already ? Loc.T("Added") : Loc.T("Flatten"), Loc.T("Add this decal to the layers as an Image layer")), EditorStyles.miniButton, GUILayout.Width(64)))
                            EditorApplication.delayCall += () => FlattenDecal(decal);
                    }
                }
            }
        }

        void FlattenDecal(DecalReader.Decal d)
        {
            if (d?.layer == null || _comp == null) return;
            var layer = JsonUtility.FromJson<ImageLayer>(JsonUtility.ToJson(d.layer));
            layer.id = System.Guid.NewGuid().ToString("N");
            layer.image = d.layer.image;
            layer.mask = d.layer.mask;
            InsertLayer(layer, "Flatten decal", captureSelection: false);
            SetTab(Tab.Layers);
            Toast(Loc.F("Added “{0}” as an Image layer. Until you save, the avatar shows the decal twice (the shader's and this layer); " +
                        "saving switches the shader's decal off on the saved material.", layer.name) + (d.notes.Count > 0 ? Loc.T(" Hover the decal in Flatten decals for what may look different.") : ""),
                d.notes.Count > 0 ? MessageType.Warning : MessageType.Info, 10f);
        }
    }
}

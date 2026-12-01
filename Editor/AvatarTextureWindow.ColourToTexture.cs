using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // Turns the shader recolour into a texture layer so a saved PNG carries it to Quest and to fallback shaders.
        // The layer works on raw PNG values like every other layer, so no colour-space handling is repeated here.
        internal string RecolourIntoTexture(out bool closeMatch)
        {
            closeMatch = false;
            if (_material == null || ByPart) return Loc.T("Choose a whole material first.");
            FinalizeRecolourIfIdle();
            if (!RecolourChanged) return Loc.T("Change a colour first, then move it into the texture.");
            if (!_rc.main) return Loc.T("Only the main colour can go into the texture. Turn Main colour on first.");
            if (_needsRebuild || !MainSlotEdited || _recipe == null || _comp == null) return Loc.T("Choose the main colour texture in Pick first.");
            if (!TabAvailable(Tab.Paint, out var why)) return why;

            bool shifts = !_rc.IsIdentity;
            var tint = AppliedMainTint;
            bool tintOn = _rcMainTintOn;
            var layer = new RecolourPartLayer { name = Loc.T("Recolour"), oklab = PreviewOklab };
            if (shifts)
            {
                layer.hue = _rc.hue;
                layer.saturation = _rc.saturation;
                layer.brightness = _rc.brightness;
            }
            else
            {
                layer.partMode = RecolourPartLayer.PartMode.Tint;
                layer.tintColour = new Color(tint.r, tint.g, tint.b, 1f);
                layer.tintStrength = 1f;
            }
            layer.modeChosen = true;
            // Hue alone matches the shader maths; the other controls and the Main Color tint are close, not identical.
            closeMatch = !shifts || tintOn || Mathf.Abs(_rc.saturation) >= 0.001f || Mathf.Abs(_rc.brightness) >= 0.001f;
            bool partial = _rc.partial;
            var entries = _rcEntries.Where(e => e.material != null).ToList();
            if (!OnlyCurrentTexture(entries))
                return Loc.T("Put it in the texture works on one texture at a time. Choose This texture first.");
            // Rim, shadow, outline and theme colours are not part of the main texture, so the layer cannot carry their shift.
            bool othersMoved = entries.Any(e => e.colorNames.Any(p => p != "_Color" && p != "_BaseColor" && e.material.HasProperty(p) && e.material.GetColor(p) != e.BaseColor(p))
                || e.floatNames.Any(p => p != "_MainHueShift" && p != "_MainHueShiftToggle" && e.material.HasProperty(p) && !Mathf.Approximately(e.material.GetFloat(p), e.BaseFloat(p))));
            closeMatch = closeMatch || othersMoved;

            int undoGroup = -1;
            WithTargetUndo("Move recolour into texture", () =>
            {
                undoGroup = Undo.GetCurrentGroup();
                Undo.RecordObjects(entries.Select(e => (Object)e.material).Append(this).ToArray(), "Move recolour into texture");
                foreach (var e in entries)
                {
                    Recolour.Restore(e);
                    if (e.family == ShaderFamily.LilToon && e.material.HasProperty("_BaseColor") && e.material.HasProperty("_Color"))
                        e.material.SetColor("_BaseColor", e.material.GetColor("_Color"));
                    EditorUtility.SetDirty(e.material);
                }
                _rc.hue = _rc.saturation = _rc.brightness = 0;
                // With a hue shift the layer carries the colour; the Main Color tint stays on the material.
                if (shifts && tintOn)
                    foreach (var e in entries) Recolour.SetMainTint(e, tint);
                else _rcMainTintOn = false;
                _rcNeedsFinalize = true;
                InsertLayer(layer, "Move recolour into texture", captureSelection: partial);
                SetTab(Tab.Paint);
            });
            SceneView.RepaintAll();
            Toast(closeMatch
                ? Loc.T("The colour is now a layer in Paint. It is a close match to the shader colour. Save a PNG to keep it.")
                : Loc.T("The colour is now a layer in Paint. Save a PNG to keep it."), MessageType.Info, 6f, undoGroup);
            return null;
        }

        bool OnlyCurrentTexture(System.Collections.Generic.List<RecolourEntry> entries)
        {
            var main = CurrentMainTexture;
            return !entries.Any(e => !e.material.HasProperty("_MainTex") || e.material.GetTexture("_MainTex") != main);
        }

    }
}

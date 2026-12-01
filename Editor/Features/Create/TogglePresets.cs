using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class PresetDef
    {
        internal string id, title, blurb, defaultName;
        internal ToggleKind[] kinds;
        internal ToggleKind DefaultKind => kinds[0];
    }

    // Presets only fill a ToggleSpec; the builder and writers do the rest, so they work the same for every preset.
    internal static class TogglePresets
    {
        internal static readonly PresetDef[] All =
        {
            new PresetDef { id = "parts", title = "Hide or show clothes and props", blurb = "Pick the jacket, hat or prop. One tap in the menu makes it appear or disappear.", defaultName = "Accessory", kinds = new[] { ToggleKind.Switch } },
            new PresetDef { id = "outfit", title = "Switch between outfits", blurb = "Several outfits, only one is visible at a time.", defaultName = "Outfit", kinds = new[] { ToggleKind.PickOne } },
            new PresetDef { id = "colour", title = "Change a colour with a slider", blurb = "Slide the colour of a material through all hues.", defaultName = "Colour", kinds = new[] { ToggleKind.Slider } },
            new PresetDef { id = "glow", title = "Make something glow", blurb = "Make a material glow, as a switch or a slider.", defaultName = "Glow", kinds = new[] { ToggleKind.Switch, ToggleKind.Slider } },
            new PresetDef { id = "shape", title = "Change body or face shape", blurb = "Uses the shape keys (blendshapes) of the model.", defaultName = "Shape", kinds = new[] { ToggleKind.Slider, ToggleKind.Switch } },
            new PresetDef { id = "dissolve", title = "Fade a part in and out", blurb = "Needs a Poiyomi material.", defaultName = "Fade", kinds = new[] { ToggleKind.Switch } },
            new PresetDef { id = "variant", title = "Swap to a saved colour", blurb = "Swap a material for one of your saved colour versions.", defaultName = "Colours", kinds = new[] { ToggleKind.Switch } },
            new PresetDef { id = "size", title = "Make a part bigger or smaller", blurb = "Make a part bigger or smaller.", defaultName = "Size", kinds = new[] { ToggleKind.Slider, ToggleKind.Switch } }
        };

        internal static PresetDef Find(string id) => All.FirstOrDefault(p => p.id == id) ?? All[0];

        internal static ToggleSpec NewSpec(PresetDef p)
        {
            var s = new ToggleSpec { name = Loc.T(p.defaultName), kind = p.DefaultKind, presetId = p.id };
            if (p.id == "dissolve") s.fadeSeconds = 0.5f;
            if (p.id == "outfit")
            {
                s.options.Add(new ToggleOption { name = Loc.T("Outfit 1") });
                s.options.Add(new ToggleOption { name = Loc.T("Outfit 2") });
            }
            return s;
        }

        static ShaderFamily Family(Renderer r, int slot)
        {
            var m = Mat(r, slot);
            return m == null ? ShaderFamily.Other : ShaderProfiles.Detect(m.shader);
        }

        internal static Material Mat(Renderer r, int slot)
        {
            if (r == null) return null;
            var mats = r.sharedMaterials;
            return slot >= 0 && slot < mats.Length ? mats[slot] : null;
        }

        // Each helper returns null when it worked, or a plain sentence saying why not.
        internal static string AddColour(ToggleTargets t, Renderer r, int slot, Color picked)
        {
            var m = Mat(r, slot);
            if (m == null) return Loc.T("Choose a part and a material first.");
            var family = Family(r, slot);
            if (family == ShaderFamily.Poiyomi)
                t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = "_MainHueShift", offValue = 0f, onValue = 1f, switchOn = new[] { "_MainColorAdjustToggle" }, label = Loc.T("Hue") });
            else if (family == ShaderFamily.LilToon && m.HasProperty("_MainTexHSVG"))
                t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = "_MainTexHSVG", component = "x", offValue = 0f, onValue = 1f, label = Loc.T("Hue") });
            else if (m.HasProperty("_Color"))
                t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = "_Color", isColor = true, offColor = m.GetColor("_Color"), onColor = picked, label = Loc.T("Colour") });
            else return Loc.T("This material has no colour setting Avistry knows.");
            return null;
        }

        internal static string AddGlow(ToggleTargets t, Renderer r, int slot)
        {
            var m = Mat(r, slot);
            if (m == null) return Loc.T("Choose a part and a material first.");
            if (Family(r, slot) == ShaderFamily.Poiyomi)
            {
                float on = m.HasProperty("_EmissionStrength") && m.GetFloat("_EmissionStrength") > 0f ? m.GetFloat("_EmissionStrength") : 1f;
                t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = "_EmissionStrength", offValue = 0f, onValue = on, switchOn = new[] { "_EnableEmission" }, label = Loc.T("Glow strength") });
                return null;
            }
            if (!m.HasProperty("_EmissionColor")) return Loc.T("This material has no glow setting Avistry knows.");
            var colour = m.GetColor("_EmissionColor");
            if (colour.maxColorComponent <= 0.001f) colour = Color.white;
            t.values.Add(new MaterialValueTarget
            {
                renderer = r, slot = slot, property = "_EmissionColor", isColor = true, offColor = Color.black, onColor = colour,
                switchOn = new[] { "_UseEmission" }, label = Loc.T("Glow colour")
            });
            return null;
        }

        internal static string AddDissolve(ToggleTargets t, Renderer r, int slot)
        {
            var m = Mat(r, slot);
            if (m == null) return Loc.T("Choose a part and a material first.");
            if (Family(r, slot) != ShaderFamily.Poiyomi) return Loc.T("Fading works with Poiyomi materials only.");
            // Alpha 1 is fully dissolved. The part is also switched on and off so it costs nothing while hidden.
            t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = "_DissolveAlpha", offValue = 1f, onValue = 0f, switchOn = new[] { "_EnableDissolve" }, label = Loc.T("Dissolve") });
            if (!t.objects.Any(o => o.go == r.gameObject)) t.objects.Add(new ObjectTarget { go = r.gameObject, shownWhenOn = true });
            return null;
        }

        // Other versions of the same material: the original and Avistry's saved copies.
        internal static List<Material> VariantsOf(Material m)
        {
            var list = new List<Material>();
            if (m == null) return list;
            string baseName = Exporter.StripAts(m.name);
            foreach (string guid in AssetDatabase.FindAssets("t:Material " + baseName))
            {
                var other = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (other != null && other != m && Exporter.StripAts(other.name) == baseName && other.shader == m.shader) list.Add(other);
            }
            return list;
        }

        internal static string AddSwap(ToggleTargets t, Renderer r, int slot, Material variant)
        {
            var m = Mat(r, slot);
            if (m == null || variant == null) return Loc.T("Choose a part, a material and a version.");
            t.swaps.RemoveAll(x => x.renderer == r && x.slot == slot);
            t.swaps.Add(new SwapTarget { renderer = r, slot = slot, off = m, on = variant });
            return null;
        }

        internal static List<string> ShapesOf(SkinnedMeshRenderer smr)
        {
            var names = new List<string>();
            if (smr == null || smr.sharedMesh == null) return names;
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++) names.Add(smr.sharedMesh.GetBlendShapeName(i));
            return names;
        }

        internal static void AddShape(ToggleTargets t, SkinnedMeshRenderer smr, string shape, float from, float to)
        {
            t.shapes.RemoveAll(x => x.renderer == smr && x.shape == shape);
            t.shapes.Add(new ShapeTarget { renderer = smr, shape = shape, off = from, on = to });
        }

        internal static void AddSize(ToggleTargets t, Transform target, float factor)
        {
            t.scales.RemoveAll(x => x.target == target);
            t.scales.Add(new ScaleTarget { target = target, off = target.localScale, on = target.localScale * factor });
        }
    }
}

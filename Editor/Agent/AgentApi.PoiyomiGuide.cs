using System.Collections.Generic;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        static IEnumerable<Dictionary<string, object>> PoiyomiGuide()
        {
            yield return PoiyomiGuideRow("pro_release", "Poiyomi Pro version",
                "The public Pro installer release verified on 3 December 2026 was 11.0.51, published on 29 November 2026. " +
                "Read the selected material's installed shader and version for each edit.",
                "https://github.com/poiyomi/Poiyomi-Pro-Downloader/releases/tag/v11.0.51", "latest release version vpm 11.0.51");

            yield return PoiyomiGuideRow("pro_changelog", "Public release notes",
                "The public installer entry gives package metadata. The public Pro changelog stops at 10.0.20 as of 3 December 2026. " +
                "Use the versioned 11.0 feature docs for behaviour and the installed shader for the actual controls.",
                "https://www.poiyomi.com/changelog", "latest changes features changelog release patch 10.0 pro 11.0");

            yield return PoiyomiGuideRow("documentation", "Poiyomi documentation",
                "Use the versioned docs for shading, normals, decals, transparency, outlines, effects, AudioLink, vertex options, " +
                "global modifiers, rendering, third-party integrations and modules. " +
                "Use the actual material property IDs and types for edits.",
                "https://www.poiyomi.com/intro", "docs manual all shader options guide version");

            yield return PoiyomiGuideRow("pro_features", "Pro feature families",
                "The official chart lists Pro-only families including SSAO, bent normals, contact shadows, Squish, triplanar projection, " +
                "Constellation, GT7 tone mapping, Lava Lamp, Self Grab, Wireframe, NameTag, Cubed and EyeFX. " +
                "Check the active variant for controls. Both editions offer Grab Pass and Lil Fur variants.",
                "https://www.poiyomi.com/download#features-chart", "pro toon free paid feature matrix screen space ambient occlusion");

            yield return PoiyomiGuideRow("alternate_variants", "Geometry, fur and specialised variants",
                "Pro variants include Geometric Dissolve, ShatterWave, full Fur and World Fur, tessellation and mesh particles. " +
                "The installed 11.0 Pro also has variants such as Triple Outline, Triplanar Projection, Self Grab and Two Pass Particle. " +
                "Match the named variant first and check extra passes or geometry costs on the intended avatar.",
                "https://www.poiyomi.com/general/alt-versions", "variant shader performance draw calls grab pass two pass outline");

            yield return PoiyomiGuideRow("modules", "Custom modules and generated shaders",
                "A material can use a generated shader with a different set of modules. Select its actual shader when listing controls. " +
                "Module installation and generation change project assets. Use the native module tools for those operations.",
                "https://www.poiyomi.com/modular-shader-system", "modular generator third party custom dependency shader schema");

            yield return PoiyomiGuideRow("thry", "Thry controls and keyword behaviour",
                "Thry controls can hide or disable fields until another setting is enabled. Some toggles, enums and texture slots " +
                "manage shader keywords. Inspector value actions can also change properties, tags or passes. " +
                "Use the native inspector for controls with unverified dependencies and confirm the result on a material copy.",
                "https://www.poiyomi.com/thryeditor", "thry inspector drawer keyword condition_show condition_enable on_value_actions");

            yield return PoiyomiGuideRow("thry_links", "Linked materials and presets",
                "Check the Thry link and preset context before editing. A linked section can propagate changes to other materials. " +
                "For a local test, use a material copy and verify the slots affected before applying a preset or linked edit.",
                "https://www.poiyomi.com/thryeditor", "thry inspector linked group copy paste targets preset");

            yield return PoiyomiGuideRow("rendering", "Rendering preset and transparency",
                "Use the Rendering Preset workflow for opaque, cutout, transparent and additive modes. The preset coordinates " +
                "render queue, tags, blending, depth, cutout and pass settings. " +
                "Editing only the numeric mode leaves dependent state behind.",
                "https://www.poiyomi.com/general/render-preset", "mode _Mode alpha cutout fade blend queue RenderType ZWrite transparency");

            yield return PoiyomiGuideRow("textures", "Texture assignments and colour space",
                "Match the slot's texture dimension and intended data. Import colour textures in sRGB. Use linear for mask and other " +
                "data maps when the slot documentation calls for it. Import normal maps using Unity's Normal map type. " +
                "Check importer settings and texture-slot keywords on the copy after assigning or clearing a texture.",
                "https://www.poiyomi.com/general/textures-and-colors", "texture importer sRGB linear colour normal packed map cubemap");

            yield return PoiyomiGuideRow("global_masks", "Packed Global Masks",
                "Up to four RGBA data textures provide sixteen channels for compatible modules. " +
                "Assign the texture and choose the channel in the consuming feature, such as 1R for the first texture's red channel.",
                "https://www.poiyomi.com/modifiers/global-masks", "global mask RGBA channel texture packer selection");

            yield return PoiyomiGuideRow("emission", "Masked emission workflow",
                "Enable the intended emission section, choose its mask or a Global Mask channel, then set the colour and strength. " +
                "The four emission slots add where they overlap. Verify the effect on the intended renderer and with its fallback.",
                "https://www.poiyomi.com/special-fx/emission", "emission glow light HDR strength colour mask");

            yield return PoiyomiGuideRow("locking", "Shader locking and optimisation",
                "Locking generates an optimised shader and can bake values into it. Make appearance changes on an unlocked copy. " +
                "Use Poiyomi's native lock or unlock workflow when needed, then inspect the resulting material and its controls again.",
                "https://www.poiyomi.com/general/locking", "locked shader optimizer optimized generated baked texture slots VRAM");

            yield return PoiyomiGuideRow("animation", "Animating Poiyomi material properties",
                "Choose the effect's runtime control and mark it Animated or Renamed before locking. Read the resulting binding name " +
                "from the material. Feature headers and keywords can be baked into the shader. Use the runtime control for animation.",
                "https://www.poiyomi.com/general/locking", "animation animated A RA rename binding toggle keyword lock FX");

            yield return PoiyomiGuideRow("animation_layers", "VRChat FX layer and material bindings",
                "Use the FX playable layer for material-property and material-swap animation. " +
                "Verify the binding on the intended renderer after Poiyomi optimisation and test the expression control in the avatar.",
                "https://creators.vrchat.com/avatars/playable-layers/", "VRChat FX animator expression menu material animation binding");

            yield return PoiyomiGuideRow("platform", "VRChat platform materials",
                "Use Poiyomi for the Windows target. VRChat Android and Quest avatars permit SDK-provided shaders, " +
                "such as VRChat/Mobile/Toon Standard. Prepare materials for that platform and verify in its build.",
                "https://creators.vrchat.com/platforms/android/quest-content-limitations/",
                "platform quest android mobile windows pc toon standard");

            yield return PoiyomiGuideRow("fallback", "VRChat shader fallback",
                "Check the material's fallback appearance when custom shaders are blocked. VRChat uses the VRCFallback tag " +
                "when provided and offers a local Fallback Shaders preview. Some Poiyomi effects will be absent in that preview.",
                "https://creators.vrchat.com/avatars/shader-fallback-system/",
                "shader blocking safety VRCFallback camera mobile toonstandard");
        }

        static Dictionary<string, object> PoiyomiGuideRow(string id, string title, string summary, string url, string keywords) =>
            D(("id", id), ("title", title), ("summary", summary), ("url", url), ("keywords", keywords));
    }
}

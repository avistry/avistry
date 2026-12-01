using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for the round-2 Recolour and drop work. Each one runs the code the matching button or drop runs.
    partial class AvatarTextureWindow
    {
        internal bool AutoRecolourSupported => _material != null && Recolour.Supports(_material);

        internal List<Material> AutoColourVersions() => BuildColourVersions();

        internal string AutoWearVersion(Material version)
        {
            string why = WearColourVersion(version);
            AutoSettle();
            return why;
        }

        internal string AutoClassifyDrop(UnityEngine.Object item) => ClassifyDrop(new[] { item }, false, out _).ToString();

        internal string AutoDropImage(Texture2D image, Vector2 uv)
        {
            string why = PlaceDroppedImage(image, uv);
            AutoSettle();
            return why;
        }
    }
}

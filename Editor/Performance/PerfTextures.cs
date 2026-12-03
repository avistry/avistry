using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;

namespace Avistry.Textures
{
    internal sealed class PerfTexture
    {
        internal Texture texture;
        internal string name, path, pcFormat, mobileFormat;
        internal int width, height, materials;
        internal float pcMb, mobileMb;
        internal bool mips, swapOnly, estimated;
        internal bool pcCrunched, mobileCrunched;
        // Size after the platform's Max Size, for the what-if cap. 0 when there are no import settings to cap.
        internal int mobileWidth, mobileHeight;
    }

    // Texture memory from import settings, without building anything: size x bits per pixel x 1.33 for mips.
    // Numbers are estimates; the GPU may pad sizes and Unity may pick another automatic format.
    internal static class PerfTextures
    {
        static MethodInfo s_sizeOf;

        internal static List<PerfTexture> Collect(Renderer[] renderers, HashSet<Material> swapMaterials)
        {
            return CollectMaterials(SceneMaterials(), swapMaterials);

            IEnumerable<Material> SceneMaterials()
            {
                foreach (var renderer in renderers)
                    foreach (var material in renderer.sharedMaterials) yield return material;
            }
        }

        internal static List<PerfTexture> CollectMaterials(IEnumerable<Material> materials, HashSet<Material> swapMaterials)
        {
            var byTexture = new Dictionary<Texture, PerfTexture>();
            var seen = new HashSet<Material>();
            foreach (var m in materials)
                if (m != null && seen.Add(m)) AddMaterial(m, false, byTexture);
            if (swapMaterials != null)
                foreach (var m in swapMaterials)
                    if (m != null && seen.Add(m)) AddMaterial(m, true, byTexture);
            return new List<PerfTexture>(byTexture.Values);
        }

        static void AddMaterial(Material m, bool swap, Dictionary<Texture, PerfTexture> byTexture)
        {
            var own = new HashSet<Texture>();
            foreach (var prop in m.GetTexturePropertyNames())
            {
                var t = m.GetTexture(prop);
                if (t == null || !(t is Texture2D || t is Cubemap || t is Texture2DArray || t is Texture3D)) continue;
                if (!own.Add(t)) continue;
                if (!byTexture.TryGetValue(t, out var e)) { e = Build(t); e.swapOnly = swap; byTexture[t] = e; }
                else if (!swap) e.swapOnly = false;
                e.materials++;
            }
        }

        static PerfTexture Build(Texture t)
        {
            var e = new PerfTexture { texture = t, name = t.name, path = AssetDatabase.GetAssetPath(t), width = t.width, height = t.height };
            int layers = t is Texture2DArray a ? Mathf.Max(1, a.depth) : t is Texture3D d ? Mathf.Max(1, d.depth) : t is Cubemap ? 6 : 1;
            var imp = e.path.Length > 0 ? AssetImporter.GetAtPath(e.path) as TextureImporter : null;
            if (imp == null)
            {
                e.pcMb = e.mobileMb = Profiler.GetRuntimeMemorySizeLong(t) / 1048576f;
                e.pcFormat = e.mobileFormat = t is Texture2D t2 ? t2.format.ToString() : t.GetType().Name;
                e.estimated = true;
                return e;
            }
            int w = t.width, h = t.height;
            try
            {
                s_sizeOf ??= typeof(TextureImporter).GetMethod("GetWidthAndHeight", BindingFlags.NonPublic | BindingFlags.Instance);
                if (s_sizeOf != null)
                {
                    var args = new object[] { 0, 0 };
                    s_sizeOf.Invoke(imp, args);
                    if ((int)args[0] > 0 && (int)args[1] > 0) { w = (int)args[0]; h = (int)args[1]; }
                }
            }
            catch (Exception) { }
            e.mips = imp.mipmapEnabled;
            e.pcMb = Estimate(imp, w, h, layers, false, out e.pcFormat, out var e1, out e.width, out e.height, out e.pcCrunched);
            e.mobileMb = Estimate(imp, w, h, layers, true, out e.mobileFormat, out var e2, out e.mobileWidth, out e.mobileHeight, out e.mobileCrunched);
            e.estimated = e1 || e2;
            return e;
        }

        // What a texture would take if its Max Size were at most cap; textures already smaller, or without import
        // settings, stay as they are. Memory scales with pixel count, so the current estimate is scaled by the size change.
        internal static float AtCap(PerfTexture t, int cap, bool android)
        {
            float mb = android ? t.mobileMb : t.pcMb;
            int w = android ? t.mobileWidth : t.width, h = android ? t.mobileHeight : t.height;
            if (t.mobileWidth <= 0 || cap <= 0 || w <= 0 || h <= 0) return mb;
            int nw = w, nh = h;
            while (Mathf.Max(nw, nh) > cap && Mathf.Max(nw, nh) > 1) { nw = Mathf.Max(1, nw / 2); nh = Mathf.Max(1, nh / 2); }
            return mb * ((float)nw * nh) / ((float)w * h);
        }

        internal sealed class WhatIf
        {
            internal float pcBefore, pcAfter, mobileBefore, mobileAfter;
            internal int changed;
        }

        internal static WhatIf Simulate(List<PerfTexture> list, bool includeSwaps, int cap)
            => Simulate(list, includeSwaps, cap, false);

        internal static WhatIf SimulateUploadCap(List<PerfTexture> list, bool includeSwaps, int cap)
            => Simulate(list, includeSwaps, cap, true);

        static WhatIf Simulate(List<PerfTexture> list, bool includeSwaps, int cap, bool upload)
        {
            var r = new WhatIf();
            var target = upload ? EditorUserBuildSettings.activeBuildTarget : BuildTarget.NoTarget;
            foreach (var t in list)
            {
                if (t.swapOnly && !includeSwaps) continue;
                float pc = upload && !CanApplyUploadCap(t, cap, false, target) ? t.pcMb : AtCap(t, cap, false);
                float mob = upload && !CanApplyUploadCap(t, cap, true, target) ? t.mobileMb : AtCap(t, cap, true);
                r.pcBefore += t.pcMb; r.mobileBefore += t.mobileMb;
                r.pcAfter += pc; r.mobileAfter += mob;
                if (pc < t.pcMb - 0.0001f || mob < t.mobileMb - 0.0001f) r.changed++;
            }
            return r;
        }

        // Avatar Optimizer extracts an existing mip level from a non-crunched Texture2D.
        internal static bool CanApplyUploadCap(Texture texture, int cap)
        {
            if (!(texture is Texture2D image) || cap <= 0) return false;
            int edge = Mathf.Max(image.width, image.height);
            if (edge <= cap || GraphicsFormatUtility.IsCrunchFormat(image.format)) return false;
            int levels = 0;
            while (edge > cap) { edge /= 2; levels++; }
            return image.mipmapCount > levels;
        }

        static bool CanApplyUploadCap(PerfTexture row, int cap, bool android, BuildTarget target)
        {
            if (!(row.texture is Texture2D image)) return false;
            int w = android ? row.mobileWidth : row.width;
            int h = android ? row.mobileHeight : row.height;
            bool current = android ? target == BuildTarget.Android
                : target == BuildTarget.StandaloneWindows || target == BuildTarget.StandaloneWindows64;
            if (current && w == image.width && h == image.height) return CanApplyUploadCap(image, cap);
            return row.mips && !(android ? row.mobileCrunched : row.pcCrunched);
        }

        static float Estimate(TextureImporter imp, int w, int h, int layers, bool android, out string format, out bool guessed,
            out int outW, out int outH, out bool crunched)
        {
            var ps = imp.GetPlatformTextureSettings(android ? "Android" : "Standalone");
            int max = ps.overridden && ps.maxTextureSize > 0 ? ps.maxTextureSize : imp.maxTextureSize;
            while (Mathf.Max(w, h) > max && Mathf.Max(w, h) > 1) { w = Mathf.Max(1, w / 2); h = Mathf.Max(1, h / 2); }
            outW = w; outH = h;

            float bpp;
            guessed = false;
            if (ps.overridden && ps.format != TextureImporterFormat.Automatic)
            {
                format = ps.format.ToString();
                bpp = Bpp(format, out guessed);
                crunched = format.IndexOf("Crunched", StringComparison.Ordinal) >= 0;
            }
            else
            {
                var comp = ps.overridden ? ps.textureCompression : imp.textureCompression;
                crunched = comp != TextureImporterCompression.Uncompressed && (ps.overridden ? ps.crunchedCompression : imp.crunchedCompression);
                if (comp == TextureImporterCompression.Uncompressed) { format = "RGBA32"; bpp = 32; }
                else if (android)
                {
                    if (comp == TextureImporterCompression.CompressedHQ) { format = "ASTC 4x4"; bpp = 8; }
                    else if (comp == TextureImporterCompression.CompressedLQ) { format = "ASTC 8x8"; bpp = 2; }
                    else { format = "ASTC 6x6"; bpp = 3.56f; }
                }
                else if (comp == TextureImporterCompression.CompressedHQ) { format = "BC7"; bpp = 8; }
                else if (imp.textureType == TextureImporterType.NormalMap ||
                    (imp.alphaSource != TextureImporterAlphaSource.None && imp.DoesSourceTextureHaveAlpha()))
                { format = "BC3 (DXT5)"; bpp = 8; }
                else if (imp.textureType == TextureImporterType.SingleChannel) { format = "BC4"; bpp = 4; }
                else { format = "BC1 (DXT1)"; bpp = 4; }
            }
            float bytes = (float)w * h * bpp / 8f * layers * (imp.mipmapEnabled ? 1.3333f : 1f);
            return bytes / 1048576f;
        }

        // Bits per pixel from the importer's format name; unknown names count as 8 and are flagged as a guess.
        static float Bpp(string f, out bool guessed)
        {
            guessed = false;
            if (f.Contains("Float")) return f.StartsWith("RGBA") ? 128 : f.StartsWith("RG") ? 64 : 32;
            if (f.Contains("Half")) return f.StartsWith("RGBA") ? 64 : f.StartsWith("RG") ? 32 : 16;
            if (f.Contains("DXT1") || f.Contains("BC4")) return 4;
            if (f.Contains("DXT5") || f.Contains("BC5") || f.Contains("BC6") || f.Contains("BC7")) return 8;
            if (f.Contains("4x4")) return 8;
            if (f.Contains("5x5")) return 5.12f;
            if (f.Contains("6x6")) return 3.56f;
            if (f.Contains("8x8")) return 2f;
            if (f.Contains("10x10")) return 1.28f;
            if (f.Contains("12x12")) return 0.89f;
            if (f.Contains("ETC2_RGBA8")) return 8;
            if (f.Contains("ETC")) return 4;
            if (f.Contains("PVRTC")) return f.Contains("2") ? 2 : 4;
            if (f == "RGBA32" || f == "ARGB32" || f == "BGRA32" || f == "RGB24") return 32;
            if (f.Contains("16")) return 16;
            if (f == "R8" || f == "Alpha8") return 8;
            guessed = true;
            return 8;
        }
    }
}

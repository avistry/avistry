using System;
using System.Globalization;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>Reads preview pixels and writes a finished capture into a new local folder.</summary>
    internal static class WorkbenchPreviewCapture
    {
        internal const float CropRadius = 0.46f;

        internal static Texture2D Read(RenderTexture source, int width, int height)
        {
            var active = RenderTexture.active;
            bool write = GL.sRGBWrite;
            var corrected = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.Blit(source, corrected);
                RenderTexture.active = corrected;
                var image = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    image.Apply(false);
                    return image;
                }
                catch
                {
                    Object.DestroyImmediate(image);
                    throw;
                }
            }
            finally
            {
                RenderTexture.active = active;
                GL.sRGBWrite = write;
                RenderTexture.ReleaseTemporary(corrected);
            }
        }

        internal static void WritePng(string path, Texture2D image)
        {
            var data = image.EncodeToPNG();
            if (data == null || data.Length == 0) throw new IOException("Unable to encode the preview.");
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(data, 0, data.Length);
        }

        internal static void WritePair(string path, Texture2D before, Texture2D after)
        {
            if (before.width != after.width || before.height != after.height)
                throw new ArgumentException("Comparison images must have matching dimensions.");
            int width = before.width, height = before.height;
            var sheet = new Texture2D(width * 2, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                sheet.SetPixels(0, 0, width, height, before.GetPixels());
                sheet.SetPixels(width, 0, width, height, after.GetPixels());
                sheet.Apply(false);
                WritePng(path, sheet);
            }
            finally { Object.DestroyImmediate(sheet); }
        }

        internal static void WriteCircleProof(string path, Texture2D thumbnail)
        {
            var proof = new Texture2D(thumbnail.width, thumbnail.height, TextureFormat.RGBA32, false)
                { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                int width = thumbnail.width;
                int height = thumbnail.height;
                var pixels = thumbnail.GetPixels32();
                var centre = new Vector2((width - 1) * 0.5f, (height - 1) * 0.5f);
                float radius = Mathf.Min(width, height) * CropRadius;
                Color32 background = new Color32(37, 39, 49, 255);
                Color32 border = new Color32(235, 236, 243, 255);
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    float distance = Vector2.Distance(new Vector2(x, y), centre);
                    if (distance > radius + 1f) pixels[index] = background;
                    else if (distance > radius - 1f) pixels[index] = border;
                }
                proof.SetPixels32(pixels);
                proof.Apply(false);
                WritePng(path, proof);
            }
            finally { Object.DestroyImmediate(proof); }
        }

        internal static string Export(string parent, Action<string> write)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string suffix = Guid.NewGuid().ToString("N").Substring(0, 10);
            string working = Path.Combine(parent, ".avis-studio-" + suffix);
            string final = Path.Combine(parent, "Avistry-Studio-" + stamp + "-" + suffix);
            if (Directory.Exists(working)) throw new IOException("A capture folder already exists.");
            Directory.CreateDirectory(working);
            try
            {
                write(working);
                Directory.Move(working, final);
                return final;
            }
            catch
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(working, "*.png")) File.Delete(file);
                    Directory.Delete(working);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}

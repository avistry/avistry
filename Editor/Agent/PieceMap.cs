using System;
using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // The numbered piece map for the AI helper: every piece in its own colour with its number on it, so a model can
    // say "piece 12" from a picture. Works on a piece id raster only, with no scene access.
    internal static class PieceMap
    {
        internal struct Entry
        {
            public int id;
            public int pixels;
            public Color32 colour;
            public bool labelled;
        }

        internal const float MinLabelShare = 0.003f;
        internal const int MaxEntries = 256;
        static readonly Color32 Empty = new Color32(30, 30, 34, 255);

        // 5x7 digits, one row per 5-bit number, top row first.
        static readonly byte[][] Font =
        {
            new byte[] { 14, 17, 19, 21, 25, 17, 14 },
            new byte[] { 4, 12, 4, 4, 4, 4, 14 },
            new byte[] { 14, 17, 1, 2, 4, 8, 31 },
            new byte[] { 30, 1, 1, 14, 1, 1, 30 },
            new byte[] { 2, 6, 10, 18, 31, 2, 2 },
            new byte[] { 31, 16, 30, 1, 1, 17, 14 },
            new byte[] { 6, 8, 16, 30, 17, 17, 14 },
            new byte[] { 31, 1, 2, 4, 8, 8, 8 },
            new byte[] { 14, 17, 17, 14, 17, 17, 14 },
            new byte[] { 14, 17, 17, 15, 1, 2, 12 },
        };

        // Golden-ratio hues keep neighbours apart however many pieces there are; saturation and brightness vary
        // in a short cycle so pieces whose hues land close still differ.
        internal static Color32 ColourOf(int id)
        {
            float h = Mathf.Repeat(0.08f + id * 0.61803399f, 1f);
            float s = 0.55f + 0.2f * (id % 2);
            float v = 0.95f - 0.17f * ((id / 2) % 3) / 2f;
            return Color.HSVToRGB(h, s, v);
        }

        // ids holds piece id + 1 per pixel (0 = no piece), row 0 at the bottom. The result is size x size.
        internal static Color32[] Render(ushort[] ids, int size, out List<Entry> entries)
        {
            int total = size * size;
            var pixels = new Color32[total];
            var count = new int[65537];
            for (int i = 0; i < total; i++)
            {
                int id = ids[i];
                count[id]++;
                pixels[i] = id == 0 ? Empty : ColourOf(id - 1);
            }

            var depth = DepthToEdge(ids, size);
            var bestAt = new Dictionary<int, int>();
            int minPixels = Mathf.Max(1, Mathf.CeilToInt(total * MinLabelShare));
            for (int i = 0; i < total; i++)
            {
                int id = ids[i];
                if (id == 0 || count[id] < minPixels) continue;
                if (!bestAt.TryGetValue(id, out int at) || depth[i] > depth[at]) bestAt[id] = i;
            }

            entries = new List<Entry>();
            for (int id = 1; id < count.Length; id++)
                if (count[id] > 0)
                    entries.Add(new Entry { id = id - 1, pixels = count[id], colour = ColourOf(id - 1), labelled = bestAt.ContainsKey(id) });
            entries.Sort((a, b) => b.pixels != a.pixels ? b.pixels.CompareTo(a.pixels) : a.id.CompareTo(b.id));

            foreach (var kv in bestAt)
            {
                int centre = kv.Value;
                DrawNumber(pixels, size, kv.Key - 1, centre % size, centre / size, depth[centre] / 3f);
            }
            return pixels;
        }

        // Distance from every pixel to the nearest pixel of another piece (or of no piece), in pixels, times 3.
        // The deepest pixel of a piece sits in its largest open area, which is where its number reads best.
        static int[] DepthToEdge(ushort[] ids, int size)
        {
            const int Far = 1 << 28;
            var d = new int[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    ushort id = ids[i];
                    bool edge = (x > 0 && ids[i - 1] != id) || (x < size - 1 && ids[i + 1] != id) ||
                                (y > 0 && ids[i - size] != id) || (y < size - 1 && ids[i + size] != id);
                    d[i] = edge ? 0 : Far;
                }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    int best = d[i];
                    if (x > 0) best = Math.Min(best, d[i - 1] + 3);
                    if (y > 0)
                    {
                        best = Math.Min(best, d[i - size] + 3);
                        if (x > 0) best = Math.Min(best, d[i - size - 1] + 4);
                        if (x < size - 1) best = Math.Min(best, d[i - size + 1] + 4);
                    }
                    d[i] = best;
                }
            for (int y = size - 1; y >= 0; y--)
                for (int x = size - 1; x >= 0; x--)
                {
                    int i = y * size + x;
                    int best = d[i];
                    if (x < size - 1) best = Math.Min(best, d[i + 1] + 3);
                    if (y < size - 1)
                    {
                        best = Math.Min(best, d[i + size] + 3);
                        if (x < size - 1) best = Math.Min(best, d[i + size + 1] + 4);
                        if (x > 0) best = Math.Min(best, d[i + size - 1] + 4);
                    }
                    d[i] = best;
                }
            return d;
        }

        static void DrawNumber(Color32[] pixels, int size, int id, int cx, int cy, float radius)
        {
            string text = (id + 1).ToString();
            int digits = text.Length;
            int unitsW = digits * 6 - 1, unitsH = 7;
            // Largest whole-pixel scale whose text box fits inside the open area, within a sensible cap.
            float half = Mathf.Sqrt(unitsW * unitsW + unitsH * unitsH) * 0.5f;
            int scale = Mathf.Clamp(Mathf.FloorToInt(radius * 0.9f / half), 1, Mathf.Max(1, size / 64));
            int w = unitsW * scale, h = unitsH * scale;
            int x0 = cx - w / 2, y0 = cy - h / 2;
            int outline = Mathf.Max(1, scale / 2);
            var dark = new Color32(15, 15, 18, 255);
            var light = new Color32(255, 255, 255, 255);
            for (int pass = 0; pass < 2; pass++)
            {
                int grow = pass == 0 ? outline : 0;
                var colour = pass == 0 ? dark : light;
                for (int k = 0; k < digits; k++)
                {
                    var glyph = Font[text[k] - '0'];
                    for (int row = 0; row < 7; row++)
                        for (int col = 0; col < 5; col++)
                        {
                            if ((glyph[row] & (16 >> col)) == 0) continue;
                            int gx = x0 + (k * 6 + col) * scale;
                            int gy = y0 + (6 - row) * scale;
                            Fill(pixels, size, gx - grow, gy - grow, gx + scale + grow, gy + scale + grow, colour);
                        }
                }
            }
        }

        static void Fill(Color32[] pixels, int size, int xa, int ya, int xb, int yb, Color32 colour)
        {
            xa = Math.Max(xa, 0); ya = Math.Max(ya, 0); xb = Math.Min(xb, size); yb = Math.Min(yb, size);
            for (int y = ya; y < yb; y++)
                for (int x = xa; x < xb; x++) pixels[y * size + x] = colour;
        }
    }
}

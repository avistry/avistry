using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Avistry.Textures
{
    // Draws the helper's patterns and shapes on the CPU. It touches no scene, asset or window, so a test can call it
    // directly. Output rows run bottom to top, like a Texture2D.
    internal static class DreamPainter
    {
        internal static readonly string[] Patterns =
            { "stripes", "checker", "dots", "plaid", "noise", "cells", "camo", "waves", "hex", "stars", "hearts", "gradient" };
        internal static readonly string[] Shapes = { "circle", "ring", "rect", "rounded", "star", "heart", "polygon" };
        internal const int MaxPoints = 64;

        internal sealed class Spec
        {
            public string pattern, shape;
            public Color[] colours;
            public int width = 512, height = 512;
            public float scale = 8f, angle, softness;
            public int seed = 1;
            public bool tiled;
            public Vector2[] points;
        }

        static bool Banded(string p) => p == "stripes" || p == "waves" || p == "plaid" || p == "gradient";
        static bool NeedsEven(string p) => p == "stripes" || p == "waves" || p == "plaid" || p == "checker" || p == "hex";
        static bool Isotropic(string p) => p == "noise" || p == "cells" || p == "camo";

        // What a pattern really uses: a tiled one needs whole repeats and square turns to join without a seam.
        internal static void Resolve(Spec s, out float scale, out float angle)
        {
            scale = 1f; angle = 0f;
            if (s.pattern == null) return;
            scale = Mathf.Clamp(s.scale, 1f, 64f);
            angle = s.angle;
            if (s.pattern == "gradient") scale = 1f;
            if (Isotropic(s.pattern)) angle = 0f;
            if (s.tiled)
            {
                if (s.pattern != "gradient")
                {
                    scale = Mathf.Max(1f, Mathf.Round(scale));
                    if (NeedsEven(s.pattern) && ((int)scale & 1) == 1) scale += scale >= 64f ? -1f : 1f;
                }
                float step = Banded(s.pattern) ? 45f : 90f;
                angle = Mathf.Round(angle / step) * step;
            }
            angle = ((angle % 360f) + 360f) % 360f;
        }

        internal static Color32[] Render(Spec s)
        {
            int w = Mathf.Max(1, s.width), h = Mathf.Max(1, s.height);
            var pixels = new Color32[w * h];
            Resolve(s, out float scale, out float angle);
            var ctx = new Ctx(s, scale, angle, w, h);
            bool shape = s.shape != null;
            Parallel.For(0, h, y =>
            {
                float v = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    Color c = shape ? ctx.Shape((x + 0.5f) / w, v) : ctx.Pattern((x + 0.5f) / w, v);
                    pixels[y * w + x] = c;
                }
            });
            return pixels;
        }

        sealed class Ctx
        {
            readonly string _kind;
            readonly Color _bg;
            readonly Color[] _inks, _all;
            readonly float _scale, _soft, _cos, _sin, _wide;
            readonly int _seed, _n, _rot, _dx, _dy, _period, _pairs;
            readonly bool _tiled;
            readonly Vector2[] _points;

            internal Ctx(Spec s, float scale, float angle, int w, int h)
            {
                _kind = s.pattern ?? s.shape;
                _all = s.colours;
                if (_all.Length >= 2)
                {
                    _bg = _all[0];
                    _inks = new Color[_all.Length - 1];
                    Array.Copy(_all, 1, _inks, 0, _inks.Length);
                }
                else
                {
                    _bg = new Color(_all[0].r, _all[0].g, _all[0].b, 0f);
                    _inks = new[] { _all[0] };
                }
                _scale = scale; _soft = Mathf.Clamp01(s.softness); _seed = s.seed; _tiled = s.tiled; _points = s.points;
                _n = Mathf.Max(1, Mathf.RoundToInt(scale));
                _period = _tiled ? _n : 0;
                _pairs = _tiled ? Mathf.Max(1, _n / 2) : 0;
                float rad = angle * Mathf.Deg2Rad;
                _cos = Mathf.Cos(rad); _sin = Mathf.Sin(rad);
                _dx = Mathf.RoundToInt(_cos); _dy = Mathf.RoundToInt(_sin);
                _rot = (4 - Mathf.RoundToInt(angle / 90f) % 4) % 4;
                // Half the width of an edge in the pattern's own units: one pixel at least, more when softened.
                _wide = s.shape != null
                    ? Mathf.Max(0.75f / Mathf.Min(w, h), _soft * 0.15f)
                    : Mathf.Max(0.75f * scale / Mathf.Min(w, h), _soft * 0.5f);
            }

            static int Wrap(int i, int p) => p > 0 ? ((i % p) + p) % p : i;

            static uint Hash(int x, int y, int seed, int salt)
            {
                unchecked
                {
                    uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041 + salt * -2048144777);
                    h = (h ^ (h >> 13)) * 1274126177u;
                    h = (h ^ (h >> 16)) * 2246822519u;
                    return h ^ (h >> 15);
                }
            }

            static float Hash01(int x, int y, int seed, int salt) => (Hash(x, y, seed, salt) & 0xFFFFFF) / 16777216f;

            static float Cov(float d, float w)
            {
                float t = Mathf.Clamp01(d / (2f * w) + 0.5f);
                return t * t * (3f - 2f * t);
            }

            static Color Mix(Color a, Color b, float ta)
            {
                float tb = 1f - ta;
                float al = a.a * ta + b.a * tb;
                if (al <= 1e-5f) return new Color(a.r, a.g, a.b, 0f);
                return new Color((a.r * a.a * ta + b.r * b.a * tb) / al, (a.g * a.a * ta + b.g * b.a * tb) / al,
                    (a.b * a.a * ta + b.b * b.a * tb) / al, al);
            }

            static Color Over(Color d, Color s, float cov)
            {
                float a = s.a * cov;
                float oa = a + d.a * (1f - a);
                if (oa <= 1e-5f) return new Color(s.r, s.g, s.b, 0f);
                float k = d.a * (1f - a);
                return new Color((s.r * a + d.r * k) / oa, (s.g * a + d.g * k) / oa, (s.b * a + d.b * k) / oa, oa);
            }

            Color Ink(int i, int j, int salt) => _inks[(int)(Hash(Wrap(i, _period), Wrap(j, _period), _seed, salt) % (uint)_inks.Length)];

            Vector2 Lattice(float u, float v)
            {
                if (_tiled)
                {
                    float x, y;
                    switch (_rot)
                    {
                        case 0: x = u; y = v; break;
                        case 1: x = 1f - v; y = u; break;
                        case 2: x = 1f - u; y = 1f - v; break;
                        default: x = v; y = 1f - u; break;
                    }
                    return new Vector2(x * _n, y * _n);
                }
                float px = u - 0.5f, py = v - 0.5f;
                return new Vector2((px * _cos + py * _sin) * _scale + _scale * 0.5f, (-px * _sin + py * _cos) * _scale + _scale * 0.5f);
            }

            // Along and across the stripes, in stripe widths.
            void Bands(float u, float v, out float along, out float across)
            {
                if (_tiled)
                {
                    along = (u * _dx + v * _dy) * _n;
                    across = (-u * _dy + v * _dx) * _n;
                    return;
                }
                float px = u - 0.5f, py = v - 0.5f;
                along = (px * _cos + py * _sin) * _scale + _scale * 0.5f;
                across = (-px * _sin + py * _cos) * _scale + _scale * 0.5f;
            }

            Color BandColour(float a)
            {
                int k0 = Mathf.FloorToInt(a * 0.5f);
                Color col = _bg;
                for (int k = k0; k <= k0 + 1; k++)
                {
                    float cov = Cov(Mathf.Min(a - 2 * k, 2 * k + 1 - a), _wide);
                    if (cov > 0f) col = Over(col, _inks[Wrap(k, _pairs) % _inks.Length], cov);
                }
                return col;
            }

            // How far inside a stripe a band coordinate is (negative between stripes).
            static float BandDepth(float a)
            {
                float m = a - 2f * Mathf.Floor(a * 0.5f);
                return m < 1f ? Mathf.Min(m, 1f - m) : -Mathf.Min(m - 1f, 2f - m);
            }

            Color CheckerCell(int i, int j) => ((i + j) & 1) == 0 ? _bg : Ink(i, j, 1);

            internal Color Pattern(float u, float v)
            {
                switch (_kind)
                {
                    case "stripes":
                    {
                        Bands(u, v, out float a, out _);
                        return BandColour(a);
                    }
                    case "waves":
                    {
                        Bands(u, v, out float a, out float c);
                        float unit = _tiled ? c / _n : c / _scale;
                        int freq = Mathf.Max(1, _n / 2);
                        return BandColour(a + 0.45f * Mathf.Sin(2f * Mathf.PI * freq * unit));
                    }
                    case "plaid":
                    {
                        Bands(u, v, out float a, out float c);
                        Color first = _inks[0], second = _inks[Mathf.Min(1, _inks.Length - 1)], line = _inks[_inks.Length - 1];
                        first.a *= 0.6f; second.a *= 0.6f;
                        Color col = Over(_bg, first, Cov(BandDepth(a), _wide));
                        col = Over(col, second, Cov(BandDepth(c), _wide));
                        col = Over(col, line, Cov(0.12f - Mathf.Abs(Mathf.Repeat(a, 2f) - 1.5f), _wide) * 0.9f);
                        col = Over(col, line, Cov(0.12f - Mathf.Abs(Mathf.Repeat(c, 2f) - 1.5f), _wide) * 0.9f);
                        return col;
                    }
                    case "checker":
                    {
                        Vector2 q = Lattice(u, v);
                        int i = Mathf.FloorToInt(q.x), j = Mathf.FloorToInt(q.y);
                        float fx = q.x - i, fy = q.y - j;
                        float wx = Cov(Mathf.Min(fx, 1f - fx), _wide), wy = Cov(Mathf.Min(fy, 1f - fy), _wide);
                        int ni = fx < 0.5f ? i - 1 : i + 1, nj = fy < 0.5f ? j - 1 : j + 1;
                        return Mix(Mix(CheckerCell(i, j), CheckerCell(ni, j), wx), Mix(CheckerCell(i, nj), CheckerCell(ni, nj), wx), wy);
                    }
                    case "dots":
                    case "stars":
                    case "hearts":
                    {
                        Vector2 q = Lattice(u, v);
                        int i = Mathf.FloorToInt(q.x), j = Mathf.FloorToInt(q.y);
                        var l = new Vector2(q.x - i - 0.5f, q.y - j - 0.5f);
                        float sd = _kind == "dots" ? l.magnitude - 0.32f
                            : _kind == "stars" ? SdStar(l / 0.85f) * 0.85f : SdHeart(l / 0.85f) * 0.85f;
                        return Over(_bg, Ink(i, j, 2), Cov(-(sd + _wide), _wide));
                    }
                    case "hex": return Hex(u, v);
                    case "cells":
                    {
                        Vector2 q = Lattice(u, v);
                        Worley(q, out float d1, out float d2, out int id1, out int id2);
                        return Mix(CellFill(id1), CellFill(id2), Cov((d2 - d1) * 0.5f, _wide));
                    }
                    case "noise":
                    {
                        Vector2 q = Lattice(u, v);
                        float t = Mathf.Clamp01((Fbm(q.x, q.y) - 0.5f) * 1.6f + 0.5f);
                        if (_all.Length >= 2) return GradientAt(t);
                        return new Color(_all[0].r, _all[0].g, _all[0].b, _all[0].a * Cov(t - 0.5f, 0.3f));
                    }
                    case "camo":
                    {
                        Vector2 q = Lattice(u, v);
                        float t = Fbm(q.x, q.y);
                        float w = 0.01f + _soft * 0.2f;
                        int m = _all.Length;
                        if (m == 1) return Over(_bg, _all[0], Cov(t - 0.5f, w));
                        Color col = _all[0];
                        for (int b = 1; b < m; b++) col = Over(col, _all[b], Cov(t - (0.5f + (b - m * 0.5f) * 0.12f), w));
                        return col;
                    }
                    default: // gradient
                    {
                        float t;
                        if (_tiled)
                        {
                            float a = u * _dx + v * _dy;
                            t = 1f - Mathf.Abs(2f * (a - Mathf.Floor(a)) - 1f);
                        }
                        else
                        {
                            float k = Mathf.Abs(_cos) + Mathf.Abs(_sin);
                            t = Mathf.Clamp01(((u - 0.5f) * _cos + (v - 0.5f) * _sin) / Mathf.Max(k, 1e-4f) + 0.5f);
                        }
                        if (_all.Length >= 2) return GradientAt(t);
                        return new Color(_all[0].r, _all[0].g, _all[0].b, _all[0].a * t);
                    }
                }
            }

            Color GradientAt(float t)
            {
                float f = Mathf.Clamp01(t) * (_all.Length - 1);
                int i = Mathf.Min(Mathf.FloorToInt(f), _all.Length - 2);
                return Mix(_all[i + 1], _all[i], f - i);
            }

            Color CellFill(int id)
            {
                uint h = Hash(id, 0, _seed, 3);
                if (_all.Length >= 2) return _all[(int)(h % (uint)_all.Length)];
                return (h & 0xFFFF) / 65536f < 0.6f ? _all[0] : _bg;
            }

            void Worley(Vector2 q, out float d1, out float d2, out int id1, out int id2)
            {
                d1 = d2 = 1e9f; id1 = id2 = 0;
                int i0 = Mathf.FloorToInt(q.x), j0 = Mathf.FloorToInt(q.y);
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int ci = i0 + di, cj = j0 + dj, iw = Wrap(ci, _period), jw = Wrap(cj, _period);
                        var pt = new Vector2(ci + Hash01(iw, jw, _seed, 4), cj + Hash01(iw, jw, _seed, 5));
                        float d = (q - pt).magnitude;
                        int id = (iw + 1000) * 4096 + jw + 1000;
                        if (d < d1) { d2 = d1; id2 = id1; d1 = d; id1 = id; }
                        else if (d < d2) { d2 = d; id2 = id; }
                    }
            }

            Color Hex(float u, float v)
            {
                Vector2 q = Lattice(u, v);
                float d1 = 1e9f, d2 = 1e9f;
                int c1 = 0, r1 = 0;
                int r0 = Mathf.RoundToInt(q.y);
                for (int r = r0 - 1; r <= r0 + 1; r++)
                {
                    float off = (r & 1) != 0 ? 0.5f : 0f;
                    int ci0 = Mathf.FloorToInt(q.x - off);
                    for (int ci = ci0; ci <= ci0 + 1; ci++)
                    {
                        float dx = q.x - (ci + off), dy = (q.y - r) * 0.866f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (d < d1) { d2 = d1; d1 = d; c1 = ci; r1 = r; }
                        else if (d < d2) d2 = d;
                    }
                }
                return Mix(Ink(c1, r1, 6), _bg, Cov((d2 - d1) * 0.5f - 0.07f, _wide));
            }

            float ValueNoise(float x, float y, int period, int salt)
            {
                int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
                float fx = x - ix, fy = y - iy;
                fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                float a = Hash01(Wrap(ix, period), Wrap(iy, period), _seed, salt);
                float b = Hash01(Wrap(ix + 1, period), Wrap(iy, period), _seed, salt);
                float c = Hash01(Wrap(ix, period), Wrap(iy + 1, period), _seed, salt);
                float d = Hash01(Wrap(ix + 1, period), Wrap(iy + 1, period), _seed, salt);
                return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
            }

            // Three octaves; each doubles the grid and its period, so a tiled result still joins up.
            float Fbm(float x, float y)
            {
                float sum = 0f, amp = 0.5f, total = 0f;
                int f = 1;
                for (int o = 0; o < 3; o++)
                {
                    sum += amp * ValueNoise(x * f, y * f, _period * f, 10 + o);
                    total += amp;
                    amp *= 0.5f; f *= 2;
                }
                return sum / total;
            }

            internal Color Shape(float u, float v)
            {
                var p = new Vector2(u - 0.5f, v - 0.5f);
                float sd;
                switch (_kind)
                {
                    case "circle": sd = p.magnitude - 0.46f; break;
                    case "ring": sd = Mathf.Abs(p.magnitude - 0.35f) - 0.1f; break;
                    case "rect": sd = SdBox(p, 0.46f, 0.46f); break;
                    case "rounded": sd = SdBox(p, 0.30f, 0.30f) - 0.16f; break;
                    case "star": sd = SdStar(p); break;
                    case "heart": sd = SdHeart(p); break;
                    default: sd = SdPolygon(new Vector2(u, v), _points); break;
                }
                float shifted = sd + _wide;
                float outer = Cov(-shifted, _wide);
                Color fill = _all[0];
                if (outer <= 0f) { fill.a = 0f; return fill; }
                if (_all.Length >= 2) fill = Mix(fill, _all[1], Cov(-(shifted + 0.05f), _wide));
                fill.a *= outer;
                return fill;
            }
        }

        static float SdBox(Vector2 p, float hx, float hy)
        {
            float dx = Mathf.Abs(p.x) - hx, dy = Mathf.Abs(p.y) - hy;
            float outside = new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(dx, dy), 0f);
        }

        static float SdStar(Vector2 p)
        {
            const float r = 0.46f, m = 3.2f;
            const int n = 5;
            float an = Mathf.PI / n, en = Mathf.PI / m;
            var acs = new Vector2(Mathf.Cos(an), Mathf.Sin(an));
            var ecs = new Vector2(Mathf.Cos(en), Mathf.Sin(en));
            float ang = Mathf.Atan2(p.x, p.y);
            float bn = ang - 2f * an * Mathf.Floor(ang / (2f * an)) - an;
            float len = p.magnitude;
            p = new Vector2(len * Mathf.Cos(bn), len * Mathf.Abs(Mathf.Sin(bn)));
            p -= r * acs;
            p += ecs * Mathf.Clamp(-Vector2.Dot(p, ecs), 0f, r * acs.y / ecs.y);
            return p.magnitude * (p.x < 0f ? -1f : 1f);
        }

        static float SdHeart(Vector2 shapeSpace)
        {
            const float k = 0.762f;
            var p = new Vector2(Mathf.Abs(shapeSpace.x) / k, (shapeSpace.y + 0.42f) / k);
            float d;
            if (p.y + p.x > 1f)
                d = (p - new Vector2(0.25f, 0.75f)).magnitude - 0.35355f;
            else
            {
                float a = (p - new Vector2(0f, 1f)).sqrMagnitude;
                float t = 0.5f * Mathf.Max(p.x + p.y, 0f);
                float b = (p - new Vector2(t, t)).sqrMagnitude;
                d = Mathf.Sqrt(Mathf.Min(a, b)) * (p.x - p.y < 0f ? -1f : 1f);
            }
            return d * k;
        }

        static float SdPolygon(Vector2 p, Vector2[] v)
        {
            int count = v.Length;
            float d = (p - v[0]).sqrMagnitude, s = 1f;
            for (int i = 0, j = count - 1; i < count; j = i, i++)
            {
                Vector2 e = v[j] - v[i], w = p - v[i];
                float ee = Vector2.Dot(e, e);
                Vector2 b = w - e * (ee > 1e-12f ? Mathf.Clamp01(Vector2.Dot(w, e) / ee) : 0f);
                d = Mathf.Min(d, Vector2.Dot(b, b));
                bool c1 = p.y >= v[i].y, c2 = p.y < v[j].y, c3 = e.x * w.y > e.y * w.x;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * Mathf.Sqrt(d);
        }
    }
}

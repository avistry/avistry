using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static class PoiyomiTileDiscard
    {
        const string Enabled = "_UVTileDissolveEnabled";
        const string AtMax = "_UVTileDissolveDiscardAtMax";
        const string Channel = "_UVTileDissolveUV";
        const float Threshold = .999f;

        enum TileRule { Unknown, Legacy, Current }

        static readonly string[] PropertyNames = PropertyList();
        static readonly int EnabledId = Shader.PropertyToID(Enabled);
        static readonly Binding[] UnlockedBindings = Array.ConvertAll(PropertyNames, name => new Binding(Shader.PropertyToID(name)));
        static readonly Dictionary<Shader, (TileRule rule, Binding[] bindings)> ShaderBindings =
            new Dictionary<Shader, (TileRule rule, Binding[] bindings)>();
        static readonly Regex Programs = new Regex(@"(?ms)^[ \t]*CGPROGRAM\s*$(?<code>.*?)^\s*ENDCG\b");
        static readonly Regex Distort = new Regex(@"(?m)^\s*#define[ \t]+DISTORT\b");
        const string VertexFlags = @"(?ms)^[ \t]*if\s*\((?<flags>[^\r\n]*_UVTileDissolveEnabled[^\r\n]*&&[^\r\n]*_UVTileDissolveDiscardAtMax[^\r\n]*)\)\s*\{\s*";
        static readonly Regex LegacyVertexRule = new Regex(VertexFlags + @"float2\s+dissolveUdim\s*=\s*0\s*;" +
            @"(?<tiles>[^{}]+?)const float threshold\s*=\s*0\.999\s*;\s*if\s*\(isDiscardedFromDissolve\s*>\s*threshold\)[^{]*\{\s*return\s*\(VertexOut\)POI_NAN\s*;");
        static readonly Regex CurrentVertexRule = new Regex(VertexFlags + @"float2\s+udim\s*=\s*floor\(" +
            @"(?<tiles>[^{}]+?)if\s*\(tileAlpha\s*>\s*0\.999\s*\)\s*\{\s*" +
            @"(?:#ifdef POI_PASS_LILFUR[^{]*?#endif\s*#else\s*)?return\s*\(VertexOut\)POI_NAN\s*;");
        static readonly Regex FurPass = new Regex(@"(?m)^\s*#define[ \t]+POI_PASS_LILFUR\b");

        static PoiyomiTileDiscard() => EditorApplication.projectChanged += ShaderBindings.Clear;

        static string[] PropertyList()
        {
            var names = new string[19];
            names[0] = Enabled; names[1] = AtMax; names[2] = Channel;
            for (int i = 0; i < 16; i++) names[i + 3] = $"_UVTileDissolveAlpha_Row{i / 4}_{i % 4}";
            return names;
        }

        readonly struct Binding : IEquatable<Binding>
        {
            readonly int _id;
            readonly float _constant;
            readonly bool _live;

            internal Binding(int id) { _id = id; _constant = 0f; _live = true; }
            internal Binding(float value) { _id = 0; _constant = value; _live = false; }
            public bool Equals(Binding other) => _id == other._id && _constant == other._constant && _live == other._live;

            internal float Read(Material material, MaterialPropertyBlock block)
            {
                if (!_live) return _constant;
                if (block != null && block.HasFloat(_id)) return block.GetFloat(_id);
                if (block != null && block.HasInteger(_id)) return block.GetInteger(_id);
                return material.HasInteger(_id) ? material.GetInteger(_id) : material.HasProperty(_id) ? material.GetFloat(_id) : float.NaN;
            }
        }

        internal static bool TryRead(Renderer renderer, int slot, Material material, ref MaterialPropertyBlock scratch,
                                     out int channel, out int tiles)
        {
            channel = 0;
            tiles = 0;
            if (!material.HasProperty(EnabledId) || material.shader == null) return false;
            var (rule, bindings) = BindingsFor(material.shader);
            if (bindings == null || bindings == UnlockedBindings && !material.IsKeywordEnabled("DISTORT")) return false;

            MaterialPropertyBlock block = null;
            if (renderer.HasPropertyBlock())
            {
                block = scratch ??= new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block, slot);
                if (block.isEmpty) renderer.GetPropertyBlock(block);
            }
            float enabled = bindings[0].Read(material, block), atMax = bindings[1].Read(material, block);
            if (rule == TileRule.Current ? !(enabled >= .5f && atMax >= .5f) : enabled != 1f || atMax != 1f) return false;
            float uv = bindings[2].Read(material, block);
            if (!(uv >= 0f && uv <= 3f) || uv != (int)uv) return false;
            channel = (int)uv;
            int discarded = 0;
            for (int i = 0; i < 16; i++)
            {
                float amount = bindings[i + 3].Read(material, block);
                if (!float.IsFinite(amount)) return false;
                if (amount > Threshold) discarded |= 1 << i;
            }
            tiles = discarded;
            return discarded != 0;
        }

        static (TileRule rule, Binding[] bindings) BindingsFor(Shader shader)
        {
            if (ShaderBindings.TryGetValue(shader, out var cached)) return cached;
            const string lockedPrefix = "Hidden/Locked/";
            string name = shader.name;
            bool locked = name.StartsWith(lockedPrefix, StringComparison.OrdinalIgnoreCase);
            if (locked) name = name.Substring(lockedPrefix.Length);
            TileRule rule = TileRule.Unknown;
            if (name.StartsWith(".poiyomi/Poiyomi 8.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".poiyomi/Poiyomi 9.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".poiyomi/Old Versions/8.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(".poiyomi/Old Versions/9.", StringComparison.OrdinalIgnoreCase))
                rule = TileRule.Legacy;
            else if (IsCurrentShader(shader, name, locked))
                rule = TileRule.Current;
            var bindings = rule == TileRule.Unknown ? null : locked ? ReadLocked(shader, rule) : UnlockedBindings;
            return ShaderBindings[shader] = (rule, bindings);
        }

        static bool IsCurrentShader(Shader shader, string name, bool locked)
        {
            const string toon = ".poiyomi/Poiyomi Toon", pro = ".poiyomi/Poiyomi Pro";
            if (locked)
                return name.StartsWith(toon + "/", StringComparison.OrdinalIgnoreCase) ||
                       name.StartsWith(pro + "/", StringComparison.OrdinalIgnoreCase);
            if (!name.Equals(toon, StringComparison.OrdinalIgnoreCase) && !name.Equals(pro, StringComparison.OrdinalIgnoreCase))
                return false;
            int label = shader.FindPropertyIndex("shader_master_label");
            return label >= 0 && shader.GetPropertyDescription(label).IndexOf("Poiyomi 11.", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Binding[] ReadLocked(Shader shader, TileRule edition)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return null;
            string source;
            try { source = File.ReadAllText(Path.Combine(Application.dataPath, path.Substring("Assets/".Length))); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (source.IndexOf("UsePass", StringComparison.Ordinal) >= 0 ||
                source.IndexOf("HLSLPROGRAM", StringComparison.Ordinal) >= 0) return null;

            Binding[] result = null;
            foreach (Match pass in Programs.Matches(source))
            {
                string code = pass.Groups["code"].Value;
                if (!Distort.IsMatch(code) || edition == TileRule.Current && FurPass.IsMatch(code)) return null;
                var rule = (edition == TileRule.Current ? CurrentVertexRule : LegacyVertexRule).Match(code);
                if (!rule.Success) return null;
                string vertex = rule.Groups["flags"].Value + rule.Groups["tiles"].Value;
                var bindings = new Binding[PropertyNames.Length];
                for (int i = 0; i < bindings.Length; i++)
                {
                    if (!TryReadBinding(shader, vertex, PropertyNames[i], out bindings[i])) return null;
                    if (result != null && !bindings[i].Equals(result[i])) return null;
                }
                result ??= bindings;
            }
            return result;
        }

        static bool TryReadBinding(Shader shader, string vertex, string property, out Binding binding)
        {
            binding = default;
            var literal = Regex.Match(vertex, @"(?<value>[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)[fF]?\s*/\*\s*" + property + @"\s*\*/");
            if (literal.Success)
            {
                if (!float.TryParse(literal.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                    !float.IsFinite(value)) return false;
                binding = new Binding(value);
                return true;
            }
            var uniform = Regex.Match(vertex, @"\b" + property + @"(?:_[A-Za-z0-9_]+)?\b");
            if (!uniform.Success || shader.FindPropertyIndex(uniform.Value) < 0) return false;
            binding = new Binding(Shader.PropertyToID(uniform.Value));
            return true;
        }

        internal readonly struct TriangleFilter
        {
            readonly ushort[] _tiles;
            readonly int _discarded;
            readonly int _firstTriangle;
            internal readonly bool AllDiscarded;

            internal TriangleFilter(ushort[] tiles, int discarded, int firstTriangle, bool allDiscarded)
            {
                _tiles = tiles;
                _discarded = discarded;
                _firstTriangle = firstTriangle;
                AllDiscarded = allDiscarded;
            }

            internal bool Discards(int triangle) => _tiles != null && (_tiles[triangle - _firstTriangle] & _discarded) != 0;
        }

        internal static ushort Tile(Vector2 uv)
        {
            if (!(uv.x >= 0 && uv.x < 4 && uv.y >= 0 && uv.y < 4)) return 0;
            return (ushort)(1 << ((int)uv.y * 4 + (int)uv.x));
        }
    }
}

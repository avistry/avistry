using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using RenderBlend = UnityEngine.Rendering.BlendMode;

namespace Avistry.Textures
{
    // Reads the installed shader's inspector declarations. It never runs an inspector drawer or action.
    internal static class PoiyomiMaterialOptions
    {
        internal sealed class Snapshot
        {
            internal string shader, sourceShader, versionLabel, renderType, fallback;
            internal bool locked, instancing, doubleSidedGI;
            internal int renderQueue, totalOptions;
            internal string[] keywords;
            internal List<Option> options;
        }

        internal sealed class Choice
        {
            internal string label;
            internal float value;
        }

        internal sealed class Option
        {
            internal string name, label, group, type, editBlocker, tooltip, condition, enableCondition, textureDimension, documentation, requires;
            internal string[] attributes, keywords, actionTypes, vectorComponents;
            internal float? min, max;
            internal bool hidden, animated, animatable, isToggle, hdr, integerInput;
            internal List<Choice> choices;
            internal object value;
            internal float[] scale, offset;
        }

        sealed class Slot
        {
            internal string Name, Label, Group, Reason, Tooltip, Condition, EnableCondition, Documentation, Requires, Preset, SearchText;
            internal string[] Attributes, Keywords, ActionTypes, VectorComponents;
            internal ShaderPropertyType Kind;
            internal ShaderPropertyFlags Flags;
            internal TextureDimension Dimension;
            internal List<Choice> Choices;
            internal bool Hidden, IsToggle, InvertKeyword, KeywordEnum, ThryHdr, IntegerInput, ButtonVector, NoTextureTransform;
            internal bool Animatable = true;
            internal Vector2 Range;

            internal bool Has(ShaderPropertyFlags flag) => (Flags & flag) != 0;
            internal bool Hdr => Has(ShaderPropertyFlags.HDR) || ThryHdr;
        }

        sealed class Schema
        {
            internal Hash128 Revision;
            internal int Count;
            internal string VersionLabel;
            internal readonly List<Slot> Slots = new List<Slot>();
            internal readonly Dictionary<string, Slot> ByName = new Dictionary<string, Slot>(StringComparer.Ordinal);
            internal readonly Dictionary<string, List<Slot>> KeywordOwners = new Dictionary<string, List<Slot>>(StringComparer.Ordinal);
        }

        static readonly Dictionary<Shader, Schema> Cache = new Dictionary<Shader, Schema>();
        static readonly Regex Markup = new Regex(@"</?(?:b|i|u|size|color|align|br)(?:=[^<>]*)?>", RegexOptions.IgnoreCase);
        static readonly Regex Names = new Regex(@"(?<![A-Za-z0-9_])_[A-Za-z0-9_]+");
        static readonly Regex DocsLink = new Regex(@"https://(?:www\.)?poiyomi\.com/[A-Za-z0-9_/.-]+");
        static readonly Regex ActionName = new Regex(@"\btype\s*:\s*([A-Z_]+)\s*,");

        const string UnitySettingsGroup = "Rendering / Unity Material";

        internal static Snapshot Inspect(Material material, string[] terms, int offset, int limit)
        {
            if (!IsPoiyomi(material)) return null;
            Shader shader = material.shader;
            var schema = GetSchema(shader);
            bool locked = IsLocked(material);
            Shader source = FindSourceShader(material, locked);
            string version = source && source != shader ? GetSchema(source).VersionLabel : schema.VersionLabel;
            var snapshot = new Snapshot
            {
                shader = shader.name, sourceShader = source ? source.name : null, versionLabel = version, locked = locked,
                renderQueue = material.renderQueue, renderType = material.GetTag("RenderType", false, ""),
                fallback = material.GetTag("VRCFallback", false, ""), instancing = material.enableInstancing,
                doubleSidedGI = material.doubleSidedGI, keywords = material.shaderKeywords,
                options = new List<Option>(limit),
            };
            string editBlocker = CopyEditBlocker(material, locked);
            foreach (var slot in schema.Slots)
            {
                if (!MatchesTerms(slot.SearchText) || !InPage()) continue;
                var opt = new Option
                {
                    name = slot.Name, label = slot.Label, group = slot.Group, type = TypeName(slot.Kind),
                    tooltip = slot.Tooltip, condition = slot.Condition, documentation = slot.Documentation, requires = slot.Requires,
                    enableCondition = slot.EnableCondition, animatable = slot.Animatable, isToggle = slot.IsToggle,
                    vectorComponents = slot.VectorComponents, hdr = slot.Hdr, integerInput = slot.IntegerInput,
                    hidden = slot.Hidden, attributes = slot.Attributes, keywords = slot.Keywords, actionTypes = slot.ActionTypes,
                    choices = slot.Choices, animated = PoiyomiAnimationSettings.IsMarked(material, slot.Name),
                    editBlocker = editBlocker ?? slot.Reason,
                    value = ReadValue(material, slot),
                };
                if (slot.Kind == ShaderPropertyType.Range)
                {
                    opt.min = slot.Range.x;
                    opt.max = slot.Range.y;
                }
                if (slot.Kind == ShaderPropertyType.Texture)
                {
                    opt.textureDimension = slot.Dimension.ToString();
                    if (!slot.NoTextureTransform)
                    {
                        opt.scale = Pair(material.GetTextureScale(slot.Name));
                        opt.offset = Pair(material.GetTextureOffset(slot.Name));
                    }
                }
                snapshot.options.Add(opt);
            }
            AddUnityOption("render_queue", "Render Queue", "int", () => QueueOverride(material), -1, 5000);
            AddUnityOption("vrc_fallback", "VRChat Fallback", "string", () => snapshot.fallback);
            AddUnityOption("enable_instancing", "Enable GPU Instancing", "bool", () => snapshot.instancing);
            AddUnityOption("double_sided_gi", "Double Sided Global Illumination", "bool", () => snapshot.doubleSidedGI);
            return snapshot;

            bool MatchesTerms(string metadata)
            {
                foreach (string term in terms)
                    if (metadata.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) return false;
                return true;
            }

            bool InPage() => snapshot.totalOptions++ >= offset && snapshot.options.Count < limit;

            void AddUnityOption(string name, string label, string type, Func<object> read, float? min = null, float? max = null)
            {
                if (!MatchesTerms(name + " " + label + " " + UnitySettingsGroup + " " + type) || !InPage()) return;
                snapshot.options.Add(new Option { name = name, label = label, group = UnitySettingsGroup,
                    type = type, value = read(), min = min, max = max, editBlocker = editBlocker });
            }
        }

        static bool IsPoiyomi(Material material) =>
            material != null && material.shader != null && ShaderProfiles.Detect(material.shader) == ShaderFamily.Poiyomi;

        static bool IsLocked(Material m) => MaterialWriter.IsSectionLocked(m) || MaterialWriter.IsPoiyomiLocked(m);

        internal static string CopyEditBlocker(Material material) => CopyEditBlocker(material, IsLocked(material));

        static string CopyEditBlocker(Material material, bool locked)
        {
            if (locked) return "The material uses a locked Poiyomi shader.";
            if (material.parent) return "The material inherits settings from a Unity Material Variant.";
            return null;
        }

        static Shader FindSourceShader(Material material, bool locked)
        {
            Shader shader = material.shader;
            if (!locked) return shader;
            Shader sectionSource = MaterialWriter.SourceShader(shader);
            if (sectionSource && sectionSource != shader) return sectionSource;
            string guid = material.GetTag("OriginalShaderGUID", false, "");
            if (guid.Length != 0)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var found = path.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (found) return found;
            }
            string name = material.GetTag("OriginalShader", false, "");
            return name.Length == 0 ? null : Shader.Find(name);
        }

        static Hash128 Dependency(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return string.IsNullOrEmpty(path) ? default : AssetDatabase.GetAssetDependencyHash(path);
        }

        static Schema GetSchema(Shader shader)
        {
            int count = shader.GetPropertyCount();
            Hash128 revision = Dependency(shader);
            if (Cache.TryGetValue(shader, out var cached) && cached.Count == count && cached.Revision == revision) return cached;
            if (Cache.Count >= 64) Cache.Clear();
            var schema = new Schema { Count = count, Revision = revision };
            var groups = new List<(string name, string label, string requirement, string condition, string docs)>();
            var references = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                string raw = shader.GetPropertyDescription(i);
                int split = raw.IndexOf("--{", StringComparison.Ordinal);
                string label = Markup.Replace(split < 0 ? raw : raw.Substring(0, split), "").Trim();
                if (name == "shader_master_label") schema.VersionLabel = label;
                string metadata = split < 0 ? "" : raw.Substring(split + 2);
                string headerRef = References(metadata).FirstOrDefault();
                string docs = DocsLink.Match(metadata).Value;
                string condition = MetadataValue(metadata, "condition_showS");
                if (ReadGroup(groups, name, label, headerRef, condition, docs))
                {
                    RecordReferences(references, metadata, GroupLabel(groups));
                    continue;
                }

                string[] attributes = shader.GetPropertyAttributes(i);
                ShaderPropertyFlags flags = shader.GetPropertyFlags(i);
                ShaderPropertyType kind = shader.GetPropertyType(i);
                string group = GroupLabel(groups);
                RecordReferences(references, metadata, group);
                if (schema.ByName.TryGetValue(name, out Slot other))
                {
                    other.Reason = "Repeated inspector controls use this property. Use the Poiyomi inspector.";
                    continue;
                }
                var slot = new Slot
                {
                    Name = name, Label = label.Length > 0 ? label : ShaderProfiles.FriendlyName(name, null), Group = group,
                    Attributes = attributes, Kind = kind, Flags = flags,
                    Hidden = (flags & ShaderPropertyFlags.HideInInspector) != 0 || attributes.Any(a => a == "ThryHideInInspector"),
                    Tooltip = MetadataValue(metadata, "tooltip"),
                    Condition = condition ?? groups.Select(g => g.condition).LastOrDefault(c => !string.IsNullOrEmpty(c)),
                    EnableCondition = MetadataValue(metadata, "condition_enable"),
                    Documentation = docs.Length > 0 ? docs : groups.Select(g => g.docs).LastOrDefault(u => !string.IsNullOrEmpty(u)),
                    Requires = groups.Select(g => g.requirement).LastOrDefault(n => !string.IsNullOrEmpty(n) && n != name),
                    Preset = name == "_Mode" || name == "_GrabMode" ? BracketValue(metadata, "on_value_actions") : null,
                    ActionTypes = ActionName.Matches(BracketValue(metadata, "on_value_actions") ?? "")
                        .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToArray(),
                };
                if (kind == ShaderPropertyType.Texture) slot.Dimension = shader.GetPropertyTextureDimension(i);
                if (kind == ShaderPropertyType.Range) slot.Range = shader.GetPropertyRangeLimits(i);
                ReadDrawers(slot);
                if (slot.ActionTypes.Length > 0 && slot.Preset == null)
                    slot.Reason = "This control runs Poiyomi inspector actions. Use the inspector for this setting.";
                else if (slot.Preset == null && (HasKey(metadata, "on_value_actions") || HasKey(metadata, "on_value")))
                    slot.Reason = "This control has unrecognized inspector actions.";
                if (slot.Preset != null && !HasKnownPresetEntries(slot.Preset))
                    slot.Reason = "The rendering preset uses unrecognized inspector actions.";
                schema.Slots.Add(slot);
                schema.ByName.Add(name, slot);
            }
            foreach (var slot in schema.Slots)
            {
                bool referenced = references.TryGetValue(slot.Name, out string group);
                if (referenced && slot.Group.Length == 0) slot.Group = group;
                if ((slot.Flags & (ShaderPropertyFlags.PerRendererData | ShaderPropertyFlags.NonModifiableTextureData)) != 0 ||
                    !slot.Name.StartsWith("_", StringComparison.Ordinal) || (slot.Hidden && !referenced && slot.Preset == null))
                    slot.Reason ??= "This is a hidden or internal shader property.";
                foreach (string keyword in slot.Keywords)
                {
                    if (!shader.keywordSpace.FindKeyword(keyword).isValid)
                    {
                        slot.Reason ??= "The declared inspector keyword is unavailable on this shader.";
                        continue;
                    }
                    if (!schema.KeywordOwners.TryGetValue(keyword, out var owners))
                        schema.KeywordOwners.Add(keyword, owners = new List<Slot>());
                    owners.Add(slot);
                }
                var terms = new[] { slot.Name, slot.Label, slot.Group, slot.Tooltip, slot.Requires, slot.Condition,
                    slot.EnableCondition, slot.Documentation, slot.Reason, TypeName(slot.Kind),
                    slot.Kind == ShaderPropertyType.Texture ? slot.Dimension.ToString() : null };
                slot.SearchText = string.Join("\n", terms.Concat(slot.Attributes).Concat(slot.Keywords).Concat(slot.ActionTypes)
                    .Concat(slot.Choices?.Select(choice => choice.label) ?? Array.Empty<string>()));
            }
            Cache[shader] = schema;
            return schema;
        }

        static string GroupLabel(List<(string name, string label, string requirement, string condition, string docs)> groups) =>
            string.Join(" / ", groups.Select(group => group.label));

        static bool ReadGroup(List<(string name, string label, string requirement, string condition, string docs)> groups,
            string name, string label, string requirement, string condition, string docs)
        {
            foreach (string prefix in new[] { "ss", "s", "g", "m" })
            {
                if (name.StartsWith(prefix + "_start", StringComparison.Ordinal))
                {
                    groups.Add((name, label, requirement, condition, docs));
                    return true;
                }
                if (!name.StartsWith(prefix + "_end", StringComparison.Ordinal)) continue;
                string expected = name.Replace(prefix + "_end", prefix + "_start");
                int match = groups.FindLastIndex(g => g.name == expected);
                if (match < 0) match = groups.FindLastIndex(g => g.name.StartsWith(prefix + "_start", StringComparison.Ordinal));
                if (match >= 0) groups.RemoveRange(match, groups.Count - match);
                return true;
            }
            if (!name.StartsWith("m_", StringComparison.Ordinal)) return false;
            groups.Clear();
            groups.Add((name, label, requirement, condition, docs));
            return true;
        }

        static IEnumerable<string> References(string metadata) =>
            Names.Matches((MetadataValue(metadata, "reference_property") ?? "") + " " +
                (BracketValue(metadata, "reference_properties") ?? ""))
                .Cast<Match>().Select(m => m.Value);

        static void RecordReferences(Dictionary<string, string> references, string metadata, string group)
        {
            foreach (var name in References(metadata))
                if (!references.ContainsKey(name)) references.Add(name, group);
        }

        static int ValueStart(string text, string key)
        {
            var match = Regex.Match(text, @"(?:\{|,)\s*" + key + @"\s*:\s*");
            return match.Success ? match.Index + match.Length : -1;
        }

        static bool HasKey(string text, string key) => ValueStart(text, key) >= 0;

        static string MetadataValue(string text, string key)
        {
            int start = ValueStart(text, key);
            if (start < 0 || start >= text.Length) return null;
            if (text[start] == '(') return BracketValue(text, key, '(', ')');
            string value = Regex.Split(text.Substring(start), @",\s*[A-Za-z_]\w*\s*:|\}", RegexOptions.None)[0].Trim('"', '\'', ' ');
            return value.Length > 320 ? value.Substring(0, 320) : value;
        }

        static string BracketValue(string text, string key, char open = '[', char close = ']')
        {
            int start = ValueStart(text, key);
            if (start < 0 || start >= text.Length || text[start] != open) return null;
            int depth = 1;
            for (int i = start + 1; i < text.Length; i++)
            {
                if (text[i] == open) depth++;
                if (text[i] == close && --depth == 0) return text.Substring(start + 1, i - start - 1);
            }
            return null;
        }

        static void ReadDrawers(Slot slot)
        {
            var keywords = new List<string>();
            slot.NoTextureTransform = slot.Has(ShaderPropertyFlags.NoScaleOffset);
            foreach (string attribute in slot.Attributes)
            {
                int paren = attribute.IndexOf('(');
                string drawer = paren < 0 ? attribute : attribute.Substring(0, paren).TrimEnd();
                string[] args = paren < 0 ? Array.Empty<string>() :
                    attribute.Substring(paren + 1).TrimEnd(')').Split(',').Select(a => a.Trim()).ToArray();
                string first = args.FirstOrDefault();
                switch (drawer)
                {
                    case "Toggle":
                    case "ToggleOff":
                    case "ToggleUI":
                    case "ThryToggle":
                    case "ThryToggleUI":
                        slot.IsToggle = true;
                        if (drawer == "ToggleUI") break;
                        slot.InvertKeyword = drawer == "ToggleOff";
                        if (drawer == "Toggle" || drawer == "ToggleOff")
                            keywords.Add(string.IsNullOrEmpty(first) ? KeywordName(slot.Name, slot.InvertKeyword ? "OFF" : "ON") : first);
                        else
                        {
                            if (args.Length > 0 && (args.Length >= 2 || !bool.TryParse(first, out _)))
                            {
                                keywords.Add(string.IsNullOrEmpty(first) ? KeywordName(slot.Name, "ON") : first);
                                slot.Animatable = false;
                            }
                        }
                        break;
                    case "TextureKeyword":
                        keywords.Add(string.IsNullOrEmpty(first) ? "PROP_" + slot.Name.TrimStart('_').ToUpperInvariant() : first);
                        break;
                    case "Enum":
                    case "ThryWideEnum":
                    case "ThryEnum":
                        slot.Choices = ReadChoices(args);
                        if (slot.Choices.Count == 0) slot.Reason = "The shader uses an unrecognized enum declaration.";
                        break;
                    case "KeywordEnum":
                        slot.KeywordEnum = true;
                        slot.Choices = args.Select((s, i) => new Choice { label = s, value = i }).ToList();
                        keywords.AddRange(args.Select(s => KeywordName(slot.Name, s)));
                        break;
                    case "ThryHDR":
                        slot.ThryHdr = true;
                        break;
                    case "IntRange":
                    case "ThryIntRange":
                    case "ByteSlider":
                    case "ByteBitField":
                        slot.IntegerInput = true;
                        break;
                    case "Vector2":
                    case "Vector3":
                    case "Vector31":
                        slot.VectorComponents = new[] { "X", "Y", "Z", "W" }.Take(drawer == "Vector2" ? 2 : drawer == "Vector3" ? 3 : 4).ToArray();
                        break;
                    case "ButtonVector":
                        slot.ButtonVector = true;
                        goto case "VectorLabel";
                    case "VectorLabel":
                        slot.VectorComponents = args.Where(a => !a.Equals("link", StringComparison.OrdinalIgnoreCase)).Take(4).ToArray();
                        break;
                    case "TextureNoSO":
                        slot.NoTextureTransform = true;
                        break;
                    case "DoNotAnimate":
                    case "ThryStencil":
                        slot.Animatable = false;
                        break;
                    case "ThryShaderOptimizerLockButton":
                        slot.Animatable = false;
                        goto case "PoiPrefabSpawner";
                    case "PoiPrefabSpawner":
                    case "ReadOnly":
                        slot.Reason = "This control belongs to the Poiyomi inspector or optimizer.";
                        break;
                }
            }
            slot.Keywords = keywords.Distinct().ToArray();
        }

        static List<Choice> ReadChoices(string[] args)
        {
            var choices = new List<Choice>();
            if (args.Length == 1)
            {
                var type = CommunityTools.TypeOf(args[0]);
                if (type?.IsEnum == true)
                    foreach (string name in Enum.GetNames(type))
                        choices.Add(new Choice { label = name, value = Convert.ToSingle(Enum.Parse(type, name), CultureInfo.InvariantCulture) });
                return choices;
            }
            if (args.Length % 2 != 0) return choices;
            for (int i = 0; i < args.Length; i += 2)
            {
                if (!TryFloat(args[i + 1], out float value)) { choices.Clear(); break; }
                choices.Add(new Choice { label = args[i], value = value });
            }
            return choices;
        }

        static string KeywordName(string name, string suffix) => (name + "_" + suffix).Replace(' ', '_').ToUpperInvariant();

        static bool Numeric(Slot slot) => slot.Kind == ShaderPropertyType.Float || slot.Kind == ShaderPropertyType.Range || slot.Kind == ShaderPropertyType.Int;

        static float Number(Material material, Slot slot) => slot.Kind == ShaderPropertyType.Int ?
            material.GetInteger(slot.Name) : material.GetFloat(slot.Name);

        static string TypeName(ShaderPropertyType kind) => kind switch
        {
            ShaderPropertyType.Float => "float",
            ShaderPropertyType.Range => "range",
            ShaderPropertyType.Int => "int",
            ShaderPropertyType.Vector => "vector",
            ShaderPropertyType.Color => "color",
            ShaderPropertyType.Texture => "texture",
            _ => "unsupported",
        };

        static float[] Pair(Vector2 v) => new[] { v.x, v.y };

        static object ReadValue(Material material, Slot slot)
        {
            switch (slot.Kind)
            {
                case ShaderPropertyType.Int: return material.GetInteger(slot.Name);
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range: return material.GetFloat(slot.Name);
                case ShaderPropertyType.Color:
                    Color c = material.GetColor(slot.Name);
                    return new[] { c.r, c.g, c.b, c.a };
                case ShaderPropertyType.Vector:
                    Vector4 v = material.GetVector(slot.Name);
                    return new[] { v.x, v.y, v.z, v.w };
                case ShaderPropertyType.Texture:
                    var texture = material.GetTexture(slot.Name);
                    if (!texture) return null;
                    string path = AssetDatabase.GetAssetPath(texture);
                    return string.IsNullOrEmpty(path) ? null : path;
                default: return null;
            }
        }

        internal sealed class Change
        {
            internal string Name;
            internal float NumericValue;
            internal Action<Material> Apply;
            internal Func<Material, object> Read;
        }

        internal sealed class Patch
        {
            readonly Material _original;
            readonly Shader _shader;
            readonly Hash128 _shaderRevision;
            readonly string _originalState;
            readonly (Texture texture, Hash128 revision)[] _textures;
            readonly List<Change> _steps;
            readonly List<Dictionary<string, object>> _description;

            internal Patch(Material original, IEnumerable<Texture> textures, List<Change> steps, List<Dictionary<string, object>> description)
            {
                _original = original;
                _shader = original.shader;
                _shaderRevision = Dependency(_shader);
                _originalState = EditorJsonUtility.ToJson(original);
                _textures = textures.Where(t => t != null).Distinct().Select(t => (t, Dependency(t))).ToArray();
                _steps = steps;
                _description = description;
            }

            internal List<Dictionary<string, object>> Describe() => _description;

            internal bool DependenciesMatch() => _shader && _shaderRevision == Dependency(_shader) &&
                _textures.All(x => x.texture && Dependency(x.texture) == x.revision);

            internal bool Matches(Material original) => original && original == _original && original.shader == _shader &&
                DependenciesMatch() && CopyEditBlocker(original) == null && _originalState == EditorJsonUtility.ToJson(original);

            internal void Apply(Material copy)
            {
                if (!copy || copy == _original || copy.shader != _shader || !Matches(_original))
                    throw new InvalidOperationException("The Poiyomi settings changed before they could be applied to a copy.");
                foreach (var step in _steps) step.Apply(copy);
            }
        }

        internal static bool TryPrepare(Material material, IDictionary changes, out Patch patch, out string error)
        {
            patch = null;
            if (!IsPoiyomi(material)) return Fail("Choose a Poiyomi material.", out error);
            string editBlocker = CopyEditBlocker(material);
            if (editBlocker != null) return Fail(editBlocker, out error);
            if (changes == null || changes.Count == 0 || changes.Count > 32)
                return Fail("Supply between 1 and 32 setting names and values.", out error);

            var schema = GetSchema(material.shader);
            var steps = new List<Change>();
            var names = new HashSet<string>();
            var keywords = new HashSet<string>();
            var dependencies = new List<Texture>();
            bool changesPreset = false;
            foreach (DictionaryEntry pair in changes)
            {
                if (!(pair.Key is string name) || string.IsNullOrEmpty(name))
                    return Fail("Use the exact shader property names as setting keys.", out error);
                if (TryUnitySetting(name, pair.Value, out string unityError, out Change unityChange))
                {
                    if (unityChange == null) return Fail(name + ": " + unityError, out error);
                    if (!Add(unityChange)) return Fail(name + ": this setting is written by another change.", out error);
                    continue;
                }
                if (!schema.ByName.TryGetValue(name, out Slot slot))
                    return Fail(name + ": this shader does not declare that setting.", out error);
                if (slot.Reason != null) return Fail(name + ": " + slot.Reason, out error);
                var edits = new List<Change>();
                if (!TryPropertyEdits(material, slot, pair.Value, edits, dependencies, out string reason))
                    return Fail(name + ": " + reason, out error);
                foreach (var edit in edits)
                    if (!Add(edit)) return Fail(edit.Name + ": this setting is written by another change.", out error);
                keywords.UnionWith(slot.Keywords);
                if (slot.Preset == null) continue;

                var presetEdits = new List<Change>();
                if (!TryPresetEdits(schema, slot.Preset, edits[0].NumericValue, presetEdits))
                    return Fail(name + ": this preset requires unsupported inspector actions.", out error);
                foreach (var edit in presetEdits)
                {
                    if (!Add(edit)) return Fail(edit.Name + ": this setting is written by another change.", out error);
                    if (schema.ByName.TryGetValue(edit.Name, out var affected)) keywords.UnionWith(affected.Keywords);
                }
                changesPreset = true;
            }

            var trial = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                foreach (var step in steps) step.Apply(trial);
                if (changesPreset && TryMatchingFallback(trial, out string fallback))
                {
                    if (!Add(TagEdit("vrc_fallback", "VRCFallback", fallback)))
                        return Fail("Set the VRChat fallback in a separate request after a rendering preset.", out error);
                    steps[steps.Count - 1].Apply(trial);
                }
                foreach (string keyword in keywords.OrderBy(k => k, StringComparer.Ordinal))
                {
                    LocalKeyword local = material.shader.keywordSpace.FindKeyword(keyword);
                    if (!local.isValid) return Fail(keyword + ": this shader does not declare the inspector keyword.", out error);
                    bool enabled = schema.KeywordOwners[keyword].Any(slot => KeywordEnabled(trial, slot, keyword));
                    var edit = new Change { Name = "keyword:" + keyword,
                        Apply = m => m.SetKeyword(local, enabled), Read = m => m.IsKeywordEnabled(local) };
                    steps.Add(edit);
                    edit.Apply(trial);
                }
                var description = new List<Dictionary<string, object>>();
                foreach (var step in steps)
                {
                    object before = step.Read(material), after = step.Read(trial);
                    if (Same(before, after)) continue;
                    description.Add(new Dictionary<string, object> { ["property"] = step.Name, ["before"] = before, ["after"] = after });
                }
                if (description.Count == 0) return Fail("The material already has those settings.", out error);
                patch = new Patch(material, dependencies, steps, description);
                error = null;
                return true;
            }
            finally { Object.DestroyImmediate(trial); }

            bool Add(Change edit)
            {
                if (!names.Add(edit.Name)) return false;
                steps.Add(edit);
                return true;
            }
        }

        static bool Same(object a, object b) =>
            a is float[] left && b is float[] right ? left.SequenceEqual(right) : Equals(a, b);

        static bool KeywordEnabled(Material material, Slot slot, string keyword)
        {
            if (slot.Kind == ShaderPropertyType.Texture) return material.GetTexture(slot.Name) != null;
            if (!Numeric(slot)) return false;
            float value = Number(material, slot);
            if (slot.KeywordEnum)
                return value >= 0 && value < slot.Keywords.Length && slot.Keywords[(int)value] == keyword;
            return (Mathf.Abs(value) > .001f) != slot.InvertKeyword;
        }

        static bool TryUnitySetting(string name, object value, out string error, out Change change)
        {
            change = null;
            error = null;
            switch (name)
            {
                case "render_queue":
                    if (TryInt(value, out int queue) && queue >= -1 && queue <= 5000)
                        change = QueueEdit(queue);
                    else error = "Use an integer from -1 (shader default) through 5000.";
                    return true;
                case "vrc_fallback":
                    if (value is string fallback && IsFallback(fallback))
                        change = TagEdit(name, "VRCFallback", fallback == "None" ? "" : fallback);
                    else error = "Use a documented VRChat fallback tag such as Toon, ToonCutoutDoubleSided, Hidden or None.";
                    return true;
                case "enable_instancing":
                case "double_sided_gi":
                    if (TryBool(value, out bool on))
                    {
                        change = name == "enable_instancing"
                            ? new Change { Name = name, Apply = m => m.enableInstancing = on, Read = m => m.enableInstancing }
                            : new Change { Name = name, Apply = m => m.doubleSidedGI = on, Read = m => m.doubleSidedGI };
                    }
                    else error = "Use true or false.";
                    return true;
                default: return false;
            }
        }

        static Change QueueEdit(int queue) => new Change
        {
            Name = "render_queue", Apply = m => m.renderQueue = queue, Read = m => QueueOverride(m),
        };

        static int QueueOverride(Material material)
        {
            using var serialized = new SerializedObject(material);
            return serialized.FindProperty("m_CustomRenderQueue")?.intValue ?? material.renderQueue;
        }

        static Change TagEdit(string name, string tag, string value) => new Change
        {
            Name = name, Apply = m => m.SetOverrideTag(tag, value), Read = m => m.GetTag(tag, false, ""),
        };

        static readonly string[] FallbackShaders = { "Standard", "Toon", "Unlit", "VertexLit", "Particle", "Sprite", "Matcap", "MobileToon" };
        static readonly string[] FallbackModes = { "", "Cutout", "Fade", "Transparent" };

        static string FallbackShader(string value)
        {
            foreach (string shader in FallbackShaders)
                foreach (string mode in FallbackModes)
                    if (value == shader + mode || value == shader + mode + "DoubleSided") return shader;
            return null;
        }

        static bool IsFallback(string value) =>
            value == "" || value == "None" || value == "Hidden" || value == "toonstandard" || value == "toonstandardoutline" ||
            FallbackShader(value) != null;

        static bool TryMatchingFallback(Material material, out string matched)
        {
            string current = material.GetTag("VRCFallback", false, "");
            string shader = FallbackShader(current);
            matched = current;
            if (shader == null) return false;
            string renderType = material.GetTag("RenderType", false, "");
            float source = RenderNumber(material, "_SrcBlend", (int)RenderBlend.One);
            bool blended = source != (int)RenderBlend.One || RenderNumber(material, "_DstBlend", (int)RenderBlend.Zero) != (int)RenderBlend.Zero;
            string mode = "";
            if (renderType == "Transparent" || (renderType == "TransparentCutout" && blended))
                mode = source == (int)RenderBlend.SrcAlpha ? "Fade" : "Transparent";
            else if (renderType == "TransparentCutout") mode = "Cutout";
            bool doubleSided = RenderNumber(material, "_Cull", (int)CullMode.Back) == (int)CullMode.Off;
            matched = shader + mode + (doubleSided ? "DoubleSided" : "");
            return current != matched;
        }

        static float RenderNumber(Material material, string name, float fallback)
        {
            int index = material.shader.FindPropertyIndex(name);
            if (index < 0) return fallback;
            return material.shader.GetPropertyType(index) == ShaderPropertyType.Int ? material.GetInteger(name) : material.GetFloat(name);
        }

        static Change NumberEdit(Slot slot, float value, int integer = 0)
        {
            return slot.Kind == ShaderPropertyType.Int
                ? new Change { Name = slot.Name, NumericValue = integer, Apply = m => m.SetInteger(slot.Name, integer), Read = m => m.GetInteger(slot.Name) }
                : new Change { Name = slot.Name, NumericValue = value, Apply = m => m.SetFloat(slot.Name, value), Read = m => m.GetFloat(slot.Name) };
        }

        static bool TryNumberEdit(Slot slot, object value, out Change edit)
        {
            edit = null;
            if (value is string label && slot.Choices != null)
            {
                var choice = slot.Choices.FirstOrDefault(x => string.Equals(x.label, label.Trim(), StringComparison.OrdinalIgnoreCase));
                if (choice != null) value = choice.value;
            }
            if (slot.IsToggle)
            {
                if (!TryBool(value, out bool enabled)) return false;
                value = enabled ? 1 : 0;
            }
            if (!TryFloat(value, out float numeric)) return false;
            if (slot.Choices != null && !slot.Choices.Any(choice => choice.value == numeric)) return false;
            if (slot.Kind == ShaderPropertyType.Range && (numeric < slot.Range.x || numeric > slot.Range.y)) return false;
            if (slot.IntegerInput && !TryInt(value, out _)) return false;
            if (slot.Kind == ShaderPropertyType.Int)
            {
                if (!TryInt(value, out int integer)) return false;
                edit = NumberEdit(slot, numeric, integer);
                return true;
            }
            edit = NumberEdit(slot, numeric);
            return true;
        }

        static bool TryPropertyEdits(Material original, Slot slot, object value, List<Change> edits, List<Texture> dependencies, out string error)
        {
            error = null;
            if (Numeric(slot))
            {
                if (!TryNumberEdit(slot, value, out var numeric))
                    return Fail("Use a supported number, enum label, or boolean from the declared options.", out error);
                edits.Add(numeric);
                return true;
            }
            switch (slot.Kind)
            {
                case ShaderPropertyType.Vector:
                    if (!TryVector(original, slot, value, out var vector)) return Fail("Use finite vector components matching the declared control. Vector buttons use 0 or 1.", out error);
                    edits.Add(new Change { Name = slot.Name,
                        Apply = m => m.SetVector(slot.Name, vector),
                        Read = m => ReadValue(m, slot) });
                    return true;
                case ShaderPropertyType.Color:
                    if (!TryColor(slot, value, out Color colour)) return Fail("Use an RGBA array or a hexadecimal colour.", out error);
                    edits.Add(new Change { Name = slot.Name, Apply = m => m.SetColor(slot.Name, colour), Read = m => ReadValue(m, slot) });
                    return true;
                case ShaderPropertyType.Texture:
                    return TryTextureEdits(original, slot, value, edits, dependencies, out error);
                default: return Fail("This shader property type cannot be changed here.", out error);
            }
        }

        static bool TryVector(Material original, Slot slot, object value, out Vector4 vector)
        {
            vector = original.GetVector(slot.Name);
            int visible = slot.VectorComponents?.Length ?? 4;
            if (!TryComponents(value, 4, out var components) &&
                (visible == 0 || !TryComponents(value, visible, out components))) return false;
            for (int i = 0; i < components.Length; i++)
            {
                if (slot.ButtonVector && components[i] != 0 && components[i] != 1) return false;
                vector[i] = components[i];
            }
            if (slot.ButtonVector)
                for (int i = 0; i < visible; i++)
                    if (slot.VectorComponents[i].Equals("NA", StringComparison.OrdinalIgnoreCase)) vector[i] = 0;
            return true;
        }

        static bool TryColor(Slot slot, object value, out Color colour)
        {
            colour = default;
            if (value is string code && code.StartsWith("#", StringComparison.Ordinal))
                return ColorUtility.TryParseHtmlString(code, out colour);
            if (TryComponents(value, 4, out var rgba))
                colour = new Color(rgba[0], rgba[1], rgba[2], rgba[3]);
            else if (TryComponents(value, 3, out var rgb))
                colour = new Color(rgb[0], rgb[1], rgb[2], 1f);
            else return false;
            return colour.a >= 0f && colour.a <= 1f && colour.r >= 0f && colour.g >= 0f && colour.b >= 0f &&
                (slot.Hdr || (colour.r <= 1f && colour.g <= 1f && colour.b <= 1f));
        }

        static bool TryTextureEdits(Material original, Slot slot, object value, List<Change> edits, List<Texture> dependencies, out string error)
        {
            error = null;
            bool setAsset = true;
            object asset = value;
            if (value is IDictionary pair)
            {
                if (pair.Count == 0) return Fail("Supply an asset, scale, or offset.", out error);
                foreach (DictionaryEntry field in pair)
                    if (!(field.Key is string key) || (key != "asset" && key != "scale" && key != "offset"))
                        return Fail("Texture fields are asset, scale, and offset.", out error);
                setAsset = pair.Contains("asset");
                asset = pair["asset"];
                foreach (string key in new[] { "scale", "offset" })
                {
                    if (!pair.Contains(key)) continue;
                    if (slot.NoTextureTransform) return Fail("This texture has no tiling or offset control.", out error);
                    if (!TryComponents(pair[key], 2, out var xy)) return Fail("Supply two finite texture " + key + " components.", out error);
                    Vector2 next = new Vector2(xy[0], xy[1]);
                    edits.Add(key == "scale"
                        ? new Change { Name = slot.Name + ".scale", Apply = m => m.SetTextureScale(slot.Name, next), Read = m => Pair(m.GetTextureScale(slot.Name)) }
                        : new Change { Name = slot.Name + ".offset", Apply = m => m.SetTextureOffset(slot.Name, next), Read = m => Pair(m.GetTextureOffset(slot.Name)) });
                }
            }

            Texture previous = original.GetTexture(slot.Name);
            if (previous != null) dependencies.Add(previous);
            if (!setAsset) return true;

            Texture texture = null;
            if (asset != null)
            {
                if (!(asset is string path) || !LocalTexturePath(path))
                    return Fail("Choose an existing project texture by its Assets/ path, or use null to clear it.", out error);
                texture = AssetDatabase.LoadAssetAtPath<Texture>(path);
                if (!texture || (slot.Dimension != TextureDimension.Any && texture.dimension != slot.Dimension))
                    return Fail("The texture is missing or does not match dimension " + slot.Dimension + ".", out error);
                dependencies.Add(texture);
            }
            edits.Add(new Change { Name = slot.Name, Apply = m => m.SetTexture(slot.Name, texture), Read = m =>
            {
                var assigned = m.GetTexture(slot.Name);
                return !assigned ? null : ReadValue(m, slot) ?? "(in-memory texture)";
            } });
            return true;
        }

        static bool LocalTexturePath(string path)
        {
            if (path.Length > 512 || !path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("\\") || path.Contains(":")) return false;
            return path.Split('/').All(p => p.Length != 0 && p != "." && p != "..");
        }

        static bool TryComponents(object raw, int count, out float[] values)
        {
            values = null;
            if (!(raw is IList items) || items.Count != count) return false;
            values = new float[count];
            for (int i = 0; i < count; i++)
                if (!TryFloat(items[i], out values[i])) return false;
            return true;
        }

        static bool TryBool(object raw, out bool value)
        {
            if (raw is bool boolean) { value = boolean; return true; }
            if (raw is string label && bool.TryParse(label, out value)) return true;
            if (TryNumber(raw, out double numeric) && (numeric == 0d || numeric == 1d)) { value = numeric == 1d; return true; }
            value = false;
            return false;
        }

        static bool TryNumber(object raw, out double value)
        {
            if (raw is string text)
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                    !double.IsNaN(value) && !double.IsInfinity(value);
            if (raw is float || raw is double || raw is decimal || raw is long || raw is int || raw is uint || raw is ulong || raw is byte || raw is short)
            {
                value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return !double.IsInfinity(value) && !double.IsNaN(value);
            }
            value = 0;
            return false;
        }

        static bool TryInt(object raw, out int value)
        {
            value = 0;
            if (!TryNumber(raw, out double number) || number < int.MinValue || number > int.MaxValue || number != Math.Truncate(number)) return false;
            value = (int)number;
            return true;
        }

        static bool TryFloat(object raw, out float value)
        {
            value = 0;
            if (!TryNumber(raw, out double number) || number < -float.MaxValue || number > float.MaxValue) return false;
            value = (float)number;
            return true;
        }

        // Only the rendering presets' declared material-local settings can be replayed. An unrecognized action
        // invalidates the entire preset, rather than silently applying just one part of it.
        static readonly Regex PresetItem = new Regex(@"\{\s*value\s*:\s*([^,{}]+)\s*,\s*actions\s*:\s*\[([^\[\]]+)\]\s*\}");
        static readonly Regex PresetAction = new Regex(@"\{\s*type\s*:\s*SET_PROPERTY\s*,\s*data\s*:\s*([A-Za-z0-9_]+)\s*=\s*([^,{}]+)\s*\}");
        static readonly HashSet<string> PresetProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "_AlphaForceOpaque", "_AlphaPremultiply", "_AlphaSharpenedA2C", "_AlphaToCoverage", "_Cutoff", "_Cull", "_ZTest", "_ZWrite",
            "_BlendOp", "_BlendOpAlpha", "_SrcBlend", "_SrcBlendAlpha", "_DstBlend", "_DstBlendAlpha",
            "_AddSrcBlend", "_AddSrcBlendAlpha", "_AddDstBlend", "_AddDstBlendAlpha",
            "_OutlineBlendOp", "_OutlineBlendOpAlpha", "_OutlineSrcBlend", "_OutlineSrcBlendAlpha", "_OutlineDstBlend", "_OutlineDstBlendAlpha",
            "_GrabSrcBlend", "_GrabDstBlend",
        };

        static bool CompleteMatches(string text, MatchCollection matches)
        {
            if (matches.Count == 0) return false;
            int end = 0;
            foreach (Match match in matches)
            {
                if (text.Substring(end, match.Index - end).Trim().Trim(',').Trim().Length != 0) return false;
                end = match.Index + match.Length;
            }
            return text.Substring(end).Trim().Trim(',').Trim().Length == 0;
        }

        static bool HasKnownPresetEntries(string text)
        {
            var entries = PresetItem.Matches(text);
            if (!CompleteMatches(text, entries)) return false;
            foreach (Match entry in entries)
            {
                if (!TryFloat(entry.Groups[1].Value, out _)) return false;
                string actions = entry.Groups[2].Value;
                var matches = PresetAction.Matches(actions);
                if (!CompleteMatches(actions, matches)) return false;
                foreach (Match action in matches)
                {
                    string name = action.Groups[1].Value, value = action.Groups[2].Value.Trim();
                    if (name == "render_queue")
                    {
                        if (!TryInt(value, out int queue) || queue < 0 || queue > 5000) return false;
                    }
                    else if (name == "render_type")
                    {
                        if (value != "Opaque" && value != "TransparentCutout" && value != "Transparent") return false;
                    }
                    else if (!PresetProperties.Contains(name) || !TryFloat(value, out _)) return false;
                }
            }
            return true;
        }

        static bool TryPresetEdits(Schema schema, string text, float selectedValue, List<Change> edits)
        {
            if (!HasKnownPresetEntries(text)) return false;
            string selected = null;
            foreach (Match entry in PresetItem.Matches(text))
                if (TryFloat(entry.Groups[1].Value, out float number) && number == selectedValue)
                {
                    if (selected != null) return false;
                    selected = entry.Groups[2].Value;
                }
            if (selected == null) return false;
            foreach (Match action in PresetAction.Matches(selected))
            {
                string name = action.Groups[1].Value, value = action.Groups[2].Value.Trim();
                if (name == "render_queue")
                {
                    if (!TryInt(value, out int queue)) return false;
                    edits.Add(QueueEdit(queue));
                }
                else if (name == "render_type") edits.Add(TagEdit("render_type", "RenderType", value));
                else
                {
                    if (!schema.ByName.TryGetValue(name, out var slot) || !Numeric(slot) || !TryFloat(value, out float floats)) return false;
                    int integer = 0;
                    if (slot.Kind == ShaderPropertyType.Int && !TryInt(value, out integer)) return false;
                    edits.Add(NumberEdit(slot, floats, integer));
                }
            }
            return true;
        }

        static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const string PoiyomiMaterialKind = "set_poiyomi_options";
        const int MaxPoiyomiChanges = 32;

        sealed class PoiyomiMaterialChange
        {
            public Transform root;
            public Renderer renderer;
            public string rendererId;
            public int slot;
            public Material original;
            public Shader shader;
            public bool shaderDefaults;
            public Hash128 originalRevision, shaderRevision;
            public PoiyomiMaterialOptions.Patch patch;
            public Dictionary<string, object> defaultOptions;
        }

        static AgentResult ReadPoiyomiOptions(AgentArgs args)
        {
            string kind = string.IsNullOrWhiteSpace(args.kind) ? "material" : args.kind.Trim();
            if (kind == "guide") return PoiyomiPage(args, kind, PoiyomiGuide());
            if (kind == "shaders")
            {
                var shaders = ShaderUtil.GetAllShaderInfo().Select(item => item.name)
                    .Where(IsPoiyomiVariantName).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal);
                return PoiyomiPage(args, kind, shaders.Select(n =>
                    D(("shader", n), ("android_allowed", PerfAndroid.AllowsShader(n)))));
            }
            if (kind == "defaults")
            {
                var shader = FindPoiyomiVariant(args.shader);
                if (!shader) return PoiShaderMissing(args.action);
                var defaults = new Material(shader);
                try { return ReadPoiyomiMaterial(args, defaults, kind); }
                finally { Object.DestroyImmediate(defaults); }
            }
            if (kind != "material") return Invalid(args.action, "Choose kind: material, shaders, defaults or guide.");
            if (!TryPoiyomiTarget(args, CurrentRoot(), out var target, out var fail)) return fail;
            return ReadPoiyomiMaterial(args, target.original, kind, target);
        }

        static AgentResult ReadPoiyomiMaterial(AgentArgs args, Material material, string kind, PoiyomiMaterialChange target = null)
        {
            if (ShaderProfiles.Detect(material.shader) != ShaderFamily.Poiyomi)
                return Fail(args.action, AgentResult.Codes.Unsupported, "That slot does not use a Poiyomi shader.", PoiOptionsHint);
            var (offset, limit) = PoiyomiPageBounds(args);
            var schema = PoiyomiMaterialOptions.Inspect(material, PoiyomiSearchTerms(args), offset, limit);
            var page = schema.options.Select(option => (object)D(
                ("property", option.name), ("label", option.label), ("group", option.group), ("type", option.type),
                ("value", option.value), ("min", option.min), ("max", option.max),
                ("choices", option.choices?.Select(value => (object)D(("label", value.label), ("value", value.value))).ToList()),
                ("attributes", option.attributes), ("declared_keywords", option.keywords), ("hidden", option.hidden),
                ("writable", option.editBlocker == null && !schema.locked), ("edit_blocker", option.editBlocker),
                ("condition", option.condition), ("enable_condition", option.enableCondition),
                ("tooltip", option.tooltip), ("documentation", option.documentation),
                ("requires", option.requires), ("action_types", option.actionTypes),
                ("texture_dimension", option.textureDimension), ("scale", option.scale), ("offset", option.offset),
                ("animated", option.animated), ("animatable", option.animatable), ("toggle", option.isToggle),
                ("hdr", option.hdr), ("integer_input", option.integerInput), ("vector_components", option.vectorComponents))).ToList();
            var extras = D(("shader", schema.shader), ("source_shader", schema.sourceShader), ("version_label", schema.versionLabel),
                ("locked", schema.locked), ("render_queue", schema.renderQueue), ("render_type", schema.renderType),
                ("fallback", schema.fallback), ("instancing", schema.instancing), ("double_sided_gi", schema.doubleSidedGI),
                ("keywords", schema.keywords),
                ("active_build_target", EditorUserBuildSettings.activeBuildTarget.ToString()),
                ("android_allowed", PerfAndroid.AllowsShader(schema.shader)),
                ("android_check", PerfAndroid.HasSdkShaderList ? "sdk_shader_allowlist" : "mobile_shader_prefix"),
                ("edit_hint", "Use set_poiyomi_options with exact property names to request a copy. Use kind guide for workflow and platform guidance."));
            if (target != null)
            {
                extras["avatar_id"] = SceneObjectId(target.root);
                extras["part_id"] = target.rendererId;
                extras["material_slot"] = target.slot;
                extras["material"] = material.name;
            }
            return PoiyomiPageResult(args, kind, offset, schema.totalOptions, page, extras);
        }

        static string[] PoiyomiSearchTerms(AgentArgs args) =>
            args.query?.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

        static (int offset, int limit) PoiyomiPageBounds(AgentArgs args) =>
            (Math.Max(0, args.offset ?? 0), Math.Clamp(args.max ?? 32, 1, MaxAvatarInspectionRows));

        static AgentResult PoiyomiPage(AgentArgs args, string kind, IEnumerable<Dictionary<string, object>> rows)
        {
            var terms = PoiyomiSearchTerms(args);
            var matches = rows.Where(row => terms.All(term => row.Values.Any(value => MatchesPoiyomiSearch(value, term)))).ToList();
            var (offset, limit) = PoiyomiPageBounds(args);
            return PoiyomiPageResult(args, kind, offset, matches.Count, matches.Skip(offset).Take(limit).Cast<object>().ToList());
        }

        static AgentResult PoiyomiPageResult(AgentArgs args, string kind, int offset, int total, List<object> page,
            Dictionary<string, object> data = null)
        {
            data ??= D();
            data["kind"] = kind;
            data["installed_version"] = CommunityTools.VersionOf(CommunityTools.Poiyomi);
            data["offset"] = offset;
            data["total"] = total;
            data["next_offset"] = offset < total && total - offset > page.Count ? (object)(offset + page.Count) : null;
            data["rows"] = page;
            return AgentResult.Ok(args.action, data);
        }

        static bool MatchesPoiyomiSearch(object value, string term)
        {
            if (value is string text) return text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
            if (value is Dictionary<string, object> map) return map.Values.Any(item => MatchesPoiyomiSearch(item, term));
            if (value is IEnumerable<object> items) return items.Any(item => MatchesPoiyomiSearch(item, term));
            return false;
        }

        static bool IsPoiyomiVariantName(string name) => !string.IsNullOrEmpty(name)
            && !name.StartsWith("Hidden/", StringComparison.OrdinalIgnoreCase)
            && name.IndexOf("poiyomi", StringComparison.OrdinalIgnoreCase) >= 0;

        static Shader FindPoiyomiVariant(string name)
        {
            if (!IsPoiyomiVariantName(name)) return null;
            var shader = Shader.Find(name);
            return shader && ShaderProfiles.Detect(shader) == ShaderFamily.Poiyomi ? shader : null;
        }

        const string PoiOptionsHint = "Read poiyomi_options with kind shaders or defaults, or use avatar_inspect to find a renderer ID and material slot.";

        static AgentResult PoiShaderMissing(string action) =>
            Fail(action, AgentResult.Codes.NotFound, "Choose an exact installed Poiyomi shader name.", PoiOptionsHint);

        static bool TryPoiyomiTarget(AgentArgs args, Transform root, out PoiyomiMaterialChange target, out AgentResult fail)
        {
            target = null;
            fail = null;
            if (!IsRegularSceneObject(root) || (!string.IsNullOrEmpty(args.avatarId) && args.avatarId != SceneObjectId(root)))
                fail = Fail(args.action, AgentResult.Codes.NoTarget, "Choose the same avatar in an open scene.", AvatarLookupHint);
            else if (!args.materialSlot.HasValue || args.materialSlot.Value < 0 || string.IsNullOrWhiteSpace(args.partId))
                fail = Invalid(args.action, "Provide part_id and the zero-based material_slot from avatar_inspect.");
            else
            {
                var renderer = ResolveSceneRendererId(root, args.partId);
                var materials = renderer ? renderer.sharedMaterials : Array.Empty<Material>();
                int slot = args.materialSlot.Value;
                if (slot < materials.Length && materials[slot] && materials[slot].shader)
                {
                    target = new PoiyomiMaterialChange
                    {
                        root = root, renderer = renderer, rendererId = args.partId, slot = slot, original = materials[slot],
                    };
                    return true;
                }
                fail = Fail(args.action, AgentResult.Codes.NotFound, "That renderer slot has no material available on this avatar.", AvatarLookupHint);
            }
            return false;
        }

        static AgentResult RequestPoiyomiMaterial(Transform root, AgentArgs args)
        {
            if (!TryPoiyomiTarget(args, root, out var target, out var fail)) return fail;
            bool defaults = args.mode == "shader_defaults";
            if ((!string.IsNullOrEmpty(args.mode) && !defaults) || defaults != !string.IsNullOrWhiteSpace(args.shader))
                return Invalid(args.action, "To switch variants, provide an exact shader and mode shader_defaults together.");
            int changes = args.shaderOptions?.Count ?? 0;
            if (changes > MaxPoiyomiChanges || (changes == 0 && !defaults))
                return Invalid(args.action, $"Provide 1 to {MaxPoiyomiChanges} options by exact property name, or select shader_defaults.");

            var protectedEdit = PoiyomiHandsOff(args.action, target);
            if (protectedEdit != null) return protectedEdit;

            var shader = defaults ? FindPoiyomiVariant(args.shader) : target.original.shader;
            if (defaults && !shader) return PoiShaderMissing(args.action);
            if (!defaults && ShaderProfiles.Detect(shader) != ShaderFamily.Poiyomi)
                return Fail(args.action, AgentResult.Codes.Unsupported, "That slot does not use a Poiyomi shader.", PoiOptionsHint);
            string editBlocker = defaults ? null : PoiyomiMaterialOptions.CopyEditBlocker(target.original);
            if (editBlocker != null)
                return Fail(args.action, AgentResult.Codes.ReadOnly, editBlocker, "Use a standalone, unlocked working material for option edits.");

            target.shader = shader;
            target.shaderDefaults = defaults;
            target.defaultOptions = defaults && changes != 0 ? args.shaderOptions : null;
            target.originalRevision = PoiMaterialRevision(target.original);
            target.shaderRevision = PoiShaderRevision(shader);
            var template = defaults ? new Material(shader) : target.original;
            try
            {
                if (changes != 0 && !PoiyomiMaterialOptions.TryPrepare(template, args.shaderOptions, out target.patch, out string error))
                    return Invalid(args.action, error);
            }
            finally { if (defaults) Object.DestroyImmediate(template); }

            var description = target.patch?.Describe() ?? new List<Dictionary<string, object>>();
            var data = D(("renderer", InspectionPath(root, target.renderer.transform)), ("part_id", target.rendererId),
                ("material_slot", target.slot), ("material", target.original.name),
                ("shader_before", target.original.shader.name), ("shader_after", shader.name),
                ("starts_from_shader_defaults", defaults), ("android_allowed", PerfAndroid.AllowsShader(shader.name)),
                ("changes", description.Select(row => (object)new Dictionary<string, object>(row)).ToList()));
            if (args.planOnly == true) return AgentResult.Ok(args.action, data);
            if (!TakeWriteSlot()) return TooFast(args.action);
            var detail = Say("Renderer {0}, material slot {1}. Ctrl+Z restores the slot. The new material file stays in the project.",
                target.renderer.name, target.slot);
            var tail = detail;
            if (defaults)
            {
                var variant = Say("The new material starts with the defaults for {0}, plus the requested changes.", shader.name);
                tail.Then(variant);
                tail = variant;
            }
            if (description.Count != 0)
            {
                const int shown = 6;
                var requested = description.OrderBy(row => args.shaderOptions.ContainsKey((string)row["property"]) ? 0 : 1);
                string values = string.Join("; ", requested.Take(shown).Select(row =>
                    (string)row["property"] + " " + PoiyomiReviewValue(row["before"]) + " → " + PoiyomiReviewValue(row["after"])));
                var summary = Say("Changes include {0}.", values);
                tail.Then(summary);
                if (description.Count > shown) summary.Then(Say("{0} more values will change.", description.Count - shown));
            }
            return BeginRequest(new PendingWork { kind = PoiyomiMaterialKind, poiyomiMaterial = target },
                Say("Your AI helper asks to use a new Poiyomi material on {0}.", root.name), detail, data: data);
        }

        static string PoiyomiReviewValue(object value)
        {
            if (value == null) return "—";
            if (value is string name) return Clip(Scrub(name));
            if (value is IEnumerable array) return "[" + string.Join(", ", array.Cast<object>().Select(PoiyomiReviewValue)) + "]";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        static AgentResult PoiyomiHandsOff(string action, PoiyomiMaterialChange target)
        {
            var fail = SceneEditHandsOff(new ScenePartChange
            {
                action = action, root = target.root, part = target.renderer.transform, renderer = target.renderer,
            }, null);
            if (fail != null) fail.action = action;
            return fail;
        }

        static Hash128 PoiShaderRevision(Shader shader)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            return string.IsNullOrEmpty(path) ? default : AssetDatabase.GetAssetDependencyHash(path);
        }

        static Hash128 PoiMaterialRevision(Material material) =>
            Hash128.Compute(EditorJsonUtility.ToJson(material) + PoiShaderRevision(material.shader));

        static AgentResult FinishPoiyomiMaterial(AgentAccess.Request req, PendingWork work)
        {
            var change = work.poiyomiMaterial;
            if (change == null || !change.original || !change.shader || CurrentRoot() != change.root ||
                ResolveSceneRendererId(change.root, change.rendererId) != change.renderer || !change.renderer)
                return PoiyomiRequestExpired();
            var slots = change.renderer.sharedMaterials;
            if (change.slot >= slots.Length || slots[change.slot] != change.original ||
                PoiMaterialRevision(change.original) != change.originalRevision || PoiShaderRevision(change.shader) != change.shaderRevision ||
                (change.patch != null && !(change.shaderDefaults
                    ? change.patch.DependenciesMatch() : change.patch.Matches(change.original))))
                return PoiyomiRequestExpired();
            var marked = PoiyomiHandsOff(PoiyomiMaterialKind, change);
            if (marked != null) return marked;
            if (change.defaultOptions == null)
                return InScope(null, "Poiyomi material", _ => 1, () => ApplyPoiyomiCopy(change, change.patch));

            var defaults = new Material(change.shader);
            try
            {
                if (!PoiyomiMaterialOptions.TryPrepare(defaults, change.defaultOptions, out var patch, out _) ||
                    Rev(patch.Describe()) != Rev(change.patch.Describe()))
                    return PoiyomiRequestExpired();
                return InScope(null, "Poiyomi material", _ => 1, () => ApplyPoiyomiCopy(change, patch));
            }
            finally { Object.DestroyImmediate(defaults); }
        }

        static AgentResult PoiyomiRequestExpired() =>
            Fail(PoiyomiMaterialKind, AgentResult.Codes.Expired, "The renderer, material or shader changed while the request was waiting.",
                "Inspect the slot again and send a new request.");

        static AgentResult ApplyPoiyomiCopy(PoiyomiMaterialChange change, PoiyomiMaterialOptions.Patch patch)
        {
            var copy = change.shaderDefaults ? new Material(change.shader) : new Material(change.original);
            string path = null;
            int group = Undo.GetCurrentGroup();
            bool recorded = false;
            try
            {
                patch?.Apply(copy);
                copy.name = ToggleBuilder.Sanitize(change.original.name) + " - Avistry";
                string folder = "Assets/Avistry/" + ToggleBuilder.Sanitize(change.root.name) + "/Materials";
                ToggleWriterOwn.EnsureFolder(folder);
                path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + copy.name + ".mat");
                AssetDatabase.CreateAsset(copy, path);
                if (!AssetDatabase.Contains(copy)) throw new InvalidOperationException("The new material could not be saved.");
                var materials = change.renderer.sharedMaterials;
                Undo.RecordObject(change.renderer, "Poiyomi material");
                recorded = true;
                materials[change.slot] = copy;
                change.renderer.sharedMaterials = materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(change.renderer);
                EditorUtility.SetDirty(change.renderer);
                EditorSceneManager.MarkSceneDirty(change.renderer.gameObject.scene);
                ToolUsage.Invalidate(change.root);
                return Done(PoiyomiMaterialKind, D(("material_asset", path), ("part_id", change.rendererId),
                    ("material_slot", change.slot), ("shader", copy.shader.name)), "Applied Poiyomi options to a material copy.");
            }
            catch
            {
                if (recorded) Undo.RevertAllDownToGroup(group);
                if (path != null && copy && AssetDatabase.LoadMainAssetAtPath(path) == copy)
                    AssetDatabase.DeleteAsset(path);
                throw;
            }
            finally
            {
                if (copy && !AssetDatabase.Contains(copy)) Object.DestroyImmediate(copy);
            }
        }
    }
}

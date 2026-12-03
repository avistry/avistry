using System;
using System.Collections.Generic;
using System.Globalization;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Avistry.Textures.McpBridge
{
    [McpForUnityTool("avistry_read", Group = "core", Description =
        "Avistry (Unity editor): inspect the avatar and open texture edit. Start with 'overview' or 'avatar_inspect'. " +
        "In this tool a 'part' is a mesh and a 'piece' is a UV island. Use 'glossary' to explain terms in the tool's own words.")]
    public static class AvistryReadTool
    {
        public static object HandleCommand(JObject @params) => Bridge.Run(Bridge.Kind.Read, @params);

        public class Parameters
        {
            [ToolParameter("One of: overview, actions, many, status, avatars, avatar_inspect, avatar_reference, poiyomi_options, parts, textures, layers, pieces, selection, look, region, colour_balance, mask, decal_check, shared_texture, history, last_save, features, findings, menu, performance, upload_check, audit, fix_plan, rank_path, quest_check, param_budget, switch_conflicts, upload_ready, notes, journal, palette, recipes, macros, changes, hands_off, harmony, glossary, tools, tool_status, tool_explain, upload_effects. Start with 'overview'; 'actions' lists every action with its parameters.")]
            public string action { get; set; }

            [ToolParameter("avatar_inspect: objects (default), renderers, shapes or bindings. poiyomi_options: material (default), shaders, defaults or guide.", Required = false)]
            public string kind { get; set; }

            [ToolParameter("avatar_inspect, poiyomi_options material: the expected selected avatar ID from overview or an earlier inspection.", Required = false)]
            public string avatar_id { get; set; }

            [ToolParameter("avatar_inspect: restrict to a saved scene object from an earlier inspection.", Required = false)]
            public string object_id { get; set; }

            [ToolParameter("avatar_inspect, poiyomi_options material: the renderer ID from avatar_inspect.", Required = false)]
            public string part_id { get; set; }

            [ToolParameter("poiyomi_options material: the zero-based slot on that renderer.", Required = false)]
            public int material_slot { get; set; }

            [ToolParameter("poiyomi_options defaults: exact installed shader name from poiyomi_options shaders.", Required = false)]
            public string shader { get; set; }

            [ToolParameter("pieces: the part's name, from the 'parts' action.", Required = false)]
            public string part { get; set; }

            [ToolParameter("performance: a Max Size in pixels for a texture memory what-if.", Required = false)]
            public int cap { get; set; }

            [ToolParameter("tool_status, tool_explain: a community tool id from 'tools', for example aao, d4rk or questtools.", Required = false)]
            public string tool { get; set; }

            [ToolParameter("notes: a note topic. tool_explain: a component key, a setting, a d4rk preset or upload. avatar_reference: a topic ID or group from an earlier result.", Required = false)]
            public string topic { get; set; }

            [ToolParameter("harmony: a colour as #RRGGBB.", Required = false)]
            public string colour { get; set; }

            [ToolParameter("harmony: complementary, analogous, triad, split or mono.", Required = false)]
            public string scheme { get; set; }

            [ToolParameter("pieces, avatar_inspect, avatar_reference or poiyomi_options: how many rows to skip.", Required = false, DefaultValue = "0")]
            public int offset { get; set; }

            [ToolParameter("How many rows to return. pieces allows up to 1024, avatar_inspect and poiyomi_options up to 100.", Required = false)]
            public int max { get; set; }

            [ToolParameter("glossary: a concept id, for example 'tint'.", Required = false)]
            public string concept { get; set; }

            [ToolParameter("glossary, notes, actions, avatar_inspect, avatar_reference or poiyomi_options: text to search for.", Required = false)]
            public string query { get; set; }

            [ToolParameter("many: the reads to run at once, at most 8, for example [\"layers\", \"selection\", \"findings\"]. Other parameters are shared.", Required = false)]
            public string[] reads { get; set; }

            [ToolParameter("Any read: the rev from an earlier answer. If nothing changed, the answer is just {unchanged: true}.", Required = false)]
            public string since { get; set; }

            [ToolParameter("mask, decal_check: the layer.", Required = false)]
            public string layer_id { get; set; }

            [ToolParameter("region: piece ids.", Required = false)]
            public int[] ids { get; set; }

            [ToolParameter("region: a bone name; pieces mostly on it.", Required = false)]
            public string bone { get; set; }

            [ToolParameter("region: a UV box corner, [u, v].", Required = false)]
            public float[] from_uv { get; set; }

            [ToolParameter("region: the other UV box corner, [u, v].", Required = false)]
            public float[] to_uv { get; set; }

            [ToolParameter("region: plain words such as 'left sleeve' or 'hair'.", Required = false)]
            public string text { get; set; }

            [ToolParameter("look: save this look under a name, for a later compare.", Required = false)]
            public string snapshot { get; set; }

            [ToolParameter("look: compare with the look saved under this name.", Required = false)]
            public string compare { get; set; }

            [ToolParameter("audit, fix_plan, rank_path: pc or quest.", Required = false)]
            public string platform { get; set; }

            [ToolParameter("rank_path: the rank to reach: excellent, good, medium or poor.", Required = false)]
            public string goal { get; set; }

            [ToolParameter("param_budget: switches you plan to make, each switch, slider or pick_one.", Required = false)]
            public string[] planned { get; set; }

            [ToolParameter("notes: the most relevant notes that fit in this many characters.", Required = false)]
            public int max_chars { get; set; }

            [ToolParameter("notes: avatar (default), project or all.", Required = false)]
            public string scope { get; set; }
        }
    }

    [McpForUnityTool("avistry_edit", Group = "core", Description =
        "Avistry: make undoable edits on the avatar: textures (pieces, recolour, layers, paint, patterns), switches in " +
        "Animations & Toggles, and the helper's notes. Each call is one Ctrl+Z step named 'AI: …'; 'batch' runs many as one. " +
        "The person's original files are never changed. Saving is not here: use avistry_request.")]
    public static class AvistryEditTool
    {
        public static object HandleCommand(JObject @params) => Bridge.Run(Bridge.Kind.Edit, @params);

        public class Parameters
        {
            [ToolParameter("One of: batch, open_window, set_avatar, set_target, set_tab, select, select_more, add_layer, set_layer, move_layer, duplicate_layer, delete_layer, select_layer, layer_menu, recolour, recolour_to, tint, brush, stroke, gradient, dream, pick_colour, history_go_to, undo_last, hide_switch, bring_back, remove_switch, switch_settings, rename_menu_item, move_menu_item, fix_finding, create_switch, try_switch, stop_try, remember, update_note, forget, recipe, restyle, match_part, save_macro, run_macro, forget_macro, layer_mask, place_image, save_colour, forget_colour, name_thing, forget_name, handoff, revert_to, start_trial, add_tool_component, set_tool_component, remove_tool_component, optimize_setup. avistry_read actions explains each.")]
            public string action { get; set; }

            [ToolParameter("batch: a list of edit steps, each an object like {\"action\": \"add_layer\", \"kind\": \"hsl\"}, at most 50. All run as one Ctrl+Z step; if one fails, none stay.", Required = false)]
            public object[] steps { get; set; }

            [ToolParameter("batch: run the steps, report each result, then put everything back.", Required = false)]
            public bool dry_run { get; set; }

            [ToolParameter("set_avatar: the avatar's name, from avistry_read avatars.", Required = false)]
            public string avatar { get; set; }

            [ToolParameter("set_avatar: the avatar's id, from avistry_read avatars.", Required = false)]
            public string avatar_id { get; set; }

            [ToolParameter("batch step: a name for this step, so later steps can use its result as \"$name.key\" (also \"$0.key\" by index).", Required = false)]
            public string step_name { get; set; }

            [ToolParameter("batch step: piece ids from an earlier step, as \"$name.key\".", Required = false)]
            public string ids_from { get; set; }

            [ToolParameter("recipe: the look's name, from avistry_read recipes.", Required = false)]
            public string recipe { get; set; }

            [ToolParameter("restyle: pastel, darker, lighter, warmer, cooler, muted or vivid.", Required = false)]
            public string style { get; set; }

            [ToolParameter("restyle, recipe: part names to change (default: the selected pieces).", Required = false)]
            public string[] parts { get; set; }

            [ToolParameter("match_part: the part whose colours to copy.", Required = false)]
            public string like { get; set; }

            [ToolParameter("run_macro, forget_macro: the macro's name.", Required = false)]
            public string macro { get; set; }

            [ToolParameter("select_more (how bone), layer_mask, name_thing, add_tool_component (ma.bone_proxy): a bone name.", Required = false)]
            public string bone { get; set; }

            [ToolParameter("layer_mask: set, add, subtract or invert.", Required = false)]
            public string op { get; set; }

            [ToolParameter("restyle, recipe: how strong, 0 to 1.", Required = false)]
            public float amount { get; set; }

            [ToolParameter("place_image: a PNG in the project, as an Assets/ path.", Required = false)]
            public string image { get; set; }

            [ToolParameter("place_image: mirror the image left to right.", Required = false)]
            public bool mirror { get; set; }

            [ToolParameter("place_image: space to leave around the image inside the piece, 0 to 0.4 of its size.", Required = false)]
            public float margin { get; set; }

            [ToolParameter("remember: why this note matters.", Required = false)]
            public string why { get; set; }

            [ToolParameter("remember: decision, failed_try, preference or fact.", Required = false)]
            public string note_kind { get; set; }

            [ToolParameter("remember: what the note is tied to: switch, piece, layer or part.", Required = false)]
            public string ref_kind { get; set; }

            [ToolParameter("remember: the id of that switch, piece, layer or part.", Required = false)]
            public string ref_id { get; set; }

            [ToolParameter("remember: avatar (default) or project (a habit for every avatar).", Required = false)]
            public string scope { get; set; }

            [ToolParameter("name_thing, forget_name: the person's own word for a part, pieces or a bone.", Required = false)]
            public string word { get; set; }

            [ToolParameter("handoff: what was done this session.", Required = false)]
            public string done { get; set; }

            [ToolParameter("handoff: what to do next time.", Required = false)]
            public string next { get; set; }

            [ToolParameter("select_more: wand, lasso, box, grow, shrink, mirror, bone, part or colour.", Required = false)]
            public string how { get; set; }

            [ToolParameter("select_more wand or colour: 0 to 1.", Required = false)]
            public float tolerance { get; set; }

            [ToolParameter("select_more wand: only connected pixels.", Required = false)]
            public bool contiguous { get; set; }

            [ToolParameter("layer_menu: merge_down, group, clear_paint, mask_show, mask_hide, select_pieces or solo.", Required = false)]
            public string item { get; set; }

            [ToolParameter("Switch edits and try_switch: the switch's feature_id from avistry_read features.", Required = false)]
            public string feature_id { get; set; }

            [ToolParameter("hide_switch, bring_back: several feature ids.", Required = false)]
            public string[] feature_ids { get; set; }

            [ToolParameter("add_tool_component, set_tool_component, remove_tool_component: the component key, for example aao.trace_and_optimize (avistry_read tool_explain lists them and what each add needs).", Required = false)]
            public string component { get; set; }

            [ToolParameter("add_tool_component, set_tool_component, remove_tool_component: Hierarchy path of the object inside the avatar. Leave out for components on the avatar root.", Required = false)]
            public string @object { get; set; }

            [ToolParameter("add_tool_component, set_tool_component: settings by name and value, for example {\"maxTextureSize\": 1024} or {\"preset\": \"Standard\"}.", Required = false)]
            public object settings { get; set; }

            [ToolParameter("add_tool_component (aao.remove_mesh_by_blendshape, ma.shape_changer): shape key names of the part.", Required = false)]
            public string[] shape_keys { get; set; }

            [ToolParameter("add_tool_component (ma.merge_armature): Hierarchy path of the avatar's armature to merge into. Default: the parent of the avatar's hips.", Required = false)]
            public string into { get; set; }

            [ToolParameter("add_tool_component (questtools.material_swap): {\"original material\": \"replacement material\"}, by material name or Assets/ path.", Required = false)]
            public object swaps { get; set; }

            [ToolParameter("add_tool_component (ma.parameters): a list like [{\"name\": \"Hat\", \"sync_type\": \"Bool\", \"default\": 0, \"saved\": true, \"local_only\": false}].", Required = false)]
            public object[] parameters { get; set; }

            [ToolParameter("remove_switch, create_switch, add_tool_component, remove_tool_component, optimize_setup: only report what would happen.", Required = false)]
            public bool plan_only { get; set; }

            [ToolParameter("switch_settings: the value it starts at, 0 to 1.", Required = false)]
            public float default_value { get; set; }

            [ToolParameter("switch_settings: remembered between worlds.", Required = false)]
            public bool saved { get; set; }

            [ToolParameter("switch_settings: the name in the menu.", Required = false)]
            public string menu_name { get; set; }

            [ToolParameter("rename_menu_item, move_menu_item: the menu page path from avistry_read menu.", Required = false)]
            public string page { get; set; }

            [ToolParameter("move_menu_item: the page to move it to.", Required = false)]
            public string to_page { get; set; }

            [ToolParameter("fix_finding: the finding's code from avistry_read findings.", Required = false)]
            public string code { get; set; }

            [ToolParameter("create_switch: Hierarchy paths of the objects under the avatar. add_tool_component (aao.merge_skinned_mesh): the parts to merge.", Required = false)]
            public string[] objects { get; set; }

            [ToolParameter("create_switch: synced to other players.", Required = false, DefaultValue = "true")]
            public bool synced { get; set; }

            [ToolParameter("try_switch: 0 to 1.", Required = false)]
            public float value { get; set; }

            [ToolParameter("try_switch: which choice of a pick-one switch.", Required = false)]
            public int option { get; set; }

            [ToolParameter("remember, update_note: look, parts, switches, performance, upload, todo, avoid or other.", Required = false)]
            public string topic { get; set; }

            [ToolParameter("remember, update_note: the note, up to 400 characters.", Required = false)]
            public string text { get; set; }

            [ToolParameter("remember, update_note: what it is about, for example a part or switch name.", Required = false)]
            public string about { get; set; }

            [ToolParameter("remember, update_note: keep it at the top.", Required = false)]
            public bool pinned { get; set; }

            [ToolParameter("update_note, forget: the note's id.", Required = false)]
            public string note_id { get; set; }

            [ToolParameter("dream: stripes, checker, dots, plaid, noise, cells, camo, waves, hex, stars, hearts or gradient.", Required = false)]
            public string pattern { get; set; }

            [ToolParameter("dream: circle, ring, rect, rounded, star, heart or polygon (with points).", Required = false)]
            public string shape { get; set; }

            [ToolParameter("dream: 1 to 5 colours as #RRGGBB.", Required = false)]
            public string[] colours { get; set; }

            [ToolParameter("dream: how many times the pattern repeats, 1 to 64.", Required = false)]
            public float scale { get; set; }

            [ToolParameter("dream: pattern angle in degrees.", Required = false)]
            public float angle { get; set; }

            [ToolParameter("dream: a whole number for a different variation.", Required = false)]
            public int seed { get; set; }

            [ToolParameter("dream: edge softness, 0 to 1.", Required = false)]
            public float softness { get; set; }

            [ToolParameter("dream: centre and fit to this piece.", Required = false)]
            public int on_piece { get; set; }

            [ToolParameter("dream: centre as [u, v].", Required = false)]
            public float[] position { get; set; }

            [ToolParameter("dream: width and height as [w, h], shares of the texture.", Required = false)]
            public float[] size_uv { get; set; }

            [ToolParameter("dream: degrees.", Required = false)]
            public float rotation { get; set; }

            [ToolParameter("dream: repeat across the texture.", Required = false)]
            public bool tiled { get; set; }

            [ToolParameter("set_target: the part's id from avistry_read parts.", Required = false)]
            public string part_id { get; set; }

            [ToolParameter("set_target, recolour, recolour_to: the part's name. add_tool_component (ma.shape_changer): the part whose shape keys mark what to remove.", Required = false)]
            public string part { get; set; }

            [ToolParameter("set_target: which material slot of the part.", Required = false, DefaultValue = "0")]
            public int material_slot { get; set; }

            [ToolParameter("set_target: the texture's name among the material's textures.", Required = false)]
            public string texture { get; set; }

            [ToolParameter("set_target: 'keep' or 'cancel' when the open edit has layers. Default cancel.", Required = false, DefaultValue = "cancel")]
            public string on_layers { get; set; }

            [ToolParameter("set_tab: Target, Colour, Select, Paint or Save.", Required = false)]
            public string tab { get; set; }

            [ToolParameter("select: set, add, remove, clear, invert or all. brush: brush or eraser. add_tool_component (ma.bone_proxy): how it attaches, for example AsChildAtRoot.", Required = false)]
            public string mode { get; set; }

            [ToolParameter("select, recolour, recolour_to, set_layer: piece ids, at most 4096.", Required = false)]
            public int[] ids { get; set; }

            [ToolParameter("add_layer: paint, hsl, levels, gradient_map, solid_colour, brightness_contrast, colour_balance, posterize, invert, threshold, tone_curve or root_tip_gradient.", Required = false)]
            public string kind { get; set; }

            [ToolParameter("add_layer, set_layer, recolour: a short name for the layer. add_tool_component (aao.merge_skinned_mesh): the new merged part's name.", Required = false)]
            public string name { get; set; }

            [ToolParameter("set_layer, move_layer, duplicate_layer, delete_layer, select_layer: the layer's id from avistry_read layers.", Required = false)]
            public string layer_id { get; set; }

            [ToolParameter("set_layer: show or hide the layer.", Required = false)]
            public bool enabled { get; set; }

            [ToolParameter("set_layer: 0 to 1.", Required = false)]
            public float opacity { get; set; }

            [ToolParameter("set_layer: blend mode name as in the Blend menu.", Required = false)]
            public string blend { get; set; }

            [ToolParameter("set_layer: whole texture or selected pieces, as in the Layers tab.", Required = false)]
            public string mask_mode { get; set; }

            [ToolParameter("set_layer: clip the layer to the one below.", Required = false)]
            public bool clip { get; set; }

            [ToolParameter("set_layer: a few settings of the layer kind, by name (see 'fields' in avistry_read layers).", Required = false)]
            public object fields { get; set; }

            [ToolParameter("move_layer: the new position in the stack.", Required = false)]
            public int to_index { get; set; }

            [ToolParameter("recolour: hue shift in degrees, -180 to 180.", Required = false)]
            public float hue { get; set; }

            [ToolParameter("recolour: -1 to 1.", Required = false)]
            public float saturation { get; set; }

            [ToolParameter("recolour: -1 to 1.", Required = false)]
            public float brightness { get; set; }

            [ToolParameter("recolour_to, tint, brush: a colour as #RRGGBB.", Required = false)]
            public string colour { get; set; }

            [ToolParameter("recolour_to: which swatch of the colour set to use.", Required = false, DefaultValue = "0")]
            public int swatch { get; set; }

            [ToolParameter("recolour_to: keep each piece's brightness.", Required = false, DefaultValue = "true")]
            public bool match_brightness { get; set; }

            [ToolParameter("tint: 0 to 1.", Required = false)]
            public float strength { get; set; }

            [ToolParameter("brush: size in pixels.", Required = false)]
            public float size { get; set; }

            [ToolParameter("brush: 0 to 1.", Required = false)]
            public float hardness { get; set; }

            [ToolParameter("stroke: UV points as [[u, v], ...] or a flat list, at most 2048 points.", Required = false)]
            public object[] points { get; set; }

            [ToolParameter("stroke: 0 to 1.", Required = false)]
            public float pressure { get; set; }

            [ToolParameter("gradient: start as [u, v].", Required = false)]
            public float[] from_uv { get; set; }

            [ToolParameter("gradient: end as [u, v].", Required = false)]
            public float[] to_uv { get; set; }

            [ToolParameter("pick_colour: u, 0 to 1.", Required = false)]
            public float u { get; set; }

            [ToolParameter("pick_colour: v, 0 to 1.", Required = false)]
            public float v { get; set; }

            [ToolParameter("history_go_to: the step's index from avistry_read history.", Required = false)]
            public int index { get; set; }
        }
    }

    [McpForUnityTool("avistry_request", Group = "core", RequiresPolling = true, PollAction = "status", MaxPollSeconds = 300, Description =
        "Avistry: ask the person in Unity to approve something that writes files, shares a picture, opens a tool's window, lets the helper set up a community tool or runs a tool step (Android setup, Setup Outfit, a Play tester, Play mode). " +
        "The call waits until they click Allow or Deny (up to 5 minutes). Saving always makes new files.")]
    public static class AvistryRequestTool
    {
        public static object HandleCommand(JObject @params) => Bridge.Run(Bridge.Kind.Request, @params);

        public class Parameters
        {
            [ToolParameter("One of: allow_avatar_files, allow_tool_setup, open_tool, quest_setup, run_tool_step, preview, plan, set_poiyomi_options, save_png, bake_ao, make_normal_map, make_face_shadow, picture, cancel.")]
            public string action { get; set; }

            [ToolParameter("set_poiyomi_options: renderer ID from avatar_inspect.", Required = false)]
            public string part_id { get; set; }

            [ToolParameter("set_poiyomi_options: selected avatar ID verified in avatar_inspect.", Required = false)]
            public string avatar_id { get; set; }

            [ToolParameter("set_poiyomi_options: zero-based material slot, including slot 0.", Required = false)]
            public int material_slot { get; set; }

            [ToolParameter("set_poiyomi_options: copy the current material by default, or use shader_defaults to start from an explicitly named variant.", Required = false)]
            public string mode { get; set; }

            [ToolParameter("set_poiyomi_options shader_defaults: the exact installed shader name.", Required = false)]
            public string shader { get; set; }

            [ToolParameter("set_poiyomi_options: object keyed by exact shader property names. Use numbers, booleans, enum labels, color or vector arrays, texture paths, or texture objects with asset, scale and offset. Read poiyomi_options for the property's allowed type.", Required = false)]
            public object options { get; set; }

            [ToolParameter("set_poiyomi_options: report changes without opening the approval card.", Required = false)]
            public bool plan_only { get; set; }

            [ToolParameter("picture: texture (the edited texture) or pieces (a numbered map of the pieces).", Required = false, DefaultValue = "texture")]
            public string view { get; set; }

            [ToolParameter("picture: width and height in pixels, 256 to 1024. Pictures up to 512 come back inline.", Required = false, DefaultValue = "512")]
            public int size { get; set; }

            [ToolParameter("make_normal_map, make_face_shadow: also use the new map on the material.", Required = false, DefaultValue = "false")]
            public bool use { get; set; }

            [ToolParameter("preview, plan: edit steps. A reviewed plan can include set_avatar_part_active, set_avatar_renderer_enabled and set_avatar_blend_shape using IDs from avatar_inspect.", Required = false)]
            public object[] steps { get; set; }

            [ToolParameter("preview, plan: a short title the person sees.", Required = false)]
            public string name { get; set; }

            [ToolParameter("allow_tool_setup, open_tool: a community tool id from avistry_read tools. run_tool_step add_play_tester: av3emulator or gesturemanager.", Required = false)]
            public string tool { get; set; }

            [ToolParameter("run_tool_step: ma_setup_outfit, add_play_tester or play_test.", Required = false)]
            public string step { get; set; }

            [ToolParameter("run_tool_step ma_setup_outfit: Hierarchy path of the outfit inside the avatar.", Required = false)]
            public string @object { get; set; }
        }
    }

    // The main assembly has no JSON library, so this assembly (which has one) hands it the step parser at load.
    [UnityEditor.InitializeOnLoad]
    static class BridgeSetup
    {
        static BridgeSetup() => AgentArgs.StepsParser = Bridge.ParseSteps;
    }

    static class Bridge
    {
        internal enum Kind { Read, Edit, Request }

        sealed class Problem : Exception
        {
            internal Problem(string message) : base(message) { }
        }

        internal static object Run(Kind kind, JObject p)
        {
            string action = null;
            try
            {
                if (p == null) throw new Problem("No parameters were sent.");
                action = Str(p, "action");
                if (string.IsNullOrEmpty(action)) throw new Problem("Give an action.");
                AgentArgs a = Parse(p);
                AgentResult r = kind == Kind.Read ? AgentApi.Read(action, a) : kind == Kind.Edit ? AgentApi.Edit(action, a) : AgentApi.Request(action, a);
                return Wrap(r);
            }
            catch (Problem ex)
            {
                return Wrap(AgentResult.Fail(action, AgentResult.Codes.InvalidParam, ex.Message, "Check the parameter names and types."));
            }
            catch (Exception)
            {
                Debug.LogWarning("[Avistry] The AI helper bridge could not read a call.");
                return Wrap(AgentResult.Fail(action, AgentResult.Codes.Unsupported, "The call could not be read.", "Check the parameters and try again."));
            }
        }

        internal static object Wrap(AgentResult r)
        {
            var envelope = new Dictionary<string, object> { ["ok"] = r.ok, ["action"] = r.action };
            if (r.warning != null) envelope["warning"] = r.warning;
            if (r.check != null) envelope["check"] = r.check;
            if (r.rev != null) envelope["rev"] = r.rev;
            if (r.nearest != null) envelope["nearest"] = r.nearest;
            if (r.tryCall != null) envelope["try"] = r.tryCall;
            if (r.retryAfter.HasValue) envelope["retry_after"] = r.retryAfter.Value;
            if (r.ok)
            {
                envelope["changed"] = r.changed ?? Array.Empty<string>();
                envelope["undo"] = r.undo;
                envelope["toast"] = r.toast;
                envelope["data"] = r.data;
                if (r.pending) return new PendingResponse(r.message, 1.0, envelope);
                return new SuccessResponse(string.IsNullOrEmpty(r.message) ? "Done." : r.message, envelope);
            }
            envelope["message"] = r.message;
            envelope["hint"] = r.hint;
            envelope["toast"] = r.toast;
            // A failed batch says which step failed and that it was rolled back.
            if (r.data != null) envelope["data"] = r.data;
            return new ErrorResponse(r.code, envelope);
        }

        static AgentArgs Parse(JObject p, bool top = true)
        {
            string action = Str(p, "action");
            var a = new AgentArgs
            {
                action = action,
                part = Str(p, "part"),
                partId = Str(p, "part_id"),
                objectId = Str(p, "object_id"),
                materialSlot = Int(p, "material_slot"),
                shader = Str(p, "shader"),
                shaderOptions = action?.Trim() == "set_poiyomi_options" ? ShaderOptions(p) : null,
                texture = Str(p, "texture"),
                onLayers = Str(p, "on_layers"),
                tab = Str(p, "tab"),
                mode = Str(p, "mode"),
                ids = Ids(p, "ids"),
                kind = Str(p, "kind"),
                name = Str(p, "name"),
                layerId = Str(p, "layer_id"),
                enabled = Bool(p, "enabled"),
                opacity = Num(p, "opacity"),
                blend = Str(p, "blend"),
                maskMode = Str(p, "mask_mode"),
                clip = Bool(p, "clip"),
                fields = Fields(p, "fields"),
                toIndex = Int(p, "to_index"),
                hue = Num(p, "hue"),
                saturation = Num(p, "saturation"),
                brightness = Num(p, "brightness"),
                colour = Str(p, "colour"),
                swatch = Int(p, "swatch"),
                matchBrightness = Bool(p, "match_brightness"),
                strength = Num(p, "strength"),
                size = Num(p, "size"),
                hardness = Num(p, "hardness"),
                points = Points(p, "points"),
                pressure = Num(p, "pressure"),
                gradientFrom = Pair(p, "from_uv", "from"),
                gradientTo = Pair(p, "to_uv", "to"),
                u = Num(p, "u"),
                v = Num(p, "v"),
                index = Int(p, "index"),
                offset = Int(p, "offset"),
                max = Int(p, "max"),
                concept = Str(p, "concept"),
                query = Str(p, "query"),
                use = Bool(p, "use"),
                avatar = Str(p, "avatar"),
                avatarId = Str(p, "avatar_id"),
                dryRun = Bool(p, "dry_run"),
                how = Str(p, "how"),
                tolerance = Num(p, "tolerance"),
                contiguous = Bool(p, "contiguous"),
                item = Str(p, "item"),
                view = Str(p, "view"),
                featureId = Str(p, "feature_id"),
                featureIds = Strs(p, "feature_ids"),
                planOnly = Bool(p, "plan_only"),
                defaultValue = Num(p, "default_value"),
                saved = Bool(p, "saved"),
                menuName = Str(p, "menu_name"),
                page = Str(p, "page"),
                toPage = Str(p, "to_page"),
                code = Str(p, "code"),
                objects = Strs(p, "objects"),
                synced = Bool(p, "synced"),
                value = Num(p, "value"),
                option = Int(p, "option"),
                cap = Int(p, "cap"),
                topic = Str(p, "topic"),
                text = Str(p, "text"),
                about = Str(p, "about"),
                noteId = Str(p, "note_id"),
                pinned = Bool(p, "pinned"),
                pattern = Str(p, "pattern"),
                shape = Str(p, "shape"),
                scheme = Str(p, "scheme"),
                colours = Strs(p, "colours"),
                scale = Num(p, "scale"),
                angle = Num(p, "angle"),
                softness = Num(p, "softness"),
                rotation = Num(p, "rotation"),
                seed = Int(p, "seed"),
                onPiece = Int(p, "on_piece"),
                position = Pair(p, "position", "position"),
                sizeUv = Pair(p, "size_uv", "size_uv"),
                tiled = Bool(p, "tiled"),
                stepAs = Str(p, "step_name"),
                idsFrom = Str(p, "ids_from"),
                reads = Strs(p, "reads"),
                since = Str(p, "since"),
                bone = Str(p, "bone"),
                snapshot = Str(p, "snapshot"),
                compare = Str(p, "compare"),
                op = Str(p, "op"),
                image = Str(p, "image"),
                amount = Num(p, "amount"),
                margin = Num(p, "margin"),
                mirror = Bool(p, "mirror"),
                recipe = Str(p, "recipe"),
                style = Str(p, "style"),
                like = Str(p, "like"),
                macro = Str(p, "macro"),
                parts = Strs(p, "parts"),
                why = Str(p, "why"),
                noteKind = Str(p, "note_kind"),
                refKind = Str(p, "ref_kind"),
                refId = Str(p, "ref_id"),
                scope = Str(p, "scope"),
                word = Str(p, "word"),
                done = Str(p, "done"),
                next = Str(p, "next"),
                maxChars = Int(p, "max_chars"),
                platform = Str(p, "platform"),
                goal = Str(p, "goal"),
                planned = Strs(p, "planned"),
                tool = Str(p, "tool"),
                component = Str(p, "component"),
                objectPath = Str(p, "object"),
                settings = Fields(p, "settings"),
                shapeKeys = Strs(p, "shape_keys"),
                into = Str(p, "into"),
                step = Str(p, "step"),
                swaps = Fields(p, "swaps"),
                maParameters = FieldList(p, "parameters"),
            };
            if (top)
            {
                a.steps = Steps(p, "steps");
                if (a.steps != null) a.stepsJson = Get(p, "steps").ToString(Newtonsoft.Json.Formatting.None);
            }
            else if (Get(p, "steps") != null) throw new Problem("A batch step can't hold steps.");
            return a;
        }

        internal static AgentArgs[] ParseSteps(string json)
        {
            var wrapper = new JObject { ["steps"] = JArray.Parse(json) };
            return Steps(wrapper, "steps");
        }

        static AgentArgs[] Steps(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!(t is JArray arr)) throw new Problem($"“{name}” should be a list of objects, each with an action.");
            if (arr.Count > AgentArgs.MaxBatchSteps) throw new Problem($"At most {AgentArgs.MaxBatchSteps} steps in one batch.");
            var list = new AgentArgs[arr.Count];
            for (int i = 0; i < list.Length; i++)
            {
                if (!(arr[i] is JObject step)) throw new Problem($"Step {i} should be an object with an action.");
                try { list[i] = Parse(step, false); }
                catch (Problem ex) { throw new Problem($"Step {i}: {ex.Message}"); }
            }
            return list;
        }

        static string[] Strs(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (t.Type == JTokenType.String) return new[] { (string)t };
            if (!(t is JArray arr)) throw new Problem($"“{name}” should be a list of text.");
            if (arr.Count > AgentArgs.MaxNameList) throw new Problem($"“{name}” holds at most {AgentArgs.MaxNameList} items.");
            var list = new string[arr.Count];
            for (int i = 0; i < list.Length; i++)
            {
                if (arr[i].Type != JTokenType.String) throw new Problem($"“{name}” should be a list of text.");
                list[i] = (string)arr[i];
            }
            return list;
        }

        static JToken Get(JObject p, string name)
        {
            if (!p.TryGetValue(name, StringComparison.Ordinal, out JToken t) || t == null || t.Type == JTokenType.Null) return null;
            return t;
        }

        static string Str(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (t.Type == JTokenType.String) return (string)t;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float || t.Type == JTokenType.Boolean) return Convert.ToString(((JValue)t).Value, CultureInfo.InvariantCulture);
            throw new Problem($"“{name}” should be text.");
        }

        static bool TryNumber(JToken t, out double n)
        {
            n = 0;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) { n = (double)t; return !double.IsNaN(n) && !double.IsInfinity(n); }
            return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !double.IsNaN(n) && !double.IsInfinity(n);
        }

        static float? Num(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!TryNumber(t, out double n)) throw new Problem($"“{name}” should be a number.");
            return (float)n;
        }

        static int? Int(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!TryNumber(t, out double n) || n != Math.Floor(n) || Math.Abs(n) > int.MaxValue) throw new Problem($"“{name}” should be a whole number.");
            return (int)n;
        }

        static bool? Bool(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (t.Type == JTokenType.Boolean) return (bool)t;
            if (t.Type == JTokenType.String && bool.TryParse((string)t, out bool b)) return b;
            throw new Problem($"“{name}” should be true or false.");
        }

        static int[] Ids(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!(t is JArray arr)) throw new Problem($"“{name}” should be a list of whole numbers.");
            var list = new int[arr.Count];
            for (int i = 0; i < list.Length; i++)
            {
                if (!TryNumber(arr[i], out double n) || n != Math.Floor(n) || Math.Abs(n) > int.MaxValue) throw new Problem($"“{name}” should be a list of whole numbers.");
                list[i] = (int)n;
            }
            return list;
        }

        static Vector2[] Points(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!(t is JArray arr)) throw new Problem($"“{name}” should be a list of [u, v] pairs.");
            if (arr.Count > 0 && arr[0] is JArray)
            {
                var pairs = new Vector2[arr.Count];
                for (int i = 0; i < pairs.Length; i++)
                {
                    if (!(arr[i] is JArray pair) || pair.Count != 2 || !TryNumber(pair[0], out double u) || !TryNumber(pair[1], out double v))
                        throw new Problem($"“{name}” should be a list of [u, v] pairs.");
                    pairs[i] = new Vector2((float)u, (float)v);
                }
                return pairs;
            }
            if (arr.Count % 2 != 0) throw new Problem($"“{name}” as a flat list needs an even number of values: u, v, u, v, …");
            var flat = new Vector2[arr.Count / 2];
            for (int i = 0; i < flat.Length; i++)
            {
                if (!TryNumber(arr[2 * i], out double u) || !TryNumber(arr[2 * i + 1], out double v)) throw new Problem($"“{name}” should hold numbers.");
                flat[i] = new Vector2((float)u, (float)v);
            }
            return flat;
        }

        static Vector2? Pair(JObject p, string name, string alias)
        {
            JToken t = Get(p, name) ?? Get(p, alias);
            if (t == null) return null;
            if (!(t is JArray arr) || arr.Count != 2 || !TryNumber(arr[0], out double u) || !TryNumber(arr[1], out double v))
                throw new Problem($"“{name}” should be [u, v].");
            return new Vector2((float)u, (float)v);
        }

        static List<Dictionary<string, object>> FieldList(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!(t is JArray arr)) throw new Problem($"“{name}” should be a list of objects.");
            if (arr.Count > AgentArgs.MaxNameList) throw new Problem($"At most {AgentArgs.MaxNameList} entries in “{name}”.");
            var list = new List<Dictionary<string, object>>();
            foreach (var item in arr) list.Add(Fields(new JObject { [name] = item }, name));
            return list;
        }

        static Dictionary<string, object> ShaderOptions(JObject p)
        {
            JToken token = Get(p, "options");
            if (token == null) return null;
            if (!(token is JObject options) || options.Count > 32)
                throw new Problem("“options” should be an object with at most 32 shader properties.");
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var option in options)
            {
                if (option.Value is JObject texture)
                {
                    if (texture.Count == 0 || texture.Count > 3)
                        throw new Problem($"“{option.Key}” should hold texture asset, scale or offset.");
                    var fields = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var field in texture)
                    {
                        if (field.Key != "asset" && field.Key != "scale" && field.Key != "offset")
                            throw new Problem($"“{option.Key}” has an unknown texture setting.");
                        fields[field.Key] = ShaderOptionValue(field.Value, option.Key);
                    }
                    result[option.Key] = fields;
                }
                else result[option.Key] = ShaderOptionValue(option.Value, option.Key);
            }
            return result;
        }

        static object ShaderOptionValue(JToken token, string property)
        {
            if (token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.String) return (string)token;
            if (token.Type == JTokenType.Boolean) return (bool)token;
            if (TryNumber(token, out var number)) return number;
            if (token is JArray array && array.Count >= 2 && array.Count <= 4)
            {
                var values = new object[array.Count];
                for (int i = 0; i < array.Count; i++)
                {
                    if (!TryNumber(array[i], out double component))
                        throw new Problem($"“{property}” should contain numeric components.");
                    values[i] = component;
                }
                return values;
            }
            throw new Problem($"“{property}” has an unsupported shader option value.");
        }

        static Dictionary<string, object> Fields(JObject p, string name)
        {
            JToken t = Get(p, name);
            if (t == null) return null;
            if (!(t is JObject obj)) throw new Problem($"“{name}” should be an object of setting names and values.");
            var d = new Dictionary<string, object>();
            foreach (var kv in obj)
            {
                JToken v = kv.Value;
                switch (v.Type)
                {
                    case JTokenType.String: d[kv.Key] = (string)v; break;
                    case JTokenType.Boolean: d[kv.Key] = (bool)v; break;
                    case JTokenType.Integer: d[kv.Key] = (long)v; break;
                    case JTokenType.Float: d[kv.Key] = (double)v; break;
                    default: throw new Problem($"“{kv.Key}” in “{name}” should be text, a number or true or false.");
                }
            }
            return d;
        }
    }
}

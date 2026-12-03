using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // The one list of helper actions. Each entry says which tool it belongs to, what must hold before it runs, how it
    // may be used as a step, and what the `actions` read tells the helper about it. Run, batch, macro and plan step
    // checks, nearest-word hints and the look-or-edit decision all read these entries, so a new action is one entry.
    internal static partial class AgentApi
    {
        // Checked in this order before the handler runs. Window: the Textures window is open. Idle: Unity and the
        // person are not busy. Slot: the edit rate limit has room. Avatar: an avatar is chosen. Files: the person
        // allowed Avistry's own files for it (skipped for a plan-only call of an action that has a plan-only mode); it
        // needs the avatar to name the files, so it carries the Avatar bit. Pre lists only what runs before the handler:
        // the tool allowance, busy and dream's file allowance are checked in the handler after the argument checks, so
        // the order of error codes stays as it was.
        [Flags]
        enum Pre { None = 0, Window = 1, Idle = 2, Slot = 4, Avatar = 8, Files = 16 | Avatar, Guard = Idle | Slot }

        [Flags]
        enum Rule
        {
            None = 0,
            // Can't be a step of a batch, preview, plan or macro: it opens its own Undo step or walks the Undo list.
            NotAStep = 1,
            // Makes files Undo can't take back, so dry runs and previews refuse it.
            KeepsFiles = 2,
            // Has a plan-only mode that changes nothing (plan_only).
            PlanOnly = 4,
            // Paints on or changes the active layer without naming it, which the hands-off check must look at.
            ActiveLayer = 8,
            // Can't be one of the reads of `many`.
            NotInMany = 16,
            // Not refused by a hands-off mark: it only looks at or moves the selection, or (batch) its steps are checked one by one.
            SkipHandsOff = 32,
            // A request that changes nothing, so a person who allowed looking only may still use it.
            Looks = 64,
            ReviewedPlanOnly = 128,
        }

        // What a handler gets: the arguments plus what the preconditions found.
        sealed class Call
        {
            public string Action;
            public AgentArgs A;
            // The chosen avatar; set for entries that list Pre.Avatar.
            public Transform Root;

            AvatarTextureWindow _w;

            // The Textures window; null only for entries that do not list Pre.Window.
            public AvatarTextureWindow W => _w != null ? _w : _w = Window();
        }

        sealed class ActionEntry
        {
            public Kind kind;
            public string name;
            public Func<Call, AgentResult> run;
            public Pre pre;
            public Rule rule;
            // Catalogue text. An entry without `does` still runs but is not listed or offered as a nearest word.
            public string parameters, does, needs;

            public bool Has(Rule r) => (rule & r) != 0;
            public bool Edits => kind == Kind.Edit || (kind == Kind.Request && !Has(Rule.Looks));
            public bool Listed => does != null;
        }

        static string ToolWord(Kind kind) => kind == Kind.Read ? "avistry_read" : kind == Kind.Edit ? "avistry_edit" : "avistry_request";

        static ActionEntry Rd(string name, Func<Call, AgentResult> run, string parameters, string does, string needs = "", Pre pre = Pre.None, Rule rule = Rule.None) =>
            new ActionEntry { kind = Kind.Read, name = name, run = run, parameters = parameters, does = does, needs = needs, pre = pre, rule = rule };

        static ActionEntry Ed(string name, Func<Call, AgentResult> run, string parameters, string does, string needs = "", Pre pre = Pre.None, Rule rule = Rule.None) =>
            new ActionEntry { kind = Kind.Edit, name = name, run = run, parameters = parameters, does = does, needs = needs, pre = pre, rule = rule };

        static ActionEntry Rq(string name, Func<Call, AgentResult> run, string parameters, string does, string needs = "", Pre pre = Pre.None, Rule rule = Rule.None) =>
            new ActionEntry { kind = Kind.Request, name = name, run = run, parameters = parameters, does = does, needs = needs, pre = pre, rule = rule };

        const string Win = "the Avistry window and a picked texture";
        const string Files = "the avatar's file allowance (avistry_request allow_avatar_files)";
        const string ToolAllow = "the tool's allowance for this avatar (avistry_request allow_tool_setup)";

        static Dictionary<(Kind, string), ActionEntry> s_index;

        static ActionEntry Find(Kind kind, string action)
        {
            if (s_index == null)
            {
                var index = new Dictionary<(Kind, string), ActionEntry>();
                foreach (var e in Actions)
                {
                    if (!index.TryAdd((e.kind, e.name), e)) throw new InvalidOperationException("Two helper actions named " + e.name);
                }
                s_index = index;
            }
            return action != null && s_index.TryGetValue((kind, action), out var hit) ? hit : null;
        }

        static IEnumerable<string> ListedNames(Kind kind) =>
            Actions.Where(e => e.kind == kind && e.Listed && !e.Has(Rule.ReviewedPlanOnly)).Select(e => e.name);

        // Edit actions that can't be a step of a batch, preview, plan or macro.
        static bool NotAStep(string action) => Find(Kind.Edit, action)?.Has(Rule.NotAStep) ?? false;

        // Steps whose files or saved notes Undo can't fully take back, so dry runs and previews refuse them.
        static bool KeepsFiles(string action) => Find(Kind.Edit, action)?.Has(Rule.KeepsFiles) ?? false;

        static bool OnActiveLayer(string action) => Find(Kind.Edit, action)?.Has(Rule.ActiveLayer) ?? false;

        // The guard of every write: Unity and the person are not busy, and the rate limit has room.
        static AgentResult Guard(string action, AvatarTextureWindow w) => BusyCheck(action, w) ?? (TakeWriteSlot() ? null : TooFast(action));

        static AgentResult CheckPre(ActionEntry e, Call c)
        {
            string action = c.Action;
            if ((e.pre & Pre.Window) != 0 && c.W == null) return NoWindow(action);
            if ((e.pre & Pre.Idle) != 0)
            {
                var busy = BusyCheck(action, c.W);
                if (busy != null) return busy;
            }
            if ((e.pre & Pre.Slot) != 0 && !TakeWriteSlot()) return TooFast(action);
            if ((e.pre & Pre.Avatar) != 0 && !RequireAvatar(action, out c.Root, out var fail)) return fail;
            if ((e.pre & Pre.Files) == Pre.Files && !(e.Has(Rule.PlanOnly) && (c.A.planOnly ?? false))) return NeedsFiles(action, c.Root);
            return null;
        }

        // Hands-off check, preconditions, then the handler. Null means the tool has no action called that.
        static AgentResult Invoke(Kind kind, string action, AgentArgs a)
        {
            var e = Find(kind, action);
            // A mistyped name is still checked against the person's marks, so that refusal does not depend on the typo.
            if (e == null) return kind == Kind.Edit ? HandsOffRefuse(action, a) : null;
            if (kind == Kind.Edit && !e.Has(Rule.SkipHandsOff))
            {
                var marked = HandsOffRefuse(action, a);
                if (marked != null) return marked;
            }
            var c = new Call { Action = action, A = a };
            return CheckPre(e, c) ?? e.run(c);
        }

        static readonly ActionEntry[] Actions =
        {

            Rd("overview", c => ReadOverview(c.A),
                "", "Where things stand in every module, the avatar and its pinned notes. Call this first."),
            Rd("actions", c => ReadActions(c.A),
                "query", "This list.", rule: Rule.NotInMany),
            Rd("status", c => ReadStatus(c.A),
                "", "The Textures window: target, layers, selection, open request."),
            Rd("avatars", c => ReadAvatars(c.A),
                "", "Avatars in the open scenes and which one is current."),
            Rd("avatar_inspect", c => ReadAvatarInspection(c.Root, c.A),
                "kind (objects, renderers, shapes, bindings), avatar_id, object_id, part_id, query, offset, max",
                "Find saved scene IDs, visibility, materials, blend-shape weights and authored clip bindings.", pre: Pre.Avatar),
            Rd("avatar_reference", c => ReadAvatarReference(c.A),
                "query, topic, offset, max", "Searches offline summaries and official links for VRChat avatar creation, platform limits, components and SDK workflows."),
            Rd("poiyomi_options", c => ReadPoiyomiOptions(c.A),
                "kind (material, shaders, defaults or guide), part_id, material_slot, avatar_id, shader, query, offset, max",
                "Find installed Poiyomi variants and inspect property names, values, controls and dependencies, or look up workflow guidance."),
            Rd("parts", c => ReadParts(c.W, c.A),
                "", "Parts (meshes) of the avatar with their materials and textures.", "the Avistry window", pre: Pre.Window),
            Rd("textures", c => ReadTextures(c.W, c.A),
                "", "Textures of the picked material.", Win, pre: Pre.Window),
            Rd("layers", c => ReadLayers(c.W, c.A),
                "", "The layer stack with settings.", Win, pre: Pre.Window),
            Rd("pieces", c => ReadPieces(c.W, c.A),
                "part, offset, max", "Pieces (UV islands): bounds, area, mean colour, main bone, side, height.", Win, pre: Pre.Window),
            Rd("selection", c => ReadSelection(c.W, c.A),
                "", "The selected pieces: coverage, bounds, parts, bones, palette, brightness histogram and a 32×32 text map.", Win, pre: Pre.Window),
            Rd("look", c => ReadLook(c.W, c.A),
                "", "The composed result as palette and histogram, and what changed since the last look. Use it to check your work.", Win, pre: Pre.Window),
            Rd("history", c => ReadHistory(c.W, c.A),
                "", "The tool's own history steps.", Win, pre: Pre.Window),
            Rd("last_save", c => ReadLastSave(c.W, c.A),
                "", "Files the last save made.", Win, pre: Pre.Window),
            Rd("features", c => ReadFeatures(c.Root, c.A),
                "", "Switches (Animations & Toggles): ids, menu paths, hidden or shown, synced bits.", pre: Pre.Avatar),
            Rd("findings", c => ReadFindings(c.Root, c.A),
                "", "Checks in Animations & Toggles, with the fix each offers.", pre: Pre.Avatar),
            Rd("menu", c => ReadMenu(c.Root, c.A),
                "", "The avatar's menu pages and items, for rename and move.", pre: Pre.Avatar),
            Rd("performance", c => ReadPerformance(c.Root, c.A),
                "cap", "VRChat performance rank on PC and Quest, every row, advice; cap gives a texture memory what-if.", pre: Pre.Avatar),
            Rd("upload_check", c => ReadUploadCheck(c.Root, c.A),
                "", "The Before you upload list.", pre: Pre.Avatar),
            Rd("notes", c => ReadNotes(c.Root, c.A),
                "topic, query", "The helper's notes about this avatar. Pinned notes are the person's wishes.", pre: Pre.Avatar),
            Rd("harmony", c => ReadHarmony(c.A),
                "colour, scheme", "Colours that go with a colour: complementary, analogous, triad, split or mono."),
            Rd("many", c => ReadMany(c.A),
                "reads (≤ 8) and their parameters", "Runs several reads in one call; each answer has ok, data and rev.", rule: Rule.NotInMany),
            Rd("region", c => ReadRegion(c.A),
                "ids, part, bone, from_uv + to_uv, or text", "Colours, bounds and a text map of an area. The selection stays as it is.", Win),
            Rd("colour_balance", c => ReadColourBalance(c.A),
                "", "Which parts share a colour family and which one sticks out.", Win),
            Rd("mask", c => ReadMask(c.A),
                "layer_id", "What a layer's mask covers, as a 32×32 text map.", Win),
            Rd("decal_check", c => ReadDecalCheck(c.A),
                "layer_id", "Flags image layers that cross a piece edge, overlap other pieces or are stretched.", Win),
            Rd("shared_texture", c => ReadSharedTexture(c.A),
                "", "Other parts and materials that use the texture being edited.", Win),
            Rd("audit", c => ReadAudit(c.A),
                "platform", "One ranked list of everything wrong with the avatar: Checks, PC and Quest rank and upload problems, each explained simply with its fix."),
            Rd("fix_plan", c => ReadFixPlan(c.A),
                "platform", "Fixes in order, each marked undoable or not, with the rank reached after each."),
            Rd("rank_path", c => ReadRankPath(c.A),
                "goal, platform", "The fewest changes that reach a performance rank."),
            Rd("quest_check", c => ReadQuestCheck(c.A),
                "", "Quest readiness: shaders, components Quest removes, polygon and bone limits, with counts."),
            Rd("param_budget", c => ReadParamBudget(c.A),
                "planned", "Synced parameter bits left, and the cheapest way to add the switches you plan."),
            Rd("switch_conflicts", c => ReadSwitchConflicts(c.A),
                "", "Switches that drive the same object or material."),
            Rd("upload_ready", c => ReadUploadReady(c.A),
                "", "Pass or fail for each upload check, the first blocker and what changed since last time."),
            Rd("journal", c => ReadJournal(c.A),
                "max", "What the helper changed on this avatar, across sessions."),
            Rd("palette", c => ReadPalette(c.A),
                "", "The avatar's accepted colours by name. recolour_to, harmony and others take these names as colours."),
            Rd("recipes", c => ReadRecipes(c.A),
                "", "Built-in looks for the recipe action."),
            Rd("macros", c => ReadMacros(c.A),
                "", "Step lists the person saved, for run_macro."),
            Rd("changes", c => ReadChanges(c.A),
                "", "Everything the helper changed this session, newest first, with which can still be taken back."),
            Rd("hands_off", c => ReadHandsOff(c.A),
                "", "Pieces, layers and switches the person marked hands off. Read them, never change them."),
            Rd("glossary", c => ReadGlossary(c.A),
                "concept or query", "The tool's own words for a concept."),
            Rd("tools", c => ReadToolList(c.A),
                "", "Every community tool (Modular Avatar, Avatar Optimizer, VRCQuestTools and others): installed, version, missing packages, what it is for, which helper actions it supports and whether it is on this avatar."),
            Rd("tool_status", c => ReadToolStatus(c.A),
                "tool", "One tool on this avatar: its components with their settings, the switches that change the upload, and conflicts."),
            Rd("tool_explain", c => ReadToolExplain(c.A),
                "tool, topic", "Plain words about a tool, a component key, a setting or a d4rk preset."),
            Rd("upload_effects", c => ReadUploadEffects(c.A),
                "", "What each installed tool does to this avatar at upload, in build order, with the components that drive it and the conflicts."),

            Ed("batch", c => EditBatch(c.A),
                "steps (≤ 50, each may have step_name and use \"$name.key\"), name, dry_run", "Runs edit steps as one Ctrl+Z step. If a step fails, nothing stays. dry_run reports and puts everything back. Files a step makes (Avistry copies, notes, dream PNGs) stay; dry_run refuses those steps.", rule: Rule.NotAStep | Rule.SkipHandsOff),
            Ed("open_window", c => EditOpenWindow(c.Action),
                "", "Opens the Avistry window.", rule: Rule.NotAStep),
            Ed("set_avatar", c => EditSetAvatar(c.W, c.A),
                "avatar or avatar_id", "Chooses the avatar the modules work on.", pre: Pre.Guard),
            Ed(PartActiveAction, c => EditReviewedAvatarPart(c.Root, c.A),
                "object_id, enabled", "Changes a child object's active state.", "a reviewed plan and a saved scene",
                pre: Pre.Avatar | Pre.Guard, rule: Rule.ReviewedPlanOnly),
            Ed(RendererEnabledAction, c => EditReviewedAvatarPart(c.Root, c.A),
                "part_id, enabled", "Changes whether a mesh renderer is enabled.", "a reviewed plan and a saved scene",
                pre: Pre.Avatar | Pre.Guard, rule: Rule.ReviewedPlanOnly),
            Ed(ShapeWeightAction, c => EditReviewedAvatarPart(c.Root, c.A),
                "part_id, shape, value (0–100)", "Sets a skinned part's current blend-shape weight.",
                "a reviewed plan and a saved scene", pre: Pre.Avatar | Pre.Guard, rule: Rule.ReviewedPlanOnly),
            Ed("set_target", c => EditSetTarget(c.W, c.A),
                "part or part_id, material_slot, texture, on_layers", "Picks the part, material and texture to edit.", "the Avistry window", pre: Pre.Window | Pre.Guard),
            Ed("set_tab", c => EditSetTab(c.W, c.A),
                "tab", "Shows a Textures tab.", "the Avistry window", pre: Pre.Window | Pre.Guard),
            Ed("select", c => EditSelect(c.W, c.A),
                "mode (set, add, remove, clear, invert, all), ids", "Selects pieces by id.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.SkipHandsOff),
            Ed("select_more", c => EditSelectMore(c.W, c.A),
                "how (wand, lasso, box, grow, shrink, mirror, bone, part, colour), mode, u, v, tolerance, contiguous, points, from_uv, to_uv, ids, name, colour",
                "The Select tab's tools. Echoes what was selected.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.SkipHandsOff),
            Ed("add_layer", c => EditAddLayer(c.W, c.A),
                "kind, name", "Adds an adjustment or paint layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("set_layer", c => EditSetLayer(c.W, c.A),
                "layer_id, name, enabled, opacity, blend, mask_mode, ids, clip, fields", "Changes a layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("move_layer", c => EditMoveLayer(c.W, c.A),
                "layer_id, to_index", "Moves a layer (0 is the bottom).", Win, pre: Pre.Window | Pre.Guard),
            Ed("duplicate_layer", c => EditDuplicateLayer(c.W, c.A),
                "layer_id", "Duplicates a layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("delete_layer", c => EditDeleteLayer(c.W, c.A),
                "layer_id", "Deletes a layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("select_layer", c => EditSelectLayer(c.W, c.A),
                "layer_id", "Makes a layer the active one.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.SkipHandsOff),
            Ed("layer_menu", c => EditLayerMenu(c.W, c.A),
                "layer_id, item (merge_down, group, clear_paint, mask_show, mask_hide, select_pieces, solo)", "The layer ⋮ menu.", Win, pre: Pre.Window | Pre.Guard),
            Ed("recolour", c => EditRecolour(c.W, c.A, false),
                "ids or part, hue, saturation, brightness, name", "Shifts the colour of pieces.", Win, pre: Pre.Window | Pre.Guard),
            Ed("recolour_to", c => EditRecolour(c.W, c.A, true),
                "ids or part, colour, swatch, match_brightness, name", "Recolours pieces to a colour, keeping shading.", Win, pre: Pre.Window | Pre.Guard),
            Ed("tint", c => EditTint(c.W, c.A),
                "colour, strength", "Tints the current colour part.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.ActiveLayer),
            Ed("brush", c => EditBrush(c.W, c.A),
                "colour, size, hardness, opacity, mode", "Sets the brush.", Win, pre: Pre.Window | Pre.Guard),
            Ed("stroke", c => EditStroke(c.W, c.A),
                "points, pressure", "Paints one stroke in UV space.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.ActiveLayer),
            Ed("gradient", c => EditGradient(c.W, c.A),
                "from_uv, to_uv", "Draws a gradient.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.ActiveLayer),
            Ed("dream", c => EditDream(c.W, c.A),
                "pattern or shape, colours, scale, angle, seed, softness, ids, on_piece, position, size_uv, rotation, tiled, name",
                "Draws a pattern or shape into a new image and adds it as a layer. Echoes the placement.", Win + " and " + Files, pre: Pre.Window | Pre.Guard, rule: Rule.KeepsFiles),
            Ed("pick_colour", c => EditPickColour(c.W, c.A),
                "u, v", "Picks the brush colour from the texture.", Win, pre: Pre.Window | Pre.Guard),
            Ed("history_go_to", c => EditHistoryGoTo(c.W, c.A),
                "index", "Goes to a step of the tool's history.", Win, pre: Pre.Window | Pre.Guard, rule: Rule.NotAStep),
            Ed("undo_last", c => UndoLast(c.W, c.Action),
                "", "Undoes the helper's last step, if it is still the newest.", pre: Pre.Guard, rule: Rule.NotAStep),
            Ed("hide_switch", c => EditHideSwitch(c.W, c.Root, c.A),
                "feature_id or feature_ids", "Hides switches from the menu.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("bring_back", c => EditBringBack(c.W, c.Root, c.A),
                "feature_id or feature_ids", "Brings hidden switches back.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("remove_switch", c => EditRemoveSwitch(c.W, c.Root, c.A),
                "feature_id, plan_only", "Removes a switch completely; plan_only shows what would go.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles | Rule.PlanOnly),
            Ed("switch_settings", c => EditSwitchSettings(c.W, c.Root, c.A),
                "feature_id, default_value, saved, menu_name", "Starts as, remembered, menu name.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("rename_menu_item", c => EditRenameMenuItem(c.W, c.Root, c.A),
                "page, index, name", "Renames a menu item.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("move_menu_item", c => EditMoveMenuItem(c.W, c.Root, c.A),
                "page, index, to_page, to_index", "Moves a menu item.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("fix_finding", c => EditFixFinding(c.W, c.Root, c.A),
                "code, index", "Runs a Checks fix.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles),
            Ed("create_switch", c => EditCreateSwitch(c.W, c.Root, c.A),
                "kind (switch, slider, pick_one), name, objects, synced, plan_only", "Makes a new switch; plan_only shows errors and cost.", Files, pre: Pre.Guard | Pre.Avatar | Pre.Files, rule: Rule.KeepsFiles | Rule.PlanOnly),
            Ed("try_switch", c => EditTrySwitch(c.W, c.Root, c.A),
                "feature_id, value, option", "Previews a switch on the avatar. Changes nothing.", pre: Pre.Guard | Pre.Avatar),
            Ed("stop_try", c => EditStopTry(c.W, c.A),
                "", "Stops the preview.", pre: Pre.Guard),
            Ed("remember", c => EditRemember(c.W, c.Root, c.A),
                "topic, text, about, pinned", "Adds a note about this avatar.", "the avatar's file allowance for the first note", pre: Pre.Guard | Pre.Avatar, rule: Rule.KeepsFiles),
            Ed("update_note", c => EditUpdateNote(c.W, c.Root, c.A),
                "note_id, text, topic, about, pinned", "Changes a note.", pre: Pre.Guard | Pre.Avatar, rule: Rule.KeepsFiles),
            Ed("forget", c => EditForget(c.W, c.Root, c.A),
                "note_id", "Removes a note.", pre: Pre.Guard | Pre.Avatar, rule: Rule.KeepsFiles),
            Ed("recipe", c => EditRecipe(c.W, c.A),
                "recipe, parts or ids, amount", "Applies a built-in look (from recipes) as layers, in one Ctrl+Z step.", Win, rule: Rule.NotAStep),
            Ed("restyle", c => EditRestyle(c.W, c.A),
                "style, parts, amount", "Restyles parts (pastel, darker, warmer...) with adjustment layers that keep the shading.", Win, rule: Rule.NotAStep),
            Ed("match_part", c => EditMatchPart(c.W, c.A),
                "part or ids, like", "Recolours a part to fit another part's colours, as a new layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("save_macro", c => EditSaveMacro(c.W, c.A),
                "name, steps", "Saves a step list by name for any avatar.", "the avatar's file allowance the first time", pre: Pre.Guard, rule: Rule.NotAStep),
            Ed("run_macro", c => EditRunMacro(c.W, c.A),
                "macro, parts", "Runs a saved macro as one Ctrl+Z step.", rule: Rule.NotAStep),
            Ed("forget_macro", c => EditForgetMacro(c.W, c.A),
                "macro", "Removes a saved macro.", pre: Pre.Guard, rule: Rule.NotAStep),
            Ed("layer_mask", c => EditLayerMask(c.W, c.A),
                "layer_id, op (set, add, subtract, invert), ids, part, bone, from_uv + to_uv", "Shapes a layer's mask.", Win, pre: Pre.Window | Pre.Guard),
            Ed("place_image", c => EditPlaceImage(c.W, c.A),
                "image, on_piece or ids, rotation, mirror, margin, name", "Fits a PNG from the project onto a piece as an image layer.", Win, pre: Pre.Window | Pre.Guard),
            Ed("save_colour", c => EditSaveColour(c.W, c.A),
                "name, colour", "Adds a named colour to the avatar's palette.", Files, pre: Pre.Guard, rule: Rule.KeepsFiles),
            Ed("forget_colour", c => EditForgetColour(c.W, c.A),
                "name", "Removes a colour from the palette.", pre: Pre.Guard, rule: Rule.KeepsFiles),
            Ed("name_thing", c => EditNameThing(c.W, c.A),
                "word, part, ids or bone", "Remembers the person's own word for a part, pieces or a bone.", Files, pre: Pre.Guard, rule: Rule.KeepsFiles),
            Ed("forget_name", c => EditForgetName(c.W, c.A),
                "word", "Forgets one of those words.", pre: Pre.Guard, rule: Rule.KeepsFiles),
            Ed("handoff", c => EditHandoff(c.W, c.A),
                "done, next", "Leaves a short done/next note; overview shows it first next time.", Files, pre: Pre.Guard, rule: Rule.KeepsFiles),
            Ed("revert_to", c => EditRevertTo(c.W, c.A),
                "index", "Takes the avatar back to just before a helper change from changes, if the person changed nothing since.", pre: Pre.Guard, rule: Rule.NotAStep),
            Ed("start_trial", c => EditStartTrial(c.W, c.A),
                "", "Starts a trial: the person can keep or discard everything the helper does from here.", pre: Pre.Guard, rule: Rule.NotAStep),
            Ed("add_tool_component", c => EditAddToolComponent(c.A),
                "component, object, settings, plan_only; some keys also part, objects, name, shape_keys, into, bone, mode, swaps or parameters",
                "Adds one tool component from a fixed list (tool_explain lists the keys and what each add needs). It changes the upload; plan_only says what it would do.", ToolAllow, rule: Rule.PlanOnly),
            Ed("set_tool_component", c => EditSetToolComponent(c.A),
                "component, object, settings", "Changes allowed settings of a tool component; returns old, new and effective values.", ToolAllow),
            Ed("remove_tool_component", c => EditRemoveToolComponent(c.A),
                "component, object, plan_only", "Removes one tool component Avistry may set up; Ctrl+Z puts it back.", ToolAllow, rule: Rule.PlanOnly),
            Ed("optimize_setup", c => EditOptimizeSetup(c.A),
                "plan_only", "Turns on upload optimisation: Avatar Optimizer's Trace and Optimize if it is installed, otherwise d4rk with its Standard preset. Never both.", ToolAllow, rule: Rule.PlanOnly),

            Rq("status", c => RequestStatus(c.A), null, null, rule: Rule.Looks),
            Rq("allow_avatar_files", c => RequestAvatarFiles(c.A),
                "", "Asks once to let the helper make Avistry's own files for this avatar until Unity closes."),
            Rq("preview", c => RequestPreview(c.A),
                "steps, name", "Applies steps for the person to see, then waits for Apply or Skip; Skip takes them back."),
            Rq("plan", c => RequestPlan(c.A),
                "steps, name", "Shows the steps as a list the person can untick, then runs the ticked ones as one Ctrl+Z step."),
            Rq("save_png", c => RequestWindowWork(c.W, c.A),
                "", "Saves a new PNG and material copy.", Win, pre: Pre.Window | Pre.Idle),
            Rq(PoiyomiMaterialKind, c => RequestPoiyomiMaterial(c.Root, c.A),
                "part_id, material_slot, avatar_id, options, plan_only; optional shader with mode shader_defaults",
                "Reviews Poiyomi settings and asks to save a new material for one renderer slot. Get exact names from poiyomi_options.",
                pre: Pre.Avatar | Pre.Idle),
            Rq("bake_ao", c => RequestWindowWork(c.W, c.A),
                "", "Bakes ambient occlusion into a new image and layer.", Win, pre: Pre.Window | Pre.Idle),
            Rq("make_normal_map", c => RequestWindowWork(c.W, c.A),
                "use", "Makes a new normal map.", Win, pre: Pre.Window | Pre.Idle),
            Rq("make_face_shadow", c => RequestWindowWork(c.W, c.A),
                "use", "Makes a new face shadow map from the selected pieces.", Win, pre: Pre.Window | Pre.Idle),
            Rq("picture", c => RequestWindowWork(c.W, c.A),
                "size, view (texture or pieces)", "A picture of the texture, or a numbered map of the pieces.", Win, pre: Pre.Window | Pre.Idle),
            Rq("allow_tool_setup", c => RequestToolSetup(c.A),
                "tool", "Asks once to let the helper add and change this tool's components on this avatar until Unity closes."),
            Rq("open_tool", c => RequestOpenTool(c.A),
                "tool", "Opens a tool's own window for the person, pointed at the avatar where the tool allows it."),
            Rq("quest_setup", c => RequestQuestSetup(c.A),
                "", "Shows what an Android (Quest) upload would change, then adds VRCQuestTools' Avatar Converter Settings after Allow. PC uploads stay as they are."),
            Rq("run_tool_step", c => RequestToolStep(c.A),
                "step (ma_setup_outfit with object, add_play_tester with tool, play_test)", "Runs one tool step after Allow: Modular Avatar's Setup Outfit, adding a Play tester to the scene, or entering Play mode. The person sees how to undo it."),
            Rq("cancel", c => RequestCancel(c.A),
                "", "Cancels the open request.", rule: Rule.Looks),
        };
    }
}

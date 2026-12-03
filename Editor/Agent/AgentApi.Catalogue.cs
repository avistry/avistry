using System;
using System.Collections.Generic;

namespace Avistry.Textures
{
    // The actions read: every listed entry of the action table, so a helper learns the whole surface with one call.
    internal static partial class AgentApi
    {
        static AgentResult ReadActions(AgentArgs a)
        {
            var list = new List<object>();
            string q = a.query?.Trim();
            foreach (var x in Actions)
            {
                if (!x.Listed) continue;
                if (!string.IsNullOrEmpty(q) && x.name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    x.does.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool planStep = x.Has(Rule.ReviewedPlanOnly);
                var d = D(("tool", ToolWord(planStep ? Kind.Request : x.kind)), ("action", planStep ? "plan" : x.name), ("does", x.does));
                if (planStep) d["step_action"] = x.name;
                if (x.parameters.Length > 0) d["params"] = x.parameters;
                if (x.needs.Length > 0) d["needs"] = x.needs;
                list.Add(d);
            }
            return AgentResult.Ok(a.action, D(
                ("actions", list),
                ("tips", new List<object>
                {
                    "Start with overview. Read notes before changing anything, and remember what the person tells you.",
                    "Use avatar_inspect to find object IDs, renderer IDs, blend shapes and clip bindings. Send scene edits as steps in plan.",
                    "Use avatar_reference for VRChat avatar guidance. Use poiyomi_options to inspect the installed shader, then set_poiyomi_options with plan_only to review settings before requesting a material copy.",
                    "A part is a mesh; a piece is a UV island. Coordinates are UV, 0 to 1, with v = 1 at the top.",
                    "Use batch for several edits: one Ctrl+Z step, all or nothing. Try dry_run first when unsure.",
                    "Check your work with look (numbers) before asking for a picture.",
                    "Send since = rev on a repeated read: an unchanged answer is tiny. Use many to read several things at once.",
                    "A failed call may carry nearest and try: the closest valid words and the corrected call.",
                    "Switch edits, dream and the first note need avistry_request allow_avatar_files once per avatar.",
                    "Tool components change what is uploaded: they need avistry_request allow_tool_setup once per avatar and tool. Read tools first.",
                })));
        }
    }
}

using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal class ModulesWindow : AvistryShellWindow
    {
        protected override string HomeModule => AvistryContext.Modules;
        protected override Vector2 MinSize => new Vector2(360, 380);

        [MenuItem("Tools/Avistry/Modules", false, 50)]
        internal static void Open() => OpenModule(AvistryContext.Modules, typeof(ModulesWindow));
    }

    // The launcher: five tasks, one version line. More options adds one closed card with the module switches and
    // the tools Avistry works with. Updates, What's new, Report a problem and the Glossary live in the gear menu.
    [Serializable]
    internal sealed class ModulesView : IModuleView
    {
        [SerializeField] Vector2 _scroll;
        // Kept under its old name: it is the open flag of the "Modules and tools" card.
        [SerializeField] bool _toolsOpen;
        [SerializeField] int _toolFilter;
        [SerializeField] int _section;
        // "How do I add a tool?" lands here even in the simple view, where the card is otherwise left out.
        [NonSerialized] bool _toolsRequested;
        [NonSerialized] IModuleHost _host;

        const float TaskHeight = 40f, TurnOnWidth = 64f;
        static bool s_pro;
        static GUIStyle s_taskTitle, s_taskBody;

        public void Activate(IModuleHost host)
        {
            _host = host;
            ModuleRegistry.Changed += Repaint;
            CommunityTools.Changed += Repaint;
        }

        public void Deactivate()
        {
            ModuleRegistry.Changed -= Repaint;
            CommunityTools.Changed -= Repaint;
        }

        void Repaint() => _host?.Repaint();

        public string Page => null;
        public string Focus => null;

        // "tools" opens the list of community tools, for "How do I add a tool?" in Performance.
        public void Apply(string page, string focus)
        {
            if (page != "tools") return;
            _toolsOpen = true;
            _toolsRequested = true;
            _section = 1;
        }

        static void EnsureStyles()
        {
            if (s_taskTitle != null && s_pro == EditorGUIUtility.isProSkin) return;
            s_pro = EditorGUIUtility.isProSkin;
            s_taskTitle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12, clipping = TextClipping.Clip, wordWrap = false };
            s_taskBody = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip, wordWrap = false };
        }

        public void OnGUI(Rect area)
        {
            EnsureStyles();
            StudioGUI.BeginPage(ref _scroll, null, null, null, 640f);
            for (int i = 0; i < LauncherCount; i++) DrawTask(i);
            GUILayout.Space(2);
            StudioGUI.HintLine(UpdateCheck.VersionLine);

            if (StudioMode.Advanced || _toolsRequested)
            {
                GUILayout.Space(6);
                DrawModulesAndTools();
            }
            StudioGUI.EndPage();
        }

        internal const int LauncherCount = 5;

        static string LauncherLabel(int i) => i switch
        {
            0 => Loc.T("Change a colour"),
            1 => Loc.T("Add a clothing switch"),
            2 => Loc.T("Make my avatar run better"),
            3 => Loc.T("Fix or paint a texture"),
            _ => Loc.T("Before you upload"),
        };

        static string LauncherHint(int i) => i switch
        {
            0 => Loc.T("Recolour a part of your avatar on a copy."),
            1 => Loc.T("A switch that shows or hides it."),
            2 => Loc.T("See your rank and what to fix first."),
            3 => Loc.T("Paint or touch up a texture. Originals stay safe."),
            _ => Loc.T("One checklist of what to fix first."),
        };

        internal static string LauncherModule(int i) => i == 0 || i == 3 ? AvistryContext.Textures : i == 1 ? AvistryContext.Features : i == 2 ? AvistryContext.Performance : AvistryContext.UploadCheck;

        internal static string LauncherPage(int i) => i == 0 ? "Colour" : i == 1 ? "Create" : i == 3 ? "Paint" : null;

        // One icon per row: two rows open Textures and the checklist's own neutral icon is a blank circle.
        static Texture LauncherIcon(int i, string id)
        {
            string[] names = i == 0 ? new[] { "ColorPicker.CycleColor", "Material Icon" }
                : i == 1 ? new[] { ModuleBar.IconOf(id) }
                : i == 2 ? new[] { ModuleBar.IconOf(id) }
                : i == 3 ? new[] { ModuleBar.IconOf(id) }
                // Never the red or green result icon: that state belongs to the switcher on the page itself.
                : new[] { "UnityEditor.ConsoleWindow", "d_FilterByLabel" };
            foreach (var n in names)
            {
                if (n == null) continue;
                var tex = StudioGUI.Icon(n, " ").image;
                if (tex != null) return tex;
            }
            return null;
        }

        // Why a launcher button cannot open its page, or null.
        static string LauncherWhy(int i)
        {
            string id = LauncherModule(i);
            if (id == AvistryContext.UploadCheck) return null;
            var m = ModuleRegistry.Find(id);
            if (m == null || !m.Available) return Loc.T("Not available in this project yet.");
            return ModuleRegistry.IsEnabled(id) ? null : Loc.T("Switched off. Turn it on to use this.");
        }

        // One button: the task as the title, one line under it. A switched-off module says so on the same button
        // and carries its own Turn on, so nobody has to find the module list first.
        void DrawTask(int i)
        {
            string id = LauncherModule(i);
            string why = LauncherWhy(i);
            var m = ModuleRegistry.Find(id);
            bool off = why != null && m != null && m.Available && !ModuleRegistry.IsEnabled(id);
            var r = GUILayoutUtility.GetRect(0, TaskHeight, GUILayout.ExpandWidth(true));
            GUILayout.Space(3);
            float turnW = off ? TurnOnWidth : 0f;
            var btn = new Rect(r.x, r.y, r.width - (off ? turnW + 4f : 0f), r.height);

            bool prev = GUI.enabled;
            GUI.enabled = prev && why == null;
            bool clicked = GUI.Button(btn, GUIContent.none);
            GUI.enabled = prev;
            if (Event.current.type == EventType.Repaint)
            {
                var icon = LauncherIcon(i, id);
                float textX = btn.x + 10f;
                if (icon != null)
                {
                    GUI.DrawTexture(new Rect(btn.x + 10f, btn.center.y - 10f, 20f, 20f), icon, ScaleMode.ScaleToFit);
                    textX += 28f;
                }
                var pad = new Rect(textX, btn.y + 4f, Mathf.Max(0f, btn.xMax - 10f - textX), 16f);
                GUI.Label(pad, StudioGUI.Fit(LauncherLabel(i), s_taskTitle, pad.width), s_taskTitle);
                string line = why ?? LauncherHint(i);
                var body = new Rect(pad.x, pad.yMax - 1f, pad.width, 16f);
                GUI.Label(body, StudioGUI.Fit(line, s_taskBody, body.width), s_taskBody);
            }
            if (why != null) StudioGUI.TipOver(btn, why);
            if (off)
            {
                var tr = new Rect(btn.xMax + 4f, r.y + (r.height - 22f) * 0.5f, turnW, 22f);
                if (GUI.Button(tr, new GUIContent(Loc.T("Turn on"), Loc.T("Switch this module on. It only shows its window.")), EditorStyles.miniButton))
                {
                    ModuleRegistry.SetEnabled(id, true);
                    GUIUtility.ExitGUI();
                }
            }
            if (clicked)
            {
                Launch(i);
                GUIUtility.ExitGUI();
            }
        }

        // With exactly one avatar in the scene it becomes the shared avatar first, so the page opens on it.
        internal void Launch(int i)
        {
            if (AvistryContext.CurrentAvatar == null)
            {
                var avatars = AvistryContext.SceneAvatars();
                if (avatars.Count == 1) AvistryContext.SetCurrentAvatar(avatars[0]);
            }
            _host?.Navigate(LauncherModule(i), LauncherPage(i));
        }

        static string FootShort(ModuleFootprint f) =>
            f == ModuleFootprint.AddsToAvatar ? Loc.T("Changes on your click") : f == ModuleFootprint.ReadOnly ? Loc.T("Only reads") : Loc.T("Adds nothing");

        static string FootPrefix(ModuleFootprint f) =>
            f == ModuleFootprint.AddsToAvatar ? Loc.T("Changes your avatar only when you press a button") : f == ModuleFootprint.ReadOnly ? Loc.T("Safe: only reads") : Loc.T("Safe: adds nothing");

        static Color FootColour(ModuleFootprint f) =>
            f == ModuleFootprint.AddsToAvatar ? StudioGUI.Accent : f == ModuleFootprint.ReadOnly ? StudioGUI.InfoBlue : StudioGUI.CardGood;

        void DrawModulesAndTools()
        {
            bool showingTools = _section == 1;
            var tools = showingTools ? CommunityTools.All : null;
            var usage = showingTools ? Usage() : null;
            var all = ModuleRegistry.All;
            string summary;
            if (showingTools)
            {
                int found = 0, used = 0;
                foreach (var t in tools)
                {
                    if (t.Found) found++;
                    if (OnAvatar(usage, t.Id)) used++;
                }
                summary = used > 0 ? Loc.F("{0} of {1} found, {2} on this avatar", found, tools.Count, used)
                    : Loc.F("{0} of {1} found", found, tools.Count);
            }
            else
            {
                int on = 0;
                foreach (var m in all) if (ModuleRegistry.IsEnabled(m.Id)) on++;
                summary = Loc.F("{0} of {1} on", on, all.Count);
            }
            bool open = StudioGUI.Card(ref _toolsOpen, Loc.T("Modules and tools"), summary, null, FillCardMenu);
            if (open)
            {
                _section = StudioGUI.Segmented(_section, new[] { new GUIContent(Loc.T("Modules")), new GUIContent(Loc.T("Tools we work with")) });
                GUILayout.Space(2);
                if (_section == 0)
                    for (int i = 0; i < all.Count; i++) DrawModuleRow(all[i]);
                else DrawTools(tools ?? CommunityTools.All, showingTools ? usage : Usage());
            }
            StudioGUI.EndCard();
        }

        // Which tools the avatar uses is extra detail for More options; the simple view stays as it was.
        static ToolUsage Usage() => StudioMode.Advanced ? ToolUsage.Of(AvistryContext.CurrentAvatar) : null;

        // NDMF has no components of its own; it counts as used when a tool it runs is on the avatar.
        static bool OnAvatar(ToolUsage usage, string id) =>
            usage != null && (CommunityTools.Find(id)?.OnAvatar(usage) ?? usage.Has(id));

        // The play-mode testers live on their own scene object, never inside the avatar; ToolUsage answers which one is on.
        static bool InScene(ToolUsage usage, string id) => usage != null && usage.HasPlayTester(id);

        void FillCardMenu(GenericMenu menu)
        {
            menu.AddItem(new GUIContent(Loc.T("Check tools again"), Loc.T("Looks for the tools in this project again.")), false, CommunityTools.Invalidate);
            menu.AddSeparator("");
            var names = StudioMode.Advanced
                ? new[] { Loc.T("All"), Loc.T("Installed"), Loc.T("Missing"), Loc.T("On this avatar") }
                : new[] { Loc.T("All"), Loc.T("Installed"), Loc.T("Missing") };
            for (int i = 0; i < names.Length; i++)
            {
                int pick = i;
                StudioGUI.AddItem(menu, Loc.T("Show tools") + "/" + names[i], true, null, () => { _section = 1; _toolFilter = pick; Repaint(); }, _toolFilter == i);
            }
        }

        void DrawModuleRow(IAvistryModule m)
        {
            bool enabled = ModuleRegistry.IsEnabled(m.Id);
            string tip = m.Summary + "\n" + FootPrefix(m.Footprint) + ": " + m.FootprintNote;
            string openWhy = !m.Available ? Loc.T("Not available in this project yet.") : !enabled ? Loc.T("Switch this on to open it.") : null;
            string id = m.Id;
            var spec = new StudioGUI.RowSpec
            {
                name = m.Name,
                tooltip = tip,
                chip = FootShort(m.Footprint),
                chipTint = FootColour(m.Footprint),
                rightText = m.AlwaysOn ? Loc.T("Always on") : null,
                primary = m.AlwaysOn ? null : new GUIContent(enabled ? Loc.T("On") : Loc.T("Off"), enabled ? Loc.T("Switch this off. It only hides its window.") : Loc.T("Switch this on.")),
                primaryEnabled = m.Available,
                primaryWhy = m.Available ? null : Loc.T("Not available in this project yet."),
                menu = menu =>
                {
                    StudioGUI.AddItem(menu, Loc.T("Open"), openWhy == null, openWhy, () => _host?.Navigate(id));
                    StudioGUI.AddItem(menu, Loc.T("Open in its own window"), openWhy == null, openWhy, () => EditorApplication.delayCall += m.Open);
                },
            };
            var hit = StudioGUI.ListRow(spec);
            if (hit == StudioGUI.RowHit.Primary)
            {
                ModuleRegistry.SetEnabled(m.Id, !enabled);
                GUIUtility.ExitGUI();
            }
            else if (hit == StudioGUI.RowHit.Row && openWhy == null)
            {
                _host?.Navigate(m.Id);
                GUIUtility.ExitGUI();
            }
        }

        void DrawTools(System.Collections.Generic.IReadOnlyList<CommunityTools.Tool> tools, ToolUsage usage)
        {
            // One short line; the VCC steps ride on its tooltip and in the (i) of the glossary entry.
            StudioGUI.HintLine(Loc.T("Optional tools made by other people. Avistry never installs them for you."),
                Loc.T("To add one: open VCC or ALCOM, pick this project, press Manage Project, search for the id (Copy id in the ⋯ menu) and press +, then Apply."));
            foreach (var t in tools)
            {
                bool onAvatar = OnAvatar(usage, t.Id);
                if (_toolFilter == 1 && !t.Found) continue;
                if (_toolFilter == 2 && t.Found) continue;
                if (_toolFilter == 3 && usage != null && !onAvatar) continue;
                var tool = t;
                string page = CommunityTools.PageOf(t.Id);
                // A ready tool opens its own window; its download page moves to the ⋯ menu.
                bool opens = t.Ready && CommunityTools.MenuOf(t.Id) != null;
                bool recommended = t.Recommended;
                int differs = t.Found ? t.VersionVsVerified : 0;
                string version = t.Found && !string.IsNullOrEmpty(t.Version) ? Loc.F("Found {0}. Checked with {1}.", t.Version, t.Verified) : Loc.F("Checked with {0}.", t.Verified);
                var spec = new StudioGUI.RowSpec
                {
                    name = t.Name,
                    tooltip = Loc.T(t.Effect) + "\n" + Loc.T(t.Use) + "\n" + version + (CommunityTools.Problem(t) is { } problem ? "\n" + problem : ""),
                    chip = !t.Found ? Loc.T("Missing") : t.Compiled ? Loc.T("Installed") : Loc.T("Not working"),
                    chipTint = !t.Found ? StudioGUI.TextDim : t.Compiled ? StudioGUI.Good : StudioGUI.Accent,
                    rightText = onAvatar ? Loc.T("On this avatar")
                        : InScene(usage, t.Id) ? Loc.T("In this scene")
                        : differs > 0 ? Loc.T("Newer than checked")
                        : differs < 0 ? Loc.T("Older than checked")
                        : recommended ? Loc.T("Recommended") : null,
                    primary = opens ? new GUIContent(Loc.T("Open"), Loc.F("Opens {0}'s own window. Avistry presses nothing.", t.Name))
                        : page != null ? new GUIContent(Loc.T("Open page"), Loc.T("Opens the download page in your browser.")) : null,
                    primaryEnabled = opens || page != null,
                    menu = menu =>
                    {
                        if (opens && page != null) menu.AddItem(new GUIContent(Loc.T("Open download page")), false, () => Application.OpenURL(page));
                        StudioGUI.AddItem(menu, Loc.T("Copy id"), !tool.Found, Loc.T("Already installed."), () =>
                        {
                            EditorGUIUtility.systemCopyBuffer = tool.PackageId;
                            _host?.NavShell?.Toast(Loc.T("Copied. Paste it into VCC or ALCOM."));
                        });
                        menu.AddItem(new GUIContent(Loc.T("Check again")), false, CommunityTools.Invalidate);
                    },
                };
                var hit = StudioGUI.ListRow(spec);
                if (hit == StudioGUI.RowHit.Primary && opens) OpenTool(tool);
                else if (hit == StudioGUI.RowHit.Primary && page != null) Application.OpenURL(page);
            }
            DrawConflict(usage);
        }

        void OpenTool(CommunityTools.Tool tool)
        {
            var root = AvistryContext.CurrentAvatar;
            CommunityTools.OpenLater(tool.Id, root != null ? root.gameObject : null, ok =>
            {
                if (!ok) _host?.NavShell?.Toast(Loc.F("{0} is installed, but its menu has a different name in your version. Look under Tools or Thry in the menu bar.", tool.Name), MessageType.Warning);
            });
        }

        // The worst tool clash on the avatar, as one line; Before you upload has the details and the fix.
        void DrawConflict(ToolUsage usage)
        {
            if (usage == null) return;
            ToolUsage.Conflict worst = null;
            foreach (var c in usage.conflicts)
                if (c.severity >= 2 && (worst == null || c.severity > worst.severity)) worst = c;
            if (worst == null) return;
            GUILayout.BeginHorizontal();
            StudioGUI.HintLine(worst.message);
            if (StudioGUI.Link(Loc.T("Before you upload"), () => _host?.Navigate(AvistryContext.UploadCheck), Loc.T("Opens the checklist with the details and the fix."), null, GUILayout.ExpandWidth(false)))
                GUIUtility.ExitGUI();
            GUILayout.EndHorizontal();
        }
    }
}

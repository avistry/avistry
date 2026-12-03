using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The 21 px row with Back, Forward and the module switcher. It replaces the old "Other Avistry windows" footer.
    internal static class ModuleBar
    {
        internal const float Height = 21f;
        const float Chevron = 20f, NarrowBelow = 480f, MaxSwitcher = 200f, MaxChip = 130f, Gap = 4f, IconSlot = 18f, GearWidth = 24f, TexturesChipBelow = 760f, ChipCompactBelow = 480f, CompactChip = 112f, MoreLabelFrom = 560f, MoreCompact = 46f;

        static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            { AvistryContext.Textures, "PreTextureRGB" },
            { AvistryContext.Features, "UnityEditor.AnimationWindow" },
            { AvistryContext.Performance, "UnityEditor.ProfilerWindow" },
            { AvistryContext.Modules, "Package Manager" },
            { AvistryContext.Updates, "Refresh" },
            { AvatarWorkbenchModule.Id, "UnityEditor.SceneView" },
        };

        // The checklist icon follows its last result: neutral before the first check, a cross while something is
        // left to fix first, a tick only when nothing is.
        internal static string IconOf(string id)
        {
            if (id == AvistryContext.UploadCheck)
                return UploadCheckView.ResultState == 1 ? "TestFailed" : UploadCheckView.ResultState == 2 ? "TestPassed" : "TestNormal";
            return Icons.TryGetValue(id ?? "", out string icon) ? icon : null;
        }

        static readonly string[] Switchable =
            { AvistryContext.Textures, AvistryContext.Features, AvistryContext.Performance, AvatarWorkbenchModule.Id };

        static GUIStyle s_switch, s_switchIcon, s_chip, s_avatar, s_more;
        static bool s_pro;

        static void EnsureStyles()
        {
            if (s_switch != null && s_pro == EditorGUIUtility.isProSkin) return;
            s_pro = EditorGUIUtility.isProSkin;
            var p = EditorStyles.toolbarDropDown.padding;
            // Room on the left for the colour stripe.
            s_switch = new GUIStyle(EditorStyles.toolbarDropDown) { padding = new RectOffset(p.left + 6, p.right, p.top, p.bottom) };
            // The icon is drawn by hand in the slot left of the text, so it can never touch the first letter.
            s_switchIcon = new GUIStyle(s_switch) { padding = new RectOffset(p.left + 6 + (int)IconSlot, p.right, p.top, p.bottom) };
            // The active More options is an accent text and underline, not a filled block, so it never outshouts the tools.
            var accent = EditorGUIUtility.isProSkin ? StudioGUI.Accent : Color.Lerp(StudioGUI.Accent, Color.black, 0.4f);
            s_more = new GUIStyle(EditorStyles.toolbarButton);
            s_more.onNormal = new GUIStyleState { background = s_more.normal.background, textColor = accent };
            s_more.onHover = new GUIStyleState { background = s_more.hover.background, textColor = accent };
            s_more.onActive = new GUIStyleState { background = s_more.active.background, textColor = accent };
            s_chip = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9 };
            s_avatar = new GUIStyle(EditorStyles.toolbarDropDown) { clipping = TextClipping.Clip, fontSize = 10 };
        }

        internal static string NameOf(string id) =>
            id == AvistryContext.Modules ? Loc.T("Modules") : id == AvistryContext.Updates ? Loc.T("Updates")
            : id == AvistryContext.UploadCheck ? Loc.T("Before you upload")
            : ModuleRegistry.Find(id)?.Name ?? id;

        static Color ColourOf(string id) =>
            id == AvistryContext.Textures ? StudioGUI.Accent : id == AvistryContext.Features ? StudioGUI.InfoBlue
            : id == AvistryContext.Performance ? StudioGUI.Good : StudioGUI.TextDim;

        static string WhyNot(string id)
        {
            if (id == AvistryContext.Textures || id == AvistryContext.Modules || id == AvistryContext.Updates || id == AvistryContext.UploadCheck) return null;
            var m = ModuleRegistry.Find(id);
            if (m == null || !m.Available) return Loc.T("Not available in this project.");
            return ModuleRegistry.IsEnabled(id) ? null : Loc.T("Switched off in the Modules window.");
        }

        static GUIContent SwitcherContent(string id, bool narrow)
        {
            string icon = IconOf(id);
            var tex = icon == null ? null : StudioGUI.Icon(icon, " ").image;
            string name = NameOf(id);
            return narrow && tex != null ? new GUIContent(tex, name) : new GUIContent(name);
        }

        static Texture SwitcherIcon(string id, bool narrow) => narrow ? null : IconOf(id) == null ? null : StudioGUI.Icon(IconOf(id), " ").image;

        static GUIContent DevChip => new GUIContent(Loc.T("DEV"));

        static float ChipWidth(GUIContent c) => s_chip.CalcSize(c).x + 10f;

        // The gear and More options sit flush right on every page, Textures included.
        internal static bool ShowGear(ModuleShell shell) => true;

        // The chip is never hidden: it shrinks to an icon instead. The Textures toolbar shares this row, so it
        // shrinks earlier there.
        internal static bool ShowAvatarChip(ModuleShell shell, float windowWidth) => true;

        internal static bool IsCompactChip(ModuleShell shell, float windowWidth) =>
            windowWidth < (shell.ShowingTextures ? TexturesChipBelow : ChipCompactBelow);

        static Transform s_chipRoot;
        static string s_chipLabel;
        static bool s_chipDirty = true, s_chipHooked;

        // The avatar's name as the menu lists it, numbered when two avatars share it. Cached because finding the
        // avatars is a scene search and the chip is drawn on every repaint.
        internal static string AvatarChipText()
        {
            var root = AvistryContext.CurrentAvatar;
            if (root == null) return Loc.T("No avatar");
            if (!s_chipHooked)
            {
                s_chipHooked = true;
                EditorApplication.hierarchyChanged += () => s_chipDirty = true;
            }
            if (s_chipDirty || s_chipRoot != root)
            {
                s_chipDirty = false;
                s_chipRoot = root;
                s_chipLabel = root.name;
                foreach (var (label, r) in AvatarChoices())
                    if (r == root) { s_chipLabel = label; break; }
            }
            return s_chipLabel;
        }

        static GUIContent AvatarChipContent(bool compact, float cap = CompactChip)
        {
            var root = AvistryContext.CurrentAvatar;
            string text = AvatarChipText();
            string tip = root == null ? Loc.T("Pick the avatar Avistry works on.") : Loc.F("{0}: the avatar every Avistry window works on. Click to switch.", text);
            // Narrow windows keep the name, cut short, because an icon alone does not say which avatar is picked.
            return new GUIContent(compact ? StudioGUI.Fit(text, s_avatar, cap - 16f) : text, tip);
        }

        // Below 340 px the compact chip goes back to 72 px so the left part, More and the gear still fit one row.
        static float CompactCap(float windowWidth) => windowWidth < 340f ? 72f : CompactChip;

        static float AvatarChipWidth(bool compact, float windowWidth) => Mathf.Min(compact ? CompactCap(windowWidth) : MaxChip, s_avatar.CalcSize(AvatarChipContent(false)).x + 4f);

        // The avatars in the open scenes; two with the same name get a number so they can be told apart.
        internal static List<(string label, Transform root)> AvatarChoices()
        {
            var roots = AvistryContext.SceneAvatars();
            var counts = new Dictionary<string, int>();
            foreach (var r in roots) counts[r.name] = counts.TryGetValue(r.name, out int n) ? n + 1 : 1;
            var seen = new Dictionary<string, int>();
            var list = new List<(string, Transform)>();
            foreach (var r in roots)
            {
                // A slash would make the name a sub-menu.
                string label = r.name.Replace('/', '\u2215');
                if (counts[r.name] > 1)
                {
                    seen[r.name] = seen.TryGetValue(r.name, out int k) ? k + 1 : 1;
                    label += " (" + seen[r.name] + ")";
                }
                list.Add((label, r));
            }
            return list;
        }

        static void ShowAvatarMenu(Rect at, ModuleShell shell)
        {
            var menu = new GenericMenu();
            var current = AvistryContext.CurrentAvatar;
            var choices = AvatarChoices();
            foreach (var (label, root) in choices)
            {
                var pick = root;
                menu.AddItem(new GUIContent(label), pick == current, () => AvistryContext.SetCurrentAvatar(pick));
            }
            if (choices.Count == 0)
                menu.AddDisabledItem(new GUIContent(Vrc.Available ? Loc.T("No avatar in the open scenes") : Loc.T("Add the VRChat SDK to list avatars")));
            menu.AddSeparator("");
            var selected = SelectedAvatar();
            var follow = new GUIContent(Loc.T("Use the selected avatar"), Loc.T("Work on the avatar you have selected in the Hierarchy."));
            if (selected != null) menu.AddItem(follow, false, () => AvistryContext.SetCurrentAvatar(selected));
            else menu.AddDisabledItem(follow);
            var show = new GUIContent(Loc.T("Select in Hierarchy"));
            if (current != null) menu.AddItem(show, false, () => { Selection.activeGameObject = current.gameObject; EditorGUIUtility.PingObject(current.gameObject); });
            else menu.AddDisabledItem(show);
            if (ExtrasOf<IAvatarChipExtras>(shell) is IAvatarChipExtras extras)
            {
                menu.AddSeparator("");
                extras.AddAvatarItems(menu);
            }
            menu.DropDown(at);
        }

        // The avatar the Hierarchy selection belongs to, or null when the selection is not part of one.
        internal static Transform SelectedAvatar()
        {
            var go = Selection.activeGameObject;
            return go == null || EditorUtility.IsPersistent(go) ? null : AvistryContext.AvatarRootOf(go.transform);
        }

        // Counted from what a scan already found. This never scans, so it costs nothing on a repaint.
        internal static int CachedProblems()
        {
            var root = AvistryContext.CurrentAvatar;
            var graph = root == null ? null : FeatureScanner.TryGetCached(Vrc.DescriptorOn(root));
            if (graph == null) return 0;
            int n = 0;
            foreach (var f in graph.findings) if (f.severity == FindingSeverity.Problem) n++;
            return n;
        }

        static readonly string[] AltKeyed = { AvistryContext.Textures, AvistryContext.Features, AvistryContext.Performance };

        // Alt+1, Alt+2, Alt+3 follow the order of the first three switcher entries.
        internal static string ModuleForAltKey(KeyCode key)
        {
            int i = key - KeyCode.Alpha1;
            return i >= 0 && i < AltKeyed.Length ? AltKeyed[i] : null;
        }

        internal static string MenuLabel(string id)
        {
            string label = NameOf(id);
            if (id == AvistryContext.Textures && AvatarTextureWindow.AnyUnsavedEdits()) label += " · " + Loc.T("unsaved");
            if (id == AvistryContext.Features)
            {
                int problems = CachedProblems();
                if (problems > 0) label += " · " + (problems == 1 ? Loc.F("{0} problem", problems) : Loc.F("{0} problems", problems));
            }
            int key = System.Array.IndexOf(AltKeyed, id);
            return key >= 0 ? label + "  Alt+" + (key + 1) : label;
        }

        // From the text width and the style's own padding; the icon slot is part of that padding.
        static float SwitcherWidth(GUIContent c, bool withIcon)
        {
            using (new IconSize(14f)) return Mathf.Min(MaxSwitcher, (withIcon ? s_switchIcon : s_switch).CalcSize(c).x);
        }

        internal static float Width(ModuleShell shell, float windowWidth)
        {
            EnsureStyles();
            bool narrow = windowWidth < NarrowBelow;
            float w = Chevron * 2f + Gap * 2f + SwitcherWidth(SwitcherContent(shell.Module, narrow), SwitcherIcon(shell.Module, narrow) != null);
            // Gap, chip, gap, one-pixel separator.
            if (ShowAvatarChip(shell, windowWidth)) w += Gap + AvatarChipWidth(IsCompactChip(shell, windowWidth), windowWidth) + Gap + 1f;
            if (UpdateCheck.IsDevBuild) w += Gap + ChipWidth(DevChip);
            return w;
        }

        internal static void Draw(Rect r, ModuleShell shell)
        {
            EnsureStyles();
            float windowWidth = shell.Host != null ? shell.Host.Width : r.width;
            float x = r.x;
            if (ChevronButton(new Rect(x, r.y, Chevron, r.height), shell.CanBack, true, Loc.T("Back (Alt+←, mouse back button)"))) shell.Back();
            x += Chevron + Gap;
            if (ChevronButton(new Rect(x, r.y, Chevron, r.height), shell.CanForward, false, Loc.T("Forward (Alt+→, mouse forward button)"))) shell.Forward();
            x += Chevron + Gap;

            bool narrow = windowWidth < NarrowBelow;
            var content = SwitcherContent(shell.Module, narrow);
            var icon = SwitcherIcon(shell.Module, narrow);
            var sw = new Rect(x, r.y, SwitcherWidth(content, icon != null), r.height);
            bool open;
            using (new IconSize(14f)) open = EditorGUI.DropdownButton(sw, content, FocusType.Passive, icon != null ? s_switchIcon : s_switch);
            if (Event.current.type == EventType.Repaint)
            {
                StudioGUI.DrawRoundedBox(new Rect(sw.x + 4f, sw.y + 5f, 3f, sw.height - 10f), ColourOf(shell.Module), Color.clear, 1.5f);
                if (icon != null) GUI.DrawTexture(new Rect(sw.x + 10f, sw.center.y - 7f, 14f, 14f), icon, ScaleMode.ScaleToFit);
            }
            if (open) ShowMenu(sw, shell);
            x = sw.xMax;

            if (ShowAvatarChip(shell, windowWidth))
            {
                bool compact = IsCompactChip(shell, windowWidth);
                var ar = new Rect(x + Gap, r.y, AvatarChipWidth(compact, windowWidth), r.height);
                if (EditorGUI.DropdownButton(ar, AvatarChipContent(compact, CompactCap(windowWidth)), FocusType.Passive, s_avatar)) ShowAvatarMenu(ar, shell);
                if (Event.current.type == EventType.Repaint)
                {
                    var line = StudioGUI.HeaderLine;
                    EditorGUI.DrawRect(new Rect(ar.xMax + Gap, r.y + 4f, 1f, r.height - 8f), line);
                }
                x = ar.xMax + Gap + 1f;
            }

            if (UpdateCheck.IsDevBuild)
            {
                var chip = DevChip;
                var cr = new Rect(x + Gap, r.y + (r.height - 14f) * 0.5f, ChipWidth(chip), 14f);
                if (Event.current.type == EventType.Repaint)
                {
                    var fill = StudioGUI.Accent; fill.a = 0.22f;
                    var line = StudioGUI.Accent; line.a = 0.8f;
                    StudioGUI.DrawRoundedBox(cr, fill, line, 4f);
                }
                chip.tooltip = UpdateCheck.VersionLine;
                GUI.Label(cr, chip, s_chip);
            }
        }

        // The page's own extras (header slot, avatar chip items): the host window for Textures, else the page shown.
        internal static T ExtrasOf<T>(ModuleShell shell) where T : class =>
            shell == null ? null : shell.ShowingTextures ? shell.Host as T : shell.ActiveView as T;

        internal static Rect GearRect(float windowWidth) => new Rect(windowWidth - GearWidth, 0f, GearWidth, Height);

        static bool MoreHasLabel(float windowWidth) => windowWidth >= MoreLabelFrom;

        static float MoreWidth(float windowWidth)
        {
            if (!MoreHasLabel(windowWidth)) return MoreCompact;
            // Fixed so the gear and the status row below do not shift between languages.
            return 100f;
        }

        // The page tool is dropped as a whole when the left part, More options and the gear would leave it no room.
        static float SlotWidth(ModuleShell shell, float windowWidth)
        {
            if (!(ExtrasOf<IModuleHeaderSlot>(shell) is IModuleHeaderSlot slot)) return 0f;
            float w = slot.HeaderSlotWidth(windowWidth);
            if (w <= 0f) return 0f;
            return Width(shell, windowWidth) + MoreWidth(windowWidth) + GearWidth + w + Gap * 3f <= windowWidth ? w : 0f;
        }

        // [page tool][More options][gear], flush right. Everything the Textures toolbar and page headers used to carry.
        internal static float RightWidth(ModuleShell shell, float windowWidth)
        {
            EnsureStyles();
            float slot = SlotWidth(shell, windowWidth);
            return GearWidth + Gap + MoreWidth(windowWidth) + (slot > 0f ? Gap + slot : 0f);
        }

        internal static void DrawRight(Rect row, ModuleShell shell)
        {
            EnsureStyles();
            float windowWidth = shell.Host != null ? shell.Host.Width : row.width;
            var gear = new Rect(row.xMax - GearWidth, row.y, GearWidth, row.height);
            if (GUI.Button(gear, StudioGUI.Icon("Settings", "", Loc.T("Settings, language and help")), EditorStyles.toolbarButton))
                ShellMenu.Build(shell).DropDown(gear);

            float moreW = MoreWidth(windowWidth);
            var more = new Rect(gear.x - Gap - moreW, row.y, moreW, row.height);
            DrawMoreOptions(more, MoreHasLabel(windowWidth));

            float slotW = SlotWidth(shell, windowWidth);
            if (slotW > 0f && ExtrasOf<IModuleHeaderSlot>(shell) is IModuleHeaderSlot slot)
                slot.DrawHeaderSlot(new Rect(more.x - Gap - slotW, row.y, slotW, row.height));
        }

        static void DrawMoreOptions(Rect r, bool withLabel)
        {
            string tip = StudioGUI.MoreOptionsLabel + "\n" + StudioGUI.MoreOptionsTip;
            GUIContent content;
            if (withLabel) content = new GUIContent(StudioGUI.MoreOptionsLabel, StudioGUI.MoreOptionsTip);
            else
            {
                // The same term at every width: the narrow form is a menu glyph and the full term is its tooltip.
                content = StudioGUI.Icon("_Menu", "", tip);
                if (content.image == null) content = new GUIContent("…", tip);
            }
            bool on = StudioMode.Advanced;
            var oldContent = GUI.contentColor;
            if (on && !withLabel) GUI.contentColor = EditorGUIUtility.isProSkin ? StudioGUI.Accent : Color.Lerp(StudioGUI.Accent, Color.black, 0.4f);
            bool next;
            try { next = GUI.Toggle(r, on, content, s_more); }
            finally { GUI.contentColor = oldContent; }
            if (on && Event.current.type == EventType.Repaint)
            {
                var tint = StudioGUI.Accent; tint.a = 0.1f;
                EditorGUI.DrawRect(r, tint);
                EditorGUI.DrawRect(new Rect(r.x + 2f, r.yMax - 2f, r.width - 4f, 2f), StudioGUI.Accent);
            }
            StudioGUI.Count("help.simpleMode", r);
            if (next == on) return;
            StudioMode.Advanced = next;
            Learn.Did(LearnEvents.ModeChanged);
            // The rest of this event was laid out for the old mode; stop here and redraw with the new one.
            GUIUtility.ExitGUI();
        }

        static bool ChevronButton(Rect r, bool enabled, bool back, string tooltip)
        {
            bool clicked;
            using (new EditorGUI.DisabledScope(!enabled))
                clicked = GUI.Button(r, new GUIContent("", tooltip), EditorStyles.toolbarButton);
            // Unity shows no tooltip on a greyed button, so an invisible label carries it.
            if (!enabled) GUI.Label(r, new GUIContent("", tooltip), GUIStyle.none);
            if (Event.current.type == EventType.Repaint)
            {
                var c = EditorStyles.label.normal.textColor;
                if (!enabled) c.a *= 0.35f;
                float cx = r.center.x, cy = r.center.y, s = back ? 1f : -1f;
                var old = Handles.color;
                try
                {
                    Handles.color = c;
                    Handles.DrawAAPolyLine(2f, new Vector3(cx + 2f * s, cy - 4f), new Vector3(cx - 2f * s, cy), new Vector3(cx + 2f * s, cy + 4f));
                }
                finally { Handles.color = old; }
            }
            return clicked && enabled;
        }

        static void ShowMenu(Rect at, ModuleShell shell)
        {
            var menu = new GenericMenu();
            foreach (var id in Switchable)
            {
                if (WhyNot(id) != null) continue;
                string label = MenuLabel(id);
                string target = id;
                menu.AddItem(new GUIContent(label), shell.Module == id, () => shell.Navigate(target));
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent(Loc.T("Before you upload…")), shell.Module == AvistryContext.UploadCheck, () => shell.Navigate(AvistryContext.UploadCheck));
            menu.AddItem(new GUIContent(Loc.T("Modules…")), shell.Module == AvistryContext.Modules, () => shell.Navigate(AvistryContext.Modules));
            menu.AddItem(new GUIContent(Loc.T("Updates…")), shell.Module == AvistryContext.Updates, () => shell.Navigate(AvistryContext.Updates));
            if (StudioMode.Advanced)
            {
                menu.AddSeparator("");
                string current = shell.Module;
                StudioGUI.AddItem(menu, Loc.T("Open this page in its own window"), !shell.ShowingTextures, Loc.T("Textures already has its own window."),
                    () => EditorApplication.delayCall += () => AvistryShellWindow.OpenModule(current, AvistryShellWindow.WindowTypeFor(current), true));
                int unavailable = 0;
                foreach (var id in Switchable) if (WhyNot(id) != null) unavailable++;
                if (unavailable > 0)
                    menu.AddDisabledItem(new GUIContent(unavailable == 1 ? Loc.T("1 module unavailable") : Loc.F("{0} modules unavailable", unavailable)));
            }
            menu.DropDown(at);
        }

        readonly struct IconSize : System.IDisposable
        {
            readonly Vector2 _old;

            internal IconSize(float size)
            {
                _old = EditorGUIUtility.GetIconSize();
                EditorGUIUtility.SetIconSize(new Vector2(size, size));
            }

            public void Dispose() => EditorGUIUtility.SetIconSize(_old);
        }
    }
}

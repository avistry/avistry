using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    static partial class StudioGUI
    {
        internal enum Priority { GoodToKnow = 0, NiceToHave = 1, WorthFixing = 2, FixFirst = 3 }

        internal static string PriorityLabel(Priority p) => p switch
        {
            Priority.FixFirst => Loc.T("Fix this first"),
            Priority.WorthFixing => Loc.T("Worth fixing"),
            Priority.NiceToHave => Loc.T("Nice to have"),
            _ => Loc.T("Good to know"),
        };

        internal static Color PriorityColour(Priority p) => p switch
        {
            Priority.FixFirst => Danger,
            Priority.WorthFixing => Accent,
            Priority.NiceToHave => InfoBlue,
            _ => TextDim,
        };

        internal static void PriorityHeading(Priority p, int count)
        {
            if (count <= 0 || StudioMode.Simple) return;
            GUILayout.Space(6);
            var old = GUI.contentColor;
            try
            {
                GUI.contentColor = PriorityColour(p);
                GUILayout.Label(PriorityLabel(p) + " (" + count + ")", EditorStyles.boldLabel);
            }
            finally { GUI.contentColor = old; }
            Divider(2);
        }

        internal static string MoreOptionsLabel => Loc.T("More options");
        internal static string MoreOptionsTip => Loc.T("Shows every setting and tool. Applies to every Avistry window. Turning it off only hides things.");

        internal static string MenuMemoryTip => Loc.T("VRChat gives each avatar 256 slots of menu memory for the switches and sliders other players see. A switch uses 1 slot, a slider uses 8. When it is full you cannot add more.");

        static GUIStyle s_helpIntroBox, s_helpCalloutBox, s_helpEmptyBox, s_helpBody, s_helpTitle, s_helpCentreTitle, s_helpCentreBody, s_helpChip;
        static bool s_helpCentreBodyPro;

        static GUIStyle HelpIntroBox => s_helpIntroBox ??= new GUIStyle { padding = new RectOffset(10, 10, 6, 6), margin = new RectOffset(0, 0, 0, 6) };
        static GUIStyle HelpCalloutBox => s_helpCalloutBox ??= new GUIStyle { padding = new RectOffset(10, 10, 6, 6), margin = new RectOffset(0, 0, 4, 4) };
        static GUIStyle HelpEmptyBox => s_helpEmptyBox ??= new GUIStyle { padding = new RectOffset(16, 16, 12, 12) };
        static GUIStyle HelpBody => s_helpBody ??= new GUIStyle(EditorStyles.wordWrappedLabel) { fontSize = 12 };
        static GUIStyle HelpTitle => s_helpTitle ??= new GUIStyle(EditorStyles.boldLabel) { wordWrap = true };
        static GUIStyle HelpCentreTitle => s_helpCentreTitle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, wordWrap = true, alignment = TextAnchor.MiddleCenter };

        // Hint's colour depends on the skin, so this centred copy is rebuilt when the skin flips.
        static GUIStyle HelpCentreBody
        {
            get
            {
                if (s_helpCentreBody == null || s_helpCentreBodyPro != Pro)
                {
                    s_helpCentreBodyPro = Pro;
                    s_helpCentreBody = new GUIStyle(Hint) { alignment = TextAnchor.UpperCenter, wordWrap = true };
                }
                return s_helpCentreBody;
            }
        }

        // White base so GUI.contentColor alone decides the tint and no shared style is mutated.
        static GUIStyle HelpChipLabel => s_helpChip ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };

        // EditorPrefs reads the registry on Windows, so the "tip hidden" flags are read once and cached.
        static readonly System.Collections.Generic.Dictionary<string, bool> s_introHidden = new System.Collections.Generic.Dictionary<string, bool>();

        internal static bool IntroHidden(string prefKey)
        {
            if (!s_introHidden.TryGetValue(prefKey, out bool hidden)) s_introHidden[prefKey] = hidden = EditorPrefs.GetBool(prefKey, false);
            return hidden;
        }

        internal static void SetIntroHidden(string prefKey, bool hidden)
        {
            s_introHidden[prefKey] = hidden;
            if (hidden) EditorPrefs.SetBool(prefKey, true); else EditorPrefs.DeleteKey(prefKey);
        }

        internal static bool Intro(string prefKey, string title, string body)
        {
            if (StudioMode.Simple || IntroHidden(prefKey)) return false;
            var r = EditorGUILayout.BeginVertical(HelpIntroBox);
            if (Event.current.type == EventType.Repaint)
            {
                var fill = InfoBlue; fill.a = 0.12f;
                var line = InfoBlue; line.a = 0.6f;
                DrawRoundedBox(r, fill, line, 4f);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(title, HelpTitle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent(Loc.T("Got it"), Loc.T("Hide this tip. Press ? at the top of the window to see it again.")), EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
                    SetIntroHidden(prefKey, true);
            }
            GUILayout.Label(body, HelpBody);
            EditorGUILayout.EndVertical();
            return true;
        }

        internal static void IntroButton(string prefKey)
        {
            if (StudioMode.Simple) return;
            bool showing = !IntroHidden(prefKey);
            using (new EditorGUI.DisabledScope(showing))
            {
                if (GUILayout.Button(new GUIContent("?", Loc.T("Show the tips for this window again")), EditorStyles.miniButton, GUILayout.Width(22)))
                    SetIntroHidden(prefKey, false);
            }
        }

        internal static bool Callout(string text, Color tint, string button = null, string buttonTip = null)
        {
            bool clicked = false;
            var r = EditorGUILayout.BeginHorizontal(HelpCalloutBox);
            if (Event.current.type == EventType.Repaint)
            {
                var fill = tint; fill.a = 0.14f;
                var line = tint; line.a = 0.7f;
                DrawRoundedBox(r, fill, line, 4f);
            }
            GUILayout.Label(text, HelpBody, GUILayout.MinWidth(60));
            if (button != null)
                clicked = GUILayout.Button(new GUIContent(button, buttonTip), EditorStyles.miniButton, GUILayout.ExpandWidth(false));
            EditorGUILayout.EndHorizontal();
            return clicked;
        }

        internal static bool EmptyState(string title, string body, string button = null)
        {
            bool clicked = false;
            GUILayout.Space(12);
            var r = EditorGUILayout.BeginVertical(HelpEmptyBox);
            if (Event.current.type == EventType.Repaint)
            {
                var fill = TextDim; fill.a = 0.08f;
                DrawRounded(r, fill, 6f);
            }
            GUILayout.Label(title, HelpCentreTitle);
            GUILayout.Label(body, HelpCentreBody);
            if (button != null)
            {
                GUILayout.Space(6);
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    clicked = GUILayout.Button(button, GUILayout.Height(24), GUILayout.ExpandWidth(false));
                    GUILayout.FlexibleSpace();
                }
            }
            EditorGUILayout.EndVertical();
            return clicked;
        }

        internal static bool ButtonWhy(GUIContent content, string whyNot, GUIStyle style, params GUILayoutOption[] options)
        {
            bool enabled = string.IsNullOrEmpty(whyNot);
            bool clicked;
            using (new EditorGUI.DisabledScope(!enabled))
                clicked = style != null ? GUILayout.Button(content, style, options) : GUILayout.Button(content, options);
            // Unity shows no tooltip on a greyed button, so an invisible label over it carries the reason.
            if (!enabled) GUI.Label(GUILayoutUtility.GetLastRect(), new GUIContent(string.Empty, whyNot), GUIStyle.none);
            return clicked && enabled;
        }

        internal static bool ButtonWhy(string label, string whyNot, GUIStyle style, params GUILayoutOption[] options)
            => ButtonWhy(new GUIContent(label), whyNot, style, options);

        internal static void WhyLine(string whyNot)
        {
            if (string.IsNullOrEmpty(whyNot)) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(2);
                GUILayout.Label(whyNot, Hint);
            }
        }

        internal static void Chip(string text, Color tint, string tooltip = null)
        {
            var content = new GUIContent(text, tooltip);
            var size = EditorStyles.miniBoldLabel.CalcSize(content);
            var r = GUILayoutUtility.GetRect(size.x + 12f, 16f, GUILayout.ExpandWidth(false));
            if (Event.current.type == EventType.Repaint)
            {
                var fill = tint; fill.a = 0.22f;
                var line = tint; line.a = 0.8f;
                DrawRoundedBox(r, fill, line, 4f);
            }
            var old = GUI.contentColor;
            try
            {
                GUI.contentColor = Pro ? tint : Color.Lerp(tint, Color.black, 0.45f);
                GUI.Label(r, content, HelpChipLabel);
            }
            finally { GUI.contentColor = old; }
        }

        internal static string SearchField(string controlName, string text, string placeholder, params GUILayoutOption[] options)
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape && GUI.GetNameOfFocusedControl() == controlName)
            {
                text = "";
                GUI.FocusControl(null);
                GUI.changed = true;
                e.Use();
            }
            GUI.SetNextControlName(controlName);
            bool hadText = !string.IsNullOrEmpty(text);
            text = EditorGUILayout.TextField(text ?? "", EditorStyles.toolbarSearchField, options);
            if (Event.current.type == EventType.Repaint && string.IsNullOrEmpty(text) && GUI.GetNameOfFocusedControl() != controlName)
            {
                var r = GUILayoutUtility.GetLastRect();
                r.x += 16f; r.width -= 16f;
                GUI.Label(r, placeholder, Hint);
            }
            if (hadText
                && GUILayout.Button(new GUIContent("x", Loc.T("Clear search")), EditorStyles.miniButton, GUILayout.Width(20)))
            {
                text = "";
                GUI.FocusControl(null);
                GUI.changed = true;
            }
            return text;
        }

        internal static int ExpandCollapseButtons()
        {
            int result = 0;
            if (GUILayout.Button(new GUIContent(Loc.T("Open all"), Loc.T("Open every group")), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) result = 1;
            if (GUILayout.Button(new GUIContent(Loc.T("Close all"), Loc.T("Close every group")), EditorStyles.miniButton, GUILayout.ExpandWidth(false))) result = -1;
            return result;
        }

        internal static bool FindButton(UnityEngine.Object target, string tooltip = null, float width = 44)
        {
            bool clicked = ButtonWhy(new GUIContent(Loc.T("Find"), tooltip ?? Loc.T("Select it in the Hierarchy or Project window")),
                target == null ? Loc.T("Nothing to find.") : null, EditorStyles.miniButton, GUILayout.Width(width));
            if (clicked)
            {
                Selection.activeObject = target;
                EditorGUIUtility.PingObject(target);
            }
            return clicked;
        }
    }
}

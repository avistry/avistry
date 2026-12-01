using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    static partial class StudioGUI
    {
        enum LinkHit { None, Click, Double, Context }

        static GUIStyle _linkStyle;
        static GUIStyle LinkStyle => _linkStyle ??= new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };

        internal static bool ObjectName(string label, UnityEngine.Object obj, GUIStyle style = null, string tooltip = null, params GUILayoutOption[] options)
        {
            style ??= LinkStyle;
            var r = GUILayoutUtility.GetRect(new GUIContent(label), style, options);
            return ObjectName(r, label, obj, style, tooltip);
        }

        internal static bool ObjectName(Rect r, string label, UnityEngine.Object obj, GUIStyle style = null, string tooltip = null)
        {
            style ??= LinkStyle;
            // The control is created whether or not the object exists, so Layout and Repaint stay in step.
            bool dead = obj == null;
            var hit = LinkControl(r, label, dead ? Loc.T("Not found in this project anymore") : Tip(tooltip), style, dead);
            if (dead) return false;
            switch (hit)
            {
                case LinkHit.Click: Reveal(obj); return true;
                case LinkHit.Double: Reveal(obj); OpenOrFrame(obj); return true;
                case LinkHit.Context: ObjectMenu(obj); return false;
            }
            return false;
        }

        internal static bool AssetPath(string label, string assetPath, GUIStyle style = null, params GUILayoutOption[] options)
        {
            style ??= LinkStyle;
            var r = GUILayoutUtility.GetRect(new GUIContent(label), style, options);
            bool dead = string.IsNullOrEmpty(assetPath) || string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(assetPath));
            var hit = LinkControl(r, label, dead ? Loc.T("Not found in this project anymore") : Tip(assetPath), style, dead);
            if (dead || hit == LinkHit.None) return false;
            // Loaded only now, so drawing a long list of paths stays cheap.
            var obj = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (obj == null) return false;
            if (hit == LinkHit.Context) { ObjectMenu(obj); return false; }
            Reveal(obj);
            if (hit == LinkHit.Double) OpenOrFrame(obj);
            return true;
        }

        internal static bool Link(string label, Action go, string tooltip = null, GUIStyle style = null, params GUILayoutOption[] options)
        {
            style ??= LinkStyle;
            var r = GUILayoutUtility.GetRect(new GUIContent(label), style, options);
            var hit = LinkControl(r, label, tooltip, style, false);
            if (hit != LinkHit.Click && hit != LinkHit.Double) return false;
            go?.Invoke();
            return true;
        }

        internal static void Reveal(UnityEngine.Object o)
        {
            if (o == null) return;
            Selection.activeObject = o;
            EditorGUIUtility.PingObject(o);
            Learn.Did(LearnEvents.AssetPinged);
        }

        internal static void OpenOrFrame(UnityEngine.Object o)
        {
            if (o == null) return;
            if (!EditorUtility.IsPersistent(o) && (o is GameObject || o is Component))
            {
                Selection.activeObject = o;
                var view = SceneView.lastActiveSceneView;
                if (view != null) view.FrameSelected();
            }
            else if (o is RuntimeAnimatorController || o is AnimationClip) AssetDatabase.OpenAsset(o);
            else EditorUtility.OpenPropertyEditor(o);
        }

        static string Tip(string tooltip)
        {
            string hint = Loc.T("Click: select · Double-click: open");
            return string.IsNullOrEmpty(tooltip) ? hint : tooltip + "\n" + hint;
        }

        static LinkHit LinkControl(Rect r, string label, string tooltip, GUIStyle style, bool dead)
        {
            int id = GUIUtility.GetControlID(FocusType.Keyboard, r);
            var e = Event.current;
            bool hover = GUI.enabled && !dead && r.Contains(e.mousePosition);
            bool focus = GUIUtility.keyboardControl == id;
            var result = LinkHit.None;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && hover)
                    {
                        GUIUtility.hotControl = id;
                        GUIUtility.keyboardControl = id;
                        e.Use();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        bool dbl = e.clickCount >= 2;
                        e.Use();
                        if (hover) result = dbl ? LinkHit.Double : LinkHit.Click;
                    }
                    break;
                case EventType.ContextClick:
                    if (hover) { e.Use(); result = LinkHit.Context; }
                    break;
                case EventType.KeyDown:
                    if (GUI.enabled && !dead && focus && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.Space))
                    {
                        e.Use();
                        result = LinkHit.Click;
                    }
                    break;
                case EventType.Repaint:
                    DrawLink(r, label, tooltip, style, dead, hover || focus);
                    break;
            }
            return result;
        }

        static void DrawLink(Rect r, string label, string tooltip, GUIStyle style, bool dead, bool lit)
        {
            string shown = Ellipsize(label, style, r.width);
            string tip = shown == label ? tooltip : (string.IsNullOrEmpty(tooltip) ? label : label + "\n" + tooltip);
            var prev = GUI.contentColor;
            if (dead) GUI.contentColor = TextDim;
            else if (lit) GUI.contentColor = InfoBlue;
            try
            {
                GUI.Label(r, new GUIContent(shown, tip), style);
                if (lit && !dead)
                {
                    float w = Mathf.Min(r.width, style.CalcSize(new GUIContent(shown)).x);
                    var a = style.alignment;
                    float x = a == TextAnchor.MiddleRight || a == TextAnchor.UpperRight || a == TextAnchor.LowerRight ? r.xMax - w
                        : a == TextAnchor.MiddleCenter || a == TextAnchor.UpperCenter || a == TextAnchor.LowerCenter ? r.center.x - w * 0.5f
                        : r.x;
                    EditorGUI.DrawRect(new Rect(x, r.yMax - 2f, w, 1f), InfoBlue);
                }
            }
            finally { GUI.contentColor = prev; }
            if (GUI.enabled && !dead) EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
        }

        static void ObjectMenu(UnityEngine.Object obj)
        {
            var menu = new GenericMenu();
            bool asset = EditorUtility.IsPersistent(obj);
            string name = obj.name;
            menu.AddItem(new GUIContent(Loc.T("Select")), false, () => Selection.activeObject = obj);
            menu.AddItem(new GUIContent(Loc.T(asset ? "Show in Project" : "Show in Hierarchy")), false, () => Reveal(obj));
            menu.AddItem(new GUIContent(Loc.T("Copy name")), false, () => EditorGUIUtility.systemCopyBuffer = name);
            if (StudioMode.Advanced && asset)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (path.StartsWith("Assets/", StringComparison.Ordinal))
                    menu.AddItem(new GUIContent(Loc.T("Copy asset path")), false, () => EditorGUIUtility.systemCopyBuffer = path);
            }
            menu.ShowAsContext();
        }
    }
}

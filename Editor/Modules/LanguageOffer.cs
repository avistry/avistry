using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // One line, once, for people whose Windows is in Japanese, Korean or Simplified Chinese but whose Unity is in
    // English (the VCC default). The text is deliberately not translated through Loc: it must read in the OS language
    // before the language setting exists.
    internal static class LanguageOffer
    {
        internal const string AskedKey = "Avistry.LanguageOffered";
        internal const float Height = 30f;

        // Tests set this ("ja-JP") to stand in for the Windows language.
        internal static string CultureOverride;

        static bool s_asked, s_askedRead, s_show;

        static string TargetCode()
        {
            string name = CultureOverride ?? CultureInfo.CurrentUICulture.Name;
            if (string.IsNullOrEmpty(name)) return null;
            string n = name.ToLowerInvariant();
            if (n.StartsWith("ja")) return "ja";
            if (n.StartsWith("ko")) return "ko";
            // Traditional Chinese (zh-TW, zh-HK) has no translation, so it is not offered.
            if (n == "zh" || n == "zh-cn" || n == "zh-sg" || n.StartsWith("zh-hans")) return "zh-CN";
            return null;
        }

        static bool Asked
        {
            get
            {
                if (!s_askedRead) { s_askedRead = true; s_asked = EditorPrefs.GetBool(AskedKey, false); }
                return s_asked;
            }
            set { s_asked = s_askedRead = value; if (value) EditorPrefs.SetBool(AskedKey, true); else EditorPrefs.DeleteKey(AskedKey); }
        }

        // Whether the offer would show now. Test hook and Layout check in one.
        internal static bool Wanted() => !Asked && Loc.Setting.Length == 0 && Loc.UnityLanguage == "en" && TargetCode() != null;

        internal static void SetAskedForTest(bool asked) { Asked = asked; }

        // Height to reserve, decided on Layout only so Layout and Repaint draw the same controls.
        internal static float HeightNow()
        {
            if (Event.current.type == EventType.Layout) s_show = Wanted();
            return s_show ? Height : 0f;
        }

        // Draws the offer and returns true when it is on screen. Safe to call every OnGUI.
        internal static bool Draw()
        {
            if (Event.current.type == EventType.Layout) s_show = Wanted();
            if (!s_show) return false;
            string code = TargetCode();
            if (code == null) return false;
            string ask, yes, no;
            switch (code)
            {
                case "ja": ask = "日本語で表示しますか？"; yes = "日本語にする"; no = "English のまま"; break;
                case "ko": ask = "한국어로 표시할까요?"; yes = "한국어로 바꾸기"; no = "English 유지"; break;
                default: ask = "要用简体中文显示吗？"; yes = "改为简体中文"; no = "保持 English"; break;
            }
            // One action; the × keeps the current language, and its tooltip says so in the same language.
            bool accept = StudioGUI.Banner(StudioGUI.BannerKind.Info, ask, yes, no, out bool keep);
            if (accept || keep)
            {
                Answer(accept ? code : null);
                GUIUtility.ExitGUI();
            }
            return true;
        }

        // Any explicit language choice, from the offer or the Language menu, counts as the answer.
        [InitializeOnLoadMethod]
        static void HookLanguageChoice() => Loc.Changed += () => Asked = true;

        internal static void Answer(string code)
        {
            Asked = true;
            s_show = false;
            if (code != null) Loc.Setting = code;
        }
    }
}

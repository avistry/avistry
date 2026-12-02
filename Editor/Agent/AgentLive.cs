using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // What the helper is doing right now, for the panels: the working cover, the "AI" marks on things it touched and
    // the follow-and-flash. Memory only; nothing here is stored or sent.
    internal static class AgentLive
    {
        internal const double WorkingSeconds = 1.5;
        internal const double MarkSeconds = 30;
        internal const double PauseSeconds = 30;
        const string FollowKey = "Avistry.Agent.Follow";

        static readonly Dictionary<string, double> s_marks = new Dictionary<string, double>();
        static double s_lastEdit = -100, s_pausedUntil = -100;
        static string s_batchLabel;
        static int s_batchSteps, s_batchStep;

        internal static string Current { get; private set; }

        internal static bool Follow
        {
            get => EditorPrefs.GetBool(FollowKey, true);
            set => EditorPrefs.SetBool(FollowKey, value);
        }

        static double Now => EditorApplication.timeSinceStartup;

        internal static bool Working => AgentAccess.Current != AgentAccess.Level.Off &&
            (s_batchLabel != null || Now - s_lastEdit < WorkingSeconds);

        internal static bool Paused => Now < s_pausedUntil;

        internal static double PausedFor => System.Math.Max(0, s_pausedUntil - Now);

        internal static string BatchText => s_batchLabel == null ? null : Loc.F("Step {0} of {1}", s_batchStep + 1, s_batchSteps);

        // The person asked to edit: helper edits are refused for a while.
        internal static void Pause()
        {
            s_pausedUntil = Now + PauseSeconds;
            s_lastEdit = -100;
            Repaint();
        }

        internal static void Resume()
        {
            s_pausedUntil = -100;
            Repaint();
        }

        // Records that the helper changed something. kind: layer, switch, note, selection, avatar, tab.
        internal static void Touch(string kind, string id, string text)
        {
            s_lastEdit = Now;
            if (!string.IsNullOrEmpty(text)) Current = text;
            if (!string.IsNullOrEmpty(id)) s_marks[kind + "|" + id] = Now;
            WatchFade();
            Repaint();
        }

        internal static bool Marked(string kind, string id) =>
            !string.IsNullOrEmpty(id) && s_marks.TryGetValue(kind + "|" + id, out double t) && Now - t < MarkSeconds;

        internal static void BeginBatch(string label, int steps)
        {
            s_batchLabel = label;
            s_batchSteps = steps;
            s_batchStep = 0;
            Current = label;
            s_lastEdit = Now;
            Repaint();
        }

        internal static void Step(int i) => s_batchStep = i;

        internal static void EndBatch()
        {
            s_batchLabel = null;
            s_lastEdit = Now;
            WatchFade();
            Repaint();
        }

        // Shows the person where an edit happened, when Follow is on: the module (and Textures tab) and a flash on
        // the control. Navigation only.
        internal static void Show(string module, string tab = null, string control = null)
        {
            if (!Follow || AgentAccess.Sandbox) return;
            try
            {
                if (module == AvistryContext.Textures)
                {
                    var w = AvatarTextureWindow.AutoFind(false);
                    if (w == null) return;
                    if (!w.Shell.ShowingTextures) w.Shell.Navigate(AvistryContext.Textures);
                    if (tab != null && w.AutoTab != tab) w.AutoSetTab(tab);
                }
                else
                {
                    var shell = AvistryShellWindow.FindShowing(module);
                    if (shell == null)
                    {
                        var w = AvatarTextureWindow.AutoFind(false);
                        if (w != null) w.Shell.Navigate(module, tab);
                    }
                    else if (tab != null) shell.Navigate(module, tab);
                }
                // Without a named control, the tab button the edit happened under is flashed.
                if (control == null && tab != null)
                {
                    if (module == AvistryContext.Textures) control = "tab." + tab.ToLowerInvariant();
                    else if (module == AvistryContext.Features) control = "features.tab" + tab;
                }
                if (control != null) StudioGUI.PulseFromHelper(control);
            }
            catch (System.Exception) { }
        }

        static bool s_fading;

        // Keeps windows repainting until the cover and the marks have faded, then stops.
        static void WatchFade()
        {
            if (s_fading) return;
            s_fading = true;
            EditorApplication.update += Fade;
        }

        static double s_nextRepaint;

        static void Fade()
        {
            if (Now < s_nextRepaint) return;
            s_nextRepaint = Now + 0.25;
            bool marks = false;
            foreach (var t in s_marks.Values) if (Now - t < MarkSeconds) { marks = true; break; }
            Repaint();
            if (Working || marks) return;
            s_marks.Clear();
            EditorApplication.update -= Fade;
            s_fading = false;
        }

        internal static void Repaint()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvatarTextureWindow>()) if (w != null) w.Repaint();
            foreach (var w in Resources.FindObjectsOfTypeAll<AvistryShellWindow>()) if (w != null) w.Repaint();
        }

        internal static void Reset()
        {
            s_marks.Clear();
            s_lastEdit = s_pausedUntil = -100;
            s_batchLabel = null;
            Current = null;
        }
    }
}

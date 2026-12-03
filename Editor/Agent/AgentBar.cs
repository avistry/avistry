using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The AI helper's place in every Avistry window: the approval banner, the activity strip and, while the helper
    // is working, a cover that keeps the person's clicks from landing mid-change. One instance per window.
    internal sealed class AgentBar
    {
        const float BannerH = 52f, StripH = 20f, CardW = 320f, CardH = 118f, RowH = 16f;
        const int MaxRows = 7;

        static GUIStyle s_text, s_strip, s_cardTitle, s_cardLine, s_row, s_toggle;
        static GUIContent s_allow => new GUIContent(Loc.T("Allow"), Loc.T("Let the helper do this once"));
        static GUIContent s_allowOnce => new GUIContent(Loc.T("Allow once"), Loc.T("Let the helper see one picture"));
        static GUIContent s_allowSession => new GUIContent(Loc.T("Allow until Unity closes"), Loc.T("Let the helper see pictures without asking again, until you close Unity"));
        static GUIContent s_allowAvatar => new GUIContent(Loc.T("Allow until Unity closes"), Loc.T("Let the helper make Avistry's own files for this avatar until you close Unity"));
        static GUIContent s_allowTool => new GUIContent(Loc.T("Allow until Unity closes"), Loc.T("Let the helper add and change this tool's components on this avatar until you close Unity"));
        static GUIContent s_apply => new GUIContent(Loc.T("Apply"), Loc.T("Keep these steps"));
        static GUIContent s_skip => new GUIContent(Loc.T("Skip"), Loc.T("Take these steps back"));
        static GUIContent s_run => new GUIContent(Loc.T("Run"), Loc.T("Run the ticked steps as one Ctrl+Z step"));
        static GUIContent s_cancelPlan => new GUIContent(Loc.T("Cancel"), Loc.T("Run nothing"));
        static GUIContent s_keepAll => new GUIContent(Loc.T("Keep all"), Loc.T("Keep everything the helper did in this trial"));
        static GUIContent s_discard => new GUIContent(Loc.T("Discard"), Loc.T("Take back everything the helper did since the trial started"));
        static GUIContent s_deny => new GUIContent(Loc.T("Deny"), Loc.T("Say no. Nothing is saved or shared"));
        static GUIContent s_what => new GUIContent(Loc.T("What will change?"), Loc.T("Shows exactly what this will do"));
        static GUIContent s_hideWhat => new GUIContent(Loc.T("Hide details"));
        static GUIContent s_undo => new GUIContent(Loc.T("Undo"), Loc.T("Undo the helper's last step"));
        static GUIContent s_stop => new GUIContent(Loc.T("Stop"), Loc.T("Switch the AI helper off"));
        static GUIContent s_letMeEdit => new GUIContent(Loc.T("Let me edit"), Loc.T("The helper waits 30 seconds while you work"));
        static GUIContent s_letItGo => new GUIContent(Loc.T("Let it continue"), Loc.T("The helper may edit again"));

        // The detail belongs to one request, so a new request starts closed again.
        AgentAccess.Request _detailFor;
        Vector2 _cardScroll;
        GUIContent _trialContent;
        int _trialKey = -1;
        string _trialLang;
        GUIContent _stripContent;
        int _stripKey = -1;
        string _stripLang;

        bool DetailOpen => _detailFor != null && _detailFor == AgentAccess.OpenRequest;
        static string DetailText => AgentApi.OpenRequestDetail ?? AgentAccess.OpenRequest?.summary ?? "";

        // Repaint the bar when the allowance or a request changes, also before any window has been opened this session.
        [InitializeOnLoadMethod]
        static void Watch()
        {
            AgentAccess.Changed -= AgentLive.Repaint;
            AgentAccess.Changed += AgentLive.Repaint;
        }

        static bool Waiting(out AgentAccess.Request r)
        {
            r = AgentAccess.OpenRequest;
            return AgentAccess.Current != AgentAccess.Level.Off && r != null && r.state == AgentAccess.RequestState.Waiting;
        }

        float BannerHeight(float width)
        {
            if (!Waiting(out _)) return 0f;
            var card = AgentApi.OpenCard;
            if (card != null) return BannerH + CardExtra(card);
            if (!DetailOpen) return BannerH;
            TextStyle();
            return BannerH + s_text.CalcHeight(new GUIContent(DetailText), Mathf.Max(40f, width - 16f)) + 4f;
        }

        static float CardExtra(AgentApi.TrustCard card) =>
            Mathf.Min(card.rows.Length, MaxRows) * RowH + (card.numbers != null ? 16f : 0f) + 4f;

        static float TrialHeight => AgentApi.TrialOn ? StripH : 0f;

        static float StripHeight
        {
            get
            {
                if (AgentAccess.Current == AgentAccess.Level.Off) return 0f;
                if (AgentLive.Paused) return StripH;
                var log = AgentAccess.Recent;
                return log.Count > 0 && EditorApplication.timeSinceStartup - log[log.Count - 1].time < 600 ? StripH : 0f;
            }
        }

        internal float Height(float width) => BannerHeight(width) + StripHeight + TrialHeight;

        internal void Draw(Rect r, AvatarTextureWindow undoWindow, Action<string> toast, Func<AvatarTextureWindow> findUndoWindow = null)
        {
            float banner = BannerHeight(r.width);
            if (banner > 0f) DrawBanner(new Rect(r.x, r.y, r.width, banner));
            float strip = StripHeight;
            if (strip > 0f) DrawStrip(new Rect(r.x, r.y + banner, r.width, strip), undoWindow, toast, findUndoWindow);
            float trial = TrialHeight;
            if (trial > 0f) DrawTrial(new Rect(r.x, r.y + banner + strip, r.width, trial));
        }

        // The trial row stays even when the helper is off, so the person can still keep or discard.
        void DrawTrial(Rect r)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.StatusBg);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), StudioGUI.HeaderLine);
            }
            s_strip ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            s_strip.normal.textColor = StudioGUI.CardTextDim;
            AgentApi.TrialCheck(out int changes, out _);
            if (changes != _trialKey || _trialLang != Loc.Current || _trialContent == null)
            {
                _trialKey = changes;
                _trialLang = Loc.Current;
                _trialContent = new GUIContent(Loc.F("Trial · {0} changes", changes), Loc.T("Keep all keeps what the helper did. Discard takes it back."));
            }
            var keep = new Rect(r.xMax - 6 - 62, r.y + 2, 62, 16);
            var discard = new Rect(keep.x - 4 - 56, r.y + 2, 56, 16);
            if (GUI.Button(keep, s_keepAll, EditorStyles.miniButton)) EditorApplication.delayCall += AgentApi.KeepTrial;
            if (GUI.Button(discard, s_discard, EditorStyles.miniButton)) EditorApplication.delayCall += AgentApi.DiscardTrialAsk;
            GUI.Label(new Rect(r.x + 8, r.y + 2, Mathf.Max(0f, discard.x - r.x - 12), 16), _trialContent, s_strip);
        }

        void DrawCardBanner(Rect r, AgentAccess.Request req, AgentApi.TrustCard card)
        {
            TextStyle();
            GUI.Label(new Rect(r.x + 10, r.y + 3, r.width - 16, 26), req.summary, s_text);
            s_row ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            s_row.normal.textColor = StudioGUI.CardText;
            if (s_toggle == null) s_toggle = new GUIStyle(EditorStyles.toggle) { clipping = TextClipping.Clip, fontSize = EditorStyles.miniLabel.fontSize };
            s_toggle.normal.textColor = s_toggle.hover.textColor = s_toggle.active.textColor = s_toggle.focused.textColor = StudioGUI.CardText;
            s_toggle.onNormal.textColor = s_toggle.onHover.textColor = s_toggle.onActive.textColor = s_toggle.onFocused.textColor = StudioGUI.CardText;

            bool plan = AgentApi.ButtonsOf(req.kind) == RequestButtons.RunOrCancel;
            int n = card.rows.Length;
            var list = new Rect(r.x + 10, r.y + 30, r.width - 20, Mathf.Min(n, MaxRows) * RowH);
            var view = new Rect(0, 0, list.width - (n > MaxRows ? 14f : 0f), n * RowH);
            _cardScroll = GUI.BeginScrollView(list, _cardScroll, view);
            for (int i = 0; i < n; i++)
            {
                var row = new Rect(0, i * RowH, view.width, RowH);
                if (plan)
                {
                    using (new EditorGUI.DisabledScope(card.enabled != null && !card.enabled[i]))
                        card.ticks[i] = GUI.Toggle(row, card.ticks[i], new GUIContent(card.rows[i], card.rows[i]), s_toggle);
                }
                else GUI.Label(row, card.rows[i], s_row);
            }
            GUI.EndScrollView();
            if (card.numbers != null) GUI.Label(new Rect(r.x + 10, list.yMax + 2, r.width - 20, 14), card.numbers, s_text);

            float x = r.x + 10, y = r.yMax - 24;
            if (plan)
            {
                bool any = false;
                foreach (bool t in card.ticks) any |= t;
                using (new EditorGUI.DisabledScope(!any))
                    if (Button(ref x, y, 56, s_run)) AgentApi.Answer(true, false, true);
                if (Button(ref x, y, 56, s_cancelPlan)) AgentApi.Answer(false);
            }
            else
            {
                if (Button(ref x, y, 56, s_apply)) AgentApi.Answer(true, false, true);
                if (Button(ref x, y, 52, s_skip)) AgentApi.Answer(false, false, true);
            }
        }

        static bool Button(ref float x, float y, float width, GUIContent content)
        {
            bool clicked = GUI.Button(new Rect(x, y, width, 20), content, EditorStyles.miniButton);
            x += width + 4;
            return clicked;
        }

        void DrawBanner(Rect r)
        {
            if (!Waiting(out var req)) return;
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.CardTryFill);
                EditorGUI.DrawRect(new Rect(r.x, r.y, 4, r.height), StudioGUI.CardAccent);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), StudioGUI.HeaderLine);
            }
            var trust = AgentApi.OpenCard;
            if (trust != null) { DrawCardBanner(r, req, trust); return; }
            TextStyle();
            GUI.Label(new Rect(r.x + 10, r.y + 3, r.width - 16, 26), req.summary, s_text);
            if (DetailOpen)
                GUI.Label(new Rect(r.x + 10, r.y + 28, r.width - 16, Mathf.Max(0f, r.height - BannerH)), DetailText, s_text);

            float x = r.x + 10, y = r.yMax - 24;
            var buttons = AgentApi.ButtonsOf(req.kind);
            if (buttons == RequestButtons.AllowOrSession)
            {
                if (Button(ref x, y, 76, s_allowOnce)) AgentApi.Answer(true, false, true);
                if (Button(ref x, y, 132, s_allowSession)) AgentApi.Answer(true, true, true);
                if (Button(ref x, y, 52, s_deny)) AgentApi.Answer(false);
                return;
            }
            if (buttons == RequestButtons.AllowAvatarFiles) { if (Button(ref x, y, 132, s_allowAvatar)) AgentApi.Answer(true, false, true); }
            else if (buttons == RequestButtons.AllowToolSetup) { if (Button(ref x, y, 132, s_allowTool)) AgentApi.Answer(true, false, true); }
            else if (Button(ref x, y, 56, s_allow)) AgentApi.Answer(true, false, true);
            if (Button(ref x, y, 52, s_deny)) AgentApi.Answer(false);
            if (Button(ref x, y, 112, DetailOpen ? s_hideWhat : s_what))
            {
                _detailFor = DetailOpen ? null : req;
                AgentLive.Repaint();
                GUIUtility.ExitGUI();
            }
        }

        static void TextStyle()
        {
            s_text ??= new GUIStyle(EditorStyles.wordWrappedMiniLabel) { clipping = TextClipping.Clip };
            s_text.normal.textColor = StudioGUI.CardText;
        }

        static string AgoText(double seconds)
        {
            if (seconds < 5) return Loc.T("just now");
            if (seconds < 60) return Loc.F("{0} s ago", (int)seconds / 5 * 5);
            return Loc.F("{0} min ago", (int)seconds / 60);
        }

        static void Stop(Action<string> toast)
        {
            AgentAccess.Current = AgentAccess.Level.Off;
            ToggleCreatorGUI.StopAll();
            AgentLive.Resume();
            toast?.Invoke(Loc.T("The AI helper is switched off. You can switch it on again in Settings › Connect an AI helper…."));
        }

        void DrawStrip(Rect r, AvatarTextureWindow undoWindow, Action<string> toast, Func<AvatarTextureWindow> findUndoWindow)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, StudioGUI.StatusBg);
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), StudioGUI.HeaderLine);
            }
            s_strip ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            s_strip.normal.textColor = StudioGUI.CardTextDim;

            float right = r.xMax - 6;
            var stop = new Rect(right - 40, r.y + 2, 40, 16);
            if (GUI.Button(stop, s_stop, EditorStyles.miniButton)) { Stop(toast); return; }
            right = stop.x - 4;

            if (AgentLive.Paused)
            {
                var go = new Rect(right - 92, r.y + 2, 92, 16);
                if (GUI.Button(go, s_letItGo, EditorStyles.miniButton)) AgentLive.Resume();
                GUI.Label(new Rect(r.x + 8, r.y + 2, Mathf.Max(0f, go.x - r.x - 12), 16),
                    Loc.T("AI helper · waiting while you edit"), s_strip);
                return;
            }

            var log = AgentAccess.Recent;
            if (log.Count == 0) return;
            var last = log[log.Count - 1];
            double age = EditorApplication.timeSinceStartup - last.time;
            undoWindow ??= findUndoWindow?.Invoke();
            bool canUndo = AgentApi.CanUndoLast(undoWindow);
            int key = (log.Count * 10000 + (age < 60 ? (int)age / 5 : 100 + (int)age / 60)) * 2 + (canUndo ? 1 : 0);
            if (key != _stripKey || _stripLang != Loc.Current)
            {
                _stripKey = key;
                _stripLang = Loc.Current;
                _stripContent = new GUIContent(Loc.F("AI helper · {0} · {1}", last.text, AgoText(age)),
                    Loc.T("Unity’s Edit menu shows which action Undo will take back."));
            }
            if (canUndo)
            {
                var undo = new Rect(right - 40, r.y + 2, 40, 16);
                if (GUI.Button(undo, s_undo, EditorStyles.miniButton))
                    EditorApplication.delayCall += () => { if (undoWindow != null) undoWindow.UndoHelperEdit(); else AgentApi.UndoLast(null, "undo_last"); };
                right = undo.x - 4;
            }
            GUI.Label(new Rect(r.x + 8, r.y + 2, Mathf.Max(0f, right - r.x - 8), 16), _stripContent, s_strip);
        }

        static Rect CardRect(Rect content) =>
            new Rect(content.center.x - Mathf.Min(CardW, content.width - 16f) * 0.5f, content.center.y - CardH * 0.5f,
                Mathf.Min(CardW, content.width - 16f), CardH);

        static Rect LetMeEditRect(Rect card) => new Rect(card.xMax - 10 - 44 - 4 - 84, card.yMax - 28, 84, 20);
        static Rect StopRect(Rect card) => new Rect(card.xMax - 10 - 44, card.yMax - 28, 44, 20);

        // Call first in OnGUI. While the helper works, input over the content is taken here, so nothing underneath
        // reacts; the card's two buttons are handled here too, because the content would see the click first.
        internal void BlockInput(Rect content, Action<string> toast)
        {
            if (!AgentLive.Working) return;
            var e = Event.current;
            bool mouse = e.isMouse || e.type == EventType.ScrollWheel || e.type == EventType.ContextClick;
            bool key = e.isKey || e.type == EventType.DragUpdated || e.type == EventType.DragPerform;
            if (mouse && !content.Contains(e.mousePosition)) return;
            if (!mouse && !key) return;
            if (mouse && e.type == EventType.MouseDown && e.button == 0)
            {
                var card = CardRect(content);
                if (LetMeEditRect(card).Contains(e.mousePosition)) AgentLive.Pause();
                else if (StopRect(card).Contains(e.mousePosition)) Stop(toast);
            }
            e.Use();
        }

        // Call last in OnGUI: the soft cover and the card saying what the helper does.
        internal static void DrawCover(Rect content)
        {
            if (!AgentLive.Working || Event.current.type != EventType.Repaint) return;
            var shade = StudioGUI.CardBg;
            shade.a = 0.55f;
            EditorGUI.DrawRect(content, shade);
            var card = CardRect(content);
            EditorGUI.DrawRect(card, StudioGUI.CardTryFill);
            EditorGUI.DrawRect(new Rect(card.x, card.y, 4, card.height), StudioGUI.CardAccent);
            StudioGUI.DrawRoundedBorder(card, StudioGUI.CardAccent, 4f, 1f);
            StudioGUI.AiChip(new Rect(card.x + 12, card.y + 11, 20, 12));

            s_cardTitle ??= new GUIStyle(EditorStyles.boldLabel) { clipping = TextClipping.Clip };
            s_cardTitle.normal.textColor = StudioGUI.CardText;
            s_cardLine ??= new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
            s_cardLine.normal.textColor = StudioGUI.CardTextDim;

            float x = card.x + 38, w = card.width - 48, y = card.y + 8;
            GUI.Label(new Rect(x, y, w, 18), Loc.T("AI helper is working"), s_cardTitle);
            y += 20;
            string now = AgentLive.Current ?? "";
            if (AgentLive.BatchText != null) now = AgentLive.BatchText + " · " + now;
            var cur = s_cardLine.normal.textColor;
            s_cardLine.normal.textColor = StudioGUI.CardText;
            GUI.Label(new Rect(card.x + 12, y, card.width - 24, 16), now, s_cardLine);
            s_cardLine.normal.textColor = cur;
            y += 16;
            var log = AgentAccess.Recent;
            for (int i = log.Count - 2, n = 0; i >= 0 && n < 2; i--, n++, y += 14)
                GUI.Label(new Rect(card.x + 12, y, card.width - 24, 14), "· " + log[i].text, s_cardLine);

            GUI.Button(LetMeEditRect(card), s_letMeEdit, EditorStyles.miniButton);
            GUI.Button(StopRect(card), s_stop, EditorStyles.miniButton);
        }
    }
}

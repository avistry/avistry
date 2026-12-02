using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static class AgentAccess
    {
        internal enum Level { Off = 0, LookOnly = 1, LookAndEdit = 2 }
        internal enum RequestState { Waiting, Allowed, Denied, Expired, Cancelled }

        internal class Request
        {
            public string kind;
            public string summary;
            public double since;
            public RequestState state;
            public AgentResult result;
        }

        internal class Activity
        {
            public string text;
            public double time;
            // The Undo step this entry made, when it made one; revert_to and "Go back to here" use it.
            public string undo;
        }

        class Mem
        {
            public Level level;
            public bool allowSaves, allowPictures;
            public string avatarFiles = "";
            public string toolSetup = "";
            public Request request;
            public readonly List<Activity> log = new List<Activity>();
        }

        internal const string LevelKey = "Avistry.Agent.Access";
        const string SavesKey = "Avistry.Agent.AllowSaves";
        const string PicturesKey = "Avistry.Agent.AllowPictures";
        internal const int ActivityMax = 50;
        internal const double RequestTimeoutSeconds = 300;

        static readonly Mem s_real = new Mem();
        static Mem s_sandbox;
        static Level? s_levelCache;

        internal static event Action Changed;

        static Mem M => s_sandbox ?? s_real;

        internal static bool Sandbox
        {
            get => s_sandbox != null;
            set
            {
                if (value == (s_sandbox != null)) return;
                s_sandbox = value ? new Mem() : null;
                Changed?.Invoke();
            }
        }

        internal static Level Current
        {
            get
            {
                if (s_sandbox != null) return s_sandbox.level;
                return s_levelCache ??= (Level)Mathf.Clamp(SessionState.GetInt(LevelKey, 0), 0, 2);
            }
            set
            {
                if (Current == value) return;
                if (s_sandbox != null) s_sandbox.level = value;
                else
                {
                    s_levelCache = value;
                    SessionState.SetInt(LevelKey, (int)value);
                }
                if (value == Level.Off) { CloseRequest(); }
                Changed?.Invoke();
            }
        }

        internal static bool AllowSaves
        {
            get => s_sandbox != null ? s_sandbox.allowSaves : SessionState.GetBool(SavesKey, false);
            set { if (s_sandbox != null) s_sandbox.allowSaves = value; else SessionState.SetBool(SavesKey, value); Changed?.Invoke(); }
        }

        internal static bool AllowPictures
        {
            get => s_sandbox != null ? s_sandbox.allowPictures : SessionState.GetBool(PicturesKey, false);
            set { if (s_sandbox != null) s_sandbox.allowPictures = value; else SessionState.SetBool(PicturesKey, value); Changed?.Invoke(); }
        }

        const string AvatarFilesKey = "Avistry.Agent.AvatarFiles";

        // Avatars whose own Avistry files (working copies, new switches, notes) the person allowed until Unity closes.
        internal static bool AvatarFilesAllowed(string avatarKey)
        {
            if (string.IsNullOrEmpty(avatarKey)) return false;
            string list = s_sandbox != null ? s_sandbox.avatarFiles : SessionState.GetString(AvatarFilesKey, "");
            return Array.IndexOf(list.Split('\n'), avatarKey) >= 0;
        }

        internal static void AllowAvatarFiles(string avatarKey)
        {
            if (string.IsNullOrEmpty(avatarKey) || AvatarFilesAllowed(avatarKey)) return;
            if (s_sandbox != null) s_sandbox.avatarFiles += avatarKey + "\n";
            else SessionState.SetString(AvatarFilesKey, SessionState.GetString(AvatarFilesKey, "") + avatarKey + "\n");
            Changed?.Invoke();
        }

        const string ToolSetupKey = "Avistry.Agent.ToolSetup";

        // Avatar and tool pairs whose tool components the person let the helper add and change until Unity closes.
        internal static bool ToolSetupAllowed(string avatarKey, string tool)
        {
            if (string.IsNullOrEmpty(avatarKey) || string.IsNullOrEmpty(tool)) return false;
            string list = s_sandbox != null ? s_sandbox.toolSetup : SessionState.GetString(ToolSetupKey, "");
            return Array.IndexOf(list.Split('\n'), avatarKey + "|" + tool) >= 0;
        }

        internal static void AllowToolSetup(string avatarKey, string tool)
        {
            if (string.IsNullOrEmpty(avatarKey) || string.IsNullOrEmpty(tool) || ToolSetupAllowed(avatarKey, tool)) return;
            string entry = avatarKey + "|" + tool + "\n";
            if (s_sandbox != null) s_sandbox.toolSetup += entry;
            else SessionState.SetString(ToolSetupKey, SessionState.GetString(ToolSetupKey, "") + entry);
            Changed?.Invoke();
        }

        internal static AgentResult Gate(string action, bool edits)
        {
            var level = Current;
            if (level == Level.Off)
                return AgentResult.Fail(action, AgentResult.Codes.AccessOff, "The AI helper is switched off.", AgentResult.AccessOffHint);
            if (edits && level < Level.LookAndEdit)
                return AgentResult.Fail(action, AgentResult.Codes.ReadOnly, "The AI helper may only look.", AgentResult.ReadOnlyHint);
            return null;
        }

        internal static Request OpenRequest
        {
            get
            {
                var r = M.request;
                if (r != null && r.state == RequestState.Waiting && EditorApplication.timeSinceStartup - r.since > RequestTimeoutSeconds)
                {
                    r.state = RequestState.Expired;
                    Changed?.Invoke();
                }
                return r;
            }
        }

        internal static Request BeginRequest(string kind, string summary)
        {
            var open = OpenRequest;
            if (open != null && open.state == RequestState.Waiting) return null;
            var r = new Request { kind = kind, summary = summary, since = EditorApplication.timeSinceStartup, state = RequestState.Waiting };
            M.request = r;
            Changed?.Invoke();
            return r;
        }

        internal static void AnswerRequest(RequestState answer)
        {
            var r = OpenRequest;
            if (r == null || r.state != RequestState.Waiting) return;
            r.state = answer;
            Changed?.Invoke();
        }

        internal static void CloseRequest()
        {
            if (M.request == null) return;
            if (M.request.state == RequestState.Waiting) M.request.state = RequestState.Cancelled;
            M.request = null;
            Changed?.Invoke();
        }

        internal static IReadOnlyList<Activity> Recent => M.log;

        internal static void Log(string text)
        {
            var log = M.log;
            log.Add(new Activity { text = text, time = EditorApplication.timeSinceStartup, undo = AgentApi.TakeLoggedUndo() });
            if (log.Count > ActivityMax) log.RemoveAt(0);
            Changed?.Invoke();
        }

        internal static void ClearActivity()
        {
            M.log.Clear();
            Changed?.Invoke();
        }
    }
}

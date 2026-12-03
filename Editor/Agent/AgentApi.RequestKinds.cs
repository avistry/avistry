using System;
using System.Collections.Generic;

namespace Avistry.Textures
{
    // Which buttons the banner draws for a request kind. The numbers are not stored anywhere.
    internal enum RequestButtons { Allow, AllowOrSession, AllowAvatarFiles, AllowToolSetup, ApplyOrSkip, RunOrCancel }

    internal static partial class AgentApi
    {
        // What differs between the things the person can be asked to approve. BeginRequest, Answer, Finish and the
        // status reply do the rest the same way for every kind.
        sealed class RequestKind
        {
            public RequestButtons buttons = RequestButtons.Allow;
            // Re-checked after Allow: the Avistry window is still there, edit access is still on, Unity is not busy.
            // Any kind that changes the avatar or its assets must set edits, or a helper switched to look-only could still write.
            public bool inWindow, edits, busy;
            // True when the person already allowed this kind until Unity closes, so no banner is needed.
            public Func<bool> autoAllowed;
            public Action rememberForSession;
            // A reason the approved request no longer fits what is open now, or null.
            public Func<AvatarTextureWindow, PendingWork, AgentResult> stillValid;
            // Runs once the person allowed it; null means the result comes later.
            public Func<AgentAccess.Request, PendingWork, AgentResult> onAllow;
            public Action<AgentAccess.Request, PendingWork> onDeny;
            public Action<PendingWork, Dictionary<string, object>> onCancel;
            public string deniedMessage = "The person clicked Deny.";
            // Shown while onDeny has not written its result yet.
            public string deniedWhile;
            public string expiredNote = "", expiredHint = "Ask again if it is still needed.";
        }

        static readonly Dictionary<string, RequestKind> s_requestKinds = BuildRequestKinds();

        static readonly RequestKind s_lostKind = new RequestKind
        {
            onAllow = (req, work) => Fail(req.kind, AgentResult.Codes.Expired, "The request was lost. Ask again.", "Ask again if it is still needed."),
        };

        static RequestKind KindOf(string id) => id != null && s_requestKinds.TryGetValue(id, out var kind) ? kind : s_lostKind;

        internal static RequestButtons ButtonsOf(string kind) => KindOf(kind).buttons;

        static Dictionary<string, RequestKind> BuildRequestKinds()
        {
            RequestKind TextureKind(bool session, Func<bool> auto, Action remember) => new RequestKind
            {
                buttons = session ? RequestButtons.AllowOrSession : RequestButtons.Allow,
                inWindow = true, edits = true, autoAllowed = auto, rememberForSession = remember,
                stillValid = StaleCheck, onAllow = (req, work) => Execute(Window(), work),
            };
            Func<bool> saves = () => AgentAccess.AllowSaves;
            Action rememberSaves = () => AgentAccess.AllowSaves = true;
            var kinds = new Dictionary<string, RequestKind>
            {
                { "save_png", TextureKind(false, saves, rememberSaves) },
                { "bake_ao", TextureKind(false, saves, rememberSaves) },
                { "make_normal_map", TextureKind(false, saves, rememberSaves) },
                { "make_face_shadow", TextureKind(false, saves, rememberSaves) },
                { "picture", TextureKind(true, () => AgentAccess.AllowPictures, () => AgentAccess.AllowPictures = true) },
                { AvatarFilesKind, new RequestKind
                    {
                        buttons = RequestButtons.AllowAvatarFiles,
                        onAllow = (req, work) =>
                        {
                            AgentAccess.AllowAvatarFiles(work.avatarKey);
                            AgentAccess.Log("Allowed Avistry's own files for " + work.avatarName);
                            return Done(work.kind, D(("avatar", work.avatarName)), "Allowed Avistry's own files for " + work.avatarName);
                        },
                    } },
                { ToolSetupKind, new RequestKind { buttons = RequestButtons.AllowToolSetup, onAllow = (req, work) => FinishToolSetup(work) } },
                { OpenToolKind, new RequestKind { onAllow = FinishOpenTool } },
                { QuestSetupKind, new RequestKind { edits = true, busy = true, onAllow = (req, work) => FinishQuestSetup(work) } },
                { ToolStepKind, new RequestKind { edits = true, busy = true, onAllow = FinishToolStep } },
                { PoiyomiMaterialKind, new RequestKind { edits = true, busy = true, onAllow = FinishPoiyomiMaterial } },
                { PreviewKind, new RequestKind
                    {
                        buttons = RequestButtons.ApplyOrSkip,
                        onAllow = (req, work) => work.kept ?? Done(PreviewKind, D(("applied", true)), null),
                        onDeny = SkipPreview,
                        // A preview is already on the avatar, so cancelling it takes it back like Skip does.
                        onCancel = (work, data) => data["preview_taken_back"] = TakeBackPreview(Window(), work) == null,
                        deniedWhile = "The person chose Skip. Taking the preview back.",
                        expiredNote = " The preview's steps are still applied.",
                        expiredHint = "Ask the person to keep them or press Ctrl+Z in Unity.",
                    } },
                { PlanKind, new RequestKind
                    {
                        buttons = RequestButtons.RunOrCancel, edits = true,
                        onAllow = (req, work) => ExecutePlan(Window(), work),
                        deniedMessage = "The person cancelled the plan. Nothing ran.",
                    } },
            };
            return kinds;
        }
    }
}

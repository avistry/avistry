using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static partial class AgentApi
    {
        const string PictureFolder = "Temp/Avistry";
        const string PictureFile = "agent-picture.png";
        const string SaveDialogTitle = "Save your edit";
        const string WaitingForAllow = "Waiting for the person to click Allow in Unity.";

        class PendingWork
        {
            public string kind;
            public bool use;
            public int size;
            public bool pieces;
            public string avatarKey, avatarName;
            public string toolId;
            public Transform avatarRoot;
            public GameObject target;
            public string detail;
            public Texture2D texture;
            public TextureRole role;
            public AgentAccess.Request request;
            public TrustCard card;
            public AgentArgs[] steps;
            public ReviewedPlan review;
            public PoiyomiMaterialChange poiyomiMaterial;
            public string name, label, undoName;
            public AgentResult kept;
        }

        static PendingWork s_pending;

        internal static string OpenRequestDetail => s_pending?.detail;

        // Banner text as an English format and its values; BeginRequest is the one place that localises it.
        sealed class BannerText
        {
            readonly string _format;
            readonly object[] _args;
            BannerText _then;

            internal BannerText(string format, object[] args) { _format = format; _args = args; }

            internal BannerText Then(BannerText next) { _then = next; return this; }

            internal string Text => Loc.F(_format, _args) + (_then != null ? " " + _then.Text : "");
        }

        static BannerText Say(string format, params object[] args) => new BannerText(format, args);

        static AgentResult OpenRequestFail(string action)
        {
            var open = AgentAccess.OpenRequest;
            if (open != null && open.state == AgentAccess.RequestState.Waiting)
                return Fail(action, AgentResult.Codes.RequestOpen, "Another request is still waiting for the person.", "Wait for it, or use avistry_request cancel.");
            return null;
        }

        // How every request starts: refuse while another one waits, run it at once when the person already allowed
        // this kind for the session, otherwise open the window the banner lives in and wait for the answer.
        static AgentResult BeginRequest(PendingWork work, BannerText ask, BannerText detail, string waiting = WaitingForAllow, Dictionary<string, object> data = null)
        {
            var busy = OpenRequestFail(work.kind);
            if (busy != null) return busy;
            var kind = KindOf(work.kind);
            if (kind.autoAllowed != null && kind.autoAllowed()) return kind.onAllow(null, work);
            if (Window() == null) AvatarTextureWindow.Open(false);
            work.detail = detail?.Text;
            work.request = AgentAccess.BeginRequest(work.kind, ask.Text);
            s_pending = work;
            data ??= D();
            data["kind"] = work.kind;
            return AgentResult.Pending(work.kind, waiting, data);
        }

        static AgentResult RequestCancel(AgentArgs a)
        {
            var cancelled = D();
            var pend = s_pending;
            var waiting = AgentAccess.OpenRequest;
            if (pend != null && waiting != null && waiting.state == AgentAccess.RequestState.Waiting && pend.request == waiting)
                KindOf(pend.kind).onCancel?.Invoke(pend, cancelled);
            AgentAccess.CloseRequest();
            s_pending = null;
            return Done(a.action, cancelled, null);
        }

        // save_png, bake_ao, make_normal_map, make_face_shadow and picture: the window is open and idle (the table checked it).
        static AgentResult RequestWindowWork(AvatarTextureWindow w, AgentArgs a)
        {
            string action = a.action;
            if (w.AutoCompositor == null || w.AutoCurrentSlot == null) return NoTarget(action);

            int size = AgentArgs.DefaultPictureSize;
            bool pieces = false;
            if (action == "picture")
            {
                if (a.size.HasValue) size = Mathf.RoundToInt(a.size.Value);
                if (size < AgentArgs.MinPictureSize || size > AgentArgs.MaxPictureSize)
                    return Invalid(action, $"size is {AgentArgs.MinPictureSize} to {AgentArgs.MaxPictureSize} pixels.");
                if (a.view != null && a.view != "texture" && a.view != "pieces") return Invalid(action, "view is texture or pieces.");
                pieces = a.view == "pieces";
                if (pieces && w.AutoMeshUV == null) return NoTarget(action);
            }
            else if (action == "save_png")
            {
                if (w.AutoRecipe == null || w.AutoRecipe.layers.Count == 0) return Invalid(action, "There is nothing to save yet: no layers.", "Add or paint a layer first.");
                if (w.AutoOutputMode == OutputMode.UpdateOriginalMaterial)
                    return Fail(action, AgentResult.Codes.Unsupported, "The person's save setting would change the original material.", "Ask them to choose a copy of the material in the Save tab.");
            }
            else if ((action == "bake_ao" || action == "make_normal_map") && w.AutoCurrentSlot.role != TextureRole.Color)
                return Fail(action, AgentResult.Codes.Unsupported, "This map is made from a colour texture, and another kind is open.", "Use set_target with the main colour texture first.");

            var work = new PendingWork { kind = action, use = a.use ?? false, size = size, pieces = pieces, texture = w.AutoCurrentSlot.texture, role = w.AutoCurrentSlot.role };
            string texture = w.AutoCurrentSlot.texture != null ? w.AutoCurrentSlot.texture.name : "the texture";
            var ask = Summary(w, work, texture, out var detail);
            return BeginRequest(work, ask, detail);
        }

        const string AvatarFilesKind = "allow_avatar_files";

        // One Allow per avatar until Unity closes: the helper may then make Avistry's own files for it (working copies
        // of the menu, parameters and controller, new switches, its notes and dreamed images). Originals stay as they are.
        static AgentResult RequestAvatarFiles(AgentArgs a)
        {
            string action = a.action;
            if (!RequireAvatar(action, out var root, out var fail)) return fail;
            string key = AvatarKeyOf(root);
            if (AgentAccess.AvatarFilesAllowed(key)) return Done(action, D(("avatar", root.name)), null);
            var work = new PendingWork { kind = AvatarFilesKind, avatarKey = key, avatarName = root.name };
            return BeginRequest(work,
                Say("Your AI helper asks to make Avistry's own files for {0}: working copies, new switches and its notes. Your originals stay as they are.", root.name),
                Say("Avistry keeps its own working copies of {0}'s menu, parameters and controller next to the originals, and uses them instead. " +
                    "New switches, the helper's notes and dreamed images go in Assets/Avistry/{1}. " +
                    "Every change is still one Ctrl+Z step, and the avatar menu's Avistry copies › Go back to my original files undoes the swap. This lasts until Unity closes.",
                    root.name, ToggleBuilder.Sanitize(root.name)));
        }

        static BannerText Summary(AvatarTextureWindow w, PendingWork work, string texture, out BannerText detail)
        {
            switch (work.kind)
            {
                case "save_png":
                    bool copy = w.AutoOutputMode == OutputMode.DuplicateMaterial;
                    string dialog = SaveDialogText(w);
                    detail = dialog != null ? Say("{0}", dialog) : null;
                    return copy ? Say("Your AI helper asks to save a new PNG and material copy of {0}. Your original stays as it is.", texture)
                                : Say("Your AI helper asks to save a new PNG of {0}. Your original stays as it is.", texture);
                case "bake_ao":
                    detail = Say("Bakes ambient occlusion (soft shading from the model) into a new image next to the texture and adds it on top as a Multiply layer. Ctrl+Z removes the layer. The new image stays as a new file.");
                    return Say("Your AI helper asks to bake ambient occlusion for {0}: a new image and a layer.", texture);
                case "make_normal_map":
                    detail = work.use ? Say("Makes a new normal map image next to {0}. It is then put in the material's normal map slot. Ctrl+Z undoes that.", texture)
                                      : Say("Makes a new normal map image next to {0}. The material is not changed.", texture);
                    return work.use ? Say("Your AI helper asks to make a new normal map from {0} and use it on the material.", texture)
                                    : Say("Your AI helper asks to make a new normal map from {0}.", texture);
                case "make_face_shadow":
                    detail = work.use ? Say("Makes a new face shadow map image next to {0} from the selected pieces. It is then put in the material and its face shading is switched to SDF. Ctrl+Z undoes that.", texture)
                                      : Say("Makes a new face shadow map image next to {0} from the selected pieces. The material is not changed.", texture);
                    return work.use ? Say("Your AI helper asks to make a new face shadow map from {0} and use it on the material.", texture)
                                    : Say("Your AI helper asks to make a new face shadow map from {0}.", texture);
                case "picture" when work.pieces:
                    detail = Say("Draws the pieces of {0} at {1} pixels, each in its own colour with its number, and keeps it as a temporary file in this project's Temp folder. It shows the layout, not the texture's colours. The picture is sent to your AI service.", texture, work.size);
                    return Say("Your AI helper asks to see a numbered map of the pieces. It will be sent to your AI service.");
                default:
                    detail = Say("Draws {0} with the current layers at {1} pixels and keeps it as a temporary file in this project's Temp folder. The picture is sent to your AI service.", texture, work.size);
                    return Say("Your AI helper asks to see a picture of your texture. It will be sent to your AI service.");
            }
        }

        static string SaveDialogText(AvatarTextureWindow w)
        {
            string text = null;
            var previous = StudioDialog.Override;
            StudioDialog.Override = q => { if (q.title == Loc.T(SaveDialogTitle)) text = q.message; return 1; };
            try { w.AutoBake(); }
            finally { StudioDialog.Override = previous; }
            return text;
        }

        static AgentResult RequestStatus(AgentArgs a)
        {
            var res = RequestStatusCore(a);
            if (res.data == null) res.data = D();
            if (res.data is Dictionary<string, object> d) d["trial"] = TrialOn;
            return res;
        }

        static AgentResult RequestStatusCore(AgentArgs a)
        {
            var r = AgentAccess.OpenRequest;
            if (r == null)
                return Fail(a.action, AgentResult.Codes.Expired, "No request is open. It may have been dropped when Unity reloaded its scripts.", "Ask again.");
            var kind = KindOf(r.kind);
            switch (r.state)
            {
                case AgentAccess.RequestState.Waiting:
                    return AgentResult.Pending(a.action, WaitingForAllow, D(("kind", r.kind)));
                case AgentAccess.RequestState.Allowed when r.result == null:
                    return AgentResult.Pending(a.action, "The person allowed it. Working on it now.", D(("kind", r.kind)));
                case AgentAccess.RequestState.Allowed:
                {
                    var result = r.result;
                    AgentAccess.CloseRequest();
                    s_pending = null;
                    return result;
                }
                case AgentAccess.RequestState.Denied:
                {
                    if (kind.deniedWhile != null && r.result == null) return AgentResult.Pending(a.action, kind.deniedWhile, D(("kind", r.kind)));
                    var denied = r.result;
                    AgentAccess.CloseRequest();
                    s_pending = null;
                    return denied ?? Fail(r.kind, AgentResult.Codes.Denied, kind.deniedMessage, "Don't ask again unless they say so.");
                }
                default:
                {
                    AgentAccess.CloseRequest();
                    s_pending = null;
                    return Fail(r.kind, AgentResult.Codes.Expired, (r.state == AgentAccess.RequestState.Expired ? "The person did not answer within 5 minutes." : "The request was cancelled.") +
                        kind.expiredNote, kind.expiredHint);
                }
            }
        }

        internal static bool Answer(bool allow, bool forSession = false, bool defer = false, bool fireLearn = true)
        {
            var req = AgentAccess.OpenRequest;
            if (req == null || req.state != AgentAccess.RequestState.Waiting) return false;
            var kind = KindOf(req.kind);
            var work = s_pending != null && s_pending.request == req ? s_pending : new PendingWork { kind = req.kind, size = AgentArgs.DefaultPictureSize, request = req };
            if (!allow)
            {
                AgentAccess.AnswerRequest(AgentAccess.RequestState.Denied);
                s_pending = null;
                if (kind.onDeny != null)
                {
                    if (defer) EditorApplication.delayCall += () => kind.onDeny(req, work);
                    else kind.onDeny(req, work);
                }
                return true;
            }
            if (fireLearn) Learn.Did(LearnEvents.AgentApproved);
            if (forSession) kind.rememberForSession?.Invoke();
            AgentAccess.AnswerRequest(AgentAccess.RequestState.Allowed);
            if (defer) EditorApplication.delayCall += () => Finish(req, work);
            else Finish(req, work);
            return true;
        }

        // The re-checks after Allow live here; each kind says which apply, because the person may have changed things while the request waited.
        static void Finish(AgentAccess.Request req, PendingWork work)
        {
            AgentResult res;
            try
            {
                var kind = KindOf(work.kind);
                var w = Window();
                AgentResult busy = null;
                if (kind.inWindow && w == null) res = NoWindow(req.kind);
                else if (kind.edits && AgentAccess.Current < AgentAccess.Level.LookAndEdit) res = Fail(req.kind, AgentResult.Codes.ReadOnly, "The AI helper may only look now.", AgentResult.ReadOnlyHint);
                else if (kind.busy && (busy = BusyCheck(work.kind, w)) != null) res = busy;
                else
                {
                    res = kind.stillValid?.Invoke(w, work) ?? kind.onAllow(req, work);
                    if (res == null) return;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Avistry] The approved AI helper request failed: " + ex.GetType().Name + " " + Scrub(ex.Message));
                res = Fail(req.kind, AgentResult.Codes.Unsupported, "Something went wrong while running this request.", "Ask the person to look at the Console in Unity.");
            }
            req.result = Clean(res);
        }

        // The person may change the target while the request waits; approval covers what was asked, not what is open now.
        static AgentResult StaleCheck(AvatarTextureWindow w, PendingWork work)
        {
            var slot = w.AutoCurrentSlot;
            const string stale = "The target changed. Ask again.";
            if (slot == null || w.AutoCompositor == null || slot.texture != work.texture || slot.role != work.role)
                return Fail(work.kind, AgentResult.Codes.Expired, stale, "Ask again if it is still needed.");
            if (work.kind == "save_png" && w.AutoOutputMode == OutputMode.UpdateOriginalMaterial)
                return Fail(work.kind, AgentResult.Codes.Unsupported, "The person's save setting would change the original material.", "Ask them to choose a copy of the material in the Save tab.");
            if ((work.kind == "bake_ao" || work.kind == "make_normal_map") && slot.role != TextureRole.Color)
                return Fail(work.kind, AgentResult.Codes.Expired, stale, "Ask again if it is still needed.");
            return null;
        }

        static AgentResult Execute(AvatarTextureWindow w, PendingWork work)
        {
            switch (work.kind)
            {
                case "save_png":
                    return InScope(w, "Save PNG", q => q.title == Loc.T(SaveDialogTitle) ? 0 : ShowToPerson(q), () =>
                    {
                        var before = w.AutoLastSave;
                        w.AutoBake();
                        var after = w.AutoLastSave;
                        if (after.png == null || after.png == before.png)
                            return Fail(work.kind, AgentResult.Codes.Unsupported, w.AutoLastToast() ?? "The save did not finish. Nothing was written.");
                        return Done(work.kind, D(("png", after.png), ("material", after.material), ("recipe", after.recipe)), "Saved " + Path.GetFileName(after.png));
                    });
                case "bake_ao":
                    return InScope(w, "Bake ambient occlusion", null, () =>
                    {
                        w.AutoClearToast();
                        w.AutoBakeAO();
                        string path = w.AutoLastAoPath;
                        if (path == null) return Fail(work.kind, AgentResult.Codes.Unsupported, w.AutoLastToast() ?? "The ambient occlusion was not made.");
                        return Done(work.kind, D(("asset", path)), "Baked ambient occlusion");
                    });
                case "make_normal_map":
                    return InScope(w, "Make normal map", null, () =>
                    {
                        w.AutoClearToast();
                        string path = AssetDatabase.GetAssetPath(w.AutoMakeNormalMap(work.use));
                        if (string.IsNullOrEmpty(path)) return Fail(work.kind, AgentResult.Codes.Unsupported, w.AutoLastToast() ?? "The normal map was not made.");
                        return Done(work.kind, D(("asset", path)), "Made a normal map");
                    });
                case "make_face_shadow":
                    return InScope(w, "Make face shadow map", null, () =>
                    {
                        w.AutoClearToast();
                        string path = AssetDatabase.GetAssetPath(w.AutoMakeFaceShadow(work.use, out _));
                        if (string.IsNullOrEmpty(path)) return Fail(work.kind, AgentResult.Codes.Unsupported, w.AutoLastToast() ?? "The face shadow map was not made.");
                        return Done(work.kind, D(("asset", path)), "Made a face shadow map");
                    });
                default:
                    return InScope(w, null, null, () => work.pieces ? MakePiecesPicture(w, work.size) : MakePicture(w, work.size));
            }
        }

        static AgentResult MakePicture(AvatarTextureWindow w, int size)
        {
            var slot = w.AutoCurrentSlot;
            if (slot == null || w.AutoRecipe == null) return NoTarget("picture");
            Texture2D tex;
            using (var comp = new Compositor(slot, size))
            {
                comp.Compose(w.AutoRecipe.layers, w.AutoMeshUV);
                tex = comp.ReadResult(false);
            }
            byte[] png = tex.EncodeToPNG();
            int width = tex.width, height = tex.height;
            UnityEngine.Object.DestroyImmediate(tex);
            Directory.CreateDirectory(PictureFolder);
            File.WriteAllBytes(PictureFolder + "/" + PictureFile, png);
            var data = D(("path", PictureFolder + "/" + PictureFile), ("width", width), ("height", height));
            if (size <= AgentArgs.MaxInlinePictureSize) data["base64"] = Convert.ToBase64String(png);
            AgentAccess.Log("Showed a picture of the texture");
            return Done("picture", data, "Showed a picture of the texture");
        }
    }
}

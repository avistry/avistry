using System;
using Avistry.Updater;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Avistry.Textures
{
    internal enum UpdateChannel { Stable, Dev }

    internal static class UpdateCheck
    {
        const string FeedUrl = "https://avistry.github.io/avistry/releases.json";
        const string VccListingUrl = "https://avistry.github.io/avistry/index.json";
        const string UrlPrefix = "https://github.com/avistry/avistry/";
        const string ModeKey = "Avistry.UpdateCheck.Mode";
        const string LastKey = "Avistry.UpdateCheck.LastUtc";
        const string EtagKey = "Avistry.UpdateCheck.Etag";
        const string TagKey = "Avistry.UpdateCheck.LatestTag";
        const string UrlKey = "Avistry.UpdateCheck.LatestUrl";
        const string SkipKey = "Avistry.UpdateCheck.Skipped";
        const string ChannelKey = "Avistry.Update.Channel";
        const string AutoKey = "Avistry.Update.Auto";
        const string PinKey = "Avistry.Update.Pinned";
        const string LaterKey = "Avistry.Update.Later";
        const string TriedKey = "Avistry.Update.TriedThisSession";
        const long DaySeconds = 24 * 60 * 60;

        internal static bool NotAsked => EditorPrefs.GetInt(ModeKey, 0) == 0;
        internal static bool Enabled => EditorPrefs.GetInt(ModeKey, 0) == 1;
        internal static void SetEnabled(bool on) { EditorPrefs.SetInt(ModeKey, on ? 1 : 2); NotifyChanged(); }

        internal static event Action Changed;

        static UnityWebRequest s_req;
        static bool s_manual;
        static bool s_shownByManual;
        static string s_installed;
        static string s_outcome = "";
        static bool s_noticeValid, s_noticeResult;
        static string s_noticeVersion, s_noticeUrl;

        internal static string LastProblem { get; private set; } = "";
        internal static bool NoReleaseYet => s_outcome == "none";

        internal static void NotifyChanged()
        {
            s_noticeValid = false;
            Changed?.Invoke();
        }

        [InitializeOnLoadMethod]
        static void HookReload() => AssemblyReloadEvents.beforeAssemblyReload += AbortRequest;

        static void AbortRequest()
        {
            EditorApplication.update -= Poll;
            if (s_req == null) return;
            try { s_req.Abort(); } catch { }
            s_req.Dispose();
            s_req = null;
        }

        internal static bool Busy => s_req != null;

        internal static UpdateChannel Channel
        {
            get
            {
                string s = EditorUserSettings.GetConfigValue(ChannelKey);
                if (s == nameof(UpdateChannel.Dev)) return UpdateChannel.Dev;
                if (s == nameof(UpdateChannel.Stable)) return UpdateChannel.Stable;
                return IsDevBuild ? UpdateChannel.Dev : UpdateChannel.Stable;
            }
            set
            {
                EditorUserSettings.SetConfigValue(ChannelKey, value.ToString());
                EditorPrefs.DeleteKey(EtagKey);
                EditorPrefs.DeleteKey(TagKey);
                EditorPrefs.DeleteKey(UrlKey);
                NotifyChanged();
            }
        }

        internal static bool IsDevBuild => InstalledVersion().IndexOf('-') >= 0;
        internal static string ChannelLabel => Channel == UpdateChannel.Dev ? Loc.T("Dev") : Loc.T("Stable");
        internal static string VersionLine => Loc.F("Avistry {0} · {1}", InstalledVersion(), ChannelLabel);

        internal static bool AutoInstall
        {
            get => EditorUserSettings.GetConfigValue(AutoKey) == "1";
            set { EditorUserSettings.SetConfigValue(AutoKey, value ? "1" : "0"); NotifyChanged(); }
        }

        // The version the user chose to stay on; while set, nothing is offered or installed automatically.
        internal static string Pinned
        {
            get => EditorUserSettings.GetConfigValue(PinKey) ?? "";
            set { EditorUserSettings.SetConfigValue(PinKey, value ?? ""); NotifyChanged(); }
        }

        internal static bool IsBad(string version) => UpdaterBoot.IsBad(version);
        internal static bool IsSkipped(string version) => !string.IsNullOrEmpty(version) && version == EditorPrefs.GetString(SkipKey, "");

        internal static bool TryGetNotice(out string version, out string url)
        {
            if (!s_noticeValid)
            {
                s_noticeResult = ComputeNotice(out s_noticeVersion, out s_noticeUrl);
                s_noticeValid = true;
            }
            version = s_noticeVersion;
            url = s_noticeUrl;
            return s_noticeResult;
        }

        static bool ComputeNotice(out string version, out string url)
        {
            version = url = null;
            if (!Enabled && !s_shownByManual) return false;
            var r = ReleaseFeed.Newest(Channel);
            if (r == null || !IsOurUrl(r.url)) return false;
            if (IsSkipped(r.version) || IsBad(r.version) || Pinned.Length > 0) return false;
            if (CompareVersions(r.version, InstalledVersion()) <= 0) return false;
            version = r.version;
            url = r.url;
            return true;
        }

        internal static bool LaterThisSession(string version) => !string.IsNullOrEmpty(version) && SessionState.GetString(LaterKey, "") == version;

        internal static void Later(string version)
        {
            SessionState.SetString(LaterKey, version ?? "");
            NotifyChanged();
        }

        internal static void Skip(string version)
        {
            EditorPrefs.SetString(SkipKey, version);
            NotifyChanged();
        }

        internal static bool IsOurUrl(string url) => !string.IsNullOrEmpty(url) && url.StartsWith(UrlPrefix, StringComparison.Ordinal);

        internal static void OpenUrl(string url)
        {
            if (IsOurUrl(url)) Application.OpenURL(url);
        }

        // VCC and ALCOM both answer this link with their own "add repository" confirmation, so nothing changes
        // until the user agrees there.
        internal static void AddToVcc()
        {
            if (!StudioDialog.Ask(Loc.T("Add Avistry to VCC"),
                    Loc.T("This opens VCC or ALCOM and asks it to add the Avistry list of versions. You confirm it there."),
                    Loc.T("Open VCC"), Loc.T("Cancel"))) return;
            Application.OpenURL("vcc://vpm/addRepo?url=" + Uri.EscapeDataString(VccListingUrl));
        }

        internal static long LastCheckedUtc => long.TryParse(EditorPrefs.GetString(LastKey, "0"), out var l) ? l : 0;

        internal static void MaybeCheckAutomatically()
        {
            if (!Enabled || Busy) return;
            if (Now() - LastCheckedUtc < DaySeconds)
            {
                // The last-check time is shared by all projects, but the downloaded list is kept per project.
                if (ReleaseFeed.Releases.Count > 0 || SessionState.GetBool(TriedKey, false)) return;
            }
            Start(false);
        }

        internal static void CheckNow()
        {
            if (Busy) return;
            UpdateInstaller.ClearProblem();
            Start(true);
        }

        // The same check without opening the Updates window, for when the user just changed the channel there.
        internal static void CheckQuietly()
        {
            if (Busy) return;
            UpdateInstaller.ClearProblem();
            s_shownByManual = true;
            Start(false);
        }

        static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        static void Start(bool manual)
        {
            s_manual = manual;
            SessionState.SetBool(TriedKey, true);
            var req = UnityWebRequest.Get(FeedUrl);
            req.timeout = 20;
            req.SetRequestHeader("User-Agent", "Avistry-UpdateCheck");
            string etag = ReleaseFeed.Etag;
            if (etag.Length > 0 && ReleaseFeed.Releases.Count > 0) req.SetRequestHeader("If-None-Match", etag);
            req.SendWebRequest();
            s_req = req;
            EditorApplication.update += Poll;
            NotifyChanged();
        }

        static void Poll()
        {
            var req = s_req;
            if (req == null) { EditorApplication.update -= Poll; return; }
            if (!req.isDone) return;
            EditorApplication.update -= Poll;
            s_req = null;
            s_outcome = "";
            try
            {
                long code = req.responseCode;
                if (code == 304) s_outcome = "ok";
                else if (code == 200 && req.result == UnityWebRequest.Result.Success)
                    s_outcome = ReleaseFeed.TryLoad(req.downloadHandler.text, req.GetResponseHeader("ETag")) ? "ok" : "bad";
                else if (code == 404) s_outcome = "none";
                else if (code == 403 || code == 429) s_outcome = "busy";
            }
            catch (Exception e)
            {
                s_outcome = "bad";
                if (s_manual) Debug.LogWarning("Avistry: could not read the version list. " + e.Message);
            }
            finally { req.Dispose(); }

            // Stamped on failure too, so an unreachable server is not asked again on every window open.
            EditorPrefs.SetString(LastKey, Now().ToString());
            LastProblem = s_outcome == "busy" ? Loc.T("The update server is busy. Avistry will try again later.")
                : s_outcome == "bad" ? Loc.T("The version list could not be read.")
                : s_outcome == "" ? Loc.T("Could not reach the update server. Check your internet connection and try again later.")
                : "";
            bool manual = s_manual;
            s_manual = false;
            if (manual) s_shownByManual = true;
            NotifyChanged();
            // The answer is the status line of the Updates window, so a manual check brings that window to the front.
            // Only bring the page forward if it is still showing; the user may have moved on while the check ran.
            if (manual && AvistryShellWindow.FindShowing(AvistryContext.Updates) != null) UpdatesWindow.Open();
        }

        [Serializable] class PackageDto { public string version; }

        internal static string InstalledVersion()
        {
            if (s_installed == null) s_installed = ReadInstalledVersion();
            return s_installed;
        }

        static string ReadInstalledVersion()
        {
            string v = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(UpdateCheck).Assembly)?.version;
            if (!string.IsNullOrEmpty(v)) return v;
            try
            {
                string path = AssetDatabase.GUIDToAssetPath("1edb04b6be5e7464bacfc5093dc8a3ed");
                if (path.StartsWith("Assets/", StringComparison.Ordinal) && System.IO.File.Exists(path))
                {
                    var dto = JsonUtility.FromJson<PackageDto>(System.IO.File.ReadAllText(path));
                    if (!string.IsNullOrEmpty(dto?.version)) return dto.version;
                }
            }
            catch (Exception e) { Debug.LogWarning("Avistry: could not read its own version. " + e.Message); }
            return "0.0.0";
        }

        internal static bool TryParseVersion(string s, out int[] core, out string pre)
        {
            core = new int[3];
            pre = "";
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim().TrimStart('v', 'V');
            int plus = s.IndexOf('+');
            if (plus >= 0) s = s.Substring(0, plus);
            int dash = s.IndexOf('-');
            if (dash >= 0) { pre = s.Substring(dash + 1); s = s.Substring(0, dash); }
            var parts = s.Split('.');
            if (parts.Length > 3) return false;
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], out core[i]) || core[i] < 0) return false;
            return true;
        }

        internal static int CompareVersions(string a, string b)
        {
            if (!TryParseVersion(a, out var ca, out var pa)) { ca = new int[3]; pa = ""; }
            if (!TryParseVersion(b, out var cb, out var pb)) { cb = new int[3]; pb = ""; }
            for (int i = 0; i < 3; i++)
                if (ca[i] != cb[i]) return ca[i].CompareTo(cb[i]);
            if (pa.Length == 0 && pb.Length == 0) return 0;
            if (pa.Length == 0) return 1;
            if (pb.Length == 0) return -1;
            var xa = pa.Split('.');
            var xb = pb.Split('.');
            for (int i = 0; i < Math.Max(xa.Length, xb.Length); i++)
            {
                if (i >= xa.Length) return -1;
                if (i >= xb.Length) return 1;
                bool na = int.TryParse(xa[i], out int ia), nb = int.TryParse(xb[i], out int ib);
                int c = na && nb ? ia.CompareTo(ib) : na ? -1 : nb ? 1 : string.CompareOrdinal(xa[i], xb[i]);
                if (c != 0) return c;
            }
            return 0;
        }

        [MenuItem("Tools/Avistry/Updates…", false, 60)]
        static void MenuUpdates() => UpdatesWindow.Open();
    }
}

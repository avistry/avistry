using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Avistry.Updater;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

namespace Avistry.Textures
{
    [Serializable]
    internal class ReleaseFile
    {
        public string kind, name, url;
        public long size;
    }

    [Serializable]
    internal class ReleaseSums
    {
        public string zip, unitypackage;
    }

    [Serializable]
    internal class ReleaseInfo
    {
        public string version, tag, name, date, url;
        public bool prerelease;
        public ReleaseFile[] files;
        public ReleaseSums sha256;

        internal ReleaseFile Zip
        {
            get
            {
                if (files == null) return null;
                foreach (var f in files)
                    if (f != null && f.kind == "zip" && ReleaseFeed.IsDownloadUrl(f.url)) return f;
                return null;
            }
        }

        internal string ZipSha => sha256?.zip ?? "";

        // Old releases have no published checksum, so they can be listed but never installed from here.
        internal bool Installable => Zip != null && ZipSha.Length == 64;
        internal bool IsDev => prerelease || (version ?? "").IndexOf('-') >= 0;
    }

    // The public list of versions (built by the website workflow) and the download of one release zip.
    internal static class ReleaseFeed
    {
        const string DownloadPrefix = "https://github.com/avistry/avistry/releases/download/";

        [Serializable] class FeedDto { public ReleaseInfo[] releases; }

        static List<ReleaseInfo> s_releases;
        static UnityWebRequest s_dl;
        static Action<bool, string> s_dlDone;
        static string s_dlVersion, s_dlPath;

        static string CacheDir => Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library", "Avistry", "Updates");
        static string CachePath => Path.Combine(CacheDir, "releases.json");
        static string EtagPath => Path.Combine(CacheDir, "releases.etag");

        // The request goes through System.Uri, which removes dot segments, so a plain prefix check is not enough.
        internal static bool IsDownloadUrl(string url) =>
            !string.IsNullOrEmpty(url) && url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
            && url.IndexOf("..", StringComparison.Ordinal) < 0 && url.IndexOf('%') < 0
            && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host == "github.com"
            && u.AbsolutePath.StartsWith("/avistry/avistry/releases/download/", StringComparison.Ordinal);

        internal static IReadOnlyList<ReleaseInfo> Releases
        {
            get
            {
                if (s_releases == null)
                {
                    s_releases = new List<ReleaseInfo>();
                    try { if (File.Exists(CachePath)) Parse(File.ReadAllText(CachePath), s_releases); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
                }
                return s_releases;
            }
        }

        internal static string Etag
        {
            get
            {
                try { return File.Exists(EtagPath) ? File.ReadAllText(EtagPath).Trim() : ""; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; }
            }
        }

        static bool Parse(string json, List<ReleaseInfo> into)
        {
            var dto = JsonUtility.FromJson<FeedDto>(json);
            if (dto?.releases == null) return false;
            foreach (var r in dto.releases)
                if (r != null && UpdateFiles.IsSafeVersion(r.version) && UpdateCheck.TryParseVersion(r.version, out _, out _) && UpdateCheck.IsOurUrl(r.url)) into.Add(r);
            into.Sort((a, b) => UpdateCheck.CompareVersions(b.version, a.version));
            return true;
        }

        internal static bool TryLoad(string json, string etag)
        {
            var list = new List<ReleaseInfo>();
            try { if (string.IsNullOrEmpty(json) || !Parse(json, list)) return false; }
            catch (ArgumentException) { return false; }
            s_releases = list;
            try
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllText(CachePath, json, new UTF8Encoding(false));
                File.WriteAllText(EtagPath, etag ?? "", new UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return true;
        }

        internal static ReleaseInfo Newest(UpdateChannel channel)
        {
            foreach (var r in Releases)
                if (channel == UpdateChannel.Dev || !r.IsDev) return r;
            return null;
        }

        internal static ReleaseInfo Find(string version)
        {
            foreach (var r in Releases)
                if (r.version == version) return r;
            return null;
        }

        internal static bool Downloading => s_dl != null;
        internal static string DownloadingVersion => s_dl != null ? s_dlVersion : null;
        internal static float DownloadProgress => s_dl != null ? s_dl.downloadProgress : 0f;

        [InitializeOnLoadMethod]
        static void HookReload() => AssemblyReloadEvents.beforeAssemblyReload += AbortDownload;

        internal static void AbortDownload()
        {
            EditorApplication.update -= PollDownload;
            var req = s_dl;
            s_dl = null;
            s_dlDone = null;
            if (req == null) return;
            try { req.Abort(); } catch { }
            req.Dispose();
        }

        internal static bool Download(ReleaseInfo r, string path, Action<bool, string> done)
        {
            var zip = r?.Zip;
            if (zip == null || !IsDownloadUrl(zip.url) || s_dl != null) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var req = new UnityWebRequest(zip.url, UnityWebRequest.kHttpVerbGET)
            {
                downloadHandler = new DownloadHandlerFile(path) { removeFileOnAbort = true },
                timeout = 300,
            };
            req.SetRequestHeader("User-Agent", "Avistry-Update");
            req.SendWebRequest();
            s_dl = req;
            s_dlDone = done;
            s_dlVersion = r.version;
            s_dlPath = path;
            EditorApplication.update += PollDownload;
            UpdateCheck.NotifyChanged();
            return true;
        }

        static void PollDownload()
        {
            var req = s_dl;
            if (req == null) { EditorApplication.update -= PollDownload; return; }
            if (!req.isDone) return;
            EditorApplication.update -= PollDownload;
            var done = s_dlDone;
            s_dl = null;
            s_dlDone = null;
            bool ok = req.result == UnityWebRequest.Result.Success && req.responseCode == 200;
            string error = ok ? null : (req.responseCode == 403 || req.responseCode == 429
                ? Loc.T("The update server is busy. Try again later.")
                : Loc.T("The download did not finish. Check your internet connection and try again."));
            req.Dispose();
            if (!ok)
            {
                try { if (File.Exists(s_dlPath)) File.Delete(s_dlPath); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            UpdateCheck.NotifyChanged();
            done?.Invoke(ok, error);
        }
    }
}

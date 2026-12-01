using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Avistry.Updater
{
    [Serializable]
    internal class UpdateMarker
    {
        public string from, to, backup, utc;
        public int attempts;
    }

    internal enum PackageProblem { None, Missing, Link, Git }

    // File work for installing and rolling back Avistry. Every path is passed in so tests can use temp folders,
    // and nothing here touches the network.
    internal static class UpdateFiles
    {
        internal const string PackageId = "com.avistry.toolkit";
        static readonly Regex SafeVersion = new Regex(@"^[0-9A-Za-z.+-]{1,64}$", RegexOptions.CultureInvariant);

        [Serializable] class PackageDto { public string name; public string version; }

        internal static bool IsSafeVersion(string v) => !string.IsNullOrEmpty(v) && SafeVersion.IsMatch(v) && !v.Contains("..");

        internal static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (var s = File.OpenRead(file))
            {
                var sb = new StringBuilder(64);
                foreach (byte b in sha.ComputeHash(s)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // A release zip holds only the package's own files at its root, so anything else is refused before it can
        // land outside the staging folder or add hidden folders Unity would skip.
        internal static bool IsSafeEntry(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0 || name[0] == '/') return false;
            var parts = name.TrimEnd('/').Split('/');
            if (parts.Length == 0 || parts[0].StartsWith(".", StringComparison.Ordinal) || parts[0].EndsWith("~", StringComparison.Ordinal)) return false;
            foreach (var p in parts)
                if (p.Length == 0 || p == "." || p == "..") return false;
            return true;
        }

        internal static bool VerifyZip(string zip, string sha256, string expectedVersion, out string error)
        {
            error = null;
            try
            {
                if (!File.Exists(zip)) { error = "the download is missing"; return false; }
                if (!IsSafeVersion(expectedVersion)) { error = "the version name is not valid"; return false; }
                if (string.IsNullOrEmpty(sha256) || !string.Equals(Sha256(zip), sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    error = "the download does not match its published checksum";
                    return false;
                }
                using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
                {
                    foreach (var e in archive.Entries)
                        if (!IsSafeEntry(e.FullName)) { error = "the download has a file in a place it may not be"; return false; }
                    var pj = archive.GetEntry("package.json");
                    if (pj == null) { error = "the download has no package.json"; return false; }
                    PackageDto dto;
                    using (var r = new StreamReader(pj.Open())) dto = JsonUtility.FromJson<PackageDto>(r.ReadToEnd());
                    if (dto == null || dto.name != PackageId) { error = "the download is not Avistry"; return false; }
                    if (dto.version != expectedVersion) { error = "the download has a different version than expected"; return false; }
                }
                return true;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                error = "the download could not be read (" + e.Message + ")";
                return false;
            }
        }

        internal static string ReadZipText(string zip, string entry)
        {
            try
            {
                using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
                {
                    var e = archive.GetEntry(entry);
                    if (e == null) return null;
                    using (var r = new StreamReader(e.Open())) return r.ReadToEnd();
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return null; }
        }

        internal static bool Stage(string zip, string stagingDir, out string error)
        {
            error = null;
            try
            {
                string root = Path.GetFullPath(stagingDir);
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.CreateDirectory(root);
                string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                using (var archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read))
                {
                    foreach (var e in archive.Entries)
                    {
                        if (!IsSafeEntry(e.FullName)) { error = "the download has a file in a place it may not be"; return false; }
                        string dest = Path.GetFullPath(Path.Combine(root, e.FullName));
                        if (!dest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { error = "the download has a file in a place it may not be"; return false; }
                        if (e.FullName.EndsWith("/", StringComparison.Ordinal)) { Directory.CreateDirectory(dest); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        using (var src = e.Open())
                        using (var dst = File.Create(dest)) src.CopyTo(dst);
                    }
                }
                if (!File.Exists(Path.Combine(root, "package.json"))) { error = "the download has no package.json"; return false; }
                return true;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                error = "the update could not be unpacked (" + e.Message + ")";
                return false;
            }
        }

        // Two renames on the same drive, so the package is never half replaced; on any failure the original goes back.
        internal static bool Swap(string packageDir, string stagedDir, string backupDir, out string error)
        {
            error = null;
            if (!Directory.Exists(packageDir)) { error = "the installed package folder was not found"; return false; }
            if (!Directory.Exists(stagedDir)) { error = "the unpacked update was not found"; return false; }
            if (Directory.Exists(backupDir)) { error = "a backup with that name already exists"; return false; }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(backupDir)));
                Directory.Move(packageDir, backupDir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = "the installed package could not be moved; close programs that use its files and try again (" + e.Message + ")";
                return false;
            }
            try
            {
                Directory.Move(stagedDir, packageDir);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                error = "the update could not be moved into place (" + e.Message + ")";
                try { Directory.Move(backupDir, packageDir); }
                catch (Exception back) when (back is IOException || back is UnauthorizedAccessException)
                {
                    error += ". The old version is in " + backupDir + "; copy it back to " + packageDir;
                }
                return false;
            }
            try { Directory.SetLastWriteTimeUtc(backupDir, DateTime.UtcNow); } catch (IOException) { }
            return true;
        }

        internal static bool Rollback(string packageDir, string backupDir, string asideDir, string manifestPath, out string error)
        {
            if (!Swap(packageDir, backupDir, asideDir, out error)) return false;
            string v = ReadPackageVersion(packageDir);
            if (v != null) TrySyncVpmManifest(manifestPath, PackageId, v);
            return true;
        }

        internal static string ReadPackageVersion(string packageDir)
        {
            try
            {
                string p = Path.Combine(packageDir, "package.json");
                if (!File.Exists(p)) return null;
                var dto = JsonUtility.FromJson<PackageDto>(File.ReadAllText(p));
                return dto != null && dto.name == PackageId && IsSafeVersion(dto.version) ? dto.version : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        // The maintainers' checkout is a junction or a git folder; replacing it would destroy their work.
        internal static PackageProblem CheckReplaceable(string packageDir)
        {
            try
            {
                if (!Directory.Exists(packageDir)) return PackageProblem.Missing;
                if ((File.GetAttributes(packageDir) & FileAttributes.ReparsePoint) != 0) return PackageProblem.Link;
                string parent = Path.GetDirectoryName(Path.GetFullPath(packageDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent != null && (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0) return PackageProblem.Link;
                string git = Path.Combine(packageDir, ".git");
                if (Directory.Exists(git) || File.Exists(git)) return PackageProblem.Git;
                return PackageProblem.None;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return PackageProblem.Missing; }
        }

        internal static string UniqueDir(string dir)
        {
            if (!Directory.Exists(dir) && !File.Exists(dir)) return dir;
            for (int i = 2; ; i++)
            {
                string d = dir + "_" + i;
                if (!Directory.Exists(d) && !File.Exists(d)) return d;
            }
        }

        // Only the two version strings change, so whatever else VCC or ALCOM keep in the file stays byte for byte.
        // The package is already swapped when this runs, so a locked or read-only manifest must not stop the rest.
        internal static void TrySyncVpmManifest(string manifestPath, string id, string version)
        {
            try { SyncVpmManifest(manifestPath, id, version); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning("Avistry: vpm-manifest.json could not be updated, so VCC may still list the old version (" + e.Message + ").");
            }
        }

        internal static void SyncVpmManifest(string manifestPath, string id, string version)
        {
            if (string.IsNullOrEmpty(manifestPath) || !File.Exists(manifestPath) || !IsSafeVersion(version)) return;
            string text = File.ReadAllText(manifestPath);
            string edited = SetVersion(SetVersion(text, "dependencies", id, version), "locked", id, version);
            if (edited != text) File.WriteAllText(manifestPath, edited, new UTF8Encoding(false));
        }

        static string SetVersion(string json, string section, string id, string version)
        {
            int root = SkipWs(json, 0);
            if (root >= json.Length || json[root] != '{') return json;
            if (!FindMember(json, root, section, out int sec) || json[sec] != '{') return json;
            if (!FindMember(json, sec, id, out int pkg) || json[pkg] != '{') return json;
            if (!FindMember(json, pkg, "version", out int v) || json[v] != '"') return json;
            int end = SkipString(json, v);
            if (end < 0) return json;
            return json.Substring(0, v + 1) + version + json.Substring(end - 1);
        }

        static int SkipWs(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        // Returns the index just past the closing quote, or -1.
        static int SkipString(string s, int i)
        {
            for (i++; i < s.Length; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] == '"') return i + 1;
            }
            return -1;
        }

        static int SkipValue(string s, int i)
        {
            if (i >= s.Length) return -1;
            if (s[i] == '"') return SkipString(s, i);
            if (s[i] == '{' || s[i] == '[')
            {
                int depth = 0;
                for (; i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == '"') { i = SkipString(s, i); if (i < 0) return -1; i--; continue; }
                    if (c == '{' || c == '[') depth++;
                    else if (c == '}' || c == ']') { depth--; if (depth == 0) return i + 1; }
                }
                return -1;
            }
            while (i < s.Length && s[i] != ',' && s[i] != '}' && s[i] != ']' && !char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        static bool FindMember(string s, int obj, string key, out int valueStart)
        {
            valueStart = -1;
            int i = obj + 1;
            while (true)
            {
                i = SkipWs(s, i);
                if (i >= s.Length || s[i] == '}' || s[i] != '"') return false;
                int keyEnd = SkipString(s, i);
                if (keyEnd < 0) return false;
                string name = s.Substring(i + 1, keyEnd - i - 2);
                i = SkipWs(s, keyEnd);
                if (i >= s.Length || s[i] != ':') return false;
                i = SkipWs(s, i + 1);
                if (name == key) { valueStart = i; return i < s.Length; }
                i = SkipValue(s, i);
                if (i < 0) return false;
                i = SkipWs(s, i);
                if (i < s.Length && s[i] == ',') i++;
            }
        }

        internal static void WriteMarker(string path, UpdateMarker marker)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, JsonUtility.ToJson(marker), new UTF8Encoding(false));
        }

        internal static UpdateMarker ReadMarker(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var m = JsonUtility.FromJson<UpdateMarker>(File.ReadAllText(path));
                return m != null && IsSafeVersion(m.to) ? m : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return null; }
        }

        internal static void DeleteMarker(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        internal struct Backup
        {
            public string version, dir;
            public DateTime utc;
        }

        // Only folders that hold an Avistry package.json count, so nothing else in the folder is listed or removed.
        internal static List<Backup> ListBackups(string dir)
        {
            var list = new List<Backup>();
            if (!Directory.Exists(dir)) return list;
            foreach (var d in Directory.GetDirectories(dir))
            {
                string v = ReadPackageVersion(d);
                if (v != null) list.Add(new Backup { version = v, dir = d, utc = Directory.GetLastWriteTimeUtc(d) });
            }
            list.Sort((a, b) => b.utc.CompareTo(a.utc));
            return list;
        }

        internal static void PruneBackups(string dir, int keep = 2)
        {
            var list = ListBackups(dir);
            for (int i = keep; i < list.Count; i++)
            {
                try { Directory.Delete(list[i].dir, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }
    }
}

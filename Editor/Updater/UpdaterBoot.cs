using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Avistry.Updater
{
    // Lives in its own assembly with no references so it still loads, and can offer to go back, when the main
    // Avistry assembly of a new version fails to compile.
    [InitializeOnLoad]
    internal static class UpdaterBoot
    {
        internal const string MainAssembly = "Avistry.Textures.Editor";
        internal const string JustUpdatedKey = "Avistry.Update.JustUpdated";
        const string BadKey = "Avistry.Update.Bad";
        const string AskedKey = "Avistry.Update.FailureAsked";
        const int MaxAttempts = 3;

        internal enum Result { None, Updated, Failed, RolledBack }

        // Tests answer the failure question here: (bad version, previous version) -> 0 go back, 1 open Console.
        internal static Func<string, string, int> AnswerOverride;

        static bool s_compileFailed;

        static UpdaterBoot()
        {
            BumpAttempts(LibraryDir);
            CompilationPipeline.assemblyCompilationFinished += OnCompiled;
            EditorApplication.delayCall += Check;
        }

        internal static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        internal static string LibraryDir => Path.Combine(ProjectRoot, "Library");
        internal static string PackageDir => Path.Combine(ProjectRoot, "Packages", UpdateFiles.PackageId);
        internal static string ManifestPath => Path.Combine(ProjectRoot, "Packages", "vpm-manifest.json");
        internal static string UpdatesDir(string libraryDir) => Path.Combine(libraryDir, "Avistry", "Updates");
        internal static string BackupsDir(string libraryDir) => Path.Combine(libraryDir, "Avistry", "Backups");
        internal static string MarkerPath(string libraryDir) => Path.Combine(UpdatesDir(libraryDir), "pending.json");

        // Counted when the domain loads, before anything else of Avistry runs, so a version that keeps crashing the
        // editor during load is still caught after a few tries.
        internal static void BumpAttempts(string libraryDir)
        {
            string path = MarkerPath(libraryDir);
            var m = UpdateFiles.ReadMarker(path);
            if (m == null) return;
            m.attempts++;
            try { UpdateFiles.WriteMarker(path, m); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        static void OnCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            // Any Avistry assembly failing stops the reload, so the main one may never compile to report it.
            if (!Path.GetFileNameWithoutExtension(assemblyPath).StartsWith("Avistry.", StringComparison.Ordinal)) return;
            if (!messages.Any(m => m.type == CompilerMessageType.Error)) return;
            if (UpdateFiles.ReadMarker(MarkerPath(LibraryDir)) == null) return;
            s_compileFailed = true;
            EditorApplication.delayCall -= Check;
            EditorApplication.delayCall += Check;
        }

        static void Check()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall -= Check;
                EditorApplication.delayCall += Check;
                return;
            }
            bool mainLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == MainAssembly);
            var r = Evaluate(LibraryDir, PackageDir, ManifestPath, mainLoaded, s_compileFailed);
            s_compileFailed = false;
            if (r == Result.RolledBack)
            {
                UnityEditor.PackageManager.Client.Resolve();
                AssetDatabase.Refresh();
            }
        }

        internal static Result Evaluate(string libraryDir, string packageDir, string manifestPath, bool mainLoaded, bool compileFailed)
        {
            string markerPath = MarkerPath(libraryDir);
            var m = UpdateFiles.ReadMarker(markerPath);
            if (m == null) return Result.None;
            string installed = UpdateFiles.ReadPackageVersion(packageDir);
            if (installed != null && installed != m.to)
            {
                // Something else (VCC, ALCOM or the user) changed the version since, so this marker no longer applies.
                UpdateFiles.DeleteMarker(markerPath);
                return Result.None;
            }
            if (!compileFailed && mainLoaded && installed != null && m.attempts < MaxAttempts)
            {
                UpdateFiles.DeleteMarker(markerPath);
                UpdateFiles.PruneBackups(BackupsDir(libraryDir), 2);
                SessionState.SetString(JustUpdatedKey, m.to);
                SessionState.EraseBool(AskedKey);
                return Result.Updated;
            }
            MarkBad(m.to);
            if (AnswerOverride == null && SessionState.GetBool(AskedKey, false)) return Result.Failed;
            SessionState.SetBool(AskedKey, true);
            int answer = Ask(m.to, m.from);
            if (answer != 0)
            {
                if (AnswerOverride == null) EditorApplication.ExecuteMenuItem("Window/General/Console");
                return Result.Failed;
            }
            string aside = UpdateFiles.UniqueDir(Path.Combine(UpdatesDir(libraryDir), "failed-" + m.to));
            string error = "no backup was recorded";
            if (string.IsNullOrEmpty(m.backup) || !UpdateFiles.Rollback(packageDir, m.backup, aside, manifestPath, out error))
            {
                if (AnswerOverride == null)
                    EditorUtility.DisplayDialog("Avistry", "Could not go back to " + m.from + ": " + error +
                        ".\n\nTo go back by hand, close Unity, then copy the folder from Library/Avistry/Backups to Packages/" +
                        UpdateFiles.PackageId + ".", "OK");
                return Result.Failed;
            }
            UpdateFiles.DeleteMarker(markerPath);
            SessionState.EraseBool(AskedKey);
            return Result.RolledBack;
        }

        static int Ask(string bad, string from)
        {
            if (AnswerOverride != null) return AnswerOverride(bad, from);
            // The main assembly may be broken here, so this text cannot come from its translations.
            return EditorUtility.DisplayDialog("Avistry",
                "Avistry " + bad + " did not load correctly. Your saved files are not touched.\n\nGo back to " + from + ", or open the Console to see what went wrong?",
                "Go back to " + from, "Open Console") ? 0 : 1;
        }

        internal static bool IsBad(string version)
        {
            if (string.IsNullOrEmpty(version)) return false;
            string list = EditorUserSettings.GetConfigValue(BadKey) ?? "";
            return list.Split(';').Contains(version);
        }

        internal static void MarkBad(string version)
        {
            if (string.IsNullOrEmpty(version) || IsBad(version)) return;
            string list = EditorUserSettings.GetConfigValue(BadKey) ?? "";
            EditorUserSettings.SetConfigValue(BadKey, list.Length == 0 ? version : list + ";" + version);
        }
    }
}

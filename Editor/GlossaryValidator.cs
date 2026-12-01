using System.IO;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static class GlossaryValidator
    {
        const string Item = "Tools/Avistry/Developer/Validate glossary";

        static bool? s_sourceCheckout;

        // For people who work on Avistry itself: a dev build, or a folder that is a Git checkout.
        internal static bool ForMaintainers
        {
            get
            {
                if (UpdateCheck.IsDevBuild) return true;
                if (s_sourceCheckout == null)
                {
                    var pi = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(GlossaryValidator).Assembly);
                    string dir = pi?.resolvedPath;
                    s_sourceCheckout = !string.IsNullOrEmpty(dir) && (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")));
                }
                return s_sourceCheckout.Value;
            }
        }

        [MenuItem(Item, true)]
        static bool RunValid() => ForMaintainers;

        [MenuItem(Item)]
        static void Run()
        {
            Glossary.Reload();
            var issues = Glossary.Validate();
            foreach (var i in issues) Debug.LogWarning("Glossary: " + i);
            string summary = issues.Count == 0 ? Loc.T("No problems found.") : Loc.F("{0} problem(s); see the Console.", issues.Count);
            Debug.Log("Glossary: " + summary);
            foreach (var w in Resources.FindObjectsOfTypeAll<GlossaryWindow>()) if (w != null) w.ShowNotification(new GUIContent(summary), 4);
        }
    }
}

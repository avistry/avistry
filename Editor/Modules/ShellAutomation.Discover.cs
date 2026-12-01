using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Test hooks for the language offer, the Avistry search provider and the Modules launcher. Each does what the
    // matching UI does through the same code; the UI never calls them.
    internal static class ShellAutomationDiscover
    {
        // Stands in for the Windows language ("ja-JP"), or null for the real one.
        internal static void AutoOfferCulture(string culture) => LanguageOffer.CultureOverride = culture;

        internal static bool AutoOfferWanted() => LanguageOffer.Wanted();

        // Presses the accept button (a language code) or the keep button (null).
        internal static void AutoOfferAnswer(string code) => LanguageOffer.Answer(code);

        internal static void AutoOfferReset(bool asked) => LanguageOffer.SetAskedForTest(asked);

        internal static bool AutoOfferAsked() => EditorPrefs.GetBool(LanguageOffer.AskedKey, false);

        // One line per result: "id|kind|label".
        internal static string AutoSearch(string query) =>
            string.Join("\n", AvistrySearchProvider.Find(query).Select(h => h.id + "|" + h.kind + "|" + h.label));

        // Runs the result's open action, as pressing Enter on it does.
        internal static string AutoSearchRun(string query, string id)
        {
            var hit = AvistrySearchProvider.Find(query).FirstOrDefault(h => h.id == id);
            if (hit == null) return "no such result";
            hit.open();
            return "ok";
        }

        // The module and page a launcher button goes to, as "module/page".
        internal static string AutoLauncherTarget(int i) => ModulesView.LauncherModule(i) + "/" + (ModulesView.LauncherPage(i) ?? "");

        // Presses launcher button i in a Modules window (opened if needed) and returns the module and page it shows once
        // the queued navigation has been applied. Textures opens its own window a tick later, so it is not read here.
        internal static string AutoLaunch(int i)
        {
            var w = ScriptableObject.CreateInstance<ModulesWindow>();
            w.Show();
            w.Shell.Navigate(AvistryContext.Modules);
            ShellAutomation.AutoApplyNav();
            w.Shell.Modules.Launch(i);
            ShellAutomation.AutoApplyNav();
            return w.Shell.Module + "/" + (w.Shell.History.Current.page ?? "");
        }
    }
}

using System.Linq;
using UnityEngine;

namespace Avistry.Textures
{
    // Test and AI-helper entry points for the Create tab. They reach the same code as the buttons.
    internal static partial class ToggleCreatorGUI
    {
        // A fresh Create tab on the "parts" preset, as if the user had just opened it.
        internal static void AutoStart(Component d)
        {
            s = null;
            EnsureSession(d);
            ApplyPreset(TogglePresets.Find("parts"));
        }

        internal static string AutoAddPart(Component d, GameObject go)
        {
            EnsureSession(d);
            s.message = "";
            AddPart(s.spec.targets, go, d.transform);
            return s.message.Length == 0 ? null : s.message;
        }

        // What the user did by hand: these stop the defaults that follow the Scene.
        internal static void AutoTypeName(Component d, string name) { EnsureSession(d); s.spec.name = name; s.nameTouched = true; }
        internal static void AutoSetStartsOn(Component d, bool on) { EnsureSession(d); s.spec.defaultOn = on; s.startTouched = true; s.startHint = ""; }

        // name|defaultOn|shownWhenOn of each part|hint|name already on the page
        internal static string AutoState(Component d)
        {
            EnsureSession(d);
            var sp = s.spec;
            return string.Join("|", sp.name, sp.defaultOn, string.Join(",", sp.targets.objects.Select(o => o.shownWhenOn)), s.startHint, NameTaken(sp));
        }

        // Pages are read when the tab refreshes, so a test that changed the menu asks for a fresh read first.
        internal static void AutoRefresh(Component d) { EnsureSession(d); s.cacheVersion = -1; Refresh(d); }

        // Same steps as the Create button without the confirmation: plan, then make one switch or one per part.
        internal static string AutoCreate(Component d, bool oneEach)
        {
            EnsureSession(d);
            s.oneEach = oneEach;
            ToggleCreator.Result result;
            if (EachMode())
            {
                var specs = ToggleBatch.Split(s.spec);
                var errors = ToggleBatch.Plan(d, specs);
                if (errors.Count > 0) return errors[0];
                result = ToggleBatch.CreateAll(d, specs);
            }
            else result = ToggleCreator.Create(d, s.spec);
            string message = result.ok ? null : result.message;
            Finished(result, null);
            return message;
        }

        internal static string AutoUndoName => s == null ? "" : s.undoName;
        internal static string AutoMessage => s == null ? "" : s.message;
    }
}

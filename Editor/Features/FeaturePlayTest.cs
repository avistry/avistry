using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Avistry.Textures
{
    // Trying a switch that Modular Avatar or VRCFury build at upload: in MA's Reaction Debugger, or in Play mode with
    // Gesture Manager or Av3Emulator. Play mode starts only on the person's click in a dialog, and the other tools'
    // settings are only read.
    internal static class FeaturePlayTest
    {
        // Read in MA 1.11: it only shows the switch and previews it; it writes no asset and changes nothing in the scene.
        const string ReactionDebugger = "nadena.dev.modular_avatar.core.editor.Simulator.ROSimulator";
        const string NdmfConfig = "nadena.dev.ndmf.config.Config";
        const string VrcfuryPlayModeKey = "com.vrcfury.playMode"; // VRCFury's own default is on

        internal static bool IsMa(Feature f) =>
            f != null && f.owner == OwnerKind.Component && f.components.Count > 0 && f.components[0] != null
            && f.components[0].GetType().FullName.StartsWith("nadena.dev.modular_avatar.", StringComparison.Ordinal);

        static bool IsFury(Feature f) => f != null && f.owner == OwnerKind.Component && f.ownerName == "VRCFury";

        internal static bool Applies(Feature f) =>
            f != null && f.builtAtUpload && !f.hidden && (f.kind == FeatureKind.Switch || f.kind == FeatureKind.Slider) && (IsMa(f) || IsFury(f));

        internal static bool CanOpenReactionDebugger(Feature f, out string why)
        {
            why = "";
            if (!IsMa(f)) { why = Loc.T("Only for switches made with Modular Avatar."); return false; }
            if (EditorApplication.isPlayingOrWillChangePlaymode) { why = Loc.T("Leave Play mode first."); return false; }
            var tool = CommunityTools.Find(CommunityTools.ModularAvatar);
            if (tool == null || !tool.Ready) { why = Loc.T("Modular Avatar is not ready in this project."); return false; }
            if (tool.VersionVsVerified != 0) { why = Loc.F("Avistry has only checked this with Modular Avatar {0}.", tool.Verified); return false; }
            if (OpenMethod() == null) { why = Loc.T("This Modular Avatar version has no Reaction Debugger."); return false; }
            return true;
        }

        static MethodInfo OpenMethod()
        {
            try { return CommunityTools.TypeOf(ReactionDebugger)?.GetMethod("OpenDebugger", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null); }
            catch (Exception) { return null; }
        }

        // After the GUI pass, since opening a window can end it. Selecting the switch's object is only a selection.
        internal static void OpenReactionDebuggerLater(Feature f, Action<bool> done)
        {
            var target = IsMa(f) ? f.components[0].gameObject : null;
            EditorApplication.delayCall += () =>
            {
                bool ok = false;
                var open = OpenMethod();
                if (open != null && target != null)
                    try
                    {
                        Selection.activeGameObject = target;
                        open.Invoke(null, new object[] { target });
                        ok = true;
                    }
                    catch (Exception) { ok = false; }
                done?.Invoke(ok);
            };
        }

        internal static bool CanPlayTest(Transform root, out string why)
        {
            why = "";
            if (EditorApplication.isPlayingOrWillChangePlaymode) { why = Loc.T("Already in Play mode."); return false; }
            var u = ToolUsage.Of(root);
            if (u.SwitchedOnPlayTester(out _) == null && u.SwitchedOffPlayTester() == null && ToolUsage.PlayTesterToAdd() == null)
            {
                why = Loc.T("Install Gesture Manager or Av3Emulator to test switches in Play mode.");
                return false;
            }
            return true;
        }

        static bool? NdmfApplyOnPlay()
        {
            try { return CommunityTools.TypeOf(NdmfConfig)?.GetProperty("ApplyOnPlay", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as bool?; }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Asks first, adds a Play tester as a new scene root when the scene has none, then enters Play mode
        /// (enterPlayMode false is for tests). The tester is a separate object outside the avatar.
        /// </summary>
        internal static FeatureActions.Result Run(FeatureGraph g, Feature f, bool enterPlayMode)
        {
            if (g == null || !Applies(f)) return new FeatureActions.Result { message = Loc.T("This one cannot be tested in Play mode.") };
            if (!CanPlayTest(g.root, out string why)) return new FeatureActions.Result { message = why };
            var u = ToolUsage.Of(g.root);
            var have = u.SwitchedOnPlayTester(out string haveId);
            if (have == null && u.SwitchedOffPlayTester() is Component off)
            {
                return new FeatureActions.Result { message = Loc.F("'{0}' is in the scene but switched off. Switch it on, then try again.", off.gameObject.name) };
            }

            string addId = null;
            var lines = new List<string> { Loc.F("Play mode builds '{0}' the way an upload does. Then flip it from the tester's menu.", f.label) };
            if (IsMa(f) && NdmfApplyOnPlay() == false)
                lines.Add(Loc.T("NDMF is off in Play mode, so Modular Avatar switches are not built (Tools > NDM Framework > Apply on Play)."));
            if (IsFury(f) && !EditorPrefs.GetBool(VrcfuryPlayModeKey, true))
                lines.Add(Loc.T("VRCFury is off in Play mode (Tools > VRCFury > Settings > Enable VRCFury in play mode)."));
            if (have != null) lines.Add(Loc.F("Uses {0} ('{1}') in the scene.", CommunityTools.NameOf(haveId), have.gameObject.name));
            else
            {
                addId = ToolUsage.PlayTesterToAdd();
                ToolSetup.AddPlayTester(addId, true, out string code, out string plan);
                if (code != "planned") return new FeatureActions.Result { message = plan };
                lines.Add(Loc.F("Avistry adds {0} as a new object at the top of the scene {1}, outside your avatar. To remove it later, delete that object.",
                    CommunityTools.NameOf(addId), SceneManager.GetActiveScene().name));
            }
            lines.Add(Loc.T("Leave Play mode with the Play button. Changes made during Play mode are not kept."));

            string ok = have != null ? Loc.T("Enter Play mode") : Loc.F("Add {0} and play", CommunityTools.NameOf(addId));
            if (!StudioDialog.Ask(Loc.F("Test '{0}' in Play mode?", f.label), string.Join("\n\n", lines), ok, Loc.T("Cancel")))
                return new FeatureActions.Result { cancelled = true };
            string message = Loc.T("Starting Play mode.");
            if (have == null)
            {
                var made = ToolSetup.AddPlayTester(addId, false, out string code, out string result);
                if (made == null) return new FeatureActions.Result { message = result };
                message = Loc.F("Added {0} as '{1}'. Delete it to remove it.", CommunityTools.NameOf(addId), made.name);
            }
            if (enterPlayMode) EditorApplication.isPlaying = true;
            return new FeatureActions.Result { ok = true, message = message };
        }
    }
}

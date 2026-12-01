using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal static partial class ToggleCreatorGUI
    {
        static Component s_pendingDescriptor;
        static List<(Renderer renderer, int slot, Material off, Material on)> s_pendingPairs;

        // Asked for by Save as colour version; applied on the next draw of the Create tab so no scan runs from a button.
        internal static void RequestColourSwitch(Component descriptor, List<(Renderer renderer, int slot, Material off, Material on)> pairs)
        {
            s_pendingDescriptor = descriptor;
            s_pendingPairs = pairs;
        }

        // One swap per slot: the saved copy when on, the original when off. It starts on because the avatar shows the copy now.
        static void ApplyPendingColourSwitch(Component descriptor)
        {
            var pairs = s_pendingPairs;
            var wanted = s_pendingDescriptor;
            s_pendingPairs = null;
            s_pendingDescriptor = null;
            if (pairs == null || wanted != descriptor) return;
            StopAll();
            bool hasWork = s.spec.TargetCount() > 0 || s.spec.name != Loc.T(s.preset.defaultName);
            if (!hasWork) { BuildColourSwitch(pairs); return; }
            // A modal dialog must not open inside OnGUI.
            EditorApplication.delayCall += () =>
            {
                if (!StudioDialog.Ask(Loc.T("Start over?"), Loc.T("The colour switch replaces what you added so far in Create. Your avatar is not touched."), Loc.T("Start over"), Loc.T("Keep working"))) return;
                BuildColourSwitch(pairs);
                UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            };
        }

        static void BuildColourSwitch(List<(Renderer renderer, int slot, Material off, Material on)> pairs)
        {
            // The choice of preset is remembered for the next session; this one is not the user's own pick.
            string remembered = EditorPrefs.GetString(PresetKey, "");
            ApplyPreset(TogglePresets.Find("variant"));
            if (remembered.Length > 0) EditorPrefs.SetString(PresetKey, remembered); else EditorPrefs.DeleteKey(PresetKey);
            var spec = s.spec;
            foreach (var p in pairs)
            {
                if (p.renderer == null || p.off == null || p.on == null) continue;
                spec.targets.swaps.RemoveAll(x => x.renderer == p.renderer && x.slot == p.slot);
                spec.targets.swaps.Add(new SwapTarget { renderer = p.renderer, slot = p.slot, off = p.off, on = p.on });
            }
            if (spec.targets.swaps.Count == 0) return;
            spec.name = Exporter.StripAts(spec.targets.swaps[0].off.name);
            spec.defaultOn = true;
            s.nameTouched = s.startTouched = true;
            s.startHint = Loc.T("Starts on, because the avatar shows the new colour now.");
            s.focusName = false;
            s.renderer = spec.targets.swaps[0].renderer;
            s.slot = spec.targets.swaps[0].slot;
        }

        // preset|swap count|name|startsOn|first swap off name|first swap on name
        internal static string AutoColourSwitchState(Component d)
        {
            EnsureSession(d);
            if (s_pendingPairs != null) ApplyPendingColourSwitch(d);
            var sp = s.spec;
            var first = sp.targets.swaps.FirstOrDefault();
            return string.Join("|", s.preset.id, sp.targets.swaps.Count, sp.name, sp.defaultOn,
                first?.off != null ? first.off.name : "", first?.on != null ? first.on.name : "");
        }

        internal static void AutoSetIcon(Component d, Texture2D icon) { EnsureSession(d); s.spec.icon = icon; }

        internal static string AutoCreatedName => s == null ? "" : s.createdName;
    }
}

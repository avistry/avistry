using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NoteKind = Avistry.Textures.AnimationIndex.NoteKind;

namespace Avistry.Textures
{
    // Name tables from the corpus study (known systems, generated layers, material property families). They only
    // ever decide how a feature is labelled and whether it is shown as "system"; nothing here edits anything.
    internal static class FeatureRules
    {
        static readonly HashSet<string> s_builtin = new HashSet<string>
        {
            "IsLocal", "Viseme", "Voice", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight", "AngularY",
            "VelocityX", "VelocityY", "VelocityZ", "VelocityMagnitude", "Upright", "Grounded", "Seated", "AFK", "TrackingType",
            "VRMode", "MuteSelf", "InStation", "Earmuffs", "ScaleModified", "ScaleFactor", "ScaleFactorInverse",
            "EyeHeightAsMeters", "EyeHeightAsPercent", "IsOnFriendsList", "AvatarVersion", "IsAnimatorEnabled", "PreviewMode",
            "Supine", "VisemeInt"
        };

        static readonly HashSet<string> s_constants = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Weight", "HasLoaded", "One", "1", "Always", "Constant", "Blend" };
        static readonly Regex s_guard = new Regex(@"^(is|has)_?loaded$|^iscalibrated$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex s_typeTag = new Regex(@"^\([^)]*\)", RegexOptions.Compiled);

        // "Toggle/(s-b)Shoes" -> "Shoes": many bases put a folder and a type tag in front of the name.
        internal static string Bare(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            int cut = p.LastIndexOf('/');
            return s_typeTag.Replace(cut < 0 ? p : p.Substring(cut + 1), "");
        }

        // "Toggle/Glove/Left/(s-b)OverLong" -> "Toggle/Glove/Left/OverLong": the name without its type tag.
        internal static string Untagged(string p)
        {
            if (string.IsNullOrEmpty(p)) return p;
            int cut = p.LastIndexOf('/');
            return cut < 0 ? s_typeTag.Replace(p, "") : p.Substring(0, cut + 1) + s_typeTag.Replace(p.Substring(cut + 1), "");
        }

        internal static bool IsBuiltin(string p) => s_builtin.Contains(p);
        internal static bool IsGuard(string p) => s_guard.IsMatch(Bare(p));
        internal static bool IsConstant(string p) => s_constants.Contains(Bare(p));

        // Parameters that mean "no feature of its own": built in, guards and constants.
        internal static bool IsPlumbing(string p) => string.IsNullOrEmpty(p) || IsBuiltin(p) || IsGuard(p) || IsConstant(p);

        static readonly (string prefix, string system)[] s_paramSystems =
        {
            ("Go/", "GoGo Loco"), ("Marker/", "VRLabs Marker"), ("M_", "VRLabs Marker"),
            ("TPS_", "SPS/TPS/DPS/OGB"), ("OGB", "SPS/TPS/DPS/OGB"), ("DPS", "SPS/TPS/DPS/OGB"), ("SPS", "SPS/TPS/DPS/OGB"),
            ("Contact/", "Contacts and PhysBones"), ("Phys/", "Contacts and PhysBones"), ("BasicDynamics/", "Contacts and PhysBones"),
            ("OSCm/", "Face tracking"), ("v2/", "Face tracking"), ("FT/", "Face tracking"), ("EyeTrackingActive", "Face tracking"),
            ("Springs/", "Springs"), ("Spring/", "Springs"), ("Follower/", "Followers"), ("GPU/", "GPU tools"), ("Yoyo/", "Props"),
            ("_Hai_", "Hai gesture templates"), ("VRCEmote", "VRChat emotes"), ("VRCFaceBlend", "VRChat emotes")
        };

        static readonly Regex s_paramPhysics = new Regex(@"_(IsGrabbed|IsPosed|Angle|Stretch|Squish|IsSquished)$|^Contact|Boop|HeadPat", RegexOptions.Compiled);

        internal static string SystemOfParam(string p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            foreach (var (prefix, system) in s_paramSystems)
                if (p.StartsWith(prefix, StringComparison.Ordinal)) return system;
            if (p == "GestureLeft" || p == "GestureRight" || p == "GestureLeftWeight" || p == "GestureRightWeight" || p == "Viseme") return "Gestures";
            if (s_paramPhysics.IsMatch(p)) return "Contacts and PhysBones";
            return null;
        }

        static readonly (Regex rx, string system)[] s_layerSystems =
        {
            (new Regex(@"^Hai_", RegexOptions.Compiled), "Hai gesture templates"),
            (new Regex(@"^\[TPS\]|^DPS|^SPS|^OGB|Orifice", RegexOptions.Compiled), "SPS/TPS/DPS/OGB"),
            (new Regex(@"^M_|^Markers?$", RegexOptions.Compiled), "VRLabs Marker"),
            (new Regex(@"^Contact_|^Basic Dynamics", RegexOptions.Compiled), "Contacts and PhysBones"),
            (new Regex(@"^(AllParts|Left Hand|Right Hand|Base Layer)$", RegexOptions.Compiled | RegexOptions.IgnoreCase), "Gestures"),
            (new Regex(@"^Fly|^Flying|^ThirdPerson$", RegexOptions.Compiled), "GoGo Loco"),
            (new Regex(@"OSCm|OSCmooth|^FT_|_OSCm_FT", RegexOptions.Compiled), "Face tracking")
        };

        internal static string SystemOfLayer(string name)
        {
            foreach (var (rx, system) in s_layerSystems) if (rx.IsMatch(name)) return system;
            return null;
        }

        static readonly (string prefix, string system)[] s_menuSystems =
        {
            ("GoGo Loco", "GoGo Loco"), ("Marker", "VRLabs Marker"), ("SPS", "SPS/TPS/DPS/OGB"), ("TPS", "SPS/TPS/DPS/OGB"),
            ("DPS", "SPS/TPS/DPS/OGB"), ("OGB", "SPS/TPS/DPS/OGB"), ("VRCFT", "Face tracking"), ("Face Tracking", "Face tracking")
        };

        internal static string SystemOfMenu(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int cut = path.IndexOf('/');
            string first = cut < 0 ? path : path.Substring(0, cut);
            foreach (var (prefix, system) in s_menuSystems)
                if (first.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return system;
            return null;
        }

        // Layers written by pack tools: shown and hideable, never removable because the tool puts them back.
        static readonly (string prefix, string tool)[] s_generated =
        {
            ("A3C:", "A3C"), ("Av3Toggle:", "Av3 Creator"), ("Av3Radial", "Av3 Creator"), ("Av3ParamDriver", "Av3 Creator"),
            ("Toggles:", "Toggle tool"), ("Av3Emulator", "Av3 Creator")
        };

        internal static string GeneratedTool(string layerName)
        {
            foreach (var (prefix, tool) in s_generated)
                if (layerName.StartsWith(prefix, StringComparison.Ordinal)) return tool;
            return null;
        }

        // "Av3Toggle: Jacket" becomes "Jacket" for display.
        internal static string StripToolPrefix(string layerName)
        {
            foreach (var (prefix, _) in s_generated)
                if (layerName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    string rest = layerName.Substring(prefix.Length).Trim();
                    return rest.Length > 0 ? rest : layerName;
                }
            return layerName.Trim();
        }

        static readonly HashSet<string> s_alwaysLive = new HashSet<string> { "_Color", "_EmissionColor", "_BumpScale", "_Cutoff", "_MainTex_ST" };

        // Properties that stay live on a locked Poiyomi material without a mark. Kept short on purpose (unverified
        // on Poiyomi 10): a wrong "live" only hides a note, a wrong "inactive" would be a false alarm.
        internal static bool AlwaysLive(string property) => s_alwaysLive.Contains(property);

        static readonly Regex s_skip = new Regex(@"^_(Mochie|Bump|TPS_|Number|Ring|Recharge|Lightning|Distortion|RgbNormal|Lighting(?!.*Colou?r))", RegexOptions.Compiled);
        static readonly Regex s_texture = new Regex(@"_ST$|Pan(Speed)?\d*$|Scroll", RegexOptions.Compiled);
        static readonly Regex s_visibility = new Regex(@"Dissolve|UVTile|UDIMDiscard|DecalBlendAlpha|Cutoff|AlphaMask|AlphaDistanceFade|ClippingMask|^_Alpha$|^_Fade", RegexOptions.Compiled);
        static readonly Regex s_colour = new Regex(@"Colou?r|Hue|Saturation|Brightness|Gamma|HSVG|Emission|Matcap|Rim|Glitter|Tint|^_PPHDR|CLC_Delta|^_Main(Hue|Sat|Bright)", RegexOptions.Compiled);

        // base: "_Color" or "_MainHueShift"; comp: "a" for _Color.a, "" for the whole property.
        internal static NoteKind ClassifyProperty(string baseName, string comp)
        {
            if (string.IsNullOrEmpty(baseName)) return NoteKind.Other;
            if (s_skip.IsMatch(baseName)) return NoteKind.Other;
            if (s_texture.IsMatch(baseName)) return NoteKind.Texture;
            if (s_visibility.IsMatch(baseName)) return NoteKind.Visibility;
            if (comp == "a" && baseName.EndsWith("Color", StringComparison.Ordinal)) return NoteKind.Visibility;
            if (s_colour.IsMatch(baseName)) return NoteKind.Colour;
            return NoteKind.Other;
        }
    }
}

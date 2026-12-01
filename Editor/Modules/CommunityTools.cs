using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Avistry.Textures
{
    // Third-party tools Avistry works with. Detection is by type name and package name only (no assembly references,
    // no network); a tool counts as found when either matches, so a wrong type name still resolves through the package.
    [InitializeOnLoad]
    internal static class CommunityTools
    {
        internal sealed class Tool
        {
            internal string Id, Name, Use, PackageId;
            internal string[] TypeNames, PackageNames;
            internal bool Found;
            internal string Version;
        }

        static readonly List<Tool> s_tools = new List<Tool>
        {
            // Entries marked (?) are from memory or secondary sources and unverified; the package name is the safety net.
            Make("modularavatar", "Modular Avatar", "Avistry adds new toggles as Modular Avatar components, so they merge cleanly at upload.",
                "nadena.dev.modular-avatar", "nadena.dev.modular_avatar.core.ModularAvatarMenuItem"),
            Make("ndmf", "NDMF", "The base that Modular Avatar and Avatar Optimizer build on. Avistry only checks that it is there.",
                "nadena.dev.ndmf", "nadena.dev.ndmf.BuildContext"),
            Make("vrcfury", "VRCFury", "Its toggles are shown read-only: they are built at upload, so you edit them in VRCFury.",
                "com.vrcfury.vrcfury", "VF.Model.VRCFury"), // (?) type name
            Make("poiyomi", "Poiyomi and Thry editor", "Avistry unlocks and re-locks Poiyomi materials around its edits.",
                "com.poiyomi.toon", "Thry.ThryEditor.ShaderOptimizer", "Thry.ShaderOptimizer"), // (?) VCC package id; Poiyomi Pro (com.poiyomi.pro) and the Thry editor package ids are unverified
            Make("liltoon", "lilToon", "Avistry reads and writes lilToon texture and colour properties.",
                "jp.lilxyzw.liltoon", "lilToon.lilToonInspector"),
            Make("aao", "Avatar Optimizer (AAO)", "Merges and trims meshes and animator layers at upload. Avistry only measures and suggests.",
                "com.anatawa12.avatar-optimizer", "Anatawa12.AvatarOptimizer.TraceAndOptimize"), // (?) type name
            Make("d4rk", "d4rk Avatar Optimizer", "Merges toggle layers and meshes at upload. Avistry only reports what it would change.",
                "com.d4rkpl4y3r.d4rkavataroptimizer", "d4rkpl4y3r.AvatarOptimizer.d4rkAvatarOptimizer"), // (?) package id and type name
            Make("lilavatarutils", "lilAvatarUtils", "A texture, material and animator clean-up tool. Use it for clean-up; Avistry does not repeat it.",
                "jp.lilxyzw.avatarutils", "lilAvatarUtils.AvatarUtils"), // (?) package id and type name
            Make("gesturemanager", "Gesture Manager", "Try your menu and toggles in Play mode before you upload.",
                "vrchat.blackstartx.gesture-manager", "BlackStartX.GestureManager.GestureManager"), // (?) type name
            Make("av3emulator", "Av3Emulator", "Try your menu, parameters and animator in Play mode before you upload.",
                "lyuma.av3emulator", "Lyuma.Av3Emulator.Runtime.LyumaAv3Emulator"), // (?) type name
            Make("questtools", "VRCQuestTools", "Converts an avatar for Quest. Use it after you finish editing.",
                "com.github.kurotu.vrc-quest-tools", "KRT.VRCQuestTools.VRCQuestTools"), // (?) package id and type name
            Make("thryperf", "Thry Avatar Performance Tools", "A second opinion on texture memory and animator cost.",
                "de.thryrallo.vrc.avatar-performance-tools", "Thry.AvatarEvaluator"), // (?) type name
            Make("aac", "Animator As Code", "A code library some avatars were built with. Avistry only notes that it is installed.",
                "dev.hai-vr.animator-as-code.v1", "AnimatorAsCode.V1.AacFlBase"), // (?) type name
        };

        static bool s_dirty = true;

        // Changes whenever a rescan finds a different answer; lets other caches know to rebuild.
        internal static int VersionCounter { get; private set; }

        internal static event Action Changed;

        static CommunityTools()
        {
            EditorApplication.projectChanged += Invalidate;
        }

        static Tool Make(string id, string name, string use, string package, params string[] types) => new Tool
        {
            Id = id, Name = name, Use = use, PackageId = package, PackageNames = new[] { package }, TypeNames = types,
        };

        internal static IReadOnlyList<Tool> All
        {
            get
            {
                // While a delayed rescan is queued the last answer is shown, so OnGUI never runs the scan. Some packages
                // assign EditorApplication.delayCall instead of adding to it, which drops the queued rescan; then scan here.
                if (s_dirty && (!s_queued || EditorApplication.timeSinceStartup - s_queuedAt > 2)) { bool late = s_queued; s_queued = false; Scan(); if (late) EditorApplication.delayCall += NotifyIfChanged; }
                return s_tools;
            }
        }

        internal static Tool Find(string id)
        {
            foreach (var t in All) if (t.Id == id) return t;
            return null;
        }

        internal static bool IsInstalled(string id) => Find(id)?.Found == true;

        internal static string VersionOf(string id) => Find(id)?.Version;

        internal static void Invalidate()
        {
            s_dirty = true;
            if (s_queued) return;
            s_queued = true;
            s_queuedAt = EditorApplication.timeSinceStartup;
            EditorApplication.delayCall += () =>
            {
                s_queued = false;
                if (s_dirty) Scan();
                NotifyIfChanged();
            };
        }

        // Most project changes do not install or remove a tool, so listeners only hear about real differences.
        static void NotifyIfChanged()
        {
            if (s_notified == VersionCounter) return;
            s_notified = VersionCounter;
            Changed?.Invoke();
        }

        static int s_notified;
        static bool s_queued;
        static double s_queuedAt;

        static void Scan()
        {
            s_dirty = false;
            var packages = new Dictionary<string, string>();
            try
            {
                foreach (var p in PackageInfo.GetAllRegisteredPackages()) packages[p.name] = p.version;
            }
            catch (Exception) { }

            var assemblies = new List<Assembly>();
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (!a.IsDynamic) assemblies.Add(a);

            bool changed = false;
            foreach (var tool in s_tools)
            {
                bool found = false;
                string version = null;
                foreach (var name in tool.PackageNames)
                    if (packages.TryGetValue(name, out var v)) { found = true; version = v; break; }

                if (!found)
                {
                    var type = FindType(assemblies, tool.TypeNames);
                    if (type != null)
                    {
                        found = true;
                        try { version = PackageInfo.FindForAssembly(type.Assembly)?.version; } catch (Exception) { }
                    }
                }

                if (tool.Found != found || tool.Version != version) changed = true;
                tool.Found = found;
                tool.Version = version;
            }
            if (changed) VersionCounter++;
        }

        static Type FindType(List<Assembly> assemblies, string[] names)
        {
            foreach (var name in names)
                foreach (var a in assemblies)
                {
                    try
                    {
                        var t = a.GetType(name, false);
                        if (t != null) return t;
                    }
                    catch (Exception) { }
                }
            return null;
        }
    }
}

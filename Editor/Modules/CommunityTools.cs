using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Avistry.Textures
{
    // Third-party tools Avistry works with. Detection is by type name and package name only (no assembly references,
    // no network). A package with none of its types loaded is installed but not compiling, usually because a package
    // it needs is missing; nothing may offer that tool's actions then.
    [InitializeOnLoad]
    internal static partial class CommunityTools
    {
        // The id strings are the stable external key (MCP results, saved settings, tests); code names them through these.
        internal const string ModularAvatar = "modularavatar", Ndmf = "ndmf", VrcFury = "vrcfury", Poiyomi = "poiyomi", LilToon = "liltoon",
            Aao = "aao", D4rk = "d4rk", LilAvatarUtils = "lilavatarutils", GestureManager = "gesturemanager", Av3Emulator = "av3emulator",
            QuestTools = "questtools", ThryPerf = "thryperf", Aac = "aac";

        /// <summary>
        /// One community tool: its facts and the rules that are its own. Callers ask the tool instead of switching on its
        /// id. The adapters are in CommunityTools.Adapters.cs.
        /// </summary>
        internal abstract class Tool
        {
            internal string Id, Name, Use, PackageId, Verified;
            // What the tool does to an avatar at upload, in one plain sentence; true for the Verified version.
            internal string Effect;
            internal string[] TypeNames, PackageNames;
            internal bool Found, Compiled;
            internal string Version;
            // Packages it needs that are not in the project; only filled in when it does not compile.
            internal string[] Missing = Array.Empty<string>();
            // Installed and its code loaded: only then may anything open, add or run it.
            internal bool Ready => Found && Compiled;

            // Download page, menu item (null: nothing to open), and the static method that opens its window already
            // showing an avatar. The menu is checked in the tool's source.
            internal string Page { get; private protected set; }
            internal string Menu { get; private protected set; }
            internal string DirectOpenType { get; private protected set; }
            internal string DirectOpenMethod { get; private protected set; }
            // The menu item is greyed out unless the avatar root is selected.
            internal bool NeedsSelection { get; private protected set; }
            // Plain English search words, and four sentences for the AI helper: what it is, what it does at upload, what of
            // it stays in the upload, and Avistry's part.
            internal string SearchWords { get; private protected set; }
            internal string[] AgentWords { get; private protected set; } = Array.Empty<string>();
            // The base type every component of the tool derives from, so one lookup finds all of them; null: none.
            internal string ComponentBase { get; private protected set; }
            // Play-mode tester component type; null for every other tool.
            internal string TesterType { get; private protected set; }
            // A shader with this name part counts the tool as installed (an Assets import has no package).
            internal string ShaderName { get; private protected set; }
            // Type name prefixes of the components Avistry may add or change for this tool.
            internal string[] OwnerPrefixes { get; private protected set; } = Array.Empty<string>();
            internal bool AtUpload { get; private protected set; }
            internal bool Recommended { get; private protected set; }
            internal bool AddsOptimiser { get; private protected set; }
            internal bool ReadsAvatar { get; private protected set; }
            // Where its step sits among steps that share a build callback order.
            internal int BuildRank { get; private protected set; } = 3;

            // NDMF runs this tool at upload, so NDMF's Apply on Build switch gates it.
            internal virtual bool RunsUnderNdmf => false;
            internal virtual bool GatedByNdmf => RunsUnderNdmf;

            // Whether it counts as used on the avatar; NDMF has no components, so it counts when a tool it runs is there.
            internal virtual bool OnAvatar(ToolUsage u) => u.Has(Id);

            /// <summary>Whether the tool will change this avatar at upload.</summary>
            internal virtual bool Acts(ToolUsage u) => u.Has(Id);

            internal virtual bool OpenOnAvatar(GameObject avatar) => false;

            /// <summary>Fills in this tool's upload step: build order and any sentence that depends on the avatar.</summary>
            internal virtual void Shape(ToolEffects.Step s, ToolUsage u, IReadOnlyList<Component> on) { }

            internal virtual bool OwnsType(string typeName)
            {
                foreach (var prefix in OwnerPrefixes) if (typeName.StartsWith(prefix, StringComparison.Ordinal)) return true;
                return false;
            }

            // Major.minor against the version the facts were read from: 1 newer, -1 older, 0 same or unknown.
            internal int VersionVsVerified => VersionDiffers(Version, Verified);

            // Ready and the version Avistry's facts were read from: the facts hold as written.
            internal bool VerifiedHere => Ready && MajorMinor(Version, out int major, out int minor)
                && MajorMinor(Verified, out int checkedMajor, out int checkedMinor)
                && major == checkedMajor && minor == checkedMinor;

            protected Tool(string id, string name, string use, string effect, string package, string verified, params string[] types)
            {
                Id = id; Name = name; Use = use; Effect = effect; PackageId = package; Verified = verified;
                PackageNames = new[] { package }; TypeNames = types;
            }
        }

        // Package ids and type names were checked against each tool's source; Verified is the version that was read.
        static readonly List<Tool> s_tools = new List<Tool>
        {
            new ModularAvatarTool(), new NdmfTool(), new VrcFuryTool(), new PoiyomiTool(), new LilToonTool(), new AaoTool(), new D4rkTool(),
            new LilAvatarUtilsTool(), new GestureManagerTool(), new Av3EmulatorTool(), new QuestToolsTool(), new ThryPerfTool(), new AacTool(),
        };

        static bool s_dirty = true;
        static int s_assemblyEpoch;
        static int s_scannedAssemblyEpoch = -1;
        static int s_cachedAssemblyEpoch = -1;
        static Assembly[] s_assemblies = Array.Empty<Assembly>();
        static readonly Dictionary<string, Type> s_types = new Dictionary<string, Type>(StringComparer.Ordinal);

        // Changes whenever a rescan finds a different answer; lets other caches know to rebuild.
        internal static int VersionCounter { get; private set; }

        internal static event Action Changed;

        static CommunityTools()
        {
            AppDomain.CurrentDomain.AssemblyLoad += (_, args) =>
            {
                if (!args.LoadedAssembly.IsDynamic) Interlocked.Increment(ref s_assemblyEpoch);
            };
            UnityEditor.PackageManager.Events.registeredPackages += _ => Invalidate();
        }

        internal static IReadOnlyList<Tool> All
        {
            get
            {
                if (s_scannedAssemblyEpoch != Volatile.Read(ref s_assemblyEpoch)) s_dirty = true;
                // While a delayed rescan is queued the last answer is shown, so OnGUI never runs the scan. Some packages
                // assign EditorApplication.delayCall instead of adding to it, which drops the queued rescan; then scan here.
                if (s_dirty && (s_scannedAssemblyEpoch < 0 || !s_queued || EditorApplication.timeSinceStartup - s_queuedAt > 2))
                {
                    s_queued = false;
                    Scan();
                    if (s_notified != VersionCounter) EditorApplication.delayCall += NotifyIfChanged;
                }
                return s_tools;
            }
        }

        internal static Tool Find(string id)
        {
            foreach (var t in All) if (t.Id == id) return t;
            return null;
        }

        internal static bool IsInstalled(string id) => Find(id)?.Found == true;

        internal static bool IsReady(string id) => Find(id)?.Ready == true;

        // A package id as people know it: the tool's name when it is one of ours.
        internal static string NameOfPackage(string package)
        {
            foreach (var t in s_tools) if (Array.IndexOf(t.PackageNames, package) >= 0) return t.Name;
            return package == "com.vrchat.avatars" ? "VRChat Avatars SDK" : package == "com.vrchat.base" ? "VRChat Base SDK" : package;
        }

        // "Installed but not working: needs NDMF, Modular Avatar" or null when the tool is fine or missing.
        internal static string Problem(Tool t)
        {
            if (t == null || !t.Found || t.Compiled) return null;
            if (t.Missing.Length == 0) return Loc.T("Installed, but its code did not load. Check the Console for errors.");
            var names = new string[t.Missing.Length];
            for (int i = 0; i < names.Length; i++) names[i] = NameOfPackage(t.Missing[i]);
            return Loc.F("Installed, but not working: it needs {0}.", string.Join(", ", names));
        }

        internal static string VersionOf(string id) => Find(id)?.Version;

        // Major.minor only: 1 when the found version is newer than the one the facts were read from, -1 when older,
        // 0 when the same or when either cannot be read (an Assets import has no version).
        internal static int VersionDiffers(string found, string verified)
        {
            if (!MajorMinor(found, out int fa, out int fb) || !MajorMinor(verified, out int va, out int vb)) return 0;
            return fa != va ? Math.Sign(fa - va) : Math.Sign(fb - vb);
        }

        // "1.10.2-beta.1" -> 1, 10.
        static bool MajorMinor(string v, out int major, out int minor)
        {
            major = minor = 0;
            var m = string.IsNullOrEmpty(v) ? null : Regex.Match(v, @"^\s*v?(\d+)\.(\d+)");
            return m != null && m.Success && int.TryParse(m.Groups[1].Value, out major) && int.TryParse(m.Groups[2].Value, out minor);
        }

        // Menu items of tools that have one, each checked in the tool's source. Menus that change the scene without
        // Undo (Av3Emulator Enable, VRCQuestTools clean-up) and the play-mode and bug-report tools are left out on purpose.
        internal static string MenuOf(string id) => Find(id)?.Menu;

        // A tool's name, or the id itself when the tool is not one of ours.
        internal static string NameOf(string id) => Find(id)?.Name ?? id;

        internal static string PageOf(string id) => Find(id)?.Page;

        // The tools NDMF runs at upload, in list order.
        internal static IEnumerable<Tool> UnderNdmf
        {
            get { foreach (var t in All) if (t.RunsUnderNdmf) yield return t; }
        }

        // Which tool owns a component type, so only components of our tools may be added or changed.
        internal static Tool OwnerOf(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            foreach (var t in s_tools) if (t.OwnsType(typeName)) return t;
            return null;
        }

        // Opens a tool's own window, pointed at the avatar where the tool allows it. Opening changes nothing in the
        // project; selecting the avatar first is only a selection. False when the tool is not ready or its menu moved.
        // Some tools end the GUI pass (ExitGUI) while opening, so from OnGUI use OpenLater.
        internal static bool Open(string id, GameObject avatar)
        {
            var tool = Find(id);
            if (tool == null || !tool.Ready) return false;
            if (avatar != null)
                try { if (tool.OpenOnAvatar(avatar)) return true; } catch (Exception) { }
            if (avatar != null && tool.DirectOpenType != null)
            {
                var direct = Static(tool.DirectOpenType, tool.DirectOpenMethod);
                if (direct != null)
                    try { direct.Invoke(null, new object[] { avatar }); return true; } catch (Exception) { }
            }
            string menu = tool.Menu;
            if (menu == null) return false;
            if (avatar != null && (tool.NeedsSelection || Selection.activeGameObject == null)) Selection.activeGameObject = avatar;
            try { return EditorApplication.ExecuteMenuItem(menu); } catch (Exception) { return false; }
        }

        // Open after the current GUI pass; done gets the result (false: tell the person to look in the menu bar).
        internal static void OpenLater(string id, GameObject avatar, Action<bool> done = null)
        {
            EditorApplication.delayCall += () =>
            {
                bool ok = Open(id, avatar);
                done?.Invoke(ok);
            };
        }

        static MethodInfo Static(string typeName, string method)
        {
            try { return TypeOf(typeName)?.GetMethod(method, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(GameObject) }, null); }
            catch (Exception) { return null; }
        }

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
            s_scannedAssemblyEpoch = Volatile.Read(ref s_assemblyEpoch);
            var packages = new Dictionary<string, PackageInfo>();
            try
            {
                foreach (var p in PackageInfo.GetAllRegisteredPackages()) packages[p.name] = p;
            }
            catch (Exception) { }

            bool changed = false;
            foreach (var tool in s_tools)
            {
                PackageInfo package = null;
                foreach (var name in tool.PackageNames)
                    if (packages.TryGetValue(name, out package)) break;
                string version = package?.version;
                Type type = null;
                foreach (string typeName in tool.TypeNames)
                {
                    type = TypeOf(typeName);
                    if (type != null) break;
                }
                if (type != null && version == null)
                    try { version = PackageInfo.FindForAssembly(type.Assembly)?.version; } catch (Exception) { }
                bool compiled = type != null;
                // A shader-only match counts as installed and working: the shaders need no assembly to load.
                bool shaderOnly = package == null && type == null && tool.ShaderName != null && HasShaderNamed(tool.ShaderName);
                bool found = package != null || type != null || shaderOnly;
                if (shaderOnly) compiled = true;
                var missing = found && !compiled ? MissingDependencies(package, packages) : Array.Empty<string>();

                if (tool.Found != found || tool.Compiled != compiled || tool.Version != version || MissingChanged(tool.Missing, missing)) changed = true;
                tool.Found = found;
                tool.Compiled = compiled;
                tool.Version = version;
                tool.Missing = missing;
            }
            if (changed) VersionCounter++;
        }

        static bool MissingChanged(string[] previous, string[] next)
        {
            if (previous.Length != next.Length) return true;
            for (int i = 0; i < previous.Length; i++)
                if (previous[i] != next[i]) return true;
            return false;
        }

        // Poiyomi ships as an Assets import, so its shaders (".poiyomi/" names) also show it is installed.
        static bool HasShaderNamed(string part)
        {
            try
            {
                foreach (var info in UnityEditor.ShaderUtil.GetAllShaderInfo())
                    if (info.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            catch (Exception) { }
            return false;
        }

        // The packages a tool lists that are not installed: Unity dependencies plus the VCC ones in its package.json.
        // Read only for a tool that does not compile, which is rare.
        static string[] MissingDependencies(PackageInfo package, Dictionary<string, PackageInfo> installed)
        {
            if (package == null) return Array.Empty<string>();
            var names = new List<string>();
            try { foreach (var d in package.dependencies) names.Add(d.name); } catch (Exception) { }
            try
            {
                string json = File.ReadAllText(Path.Combine(package.resolvedPath, "package.json"));
                int at = json.IndexOf("\"vpmDependencies\"", StringComparison.Ordinal);
                int open = at < 0 ? -1 : json.IndexOf('{', at), close = open < 0 ? -1 : json.IndexOf('}', open);
                if (close > open)
                    foreach (Match m in Regex.Matches(json.Substring(open, close - open), "\"([^\"]+)\"\\s*:")) names.Add(m.Groups[1].Value);
            }
            catch (Exception) { }
            var missing = new List<string>();
            foreach (var n in names) if (!installed.ContainsKey(n) && !missing.Contains(n)) missing.Add(n);
            return missing.ToArray();
        }

        // A type of an optional tool by its full name, or null; for reflection calls into a tool that is ready.
        internal static Type TypeOf(string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return null;
            lock (s_types)
            {
                int epoch = Volatile.Read(ref s_assemblyEpoch);
                if (s_cachedAssemblyEpoch != epoch)
                {
                    s_assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    s_types.Clear();
                    s_cachedAssemblyEpoch = epoch;
                }
                if (!s_types.TryGetValue(fullName, out var type))
                {
                    type = FindType(fullName);
                    s_types.Add(fullName, type);
                }
                return type;
            }
        }

        static Type FindType(string fullName)
        {
            foreach (var a in s_assemblies)
            {
                if (a.IsDynamic) continue;
                try
                {
                    var t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
                catch (Exception) { }
            }
            return null;
        }
    }

    // Imported shaders can expose a tool installed under Assets. Texture reimports cannot change that inventory.
    internal sealed class CommunityToolImports : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (MayChangeInventory(imported) || MayChangeInventory(deleted) ||
                MayChangeInventory(moved) || MayChangeInventory(movedFrom)) CommunityTools.Invalidate();
        }

        static bool MayChangeInventory(string[] paths)
        {
            foreach (string path in paths)
            {
                string extension = Path.GetExtension(path);
                if (extension.Length == 0 ||
                    extension.Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith("/package.json", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}

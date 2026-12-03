using System;
using System.Collections.Generic;
using UnityEditor;

namespace Avistry.Textures
{
    // What a module leaves in the uploaded avatar; shown in the Modules window so users can judge the cost.
    internal enum ModuleFootprint { Nothing, AddsToAvatar, ReadOnly }

    internal interface IAvistryModule
    {
        string Id { get; }
        string Name { get; }
        string Summary { get; }
        string FootprintNote { get; }
        ModuleFootprint Footprint { get; }
        bool AlwaysOn { get; }
        bool Available { get; }
        void Open();
    }

    internal static class ModuleRegistry
    {
        const string PrefPrefix = "Avistry.Module.";

        static readonly List<IAvistryModule> s_modules = new List<IAvistryModule>();

        internal static event Action Changed;

        internal static IReadOnlyList<IAvistryModule> All => s_modules;

        internal static void Register(IAvistryModule module)
        {
            if (module == null) return;
            s_modules.RemoveAll(m => m.Id == module.Id);
            s_modules.Add(module);
            s_modules.Sort((a, b) => Order(a.Id).CompareTo(Order(b.Id)));
            Changed?.Invoke();
        }

        static int Order(string id) => id == "textures" ? 0 : id == "features" ? 1 : id == "performance" ? 2
            : id == AvatarWorkbenchModule.Id ? 3 : 10;

        internal static IAvistryModule Find(string id)
        {
            foreach (var m in s_modules) if (m.Id == id) return m;
            return null;
        }

        // Built-in modules are always compiled; "off" only hides their windows, menu entries and texture notes.
        internal static bool IsEnabled(string id)
        {
            var m = Find(id);
            if (m != null && m.AlwaysOn) return true;
            return EditorPrefs.GetBool(PrefPrefix + id, true);
        }

        internal static void SetEnabled(string id, bool on)
        {
            if (IsEnabled(id) == on) return;
            EditorPrefs.SetBool(PrefPrefix + id, on);
            Changed?.Invoke();
        }
    }
}

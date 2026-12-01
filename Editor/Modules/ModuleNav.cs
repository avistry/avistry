using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    [Serializable]
    internal struct NavEntry : IEquatable<NavEntry>
    {
        public string module, page, focus;

        public bool Equals(NavEntry o) => module == o.module && page == o.page && focus == o.focus;
        public override bool Equals(object obj) => obj is NavEntry o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(module, page, focus);
        public static bool operator ==(NavEntry a, NavEntry b) => a.Equals(b);
        public static bool operator !=(NavEntry a, NavEntry b) => !a.Equals(b);
    }

    // Browser-style history. Entries are recorded by observing where the window is, so tab strips, shortcuts and
    // in-window links need no call-site hooks; moving back or forward only moves the index.
    [Serializable]
    internal sealed class ModuleHistory
    {
        internal const int Cap = 50;

        public List<NavEntry> entries = new List<NavEntry>();
        public int index = -1;

        public NavEntry Current => index >= 0 && index < entries.Count ? entries[index] : default;

        // replace = true rewrites the current entry (a target that had to be adjusted) instead of pushing.
        public void Observe(NavEntry e, bool replace = false)
        {
            if (index >= 0 && index < entries.Count && entries[index] == e) return;
            if (replace && index >= 0 && index < entries.Count)
            {
                entries[index] = e;
                return;
            }
            if (index < entries.Count - 1) entries.RemoveRange(index + 1, entries.Count - index - 1);
            entries.Add(e);
            if (entries.Count > Cap) entries.RemoveRange(0, entries.Count - Cap);
            index = entries.Count - 1;
        }

        public bool CanBack(Func<NavEntry, bool> usable) => Find(-1, usable) >= 0;

        public bool CanForward(Func<NavEntry, bool> usable) => Find(1, usable) >= 0;

        public bool TryBack(Func<NavEntry, bool> usable, out NavEntry e) => Move(-1, usable, out e);

        public bool TryForward(Func<NavEntry, bool> usable, out NavEntry e) => Move(1, usable, out e);

        bool Move(int dir, Func<NavEntry, bool> usable, out NavEntry e)
        {
            int i = Find(dir, usable);
            if (i < 0) { e = default; return false; }
            index = i;
            e = entries[i];
            return true;
        }

        int Find(int dir, Func<NavEntry, bool> usable)
        {
            for (int i = index + dir; i >= 0 && i < entries.Count; i += dir)
                if (usable == null || usable(entries[i])) return i;
            return -1;
        }
    }

    internal interface IModuleHost
    {
        void Repaint();
        float Width { get; }
        bool Alive { get; }
        void Navigate(string module, string page = null, string focus = null);
        ModuleShell NavShell { get; }
    }

    // A page tool that sits in the shell bar, left of More options (Performance's Refresh, for example).
    // The width is decided from the window width alone so Layout and Repaint agree.
    internal interface IModuleHeaderSlot
    {
        float HeaderSlotWidth(float windowWidth);
        void DrawHeaderSlot(Rect r);
    }

    // Avatar-level actions a page adds to the avatar chip menu (Follow selection, Avistry copies).
    internal interface IAvatarChipExtras
    {
        void AddAvatarItems(GenericMenu menu);
    }

    // What a host window adds to the gear menu. Only the Textures window implements it today.
    internal interface IShellMenuExtras
    {
        bool HasShortcuts { get; }
        string GuidePage { get; }
        // Null means the shared Report a problem window.
        System.Action ReportProblem { get; }
        void AddShellItems(GenericMenu menu);
    }
}

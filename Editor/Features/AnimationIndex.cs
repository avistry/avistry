using System.Collections.Generic;
using UnityEngine;

namespace Avistry.Textures
{
    // Read-only answer to "does anything on this avatar animate this material?" for the texture editor.
    internal static class AnimationIndex
    {
        internal enum NoteKind { Colour, Visibility, Texture, Swap, Other }

        internal sealed class Note
        {
            internal NoteKind kind;
            internal string property;      // shader property, or "material swap"
            internal string featureLabel;  // menu name or layer name the player sees
            internal string menuPath;      // "Clothes/Hoodie colour", empty when no menu item
            internal string clipPath;
            internal Component descriptor;   // avatar the feature belongs to
            internal string featureId;       // id of the feature, for opening it in Animations & Toggles
            internal bool inactiveAfterLock; // Poiyomi locked and not marked: the animation does nothing in game
        }

        static readonly List<Note> s_none = new List<Note>();

        // Always answers, whether or not the "features" module is on; the caller decides what to show. Cached per
        // avatar scan, so it is cheap to call when a target is set.
        internal static List<Note> NotesFor(Renderer renderer, int materialIndex)
        {
            if (renderer == null || materialIndex < 0) return new List<Note>();
            var graph = FeatureScanner.ForRenderer(renderer);
            if (graph == null || graph.failed) return new List<Note>();
            long key = ((long)renderer.GetInstanceID() << 16) ^ (uint)materialIndex;
            if (!graph.noteCache.TryGetValue(key, out var notes))
            {
                notes = Build(graph, renderer, materialIndex);
                graph.noteCache[key] = notes;
            }
            return new List<Note>(notes);
        }

        static List<Note> Build(FeatureGraph graph, Renderer renderer, int slot)
        {
            if (!graph.renderUses.TryGetValue(renderer, out var uses)) return s_none;
            var notes = new List<Note>();
            var seen = new HashSet<string>();
            foreach (var use in uses)
            {
                var b = use.binding;
                MaterialHit hit = null;
                foreach (var h in b.materials) if (h.slot == slot) { hit = h; break; }
                if (hit == null) continue;
                string label = use.feature.parent != null ? use.feature.parent.label : use.feature.label;
                string property = b.kind == BindingKind.MaterialSwap ? "material swap" : b.baseProperty;
                if (!seen.Add(b.noteKind + "|" + property + "|" + label + "|" + b.suffix)) continue;
                notes.Add(new Note
                {
                    kind = b.noteKind,
                    property = property,
                    featureLabel = label,
                    menuPath = use.feature.MenuPath,
                    clipPath = b.clip != null ? (b.clip.assetPath.Length > 0 ? b.clip.assetPath : b.clip.name) : "",
                    descriptor = graph.descriptor,
                    featureId = (use.feature.parent ?? use.feature).id,
                    inactiveAfterLock = hit.state == HitState.InactiveAfterLock
                });
            }
            return notes;
        }

        internal static void Invalidate() => FeatureScanner.Invalidate();
    }
}

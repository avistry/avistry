using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Builds the read-only feature graph for one avatar and caches it. Never scan inside OnGUI every frame: ask for
    // the graph on a click or a repaint after Version changed.
    internal static class FeatureScanner
    {
        internal static int Version { get; private set; }

        static readonly Dictionary<int, FeatureGraph> s_graphs = new Dictionary<int, FeatureGraph>();
        static readonly Dictionary<int, RawClip> s_clips = new Dictionary<int, RawClip>();
        static bool s_hooked;

        internal sealed class RawBinding
        {
            internal string path, property;
            internal Type type;
            internal bool isRef;
            internal Material[] swaps;
        }

        internal sealed class RawClip
        {
            internal RawBinding[] bindings;
        }

        static void Hook()
        {
            if (s_hooked) return;
            s_hooked = true;
            // Testing and recording only flip values on the avatar, so they must not force a rescan on every change.
            EditorApplication.hierarchyChanged += () => { if (TogglePreview.Active || ToggleRecorder.Active) return; Version++; s_graphs.Clear(); };
            EditorApplication.projectChanged += Invalidate;
            // Finding texts are built at scan time, so a new language needs a new scan.
            Loc.Changed += () => { Version++; s_graphs.Clear(); };
        }

        // Also call after Avistry edits a clip or controller in memory, since Unity may not raise projectChanged.
        internal static void Invalidate()
        {
            Version++;
            s_graphs.Clear();
            s_clips.Clear();
            FeatureBuilder.ClearWriteDefaultsCache();
        }

        internal static FeatureGraph Get(Component descriptor)
        {
            if (descriptor == null) return null;
            Hook();
            int id = descriptor.GetInstanceID();
            if (s_graphs.TryGetValue(id, out var cached) && cached.version == Version) return cached;
            FeatureGraph graph;
            try { graph = new FeatureBuilder(descriptor, Version).Build(); }
            catch (Exception e)
            {
                Debug.LogWarning("[Avistry] Could not read the avatar's switches: " + e.Message);
                graph = new FeatureGraph { descriptor = descriptor, root = descriptor.transform, version = Version, failed = true };
                graph.coverage.Add(Loc.T("The avatar's switches could not be read."));
            }
            s_graphs[id] = graph;
            return graph;
        }

        // What a scan already found, or null. Never scans, so the module bar can call it on every repaint.
        internal static FeatureGraph TryGetCached(Component descriptor)
        {
            if (descriptor == null) return null;
            return s_graphs.TryGetValue(descriptor.GetInstanceID(), out var g) && g.version == Version && !g.failed ? g : null;
        }

        internal static FeatureGraph ForRoot(Transform avatarRoot) => Get(Vrc.DescriptorOn(avatarRoot));

        internal static FeatureGraph ForRenderer(Renderer renderer) => renderer == null ? null : ForRoot(MaterialAudit.FindAvatarRoot(renderer));

        // Bindings are cached by clip instance id: a clip is shared by many states and many scans.
        internal static RawClip GetRaw(AnimationClip clip)
        {
            int id = clip.GetInstanceID();
            if (s_clips.TryGetValue(id, out var raw)) return raw;
            var curves = AnimationUtility.GetCurveBindings(clip);
            var refs = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            var list = new List<RawBinding>(curves.Length + refs.Length);
            foreach (var b in curves) list.Add(new RawBinding { path = b.path, property = b.propertyName, type = b.type });
            foreach (var b in refs)
            {
                var rb = new RawBinding { path = b.path, property = b.propertyName, type = b.type, isRef = true };
                if (b.propertyName.StartsWith("m_Materials", StringComparison.Ordinal))
                {
                    var swaps = new List<Material>();
                    foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, b))
                        if (key.value is Material m && !swaps.Contains(m)) swaps.Add(m);
                    rb.swaps = swaps.ToArray();
                }
                list.Add(rb);
            }
            raw = new RawClip { bindings = list.ToArray() };
            s_clips[id] = raw;
            return raw;
        }

        // Another descriptor in the scene whose parameter list is the same asset or lines up with this one: the
        // PC and Quest versions of an avatar. Order and type must match position by position.
        internal static List<Component> FindTwins(Component descriptor)
        {
            var twins = new List<Component>();
            var mine = Vrc.GetParameters(descriptor);
            if (mine == null) return twins;
            var mineList = Vrc.ReadParams(mine);
            foreach (var other in Vrc.FindDescriptors())
            {
                if (other == descriptor) continue;
                var theirs = Vrc.GetParameters(other);
                if (theirs == null) continue;
                if (theirs == mine) { twins.Add(other); continue; }
                var theirList = Vrc.ReadParams(theirs);
                int shared = 0;
                var names = new HashSet<string>();
                foreach (var p in mineList) names.Add(p.name);
                foreach (var p in theirList) if (names.Contains(p.name)) shared++;
                if (shared * 2 >= Math.Min(mineList.Count, theirList.Count) && shared > 0) twins.Add(other);
            }
            return twins;
        }
    }
}

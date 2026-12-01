using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The heaviest parts, so "Triangles: Poor" says which outfit to hide, swap or optimise. Read only.
    internal sealed partial class PerformanceView
    {
        // The switch graph is only read when it is already cached; this window never starts a scan.
        [NonSerialized] FeatureGraph _switchGraph;
        [NonSerialized] Dictionary<GameObject, string> _switchedBy;

        const int MaxPartRows = 20;

        // The same one-line rows in the Triangles card and in Where the cost is: name, a bar, the count and its share.
        // The first rows show; the rest sit behind Show more parts.
        void DrawPartRows(int visible, ref bool expanded)
        {
            float total = Mathf.Max(1f, _report.pc[(int)PerfMetric.Triangles]);
            int count = Math.Min(_report.parts.Count, MaxPartRows);
            int limit = expanded ? count : Math.Min(visible, count);
            int top = _report.parts.Count > 0 ? Math.Max(1, _report.parts[0].triangles) : 1;
            int shown = 0;
            foreach (var p in _report.parts)
            {
                if (shown >= limit) break;
                if (p.renderer == null) continue;
                var r = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                float nameW = r.width * 0.38f, countW = Mathf.Min(120f, r.width * 0.34f);
                // The bar takes what the name and the count leave; a part with no room for it just shows both.
                var bar = new Rect(r.x + nameW + 4f, r.y + 5f, Mathf.Max(0f, r.width - nameW - countW - 12f), 8f);
                if (Event.current.type == EventType.Repaint && bar.width > 8f)
                {
                    EditorGUI.DrawRect(bar, StudioGUI.RowAlt);
                    var fill = new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(p.triangles / (float)top), bar.height);
                    EditorGUI.DrawRect(fill, StudioGUI.Accent);
                }
                StudioGUI.ObjectName(new Rect(r.x, r.y, nameW, r.height), p.renderer.name, p.renderer.gameObject, s_cell, Event.current.type == EventType.Repaint ? PartTip(p) : null);
                GUI.Label(new Rect(r.xMax - countW, r.y, countW, r.height),
                    p.triangles.ToString("N0") + " (" + Mathf.RoundToInt(p.triangles * 100f / total) + "%)", s_cell);
                shown++;
            }
            StudioGUI.ShowMore(ref expanded, count - Math.Min(visible, count), Loc.T("parts"));
        }

        string PartTip(PerfPart p)
        {
            string details = PartDetails(p);
            return p.activeInHierarchy ? details : details + "\n" + Loc.T("Hidden parts still count toward the rank: VRChat counts everything under the avatar, switched on or off.");
        }

        string PartDetails(PerfPart p)
        {
            var bits = new List<string>();
            bits.Add(p.slots == 1 ? Loc.T("1 material slot") : Loc.F("{0} material slots", p.slots));
            if (p.bones > 0) bits.Add(p.bones == 1 ? Loc.T("1 bone") : Loc.F("{0} bones", p.bones));
            if (p.extraSlots > 0) bits.Add(p.extraSlots == 1 ? Loc.T("1 extra material slot (draws part of it twice)") : Loc.F("{0} extra material slots (draw part of it twice)", p.extraSlots));
            if (!p.activeInHierarchy) bits.Add(Loc.T("hidden now"));
            string by = SwitchedBy(p.renderer);
            if (by != null) bits.Add(Loc.F("switched by {0}", by));
            return string.Join(" · ", bits);
        }
        // The switch that shows or hides this part, from the scan Features already made.
        string SwitchedBy(Renderer r)
        {
            if (_root == null || r == null) return null;
            var graph = FeatureScanner.TryGetCached(Vrc.DescriptorOn(_root.transform));
            if (graph == null) return null;
            if (graph != _switchGraph)
            {
                _switchGraph = graph;
                _switchedBy = new Dictionary<GameObject, string>();
                foreach (var f in graph.features)
                {
                    if (!f.touchesVisibility) continue;
                    foreach (var b in f.bindings)
                    {
                        // Only bindings that show or hide something; a blendshape on Body does not hide Body, and an empty path means the avatar root.
                        if (b.gameObject == null || b.transform == graph.root) continue;
                        bool shows = b.kind == BindingKind.GameObjectActive || (b.kind == BindingKind.ComponentEnabled && b.target is Renderer);
                        if (shows && !_switchedBy.ContainsKey(b.gameObject)) _switchedBy[b.gameObject] = f.label;
                    }
                }
            }
            for (var t = r.transform; t != null && t != _root.transform.parent; t = t.parent)
                if (_switchedBy.TryGetValue(t.gameObject, out var name)) return name;
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Pick several rows, then hide or bring them back in one go (one question, one Undo step). Ctrl or Shift on a row
    // picks in both views; the tools menu's Select... also shows a checkbox on every row.
    internal sealed partial class FeaturesView
    {
        [NonSerialized] HashSet<string> _picked = new HashSet<string>();
        [NonSerialized] Component _pickedFor;
        [NonSerialized] bool _selectMode;
        // The row the last pick started from, for Shift to pick everything between.
        [NonSerialized] string _anchorId;

        void TogglePick(Feature f)
        {
            if (f.IsSystem) return;
            if (!_picked.Remove(f.id)) _picked.Add(f.id);
            _anchorId = f.id;
            Repaint();
        }

        // Shift picks every row between the anchor and this one, as the list shows them now.
        void PickRange(Feature f)
        {
            if (f.IsSystem) return;
            int to = _order.IndexOf(f);
            int from = _anchorId == null ? -1 : _order.FindIndex(x => x.id == _anchorId);
            if (from < 0 || to < 0) { TogglePick(f); return; }
            for (int i = Mathf.Min(from, to); i <= Mathf.Max(from, to); i++)
                if (!_order[i].IsSystem) _picked.Add(_order[i].id);
            Repaint();
        }

        List<Feature> PickedFeatures() => _graph == null ? new List<Feature>() : _graph.features.Where(f => _picked.Contains(f.id) && !f.IsSystem).ToList();

        // Under the list, outside the scroll area: it stays in view while the rows scroll, and it never moves them.
        void DrawBulkBar()
        {
            var picked = PickedFeatures();
            var r = GUILayoutUtility.GetRect(0, 28f, GUILayout.ExpandWidth(true));
            StudioGUI.Count("features.bulk", r);
            if (Event.current.type == EventType.Repaint) StudioGUI.DrawRoundedBox(new Rect(r.x + 4f, r.y + 2f, r.width - 8f, r.height - 4f), StudioGUI.GroupBg, StudioGUI.CardBorder, 4f);
            int hidden = picked.Count(f => f.hidden), shown = picked.Count - hidden;
            var inner = new Rect(r.x + 10f, r.y + 4f, r.width - 20f, r.height - 8f);
            const float gap = 4f;
            float btn = Mathf.Max(52f, Mathf.Min(96f, (inner.width * 0.6f - gap * 2f) / 3f));
            var clear = new Rect(inner.xMax - btn, inner.y, btn, inner.height);
            var back = new Rect(clear.x - gap - btn, inner.y, btn, inner.height);
            var hide = new Rect(back.x - gap - btn, inner.y, btn, inner.height);
            var label = new Rect(inner.x, inner.y, Mathf.Max(0f, hide.x - inner.x - gap), inner.height);
            if (Event.current.type == EventType.Repaint)
                GUI.Label(label, new GUIContent(Fit(Loc.F("{0} selected", picked.Count), label.width)), StudioGUI.RowLabel);
            bool prev = GUI.enabled;
            GUI.enabled = prev && shown > 0;
            bool doHide = GUI.Button(hide, new GUIContent(Loc.T("Hide"), Loc.T("Take the selected switches out of your VRChat menu. Bring back puts them back.")), EditorStyles.miniButton);
            GUI.enabled = prev && hidden > 0;
            bool doBack = GUI.Button(back, new GUIContent(Loc.T("Bring back"), Loc.T("Put the selected hidden switches back in your VRChat menu.")), EditorStyles.miniButton);
            GUI.enabled = prev;
            if (shown == 0) StudioGUI.TipOver(hide, Loc.T("Everything selected is already hidden."));
            if (hidden == 0) StudioGUI.TipOver(back, Loc.T("Nothing selected is hidden."));
            bool doClear = GUI.Button(clear, new GUIContent(Loc.T("Clear"), Loc.T("Unselect everything.")), EditorStyles.miniButton);
            if (doHide)
            {
                var list = picked.Where(f => !f.hidden).ToList();
                _picked.Clear();
                RunAction(g => FeatureActions.HideMany(g, list));
            }
            else if (doBack)
            {
                var list = picked.Where(f => f.hidden).ToList();
                _picked.Clear();
                RunAction(g => FeatureActions.BringBackMany(g, list));
            }
            else if (doClear) { _picked.Clear(); _selectMode = false; }
        }

        static string Fit(string text, float width) => StudioGUI.Fit(text, StudioGUI.RowLabel, width);
    }
}

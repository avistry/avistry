using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // The cards below What to fix first: Details in both views, Where the cost is and Deep checks in More options.
    internal sealed partial class PerformanceView
    {
        // Below this width the Android and Format columns drop; one decision from the rect width, so Layout and Repaint agree.
        const float WideAt = 520f;
        const int SimpleTextureRows = 5, GoalRows = 5;
        const float MoreW = 24f;
        static readonly float[] Cols = { 0.34f, 0.14f, 0.19f, 0.14f, 0.19f };
        static readonly float[] NarrowCols = { 0.46f, 0.22f, 0.32f, 0f, 0f };
        static readonly float[] TexCols = { 0.36f, 0.17f, 0.21f, 0.13f, 0.13f };
        static readonly float[] TexColsNarrow = { 0.5f, 0.2f, 0.3f, 0f, 0f };
        static readonly int[] WhatIfCaps = { 0, 2048, 1024, 512 };
        [NonSerialized] ThryTextureMemory.Reading? _thryReading;

        // ---- Details ----

        void DrawDetailsCard()
        {
            int used = 0;
            foreach (var t in _report.textures) if (!t.swapOnly || _includeSwaps) used++;
            StudioGUI.Card(ref _cardDetails, Loc.T("Details"), Loc.F("{0} textures", used));
            HeaderTip("perf-details");
            if (_cardDetails)
            {
                DrawGoalNumbers();
                DrawTextures(used);
            }
            StudioGUI.EndCard();
        }

        // Exactly how much each count must drop to reach the goal, for one platform at a time.
        void DrawGoalNumbers()
        {
            var goal = PerfLimits.Goal;
            StudioGUI.SubHead(Loc.F("Numbers to reach {0}", PerfLimits.RankName(goal)));
            bool androidOk = ShowAndroid || _androidAdvice;
            var cells = new[] { new GUIContent(Loc.T("PC")), new GUIContent(Loc.T("Android"), Loc.T("Only matters if you upload a Quest/Android version.")) };
            _detailPlatform = StudioGUI.Segmented(androidOk ? _detailPlatform : 0, cells, new[] { true, androidOk }, 20f, GUILayout.MaxWidth(180f));
            bool mobile = androidOk && _detailPlatform == 1;
            var gaps = PerfLimits.GoalGaps(_report, mobile, goal);
            if (gaps.Count == 0)
            {
                StudioGUI.CheckRow(StudioGUI.Check.Ok, Loc.F("{0}: done for {1}", mobile ? Loc.T("Android") : Loc.T("PC"), PerfLimits.RankName(goal)));
                return;
            }
            int limit = _showAllGaps ? int.MaxValue : GoalRows;
            for (int i = 0; i < gaps.Count && i < limit; i++)
            {
                // "Name now → goal (cut x)" as two columns; a line without the arrow stays one cell.
                var r = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                if (i % 2 == 1 && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
                int arrow = gaps[i].IndexOf(" → ", StringComparison.Ordinal);
                if (arrow < 0) { GUI.Label(r, gaps[i], s_cell); continue; }
                var left = new Rect(r.x, r.y, r.width * 0.5f, r.height);
                var right = new Rect(left.xMax, r.y, r.width - left.width, r.height);
                GUI.Label(left, new GUIContent(gaps[i].Substring(0, arrow), gaps[i]), s_cell);
                GUI.Label(right, new GUIContent("→ " + gaps[i].Substring(arrow + 3), gaps[i]), s_cell);
            }
            StudioGUI.ShowMore(ref _showAllGaps, gaps.Count - GoalRows, Loc.T("numbers"));
        }

        // Biggest first; five rows, then the rest behind Show more. More options adds Format and Android when there is room.
        void DrawTextures(int used)
        {
            var list = _report.textures;
            StudioGUI.SubHead(Loc.T("Texture memory"));
            if (Event.current.type == EventType.Repaint) _textureY = GUILayoutUtility.GetLastRect().y;
            DrawWhatIf(list);
            DrawThryTextureMemory();

            bool simple = StudioMode.Simple;
            var h = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
            bool wide = !simple && h.width >= WideAt;
            var c = TextureCells(h, wide);
            GUI.Label(c[0], Loc.T("Biggest first"), EditorStyles.miniBoldLabel);
            GUI.Label(c[1], Loc.T("Size"), EditorStyles.miniBoldLabel);
            if (wide) GUI.Label(c[2], Loc.T("Format (PC)"), EditorStyles.miniBoldLabel);
            GUI.Label(wide ? c[3] : c[2], Loc.T("PC"), EditorStyles.miniBoldLabel);
            if (wide) GUI.Label(c[4], Loc.T("Android"), EditorStyles.miniBoldLabel);

            int shown = 0, limit = _showAllTextures ? int.MaxValue : SimpleTextureRows;
            foreach (var t in list)
            {
                if (t.swapOnly && !_includeSwaps) continue;
                if (shown >= limit) break;
                var r = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                if (shown % 2 == 1 && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
                c = TextureCells(r, wide);
                string tip = t.path + (t.swapOnly ? "\n" + Loc.T("Only used by a material swap") : "") + (t.estimated ? "\n" + Loc.T("Rough: no import settings found") : "");
                // One link for the whole name: it selects the picture in the Project window.
                StudioGUI.ObjectName(c[0], t.name + (t.swapOnly ? " *" : ""), t.texture, s_cell, tip);
                GUI.Label(c[1], t.width + "x" + t.height + (t.mips ? "" : " " + Loc.T("no mips")), s_cell);
                if (wide) GUI.Label(c[2], t.pcFormat, s_cell);
                float capped = _whatIfCap > 0 ? PerfTextures.AtCap(t, _whatIfCap, false) : t.pcMb;
                var pcRect = wide ? c[3] : c[2];
                if (capped < t.pcMb - 0.0001f)
                    GUI.Label(pcRect, new GUIContent(t.pcMb.ToString("0.0") + " > " + capped.ToString("0.0") + " MB", Loc.F("Saves {0} MB on PC if capped at {1}.", (t.pcMb - capped).ToString("0.0"), _whatIfCap)), s_cell);
                else GUI.Label(pcRect, t.pcMb.ToString("0.0") + " MB", s_cell);
                if (wide) GUI.Label(c[4], t.mobileMb.ToString("0.0") + " MB", s_cell);
                var tex = t.texture;
                StudioGUI.OverflowButton(new Rect(r.xMax - MoreW, r.y, MoreW, r.height), menu => FillTextureMenu(menu, tex));
                shown++;
            }
            StudioGUI.ShowMore(ref _showAllTextures, used - SimpleTextureRows, Loc.T("textures"));
        }

        void DrawThryTextureMemory()
        {
            if (!ThryTextureMemory.Available) return;
            string scope = Loc.T("Thry estimates texture memory before upload from the current Unity imports. Its scan includes hidden parts and any base-layer material swaps it can read.");
            string text;
            if (_stale || (_thryReading.HasValue && !HasCurrentThryMeasurement))
                text = Loc.T("Updating…");
            else if (_thryReading is ThryTextureMemory.Reading measurement)
                text = Loc.F("{0:0.00} MiB · {1} import target", measurement.bytes / 1048576d, measurement.activeBuildTarget);
            else
                text = Loc.T("Thry could not measure these textures.");
            GUILayout.Label(new GUIContent(ThryTextureMemory.Source, scope), EditorStyles.miniLabel);
            GUILayout.Label(new GUIContent(text, scope), EditorStyles.wordWrappedMiniLabel);
        }

        bool HasCurrentThryMeasurement => !_stale && _report != null && _thryReading.HasValue &&
            _thryReading.Value.activeBuildTarget == EditorUserBuildSettings.activeBuildTarget;

        void RefreshThryTextureMemory() =>
            _thryReading = ThryTextureMemory.TryMeasure(_report.root, out var measurement) ? measurement : null;

        // Edit in Textures finds its part only when the menu opens, so drawing does no lookup per row.
        void FillTextureMenu(GenericMenu menu, Texture tex)
        {
            bool found = FindEditPart(tex, out var part, out var mat);
            StudioGUI.AddItem(menu, Loc.T("Edit in Textures"), found, Loc.T("No part of this avatar uses this texture."),
                () => EditorApplication.delayCall += () => AvistryContext.RequestEditTexture(part, mat, tex));
            StudioGUI.AddItem(menu, Loc.T("Select in Project"), tex != null, Loc.T("This texture is gone."), () =>
            {
                Selection.activeObject = tex;
                EditorGUIUtility.PingObject(tex);
            });
            menu.AddSeparator("");
            string root = Loc.T("What if every texture were") + "/";
            string[] names = { Loc.T("Current"), Loc.F("At most {0}", 2048), Loc.F("At most {0}", 1024), Loc.F("At most {0}", 512) };
            for (int i = 0; i < WhatIfCaps.Length; i++)
            {
                int cap = WhatIfCaps[i];
                menu.AddItem(new GUIContent(root + names[i]), cap == _whatIfCap, () => { _whatIfCap = cap; Repaint(); });
            }
            // Unlike lowering Max Size, this caps only the uploaded copy, so textures other avatars share stay as they are.
            if (_whatIfCap > 0 && CommunityTools.IsReady(CommunityTools.Aao))
            {
                int upload = _whatIfCap;
                var avatar = _root;
                ToolSetup.AddMaxTextureSize(avatar, upload, true, out string code, out string why);
                StudioGUI.AddItem(menu, Loc.F("Cap at upload instead ({0})", CommunityTools.NameOf(CommunityTools.Aao)) + "…", code == "planned", why,
                    () => EditorApplication.delayCall += () => CapAtUpload(avatar, upload));
            }
        }

        // Read-only: shows what texture memory would be if every Max Size were lowered. Applying stays manual.
        void DrawWhatIf(List<PerfTexture> list)
        {
            if (_whatIfCap <= 0) return;
            var w = PerfTextures.Simulate(list, _includeSwaps, _whatIfCap);
            var rank = PerfLimits.RankOf(PerfMetric.TextureMemory, w.pcAfter, false);
            var goal = PerfLimits.Goal;
            string met = rank <= goal
                ? Loc.F("That meets your goal of {0} for texture memory.", PerfLimits.RankName(goal))
                : Loc.F("Still over your goal of {0}: it needs {1} MB or less.", PerfLimits.RankName(goal), PerfLimits.Of(PerfMetric.TextureMemory, false)[(int)goal].ToString("0.#"));
            string tip = Loc.F("Capping at {0} takes texture memory from {1} MB to {2} MB on PC ({3} for texture memory alone; your avatar's rank also depends on the other counts).", _whatIfCap, w.pcBefore.ToString("0"), w.pcAfter.ToString("0"), PerfLimits.RankName(rank))
                + "\n" + met;
            if (StudioMode.Advanced || _androidFirst)
            {
                var mrank = PerfLimits.RankOf(PerfMetric.TextureMemory, w.mobileAfter, true);
                tip += "\n" + Loc.F("On Android: {0} MB to {1} MB ({2} for texture memory alone).", w.mobileBefore.ToString("0"), w.mobileAfter.ToString("0"), PerfLimits.RankName(mrank));
            }
            if (w.changed == 0) tip += "\n" + Loc.T("No texture is bigger than this, so nothing would change.");
            if (StudioGUI.Banner(StudioGUI.BannerKind.Info, Loc.F("Capped at {0}: {1} MB → {2} MB on PC", _whatIfCap, w.pcBefore.ToString("0"), w.pcAfter.ToString("0")), Loc.T("Clear"), null, tip))
                _whatIfCap = 0;
        }

        bool FindEditPart(Texture tex, out Renderer part, out Material mat)
        {
            part = null; mat = null;
            if (tex == null || _root == null) return false;
            _editParts ??= new Dictionary<Texture, KeyValuePair<Renderer, Material>>();
            if (!_editParts.TryGetValue(tex, out var hit))
            {
                foreach (var r in AvistryContext.FindPartsUsing(_root.transform, tex))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null || m.shader == null) continue;
                        foreach (var prop in m.GetTexturePropertyNames())
                            if (m.GetTexture(prop) == tex) { hit = new KeyValuePair<Renderer, Material>(r, m); break; }
                        if (hit.Key != null) break;
                    }
                    if (hit.Key != null) break;
                }
                _editParts[tex] = hit;
            }
            part = hit.Key; mat = hit.Value;
            return part != null && mat != null;
        }

        static Rect[] TextureCells(Rect r, bool wide)
        {
            var cols = wide ? TexCols : TexColsNarrow;
            float total = Mathf.Max(0f, r.width - MoreW);
            var cells = new Rect[cols.Length];
            float x = r.x;
            for (int i = 0; i < cols.Length; i++) { float w = total * cols[i]; cells[i] = new Rect(x, r.y, w, r.height); x += w; }
            return cells;
        }

        // ---- Deep checks (More options): where the cost is, then the counts ----

        // The card has no (i) cell; the glossary tip is the header tooltip instead.
        static void HeaderTip(string learnId)
        {
            string tip = Glossary.Get(learnId)?.tip;
            if (!string.IsNullOrEmpty(tip)) GUI.Label(GUILayoutUtility.GetLastRect(), new GUIContent(string.Empty, tip), GUIStyle.none);
        }

        void DrawCostRows()
        {
            var pbs = _report.physBones;
            var extra = new List<Component>();
            foreach (var a in _report.ComponentsOf(PerfMetric.Animators)) if (a != null && a.gameObject != _root) extra.Add(a);
            {
                if (_report.parts.Count > 0)
                {
                    StudioGUI.SubHead(Loc.T("Heaviest parts"));
                    DrawPartRows(8, ref _costPartsAll);
                }
                if (pbs.Count > 0)
                {
                    StudioGUI.SubHead(Loc.T("Most expensive PhysBones"));
                    for (int i = 0; i < pbs.Count && i < 8; i++)
                    {
                        var pb = pbs[i];
                        if (pb.component == null) continue;
                        var r = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                        if (i % 2 == 1 && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
                        StudioGUI.ObjectName(new Rect(r.x, r.y, r.width * 0.5f, r.height), pb.component.name, pb.component.gameObject, s_cell,
                            Loc.T("Sorted by affected transforms times colliders. Click a name to select it."));
                        GUI.Label(new Rect(r.x + r.width * 0.5f, r.y, r.width * 0.5f, r.height), Loc.F("{0} transforms x {1} colliders = {2} checks", pb.transforms, pb.colliders, pb.Checks), s_cell);
                    }
                }
                if (extra.Count > 0)
                {
                    StudioGUI.SubHead(Loc.T("Animators besides the avatar's own"));
                    for (int i = 0; i < extra.Count && i < 8; i++)
                    {
                        var r = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
                        StudioGUI.ObjectName(r, extra[i].name, extra[i].gameObject, s_cell, null);
                    }
                }
            }
        }

        void DrawDeepCard()
        {
            StudioGUI.Card(ref _cardDeep, Loc.T("Deep checks"));
            HeaderTip("perf-deep");
            if (_cardDeep)
            {
                DrawCostRows();
                // The three notes about how counting works are one tooltip, and the (i) when the glossary has it.
                StudioGUI.HintLine(Loc.F("Based on VRChat's published limits ({0}). The real rank can change a little after upload.", PerfLimits.TableDate),
                    Loc.T("On PC, switched-off objects still count. Meshes, material slots, skinned meshes, bones, triangles and texture memory over the Poor limit make VRChat show a fallback avatar; other stats only lose the extra parts.")
                    + "\n" + Loc.T("On Android, Poor and Very Poor avatars are hidden by default, and PhysBones, contacts and constraints over the limits are removed. Greyed counts are removed on Android and do not count there.")
                    + "\n" + Loc.T("PhysBone transforms and collision checks are estimates from the component settings; constraint depth is not measured."));
                StudioGUI.SubHead(Loc.T("Counts by platform"));
                DrawCounts();
                StudioGUI.SubHead(Loc.T("Animator"));
                DrawAnimator();
            }
            StudioGUI.EndCard();
        }

        void DrawCounts()
        {
            _rankProblemsOnly = EditorGUILayout.ToggleLeft(Loc.T("Show only problems"), _rankProblemsOnly);
            var h = GUILayoutUtility.GetRect(0, 18, GUILayout.ExpandWidth(true));
            bool wide = h.width >= WideAt;
            var cells = Split(h, wide);
            GUI.Label(cells[0], Loc.T("What is counted"), EditorStyles.miniBoldLabel);
            GUI.Label(Join(cells[1], cells[2]), Loc.T("PC"), EditorStyles.miniBoldLabel);
            if (wide) GUI.Label(Join(cells[3], cells[4]), Loc.T("Android"), EditorStyles.miniBoldLabel);
            int row = 0;
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                if (_rankProblemsOnly && _report.RankOf(m, false) <= PerfRank.Good && _report.RankOf(m, true) <= PerfRank.Good) continue;
                DrawMetricRow(m, row++, wide);
            }
        }

        static Rect[] Split(Rect r, bool wide)
        {
            var cols = wide ? Cols : NarrowCols;
            float total = Mathf.Max(0f, r.width - MoreW);
            var cells = new Rect[cols.Length];
            float x = r.x;
            for (int i = 0; i < cols.Length; i++) { float w = total * cols[i]; cells[i] = new Rect(x, r.y, w, r.height); x += w; }
            return cells;
        }

        static Rect Join(Rect a, Rect b) => new Rect(a.x, a.y, a.width + b.width, a.height);

        static Rect Pad(Rect r) => new Rect(r.x + 2, r.y, r.width - 6, r.height);

        void DrawMetricRow(PerfMetric m, int index, bool wide)
        {
            var r = GUILayoutUtility.GetRect(0, 20, GUILayout.ExpandWidth(true));
            if (index % 2 == 1 && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, StudioGUI.RowAlt);
            var c = Split(r, wide);
            bool blocking = PerfLimits.Blocking(m);
            var nameRect = c[0];
            // The change since the starting point sits at the right end of the name cell.
            var baseline = Baseline();
            float delta = baseline != null ? baseline.Delta(_report, m, false) : 0f;
            if (Mathf.Abs(delta) >= 0.05f && nameRect.width - 50 >= 40)
            {
                nameRect.width -= 50;
                var dr = new Rect(nameRect.xMax + 2, r.y, 48, r.height);
                var prev = GUI.contentColor;
                GUI.contentColor = delta > 0 ? StudioGUI.Danger : StudioGUI.Good;
                GUI.Label(dr, new GUIContent(Signed(m, delta), Loc.F("Since {0}", baseline.when.ToString("HH:mm"))), s_cell);
                GUI.contentColor = prev;
            }
            GUI.Label(nameRect, new GUIContent(PerfLimits.Name(m), blocking ? Loc.T("Over the Poor limit on PC, VRChat shows a fallback avatar") : null), s_cell);
            var rank = _report.RankOf(m, false);
            Chip(Pad(c[1]), rank, PerfLimits.Format(m, _report.Value(m, false)));
            if (rank > PerfRank.Excellent)
            {
                float cut = PerfLimits.ToNextRank(m, _report.Value(m, false), false, out var next);
                if (cut > 0 && !PerfLimits.IsFlag(m) && m != PerfMetric.BoundsSize)
                    GUI.Label(Pad(c[1]), new GUIContent(string.Empty, Loc.F("Cut {0} to reach {1}.", PerfLimits.Format(m, cut), PerfLimits.RankName(next))), GUIStyle.none);
            }
            GUI.Label(c[2], PerfLimits.LimitsText(m, false), s_cell);
            if (wide)
            {
                if (PerfLimits.RemovedOnAndroid(m))
                {
                    var g = Pad(c[3]);
                    g.height = Mathf.Min(g.height, 18); g.y += 1;
                    StudioGUI.DrawRoundedBox(g, new Color(0.5f, 0.5f, 0.5f, 0.55f), Color.clear, 4f);
                    GUI.Label(g, new GUIContent(Loc.T("removed"), Loc.T("VRChat removes this on Android, so it does not count there.")), s_chip);
                }
                else
                {
                    Chip(Pad(c[3]), _report.RankOf(m, true), PerfLimits.Format(m, _report.Value(m, true)),
                        PerfAndroid.KeptByQuestTools(_report, m) ? Loc.T("After VRCQuestTools: counts only what its converter keeps when you upload for Android.") : null);
                    GUI.Label(c[4], PerfLimits.LimitsText(m, true), s_cell);
                }
            }
            var rep = _report;
            int selectable = rep.ComponentsOf(m).Count;
            StudioGUI.OverflowButton(new Rect(r.xMax - MoreW, r.y, MoreW, r.height), selectable == 0 ? null : (Action<GenericMenu>)(menu =>
                menu.AddItem(new GUIContent(Loc.F("Select ({0})", selectable), Loc.T("Selects these in the Hierarchy so you can find them. Nothing is changed.")), false, () => rep.SelectComponents(m))));
        }

        // The animator numbers, then the speed guess as one line and a way to the full checks.
        void DrawAnimator()
        {
            var a = _report.animator;
            if (!a.found)
            {
                StudioGUI.HintLine(Loc.T("Nothing to measure yet. This is normal if your avatar has no switches or animations."));
                return;
            }
            StudioGUI.HintLine(Loc.F("Measured: {0}. Rough guidance, not rules.", a.source),
                Loc.T("This runs your switches behind the scenes. These numbers only matter if your avatar feels slow or your menu stops working.") + "\n" +
                Loc.F("Measured: {0}. Comparison numbers come from avatars we looked at; they are rough guidance, not rules. Hover a row to see what it means.", a.source));

            Row(Loc.T("Layers"), a.layers.ToString(), Bucket(a.layers, 35, 77), Loc.T("Typical: half have 35 or fewer, 9 in 10 have 77 or fewer. Each layer costs time every frame."));
            Row(Loc.T("Steps (states)"), a.states.ToString(), PerfRank.Excellent, null);
            Row(Loc.T("Shortcut jumps (Any State transitions)"), a.anyStateTransitions.ToString(), Bucket(a.anyStateTransitions, 26, 65), Loc.T("Typical: half have 26 or fewer, 9 in 10 have 65 or fewer."));
            Row(Loc.T("Write Defaults (animation setting)"), a.WdMixed ? Loc.F("mixed ({0} on, {1} off)", a.wdOn, a.wdOff) : a.wdOff > 0 ? Loc.T("all off") : Loc.T("all on"),
                a.WdMixed ? PerfRank.Poor : a.wdOff > 0 ? PerfRank.Medium : PerfRank.Excellent,
                Loc.T("Mixed values are what VRChat advises against. Off adds about 50% to layer cost in the benchmark."));
            Row(Loc.T("Simple switches (one layer each)"), a.toggleLayers.ToString(), a.toggleLayers >= 8 ? PerfRank.Medium : PerfRank.Excellent,
                (a.toggleLayerNames.Count > 0 ? Loc.F("Simple switch layers: {0}", string.Join(", ", a.toggleLayerNames) + (a.toggleLayers > a.toggleLayerNames.Count ? ", ..." : "")) + "\n" : "")
                + Loc.T("One Bool, two states. Could become one direct blend tree (about 75% cheaper in the benchmark)."));
            Row(Loc.T("Empty states"), a.emptyStates.ToString(), a.emptyStates > 0 ? PerfRank.Medium : PerfRank.Excellent, Loc.T("States with no animation, often left by generators."));
            Row(Loc.T("Extra scripts on steps (state behaviours)"), a.behavioursAnywhere ? Loc.T("present") : Loc.T("none"), PerfRank.Excellent, Loc.T("Any behaviour adds about 50% to layer cost in the benchmark; the default Action and Gesture layers have some."));
            Row(Loc.T("Values the animator uses (parameters)"), a.parameters.ToString(), PerfRank.Excellent, null);
            if (a.hasExpressionParameters)
                Row(Loc.T("Menu memory used (of 256)"), a.syncedBits + " / 256", a.syncedBits > 256 ? PerfRank.VeryPoor : a.syncedBits > 200 ? PerfRank.Poor : a.syncedBits > 128 ? PerfRank.Medium : PerfRank.Excellent,
                    Loc.F("{0} parameters in the menu list.", a.exprParameters) + " " + StudioGUI.MenuMemoryTip);

            var sb = new System.Text.StringBuilder();
            sb.Append(Loc.T("Rough and relative. Built from community benchmark numbers measured on one fast computer, so use it to compare ideas, not to predict your frame rate. It does not change the rank. Large animators cost more than this adds up to, because the cost grows faster than the layer count."));
            foreach (var p in _report.estimate) sb.Append('\n').Append(p.label).Append(": ").Append(p.ms.ToString("0.000")).Append(" ms (").Append(p.formula).Append(')');
            sb.Append('\n').Append(Loc.T("Left out: real GPU time, shaders, overdraw, particles and lights."));
            using (new EditorGUILayout.HorizontalScope())
            {
                StudioGUI.HintLine(Loc.F("Speed guess: {0} ms", _report.estimateMs.ToString("0.00")), sb.ToString());
                if (GUILayout.Button(Loc.T("Open Checks"), EditorStyles.linkLabel, GUILayout.ExpandWidth(false)))
                    _host?.Navigate(AvistryContext.Features, "Checks");
                EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);
            }
        }

        static PerfRank Bucket(int v, int median, int p90) => v <= median ? PerfRank.Excellent : v <= p90 ? PerfRank.Medium : PerfRank.Poor;

        static void Row(string label, string value, PerfRank tone, string note)
        {
            var r = GUILayoutUtility.GetRect(0, 20, GUILayout.ExpandWidth(true));
            var tip = string.IsNullOrEmpty(note) ? null : note;
            GUI.Label(new Rect(r.x, r.y, r.width * 0.5f, r.height), new GUIContent(StudioGUI.Fit(label, s_cell, r.width * 0.5f), tip ?? label), s_cell);
            var chip = new Rect(r.x + r.width * 0.5f, r.y, Mathf.Min(170, r.width * 0.45f), r.height);
            Chip(chip, tone, value);
            GUI.Label(chip, new GUIContent("", tip));
        }
    }
}

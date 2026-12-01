using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Avistry.Textures
{
    // Record by snapshot diff: take a snapshot, let the user change the avatar, then turn the differences into targets
    // (after = on, before = off) and put everything back. Material values are only recorded on Avistry's editable copies.
    internal static class ToggleRecorder
    {
        sealed class MatSnap
        {
            internal Shader shader;
            internal Dictionary<string, Vector4> values = new Dictionary<string, Vector4>();
            internal Dictionary<string, ShaderPropertyType> types = new Dictionary<string, ShaderPropertyType>();
        }

        sealed class Snapshot
        {
            internal Transform root;
            internal Dictionary<GameObject, bool> active = new Dictionary<GameObject, bool>();
            internal Dictionary<Transform, Vector3> scale = new Dictionary<Transform, Vector3>();
            internal Dictionary<SkinnedMeshRenderer, float[]> weights = new Dictionary<SkinnedMeshRenderer, float[]>();
            internal Dictionary<Renderer, Material[]> materials = new Dictionary<Renderer, Material[]>();
            internal Dictionary<Material, MatSnap> values = new Dictionary<Material, MatSnap>();
            internal List<(Renderer renderer, int slot)> chosen = new List<(Renderer, int)>();
        }

        internal sealed class Report
        {
            internal List<string> summary = new List<string>();
            internal List<string> notRecorded = new List<string>();
        }

        static Snapshot s_snap;

        internal static bool Active => s_snap != null;

        [InitializeOnLoadMethod]
        static void Hook()
        {
            EditorApplication.playModeStateChanged += _ => Cancel();
            AssemblyReloadEvents.beforeAssemblyReload += Cancel;
        }
        internal static Transform Root => s_snap?.root;

        // `slots` are the material slots whose values should be recorded. They become editable copies first.
        internal static string Start(Transform root, IEnumerable<(Renderer renderer, int slot)> slots, List<string> notes)
        {
            if (Active) return Loc.T("Already recording.");
            if (root == null) return Loc.T("No avatar is selected.");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(Loc.T("Start recording"));
            var snap = new Snapshot { root = root };
            try
            {
                foreach (var (r, slot) in slots.Distinct())
                {
                    var copy = ToggleMaterials.EnsureCopy(r, slot, out string error);
                    if (copy == null) return error;
                    if (error != null) notes.Add(error);
                    snap.chosen.Add((r, slot));
                }
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    snap.active[t.gameObject] = t.gameObject.activeSelf;
                    snap.scale[t] = t.localScale;
                }
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    snap.materials[r] = mats;
                    if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
                    {
                        var w = new float[smr.sharedMesh.blendShapeCount];
                        for (int i = 0; i < w.Length; i++) w[i] = smr.GetBlendShapeWeight(i);
                        snap.weights[smr] = w;
                    }
                    foreach (var m in mats) if (m != null && !snap.values.ContainsKey(m)) snap.values[m] = Read(m);
                }
            }
            finally { Undo.CollapseUndoOperations(group); }
            s_snap = snap;
            return null;
        }

        static MatSnap Read(Material m)
        {
            var ms = new MatSnap { shader = m.shader };
            var sh = m.shader;
            for (int i = 0, n = sh.GetPropertyCount(); i < n; i++)
            {
                string name = sh.GetPropertyName(i);
                var type = sh.GetPropertyType(i);
                if (type == ShaderPropertyType.Texture) continue;
                ms.types[name] = type;
                ms.values[name] = type == ShaderPropertyType.Color ? (Vector4)m.GetColor(name) : type == ShaderPropertyType.Vector ? m.GetVector(name) : new Vector4(m.GetFloat(name), 0, 0, 0);
            }
            return ms;
        }

        internal static void Cancel()
        {
            if (!Active) return;
            Restore(s_snap, Loc.T("Cancel recording"));
            s_snap = null;
        }

        // Fills `spec.targets` with what changed since Start, then restores the avatar.
        internal static Report Stop(ToggleSpec spec)
        {
            var report = new Report();
            if (!Active) return report;
            var snap = s_snap;
            s_snap = null;
            var t = spec.targets;

            foreach (var kv in snap.active)
                if (kv.Key != null && kv.Key.activeSelf != kv.Value && kv.Key.transform != snap.root)
                {
                    t.objects.RemoveAll(o => o.go == kv.Key);
                    t.objects.Add(new ObjectTarget { go = kv.Key, shownWhenOn = kv.Key.activeSelf });
                    report.summary.Add(kv.Key.activeSelf ? Loc.F("{0}: shown", kv.Key.name) : Loc.F("{0}: hidden", kv.Key.name));
                }
            foreach (var kv in snap.scale)
                if (kv.Key != null && (kv.Key.localScale - kv.Value).sqrMagnitude > 1e-8f)
                {
                    t.scales.RemoveAll(x => x.target == kv.Key);
                    t.scales.Add(new ScaleTarget { target = kv.Key, off = kv.Value, on = kv.Key.localScale });
                    report.summary.Add(Loc.F("{0}: size changed", kv.Key.name));
                }
            foreach (var kv in snap.weights)
            {
                var smr = kv.Key;
                if (smr == null || smr.sharedMesh == null) continue;
                for (int i = 0; i < kv.Value.Length && i < smr.sharedMesh.blendShapeCount; i++)
                {
                    float now = smr.GetBlendShapeWeight(i);
                    if (Mathf.Abs(now - kv.Value[i]) < 0.01f) continue;
                    string shape = smr.sharedMesh.GetBlendShapeName(i);
                    t.shapes.RemoveAll(x => x.renderer == smr && x.shape == shape);
                    t.shapes.Add(new ShapeTarget { renderer = smr, shape = shape, off = kv.Value[i], on = now });
                    report.summary.Add(Loc.F("{0}: shape {1} from {2} to {3}", smr.name, shape, Mathf.Round(kv.Value[i]), Mathf.Round(now)));
                }
            }
            foreach (var kv in snap.materials)
            {
                var r = kv.Key;
                if (r == null) continue;
                var now = r.sharedMaterials;
                for (int i = 0; i < now.Length && i < kv.Value.Length; i++)
                    if (now[i] != kv.Value[i] && now[i] != null && kv.Value[i] != null)
                    {
                        t.swaps.RemoveAll(x => x.renderer == r && x.slot == i);
                        t.swaps.Add(new SwapTarget { renderer = r, slot = i, off = kv.Value[i], on = now[i] });
                        report.summary.Add(Loc.F("{0}: material swapped", r.name));
                    }
            }

            var recordable = new HashSet<Material>();
            foreach (var (r, slot) in snap.chosen)
            {
                t.values.RemoveAll(x => x.renderer == r && x.slot == slot);
                var m = slot < snap.materials[r].Length ? snap.materials[r][slot] : null;
                if (m == null || !snap.values.TryGetValue(m, out var before)) continue;
                recordable.Add(m);
                foreach (var kv in before.values)
                {
                    var type = before.types[kv.Key];
                    Vector4 now = type == ShaderPropertyType.Color ? (Vector4)m.GetColor(kv.Key) : type == ShaderPropertyType.Vector ? m.GetVector(kv.Key) : new Vector4(m.GetFloat(kv.Key), 0, 0, 0);
                    if ((now - kv.Value).sqrMagnitude < 1e-8f) continue;
                    if (type == ShaderPropertyType.Color)
                        t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = kv.Key, isColor = true, offColor = kv.Value, onColor = now, label = kv.Key });
                    else if (type == ShaderPropertyType.Vector)
                        for (int c = 0; c < 4; c++)
                        {
                            if (Mathf.Abs(now[c] - kv.Value[c]) < 1e-5f) continue;
                            t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = kv.Key, component = "xyzw"[c].ToString(), offValue = kv.Value[c], onValue = now[c], label = kv.Key });
                        }
                    else t.values.Add(new MaterialValueTarget { renderer = r, slot = slot, property = kv.Key, offValue = kv.Value.x, onValue = now.x, label = kv.Key });
                    report.summary.Add(Loc.F("{0}: {1} changed", m.name, kv.Key));
                }
            }
            foreach (var kv in snap.values)
            {
                if (kv.Key == null || recordable.Contains(kv.Key)) continue;
                if (Changed(kv.Key, kv.Value)) report.notRecorded.Add(kv.Key.name);
            }

            Restore(snap, Loc.T("Stop recording"));
            return report;
        }

        static bool Changed(Material m, MatSnap before)
        {
            foreach (var kv in before.values)
            {
                var type = before.types[kv.Key];
                var now = type == ShaderPropertyType.Color ? (Vector4)m.GetColor(kv.Key) : type == ShaderPropertyType.Vector ? m.GetVector(kv.Key) : new Vector4(m.GetFloat(kv.Key), 0, 0, 0);
                if ((now - kv.Value).sqrMagnitude > 1e-8f) return true;
            }
            return false;
        }

        static void Restore(Snapshot snap, string undoName)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(undoName);
            foreach (var kv in snap.active)
                if (kv.Key != null && kv.Key.activeSelf != kv.Value) { Undo.RecordObject(kv.Key, undoName); kv.Key.SetActive(kv.Value); }
            foreach (var kv in snap.scale)
                if (kv.Key != null && kv.Key.localScale != kv.Value) { Undo.RecordObject(kv.Key, undoName); kv.Key.localScale = kv.Value; }
            foreach (var kv in snap.weights)
            {
                var smr = kv.Key;
                if (smr == null || smr.sharedMesh == null) continue;
                bool recorded = false;
                for (int i = 0; i < kv.Value.Length && i < smr.sharedMesh.blendShapeCount; i++)
                {
                    if (Mathf.Approximately(smr.GetBlendShapeWeight(i), kv.Value[i])) continue;
                    if (!recorded) { Undo.RecordObject(smr, undoName); recorded = true; }
                    smr.SetBlendShapeWeight(i, kv.Value[i]);
                }
            }
            foreach (var kv in snap.materials)
                if (kv.Key != null && !kv.Key.sharedMaterials.SequenceEqual(kv.Value)) { Undo.RecordObject(kv.Key, undoName); kv.Key.sharedMaterials = kv.Value; }
            foreach (var kv in snap.values)
            {
                var m = kv.Key;
                if (m == null || !Changed(m, kv.Value)) continue;
                Undo.RecordObject(m, undoName);
                foreach (var p in kv.Value.values)
                {
                    var type = kv.Value.types[p.Key];
                    if (type == ShaderPropertyType.Color) m.SetColor(p.Key, p.Value);
                    else if (type == ShaderPropertyType.Vector) m.SetVector(p.Key, p.Value);
                    else m.SetFloat(p.Key, p.Value.x);
                }
                EditorUtility.SetDirty(m);
            }
            Undo.CollapseUndoOperations(group);
        }
    }
}

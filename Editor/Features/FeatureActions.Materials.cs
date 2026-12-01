using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // Material side of Remove completely and the "Fix sliders" action (plan 7.4.1, 7.4.2, 5.2). Poiyomi order:
    // unlock the editable copy, clear the marks, set the resting look, lock again only if it was locked.
    internal static partial class FeatureActions
    {
        const string Rule = "Hidden/Locked/";

        sealed class MatJob
        {
            internal Material material;
            internal bool poi, locked, lil;
            internal string skipAll;
            internal HashSet<string> clear = new HashSet<string>();
            internal Dictionary<string, float[]> resting = new Dictionary<string, float[]>(); // property -> r,g,b,a or x,y,z,w (NaN = unknown)
            internal List<string> skipped = new List<string>();
        }

        static List<MatJob> PlanMaterials(FeatureGraph g, Feature f)
        {
            var jobs = new Dictionary<Material, MatJob>();
            bool unsure = g.hasComponents || g.coverage.Count > 0;
            foreach (var b in f.bindings)
            {
                if (b.kind != BindingKind.MaterialProperty) continue;
                foreach (var h in b.materials)
                {
                    var m = h.material;
                    if (m == null) continue;
                    if (!jobs.TryGetValue(m, out var job)) jobs[m] = job = NewJob(g, m, unsure);
                    if (job.skipAll != null) continue;
                    string note = null;
                    if (b.suffix.Length > 0) note = Loc.F("{0} uses a renamed copy of the setting, so it was left as it is.", b.baseProperty);
                    else if (UsedElsewhere(g, f, m, b.baseProperty)) note = Loc.F("{0} is still animated by another switch, so it was left as it is.", b.baseProperty);
                    if (note != null) { if (!job.skipped.Contains(note)) job.skipped.Add(note); continue; }
                    job.clear.Add(b.baseProperty);
                    AddResting(job, f, b);
                }
            }
            return jobs.Values.Where(j => j.clear.Count > 0 || j.skipped.Count > 0 || j.skipAll != null).ToList();
        }

        static MatJob NewJob(FeatureGraph g, Material m, bool unsure)
        {
            var family = ShaderProfiles.Detect(m.shader);
            var job = new MatJob { material = m, poi = family == ShaderFamily.Poiyomi, lil = family == ShaderFamily.LilToon };
            job.locked = job.poi && MaterialWriter.IsPoiyomiLocked(m);
            if (unsure) job.skipAll = Loc.T("We cannot prove no other animation uses this. The mark stays.");
            else if (job.locked && (m.shader == null || m.shader.name.Contains("InternalErrorShader")))
                job.skipAll = Loc.T("This material is locked but its shader file is missing. Unlock or re-lock it in Poiyomi first.");
            else if (SharedOutside(g.root, m)) job.skipAll = Loc.T("This material is also used outside this avatar, so it was left as it was.");
            return job;
        }

        static bool SharedOutside(Transform root, Material m)
        {
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if (EditorUtility.IsPersistent(r) || r.transform.IsChildOf(root)) continue;
                if (r.sharedMaterials.Contains(m)) return true;
            }
            return false;
        }

        static bool UsedElsewhere(FeatureGraph g, Feature f, Material m, string property)
        {
            foreach (var kv in g.renderUses)
                foreach (var use in kv.Value)
                {
                    if (use.feature == f || use.binding.baseProperty != property) continue;
                    foreach (var h in use.binding.materials) if (h.material == m) return true;
                }
            return false;
        }

        // What the property reads in the layer's default state, which is how the avatar looks before any switch is used.
        static void AddResting(MatJob job, Feature f, Binding b)
        {
            string rest = b.property.StartsWith("material.", StringComparison.Ordinal) ? b.property.Substring(9) : b.property;
            string comp = rest.Length > b.baseProperty.Length ? rest.Substring(b.baseProperty.Length).TrimStart('.') : "";
            int at = comp.Length == 0 ? 0 : "rgbaxyzw".IndexOf(comp[0]) % 4;
            if (at < 0) return;
            float? v = RestingValue(f, b);
            if (v == null) return;
            if (!job.resting.TryGetValue(b.baseProperty, out var arr)) job.resting[b.baseProperty] = arr = new[] { float.NaN, float.NaN, float.NaN, float.NaN };
            arr[at] = v.Value;
        }

        static float? RestingValue(Feature f, Binding b)
        {
            foreach (var ln in f.layers)
            {
                if (ln.feature != f || ln.controller.controller == null) continue;
                var layers = ln.controller.controller.layers;
                if (ln.index >= layers.Length) continue;
                var clip = layers[ln.index].stateMachine.defaultState?.motion as AnimationClip;
                if (clip == null) continue;
                var oc = ln.controller.overrideController;
                if (oc != null && oc[clip] != null) clip = oc[clip];
                foreach (var cb in AnimationUtility.GetCurveBindings(clip))
                {
                    if (cb.path != b.path || cb.propertyName != b.property || cb.type != b.type) continue;
                    var curve = AnimationUtility.GetEditorCurve(clip, cb);
                    if (curve != null && curve.length > 0) return curve.Evaluate(0f);
                }
            }
            return null;
        }

        static void ApplyResting(Material m, MatJob job)
        {
            foreach (var kv in job.resting)
            {
                int index = m.shader.FindPropertyIndex(kv.Key);
                if (index < 0) continue;
                var v = kv.Value;
                switch (m.shader.GetPropertyType(index))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        var c = m.GetColor(kv.Key);
                        for (int i = 0; i < 4; i++) if (!float.IsNaN(v[i])) c[i] = v[i];
                        m.SetColor(kv.Key, c);
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        var vec = m.GetVector(kv.Key);
                        for (int i = 0; i < 4; i++) if (!float.IsNaN(v[i])) vec[i] = v[i];
                        m.SetVector(kv.Key, vec);
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        if (!float.IsNaN(v[0])) m.SetFloat(kv.Key, v[0]);
                        break;
                }
            }
        }

        static void ApplyMaterials(FeatureGraph g, List<MatJob> jobs, string undo, List<string> notes)
        {
            foreach (var job in jobs)
            {
                string name = job.material.name;
                if (job.skipAll != null) { notes.Add(name + ": " + job.skipAll); continue; }
                foreach (var s in job.skipped) notes.Add(name + ": " + s);
                if (job.clear.Count == 0) continue;
                var copy = EditableCopy(g.root, job.material, out string err);
                if (copy == null) { notes.Add(name + ": " + err); continue; }
                bool locked = job.poi && MaterialWriter.IsPoiyomiLocked(copy);
                if (locked) Undo.RecordObject(copy, undo);
                if (locked && !MaterialWriter.UnlockPoiyomi(new[] { copy })) { notes.Add(name + ": " + Loc.T("could not be unlocked, so its marks and look were left as they were.")); continue; }
                Undo.RecordObject(copy, undo);
                if (job.poi)
                    foreach (var p in job.clear)
                        if (PoiyomiAnimationSettings.IsMarked(copy, p)) PoiyomiAnimationSettings.ClearMark(copy, new PoiyomiAnimationSettings.Setting(p, p, false));
                ApplyResting(copy, job);
                if (job.lil) MaterialWriter.AfterLilToonEdit(new[] { copy });
                EditorUtility.SetDirty(copy);
                if (locked) Relock(g, copy, job.material, notes);
                AssetDatabase.SaveAssetIfDirty(copy);
            }
        }

        // Locks again only when nothing left on the material would break; leaving it unlocked is safe for upload.
        static void Relock(FeatureGraph g, Material copy, Material original, List<string> notes)
        {
            bool breaks = g.renderUses.Values.SelectMany(l => l).Any(u => u.binding.materials.Any(h => h.material == original && h.state == HitState.BreaksOnLock));
            if (breaks) { notes.Add(copy.name + ": " + Loc.T("left unlocked because another switch would stop working if it were locked.")); return; }
            if (!MaterialWriter.LockPoiyomi(new[] { copy }) || copy.shader == null || !copy.shader.name.StartsWith(Rule, StringComparison.Ordinal))
                notes.Add(copy.name + ": " + Loc.T("could not be locked again. Lock it in Poiyomi before you upload."));
        }

        // The material itself when it is already an Avistry copy, otherwise a new copy put on every part that used it.
        static Material EditableCopy(Transform root, Material m, out string err)
        {
            err = "";
            if (Exporter.IsToolCopy(m)) return m;
            var users = TargetResolver.FindMaterialUsers(root, m);
            if (users.Count == 0) { err = Loc.T("it is not on any part of this avatar."); return null; }
            string path = Exporter.CopyMaterial(m, users, () => true);
            var copy = path == null ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
            if (copy == null) err = Loc.T("the editable copy could not be made.");
            return copy;
        }

        // ---- Fix sliders --------------------------------------------------------------------------------------

        internal static HashSet<string> BrokenProperties(FeatureGraph g, Material m)
        {
            var props = new HashSet<string>();
            foreach (var kv in g.renderUses)
                foreach (var use in kv.Value)
                {
                    var b = use.binding;
                    if (b.kind != BindingKind.MaterialProperty || b.suffix.Length > 0) continue;
                    foreach (var h in b.materials) if (h.material == m && h.state != HitState.Works) props.Add(b.baseProperty);
                }
            return props;
        }

        internal static Result FixSliders(FeatureGraph g, Material m)
        {
            if (g == null || m == null) return Fail(Loc.T("No material."));
            if (ShaderProfiles.Detect(m.shader) != ShaderFamily.Poiyomi) return Fail(Loc.T("Only Poiyomi materials need this."));
            var props = BrokenProperties(g, m);
            if (props.Count == 0) return Fail(Loc.T("Nothing to fix on this material."));
            bool wasLocked = MaterialWriter.IsPoiyomiLocked(m);
            if (wasLocked && (m.shader == null || m.shader.name.Contains("InternalErrorShader")))
                return Fail(Loc.T("This material is locked but its shader file is missing. Unlock or re-lock it in Poiyomi first."));

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(Loc.F("Avistry marks {0} as animated on an editable copy of '{1}'.", string.Join(", ", props.OrderBy(p => p).Take(6)), m.name));
            sb.AppendLine(Exporter.IsToolCopy(m) ? Loc.T("This material is already an Avistry copy, so it is changed in place.") : Loc.T("The copy goes on the parts that use it. Ctrl+Z puts the original back."));
            if (wasLocked) sb.AppendLine(Loc.T("It is unlocked first and locked again. Locking makes shader files that Undo cannot remove."));
            if (!StudioDialog.Ask(Loc.T("Fix animated settings"), sb.ToString().TrimEnd(), Loc.T("Fix them"), Loc.T("Cancel"))) return Cancelled();

            string undo = Loc.F("Fix sliders on {0}", m.name);
            int group = BeginGroup(undo);
            var notes = new List<string>();
            var copy = EditableCopy(g.root, m, out string err);
            if (copy == null) { Undo.CollapseUndoOperations(group); return Fail(Loc.F("Could not make a copy: {0}", err)); }
            bool locked = MaterialWriter.IsPoiyomiLocked(copy);
            if (locked) Undo.RecordObject(copy, undo);
            if (locked && !MaterialWriter.UnlockPoiyomi(new[] { copy })) { Undo.CollapseUndoOperations(group); return Fail(Loc.T("The copy could not be unlocked. Unlock it in the Poiyomi inspector and try again.")); }
            Undo.RecordObject(copy, undo);
            foreach (var p in props) PoiyomiAnimationSettings.Mark(copy, p);
            EditorUtility.SetDirty(copy);
            if (locked && (!MaterialWriter.LockPoiyomi(new[] { copy }) || copy.shader == null || !copy.shader.name.StartsWith(Rule, StringComparison.Ordinal)))
                notes.Add(Loc.T("The copy could not be locked again. Lock it in Poiyomi before you upload."));
            AssetDatabase.SaveAssetIfDirty(copy);
            Undo.CollapseUndoOperations(group);
            FeatureScanner.Invalidate();
            var res = new Result { ok = true, message = Loc.F("Marked {0} settings as animated on '{1}'.", props.Count, copy.name) };
            res.notes.AddRange(notes);
            return res;
        }
    }
}

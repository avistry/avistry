using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using NoteKind = Avistry.Textures.AnimationIndex.NoteKind;

namespace Avistry.Textures
{
    internal sealed partial class FeatureBuilder
    {
        readonly Dictionary<string, Transform> _paths = new Dictionary<string, Transform>();
        readonly Dictionary<long, Renderer> _renderers = new Dictionary<long, Renderer>();
        readonly Dictionary<int, Material[]> _slots = new Dictionary<int, Material[]>();
        readonly Dictionary<int, bool> _locked = new Dictionary<int, bool>();
        readonly Dictionary<string, MaterialHit[]> _hits = new Dictionary<string, MaterialHit[]>();

        static readonly Regex s_component = new Regex(@"\.(r|g|b|a|x|y|z|w)$", RegexOptions.Compiled);
        static readonly Regex s_slot = new Regex(@"data\[(\d+)\]", RegexOptions.Compiled);

        Transform Resolve(string path)
        {
            if (path.Length == 0) return _root;
            if (_paths.TryGetValue(path, out var t)) return t;
            t = _root.Find(path);
            _paths[path] = t;
            return t;
        }

        Binding MakeBinding(ClipNode clip, FeatureScanner.RawBinding rb)
        {
            var b = new Binding { clip = clip, path = rb.path ?? "", property = rb.property ?? "", type = rb.type, objectReference = rb.isRef };
            b.transform = Resolve(b.path);
            b.gameObject = b.transform != null ? b.transform.gameObject : null;
            b.target = b.gameObject;
            string prop = b.property;
            var type = b.type;
            bool isRenderer = type != null && typeof(Renderer).IsAssignableFrom(type);

            if (rb.isRef && prop.StartsWith("m_Materials", StringComparison.Ordinal))
            {
                b.kind = BindingKind.MaterialSwap;
                b.noteKind = NoteKind.Swap;
                b.baseProperty = "material swap";
                b.swapTargets = rb.swaps ?? Array.Empty<Material>();
                var m = s_slot.Match(prop);
                b.swapSlot = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                b.renderer = RendererAt(b);
                if (b.renderer != null)
                {
                    b.target = b.renderer;
                    var mats = SlotsOf(b.renderer);
                    b.materials = new[] { new MaterialHit { slot = b.swapSlot, material = b.swapSlot < mats.Length ? mats[b.swapSlot] : null, state = HitState.Works } };
                }
            }
            else if (prop.StartsWith("material.", StringComparison.Ordinal) && isRenderer)
            {
                b.kind = BindingKind.MaterialProperty;
                string full = prop.Substring(9);
                string comp = "";
                var cm = s_component.Match(full);
                if (cm.Success) { comp = cm.Groups[1].Value; full = full.Substring(0, cm.Index); }
                b.renderer = RendererAt(b);
                if (b.renderer != null)
                {
                    b.target = b.renderer;
                    b.materials = HitsFor(b.renderer, full, out string baseName, out string suffix);
                    b.baseProperty = baseName;
                    b.suffix = suffix;
                }
                else b.baseProperty = full;
                b.noteKind = FeatureRules.ClassifyProperty(b.baseProperty, comp);
            }
            else if (type == typeof(GameObject) && prop == "m_IsActive") b.kind = BindingKind.GameObjectActive;
            else if (prop.StartsWith("blendShape.", StringComparison.Ordinal))
            {
                b.kind = BindingKind.Blendshape;
                b.renderer = RendererAt(b);
                if (b.renderer != null) b.target = b.renderer;
            }
            else if (prop == "m_Enabled")
            {
                b.kind = BindingKind.ComponentEnabled;
                if (b.gameObject != null && type != null && typeof(Component).IsAssignableFrom(type)) b.target = b.gameObject.GetComponent(type);
            }
            else if (type == typeof(Transform) || type == typeof(RectTransform)) b.kind = BindingKind.Transform;
            else b.kind = BindingKind.Other;
            return b;
        }

        Renderer RendererAt(Binding b)
        {
            if (b.transform == null) return null;
            long key = ((long)b.transform.GetInstanceID() << 32) ^ (uint)(b.type != null ? b.type.GetHashCode() : 0);
            if (_renderers.TryGetValue(key, out var r)) return r;
            r = (b.type != null && typeof(Renderer).IsAssignableFrom(b.type) ? b.transform.GetComponent(b.type) as Renderer : null) ?? b.transform.GetComponent<Renderer>();
            _renderers[key] = r;
            return r;
        }

        Material[] SlotsOf(Renderer r)
        {
            int id = r.GetInstanceID();
            if (!_slots.TryGetValue(id, out var mats)) _slots[id] = mats = r.sharedMaterials;
            return mats;
        }

        bool IsLocked(Material m)
        {
            int id = m.GetInstanceID();
            if (!_locked.TryGetValue(id, out var v)) _locked[id] = v = MaterialWriter.IsPoiyomiLocked(m);
            return v;
        }

        // Letters and digits only, lower case: how Poiyomi turns a material name into a renamed-animated suffix.
        static string Nz(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        // A plain curve hits every material on the renderer that has the property; a renamed-animated curve only
        // the material whose name matches its suffix. A locked Poiyomi material only reacts when the property is
        // marked, so locked-and-unmarked is reported as inactive, never silently dropped.
        MaterialHit[] HitsFor(Renderer r, string full, out string baseName, out string suffix)
        {
            string key = r.GetInstanceID() + "|" + full;
            baseName = full; suffix = "";
            if (_hits.TryGetValue(key, out var cached))
            {
                if (cached.Length > 0 && cached[0].renamed) SplitSuffix(full, cached[0].material, out baseName, out suffix);
                return cached;
            }
            var mats = SlotsOf(r);
            var live = new List<MaterialHit>();
            var dead = new List<MaterialHit>();
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || m.shader == null) continue;
                bool poi = ShaderProfiles.Detect(m.shader) == ShaderFamily.Poiyomi;
                bool locked = poi && IsLocked(m);
                if (SplitSuffix(full, m, out string stripped, out string suf))
                {
                    baseName = stripped; suffix = suf;
                    bool marked = poi && PoiyomiAnimationSettings.IsMarked(m, full);
                    live.Add(new MaterialHit { slot = i, material = m, locked = locked, marked = marked, renamed = true, state = locked && !marked ? HitState.InactiveAfterLock : HitState.Works });
                    continue;
                }
                if (!poi)
                {
                    if (m.HasProperty(full)) live.Add(new MaterialHit { slot = i, material = m, state = HitState.Works });
                    continue;
                }
                bool alwaysLive = FeatureRules.AlwaysLive(full);
                bool isMarked = PoiyomiAnimationSettings.IsMarked(m, full);
                if (locked)
                {
                    var hit = new MaterialHit { slot = i, material = m, locked = true, marked = isMarked };
                    if (isMarked || alwaysLive) { hit.state = HitState.Works; live.Add(hit); }
                    else { hit.state = HitState.InactiveAfterLock; dead.Add(hit); }
                }
                else if (m.HasProperty(full))
                    live.Add(new MaterialHit { slot = i, material = m, marked = isMarked, state = isMarked || alwaysLive ? HitState.Works : HitState.BreaksOnLock });
            }
            var result = (live.Count > 0 ? live : dead).ToArray();
            _hits[key] = result;
            return result;
        }

        // "_MainHueShift_NormBlack" on a material called "Norm Black": the suffix is the name without punctuation.
        static bool SplitSuffix(string full, Material m, out string baseName, out string suffix)
        {
            baseName = full; suffix = "";
            string want = Nz(m.name);
            if (want.Length == 0) return false;
            for (int p = full.IndexOf('_', 1); p > 0; p = full.IndexOf('_', p + 1))
            {
                if (p + 1 >= full.Length) break;
                if (Nz(full.Substring(p + 1)) != want) continue;
                baseName = full.Substring(0, p);
                suffix = full.Substring(p + 1);
                return true;
            }
            return false;
        }
    }
}

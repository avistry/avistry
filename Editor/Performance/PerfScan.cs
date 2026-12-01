using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;

namespace Avistry.Textures
{
    internal sealed class PerfEstimatePart
    {
        internal string label, formula;
        internal float ms;
    }

    internal sealed class PerfPhysBone
    {
        internal Component component;
        internal int transforms, colliders;
        internal long Checks => (long)transforms * colliders;
    }

    // One mesh renderer's share of the counts. Read only; kept so the window can say which part costs the most.
    internal sealed class PerfPart
    {
        internal Renderer renderer;
        internal int triangles, slots, bones, extraSlots;
        // Switched on and visible right now. Hidden parts still count for the rank, so the window says so.
        internal bool activeInHierarchy;
    }

    // The counts at one moment, kept in memory only so a later measurement can say what changed.
    internal sealed class PerfSnapshot
    {
        internal float[] pc, mobile;
        internal DateTime when;
        internal bool includeSwaps;

        internal static PerfSnapshot Of(PerfReport rep, bool includeSwaps) => new PerfSnapshot
        {
            pc = (float[])rep.pc.Clone(), mobile = (float[])rep.mobile.Clone(), when = DateTime.Now, includeSwaps = includeSwaps,
        };

        internal float Delta(PerfReport rep, PerfMetric m, bool isMobile) => rep.Value(m, isMobile) - (isMobile ? mobile : pc)[(int)m];
    }

    internal sealed class PerfReport
    {
        internal Transform root;
        internal bool hasDescriptor;
        internal readonly float[] pc = new float[PerfLimits.MetricCount];
        internal readonly float[] mobile = new float[PerfLimits.MetricCount];
        internal readonly PerfRank[] pcRank = new PerfRank[PerfLimits.MetricCount];
        internal readonly PerfRank[] mobileRank = new PerfRank[PerfLimits.MetricCount];
        internal PerfRank pcWorst, mobileWorst;
        internal PerfRank adviceGoal;
        internal readonly List<Mesh> noReadWrite = new List<Mesh>();
        internal List<PerfTexture> textures = new List<PerfTexture>();
        internal PerfAnimatorReport animator = new PerfAnimatorReport();
        internal int unityConstraints, vrcConstraints;
        internal Vector3 boundsSize;
        internal PerfAndroidReport android = new PerfAndroidReport();
        // Plain lines for counts that could not be made with this SDK version, so a 0 is never shown as a fact.
        internal readonly List<string> coverage = new List<string>();
        internal readonly List<PerfPhysBone> physBones = new List<PerfPhysBone>();
        // Mesh renderers, biggest triangle count first; the triangles add up to pc[Triangles].
        internal readonly List<PerfPart> parts = new List<PerfPart>();
        // Community tool ids found on the avatar that trim counts at upload (aao, d4rk, modularavatar).
        internal readonly List<string> optimisers = new List<string>();
        // References to the counted components, dropped with the report on the next rescan.
        readonly Dictionary<PerfMetric, List<Component>> _components = new Dictionary<PerfMetric, List<Component>>();
        static readonly List<Component> s_none = new List<Component>();
        internal readonly List<PerfEstimatePart> estimate = new List<PerfEstimatePart>();
        internal float estimateMs;
        internal List<PerfAdviceItem> advice = new List<PerfAdviceItem>();
        internal double seconds;
        internal DateTime when;

        internal List<Component> ComponentsOf(PerfMetric m) => _components.TryGetValue(m, out var l) ? l : s_none;
        // Selection only; nothing is changed. Returns how many objects were selected.
        internal int SelectComponents(PerfMetric m)
        {
            var objs = new List<UnityEngine.Object>();
            foreach (var c in ComponentsOf(m)) if (c != null) objs.Add(c.gameObject);
            Selection.objects = objs.ToArray();
            return objs.Count;
        }

        internal void SetComponents(PerfMetric m, IEnumerable<Component> items)
        {
            var l = new List<Component>();
            foreach (var c in items) if (c != null) l.Add(c);
            _components[m] = l;
        }

        internal float Value(PerfMetric m, bool isMobile) => (isMobile ? mobile : pc)[(int)m];
        internal PerfRank RankOf(PerfMetric m, bool isMobile) => (isMobile ? mobileRank : pcRank)[(int)m];
    }

    // Counts what the official VRChat rank counts: every component under the avatar root, switched on or off.
    // Nothing here changes the scene or any asset.
    internal static class PerfScan
    {
        static readonly Dictionary<string, Type> s_types = new Dictionary<string, Type>();

        internal static Type TypeNamed(string fullName)
        {
            if (s_types.TryGetValue(fullName, out var cached)) return cached;
            Type found = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic) continue;
                try { found = a.GetType(fullName, false); } catch (Exception) { }
                if (found != null) break;
            }
            s_types[fullName] = found;
            return found;
        }

        static Type DescriptorType => TypeNamed("VRC.SDK3.Avatars.Components.VRCAvatarDescriptor");

        // The avatar a selected object belongs to: the descriptor, else the top Animator, else its scene root
        // (or nothing when requireAvatar, so clicking a prop does not swap the avatar for a whole scene).
        internal static Transform FindRoot(GameObject go, bool requireAvatar = false)
        {
            if (go == null) return null;
            var d = DescriptorType;
            Transform topAnimator = null;
            for (var t = go.transform; t != null; t = t.parent)
            {
                if (d != null && t.GetComponent(d) != null) return t;
                if (t.GetComponent<Animator>() != null) topAnimator = t;
            }
            return topAnimator != null ? topAnimator : requireAvatar ? null : go.transform.root;
        }

        internal static List<Component> All(Transform root, params string[] typeNames)
        {
            var list = new List<Component>();
            var seen = new HashSet<Component>();
            foreach (var n in typeNames)
            {
                var t = TypeNamed(n);
                if (t == null) continue;
                foreach (var c in root.GetComponentsInChildren(t, true)) if (c != null && seen.Add(c)) list.Add(c);
            }
            return list;
        }

        // The concrete SDK types first, then the base types that cover other SDK versions. The set removes doubles.
        static readonly string[] ContactTypes =
        {
            "VRC.SDK3.Dynamics.Contact.Components.VRCContactSender", "VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver",
            "VRC.Dynamics.ContactBase",
        };

        static readonly string[] ConstraintTypes =
        {
            "VRC.SDK3.Dynamics.Constraint.Components.VRCAimConstraint", "VRC.SDK3.Dynamics.Constraint.Components.VRCLookAtConstraint",
            "VRC.SDK3.Dynamics.Constraint.Components.VRCParentConstraint", "VRC.SDK3.Dynamics.Constraint.Components.VRCPositionConstraint",
            "VRC.SDK3.Dynamics.Constraint.Components.VRCRotationConstraint", "VRC.SDK3.Dynamics.Constraint.Components.VRCScaleConstraint",
            "VRC.Dynamics.VRCConstraintBase",
        };

        static bool HasAny(Transform root, string typeName)
        {
            var t = TypeNamed(typeName);
            return t != null && root.GetComponentInChildren(t, true) != null;
        }

        static bool AnyResolved(string[] names)
        {
            foreach (var n in names) if (TypeNamed(n) != null) return true;
            return false;
        }

        static bool IsProjectMesh(Mesh m)
        {
            var p = AssetDatabase.GetAssetPath(m);
            return p.Length > 0 && !p.StartsWith("Library/", StringComparison.Ordinal);
        }

        static int Triangles(Mesh m)
        {
            int n = 0;
            for (int i = 0; i < m.subMeshCount; i++)
            {
                var sm = m.GetSubMesh(i);
                if (sm.topology == MeshTopology.Triangles) n += (int)(sm.indexCount / 3);
            }
            return n;
        }

        internal static PerfReport Run(Transform root)
        {
            var sw = Stopwatch.StartNew();
            var rep = new PerfReport { root = root, when = DateTime.Now };
            var descriptorType = DescriptorType;
            var descriptor = descriptorType != null ? root.GetComponent(descriptorType) : null;
            rep.hasDescriptor = descriptor != null;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var bones = new HashSet<Transform>();
            var triCache = new Dictionary<Mesh, int>();
            float tri = 0, skinned = 0, basic = 0, slots = 0;
            foreach (var r in renderers)
            {
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr)
                {
                    skinned++;
                    mesh = smr.sharedMesh;
                    foreach (var b in smr.bones) if (b != null) bones.Add(b);
                }
                else if (r is MeshRenderer)
                {
                    basic++;
                    mesh = TargetResolver.GetSharedMesh(r);
                }
                int mats = r.sharedMaterials.Length;
                slots += mats;
                if (mesh == null) continue;
                if (!triCache.TryGetValue(mesh, out int t)) triCache[mesh] = t = Triangles(mesh);
                tri += t;
                rep.parts.Add(new PerfPart
                {
                    renderer = r, triangles = t, slots = mats, bones = r is SkinnedMeshRenderer sk ? sk.bones.Length : 0,
                    extraSlots = Mathf.Max(0, mats - mesh.subMeshCount), activeInHierarchy = r.enabled && r.gameObject.activeInHierarchy,
                });
                if (!mesh.isReadable && IsProjectMesh(mesh) && !rep.noReadWrite.Contains(mesh)) rep.noReadWrite.Add(mesh);
            }

            rep.parts.Sort((a, b) => b.triangles.CompareTo(a.triangles));
            if (HasAny(root, "Anatawa12.AvatarOptimizer.TraceAndOptimize")) rep.optimisers.Add("aao");
            if (HasAny(root, "d4rkpl4y3r.AvatarOptimizer.d4rkAvatarOptimizer")) rep.optimisers.Add("d4rk");
            if (HasAny(root, "nadena.dev.modular_avatar.core.ModularAvatarMergeArmature")) rep.optimisers.Add("modularavatar");

            float pbTransforms = 0, pbChecks = 0;
            var physBones = All(root, "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            foreach (var pb in physBones)
            {
                PhysBoneCost(pb, out int n, out int colliders);
                pbTransforms += n;
                pbChecks += n * colliders;
                rep.physBones.Add(new PerfPhysBone { component = pb, transforms = n, colliders = colliders });
            }
            rep.physBones.Sort((a, b) => b.Checks != a.Checks ? b.Checks.CompareTo(a.Checks) : b.transforms.CompareTo(a.transforms));
            var pbColliders = All(root, "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBoneCollider");

            var contactList = new List<Component>();
            foreach (var c in All(root, ContactTypes))
            {
                // Receivers set to Local Only are not counted by VRChat.
                using (var cso = new SerializedObject(c))
                {
                    var local = cso.FindProperty("localOnly");
                    if (local == null || !local.boolValue) contactList.Add(c);
                }
            }
            float contacts = contactList.Count;

            var unityConstraintList = new List<Component>();
            foreach (var ic in root.GetComponentsInChildren<IConstraint>(true)) if (ic is Component cc) unityConstraintList.Add(cc);
            var vrcConstraintList = All(root, ConstraintTypes);
            rep.unityConstraints = unityConstraintList.Count;
            rep.vrcConstraints = vrcConstraintList.Count;
            if (descriptor != null)
            {
                if (!AnyResolved(ContactTypes)) rep.coverage.Add(Loc.T("Could not count contacts with this SDK version."));
                if (TypeNamed("VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone") == null) rep.coverage.Add(Loc.T("Could not count PhysBones with this SDK version."));
            }

            var lights = root.GetComponentsInChildren<Light>(true);
            var audio = root.GetComponentsInChildren<AudioSource>(true);
            var particles = root.GetComponentsInChildren<ParticleSystem>(true);
            var animators = root.GetComponentsInChildren<Animator>(true);
            var cloths = root.GetComponentsInChildren<Cloth>(true);
            var physColliders = root.GetComponentsInChildren<Collider>(true);
            var bodies = root.GetComponentsInChildren<Rigidbody>(true);
            var trailRenderers = root.GetComponentsInChildren<TrailRenderer>(true);
            var lineRenderers = root.GetComponentsInChildren<LineRenderer>(true);

            float maxParticles = 0, meshPolys = 0;
            var withTrails = new List<Component>();
            var withCollision = new List<Component>();
            foreach (var ps in particles)
            {
                int max = ps.main.maxParticles;
                maxParticles += max;
                if (ps.trails.enabled) withTrails.Add(ps);
                if (ps.collision.enabled) withCollision.Add(ps);
                var psr = ps.GetComponent<ParticleSystemRenderer>();
                if (psr != null && psr.renderMode == ParticleSystemRenderMode.Mesh && psr.mesh != null)
                {
                    if (!triCache.TryGetValue(psr.mesh, out int pt)) triCache[psr.mesh] = pt = Triangles(psr.mesh);
                    meshPolys += (float)max * pt;
                }
            }
            float clothVerts = 0;
            foreach (var cl in cloths) if (cl.vertices != null) clothVerts += cl.vertices.Length;

            bool anyBounds = false;
            var bounds = new Bounds();
            foreach (var r in renderers)
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!anyBounds) { bounds = r.bounds; anyBounds = true; } else bounds.Encapsulate(r.bounds);
            }
            rep.boundsSize = anyBounds ? bounds.size : Vector3.zero;

            rep.pc[(int)PerfMetric.Triangles] = tri;
            rep.pc[(int)PerfMetric.SkinnedMeshes] = skinned;
            rep.pc[(int)PerfMetric.Meshes] = basic;
            rep.pc[(int)PerfMetric.MaterialSlots] = slots;
            rep.pc[(int)PerfMetric.Bones] = bones.Count;
            rep.pc[(int)PerfMetric.PhysBones] = physBones.Count;
            rep.SetComponents(PerfMetric.PhysBones, physBones);
            rep.SetComponents(PerfMetric.PhysBoneTransforms, physBones);
            rep.SetComponents(PerfMetric.PhysBoneChecks, physBones);
            rep.SetComponents(PerfMetric.PhysBoneColliders, pbColliders);
            rep.SetComponents(PerfMetric.Contacts, contactList);
            var allConstraints = new List<Component>(unityConstraintList);
            allConstraints.AddRange(vrcConstraintList);
            rep.SetComponents(PerfMetric.Constraints, allConstraints);
            rep.SetComponents(PerfMetric.Animators, animators);
            rep.SetComponents(PerfMetric.Lights, lights);
            rep.SetComponents(PerfMetric.ParticleSystems, particles);
            rep.SetComponents(PerfMetric.MaxParticles, particles);
            rep.SetComponents(PerfMetric.MeshParticlePolys, particles);
            rep.SetComponents(PerfMetric.ParticleTrails, withTrails);
            rep.SetComponents(PerfMetric.ParticleCollision, withCollision);
            rep.SetComponents(PerfMetric.AudioSources, audio);
            rep.SetComponents(PerfMetric.TrailRenderers, trailRenderers);
            rep.SetComponents(PerfMetric.LineRenderers, lineRenderers);
            rep.SetComponents(PerfMetric.Cloths, cloths);
            rep.SetComponents(PerfMetric.ClothVertices, cloths);
            rep.SetComponents(PerfMetric.PhysicsColliders, physColliders);
            rep.SetComponents(PerfMetric.Rigidbodies, bodies);
            rep.pc[(int)PerfMetric.PhysBoneTransforms] = pbTransforms;
            rep.pc[(int)PerfMetric.PhysBoneColliders] = pbColliders.Count;
            rep.pc[(int)PerfMetric.PhysBoneChecks] = pbChecks;
            rep.pc[(int)PerfMetric.Contacts] = contacts;
            rep.pc[(int)PerfMetric.Constraints] = rep.unityConstraints + rep.vrcConstraints;
            rep.pc[(int)PerfMetric.Animators] = animators.Length;
            rep.pc[(int)PerfMetric.Lights] = lights.Length;
            rep.pc[(int)PerfMetric.ParticleSystems] = particles.Length;
            rep.pc[(int)PerfMetric.AudioSources] = audio.Length;
            rep.pc[(int)PerfMetric.BoundsSize] = Mathf.Max(rep.boundsSize.x, Mathf.Max(rep.boundsSize.y, rep.boundsSize.z));
            rep.pc[(int)PerfMetric.MaxParticles] = maxParticles;
            rep.pc[(int)PerfMetric.MeshParticlePolys] = meshPolys;
            rep.pc[(int)PerfMetric.ParticleTrails] = withTrails.Count > 0 ? 1 : 0;
            rep.pc[(int)PerfMetric.ParticleCollision] = withCollision.Count > 0 ? 1 : 0;
            rep.pc[(int)PerfMetric.TrailRenderers] = trailRenderers.Length;
            rep.pc[(int)PerfMetric.LineRenderers] = lineRenderers.Length;
            rep.pc[(int)PerfMetric.Cloths] = cloths.Length;
            rep.pc[(int)PerfMetric.ClothVertices] = clothVerts;
            rep.pc[(int)PerfMetric.PhysicsColliders] = physColliders.Length;
            rep.pc[(int)PerfMetric.Rigidbodies] = bodies.Length;
            rep.android = PerfAndroid.Scan(root, renderers);

            var swaps = new HashSet<Material>();
            rep.animator = PerfAnimator.Analyze(root, descriptor, swaps);
            rep.textures = PerfTextures.Collect(renderers, swaps);
            rep.textures.Sort((a, b) => b.pcMb.CompareTo(a.pcMb));

            sw.Stop();
            rep.seconds = sw.Elapsed.TotalSeconds;
            return rep;
        }

        // Affected transforms and collider count of one PhysBone, read through its serialised fields.
        static void PhysBoneCost(Component pb, out int transforms, out int colliders)
        {
            transforms = 0; colliders = 0;
            using var so = new SerializedObject(pb);
            var rt = so.FindProperty("rootTransform")?.objectReferenceValue as Transform ?? pb.transform;
            var ignore = new HashSet<Transform>();
            var ig = so.FindProperty("ignoreTransforms");
            if (ig != null && ig.isArray)
                for (int i = 0; i < ig.arraySize; i++)
                    if (ig.GetArrayElementAtIndex(i).objectReferenceValue is Transform t) ignore.Add(t);

            var stack = new Stack<Transform>();
            stack.Push(rt);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                foreach (Transform child in cur)
                {
                    if (ignore.Contains(child)) continue;
                    transforms++;
                    stack.Push(child);
                }
            }

            var cp = so.FindProperty("colliders");
            if (cp != null && cp.isArray)
                for (int i = 0; i < cp.arraySize; i++)
                    if (cp.GetArrayElementAtIndex(i).objectReferenceValue != null) colliders++;
        }

        // Cheap second step: texture totals, ranks, runtime estimate and advice. Re-run when a switch in the window changes.
        internal static void Apply(PerfReport rep, bool includeSwaps, bool androidAdvice)
        {
            float pcMb = 0, mobMb = 0;
            foreach (var t in rep.textures)
            {
                if (t.swapOnly && !includeSwaps) continue;
                pcMb += t.pcMb; mobMb += t.mobileMb;
            }
            Array.Copy(rep.pc, rep.mobile, rep.pc.Length);
            // Unity constraints are removed on Android, so only VRChat constraints count there.
            rep.mobile[(int)PerfMetric.Constraints] = rep.vrcConstraints;
            rep.pc[(int)PerfMetric.TextureMemory] = pcMb;
            rep.mobile[(int)PerfMetric.TextureMemory] = mobMb;

            rep.pcWorst = rep.mobileWorst = PerfRank.Excellent;
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                rep.pcRank[i] = PerfLimits.RankOf(m, rep.pc[i], false);
                rep.mobileRank[i] = PerfLimits.RankOf(m, rep.mobile[i], true);
                if (m == PerfMetric.BoundsSize) rep.pcRank[i] = rep.mobileRank[i] = PerfLimits.BoundsRank(rep.boundsSize);
                // Removed on Android: shown greyed in the window, never part of the Android rank.
                if (PerfLimits.RemovedOnAndroid(m)) rep.mobileRank[i] = PerfRank.Excellent;
                if (rep.pcRank[i] > rep.pcWorst) rep.pcWorst = rep.pcRank[i];
                if (rep.mobileRank[i] > rep.mobileWorst) rep.mobileWorst = rep.mobileRank[i];
            }
            if (rep.noReadWrite.Count > 0) rep.pcWorst = rep.mobileWorst = PerfRank.VeryPoor;

            BuildEstimate(rep);
            rep.advice = PerfAdvice.Build(rep, androidAdvice);
            rep.adviceGoal = PerfLimits.Goal;
        }

        // Relative guidance from the community benchmark (RTX 4090), not a measurement of your avatar.
        static void BuildEstimate(PerfReport rep)
        {
            rep.estimate.Clear();
            var a = rep.animator;
            void Add(string label, float ms, string formula) => rep.estimate.Add(new PerfEstimatePart { label = label, ms = ms, formula = formula });

            Add(Loc.T("Draw calls"), rep.pc[(int)PerfMetric.MaterialSlots] * 0.002f, Loc.T("material slots x 0.002 ms"));
            if (a.found)
            {
                float layerMs = a.layers * 0.01f;
                string f = Loc.T("layers x 0.01 ms");
                if (a.behavioursAnywhere) { layerMs *= 1.5f; f += Loc.T(", x1.5 because a state has a behaviour"); }
                if (a.wdOff > 0) { layerMs *= 1.5f; f += Loc.T(", x1.5 because some states have Write Defaults off"); }
                Add(Loc.T("Animator layers"), layerMs, f);
                Add(Loc.T("Animator parameters"), a.parameters * 0.0015f, Loc.T("parameters x 0.0015 ms"));
            }
            Add(Loc.T("PhysBones"), rep.pc[(int)PerfMetric.PhysBoneTransforms] * 0.00066f, Loc.T("affected transforms x 0.00066 ms"));
            Add(Loc.T("Bones"), rep.pc[(int)PerfMetric.Bones] * 0.00032f, Loc.T("bones x 0.00032 ms"));
            Add(Loc.T("Contacts"), rep.pc[(int)PerfMetric.Contacts] * 0.0005f, Loc.T("contacts x 0.0005 ms"));
            Add(Loc.T("Constraints"), rep.unityConstraints * 0.003f + rep.vrcConstraints * 0.00025f, Loc.T("Unity constraints x 0.003 ms, VRChat constraints x 0.00025 ms"));

            rep.estimateMs = 0;
            foreach (var p in rep.estimate) rep.estimateMs += p.ms;
        }
    }
}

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
        // The colliders counted in colliders, so a count after a tool removes some can be made.
        internal readonly List<UnityEngine.Object> colliderRefs = new List<UnityEngine.Object>();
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
        internal PerfRank pcWorst, mobileWorst;
        internal int animatorLayers;

        internal static PerfSnapshot Of(PerfReport rep, bool includeSwaps) => new PerfSnapshot
        {
            pc = (float[])rep.pc.Clone(), mobile = (float[])rep.mobile.Clone(), when = DateTime.Now, includeSwaps = includeSwaps,
            pcWorst = rep.pcWorst, mobileWorst = rep.mobileWorst, animatorLayers = rep.animator.layers,
        };

        internal float Value(PerfMetric m, bool isMobile) => (isMobile ? mobile : pc)[(int)m];

        internal float Delta(PerfReport rep, PerfMetric m, bool isMobile) => rep.Value(m, isMobile) - Value(m, isMobile);
    }

    internal sealed class PerfReport
    {
        internal Transform root;
        internal bool hasDescriptor;
        internal float[] pc = new float[PerfLimits.MetricCount];
        internal float[] mobile = new float[PerfLimits.MetricCount];
        internal PerfRank[] pcRank = new PerfRank[PerfLimits.MetricCount];
        internal PerfRank[] mobileRank = new PerfRank[PerfLimits.MetricCount];
        internal PerfRank pcWorst, mobileWorst;
        internal PerfRank adviceGoal;
        internal bool includeSwaps; // as last applied, so advice can total the textures the same way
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

        // Renderers under the avatar to find for a mesh count, which keeps no component list; null for other counts.
        internal Renderer[] RenderersFor(PerfMetric m)
        {
            if (root == null) return null;
            switch (m)
            {
                case PerfMetric.SkinnedMeshes: return root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                case PerfMetric.Meshes:
                case PerfMetric.MaterialSlots: return root.GetComponentsInChildren<Renderer>(true);
                default: return null;
            }
        }
        internal List<PerfEstimatePart> estimate = new List<PerfEstimatePart>();
        internal float estimateMs;
        internal List<PerfAdviceItem> advice = new List<PerfAdviceItem>();

        // Share the captured scene data and give Apply its own counts, ranks and estimate.
        internal PerfReport CopyForSettings()
        {
            var copy = (PerfReport)MemberwiseClone();
            copy.pc = (float[])pc.Clone();
            copy.mobile = new float[PerfLimits.MetricCount];
            copy.pcRank = new PerfRank[PerfLimits.MetricCount];
            copy.mobileRank = new PerfRank[PerfLimits.MetricCount];
            copy.estimate = new List<PerfEstimatePart>();
            return copy;
        }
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

        // One count's rank. Bounds Size ranks by the avatar's box, and counts removed on Android never rank there.
        internal PerfRank RankFor(PerfMetric m, float value, bool isMobile)
        {
            if (isMobile && PerfLimits.RemovedOnAndroid(m)) return PerfRank.Excellent;
            return m == PerfMetric.BoundsSize ? PerfLimits.BoundsRank(boundsSize) : PerfLimits.RankOf(m, value, isMobile);
        }

        // The rank if these were the counts, one per metric. Read/Write off on any part is Very Poor unless the what-if fixes it.
        internal PerfRank RankIf(bool isMobile, float[] counts, bool readWriteOff = true)
        {
            var worst = PerfRank.Excellent;
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var r = RankFor((PerfMetric)i, counts[i], isMobile);
                if (r > worst) worst = r;
            }
            return readWriteOff && noReadWrite.Count > 0 ? PerfRank.VeryPoor : worst;
        }

        // The biggest Max Size that brings texture memory to the given rank, or the smallest one tried when none does.
        // Reads import settings only; nothing is changed.
        internal bool MaxSizeReaching(bool isMobile, PerfRank rank, out int cap, out float before, out float after)
        {
            float limit = PerfLimits.Of(PerfMetric.TextureMemory, isMobile)[(int)rank];
            cap = MaxSizeSteps[MaxSizeSteps.Length - 1];
            before = after = Value(PerfMetric.TextureMemory, isMobile);
            foreach (int c in MaxSizeSteps)
            {
                var w = PerfTextures.Simulate(textures, includeSwaps, c);
                cap = c;
                before = isMobile ? w.mobileBefore : w.pcBefore;
                after = isMobile ? w.mobileAfter : w.pcAfter;
                if (after <= limit) return true;
            }
            return false;
        }

        internal static readonly int[] MaxSizeSteps = { 4096, 2048, 1024, 512, 256 };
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
            var rendererMaterials = new List<Material>();
            var materials = new List<Material>();
            var androidMaterials = new List<Material>();
            var seenMaterials = new HashSet<Material>();
            var seenAndroidMaterials = new HashSet<Material>();
            bool anyBounds = false;
            var bounds = new Bounds();
            float tri = 0, skinned = 0, basic = 0, slots = 0;
            foreach (var r in renderers)
            {
                Mesh mesh = null;
                int boneCount = 0;
                if (r is SkinnedMeshRenderer smr)
                {
                    skinned++;
                    mesh = smr.sharedMesh;
                    var skinBones = smr.bones;
                    boneCount = skinBones.Length;
                    foreach (var b in skinBones) if (b != null) bones.Add(b);
                }
                else if (r is MeshRenderer)
                {
                    basic++;
                    mesh = TargetResolver.GetSharedMesh(r);
                }
                r.GetSharedMaterials(rendererMaterials);
                int mats = rendererMaterials.Count;
                slots += mats;
                bool shipsOnAndroid = mats > 0 && !PerfAndroid.IsEditorOnly(r);
                foreach (var material in rendererMaterials)
                {
                    if (material == null) continue;
                    if (seenMaterials.Add(material)) materials.Add(material);
                    if (shipsOnAndroid && seenAndroidMaterials.Add(material)) androidMaterials.Add(material);
                }

                bool shown = r.enabled && r.gameObject.activeInHierarchy;
                if (shown && (r is MeshRenderer || r is SkinnedMeshRenderer))
                {
                    if (anyBounds) bounds.Encapsulate(r.bounds);
                    else { bounds = r.bounds; anyBounds = true; }
                }
                if (mesh == null) continue;
                if (!triCache.TryGetValue(mesh, out int t))
                {
                    triCache[mesh] = t = Triangles(mesh);
                    if (!mesh.isReadable && IsProjectMesh(mesh)) rep.noReadWrite.Add(mesh);
                }
                tri += t;
                rep.parts.Add(new PerfPart
                {
                    renderer = r, triangles = t, slots = mats, bones = boneCount,
                    extraSlots = Mathf.Max(0, mats - mesh.subMeshCount), activeInHierarchy = shown,
                });
            }
            rep.boundsSize = anyBounds ? bounds.size : Vector3.zero;

            rep.parts.Sort((a, b) => b.triangles.CompareTo(a.triangles));
            // Only the tools that will really act at upload: a switched-off component or upload switch trims nothing.
            var usage = ToolUsage.ForPerformance(root);
            rep.optimisers.AddRange(usage.UploadOptimisers);

            float pbTransforms = 0, pbChecks = 0;
            var physBones = All(root, "VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone");
            foreach (var pb in physBones)
            {
                var cost = new PerfPhysBone { component = pb };
                PhysBoneCost(pb, out int n, cost.colliderRefs);
                int colliders = cost.colliderRefs.Count;
                pbTransforms += n;
                pbChecks += n * colliders;
                cost.transforms = n;
                cost.colliders = colliders;
                rep.physBones.Add(cost);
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
            rep.android = PerfAndroid.ScanShaders(androidMaterials);
            rep.android.removedLights = PerfAndroid.CountLive(lights);
            rep.android.removedAudio = PerfAndroid.CountLive(audio);
            rep.android.removedUnityConstraints = PerfAndroid.CountLive(unityConstraintList);
            rep.android.removedCloth = PerfAndroid.CountLive(cloths);
            rep.android.removedColliders = PerfAndroid.CountLive(physColliders);
            rep.android.removedRigidbodies = PerfAndroid.CountLive(bodies);
            PerfAndroid.ReadQuestTools(rep);

            var swaps = new HashSet<Material>();
            rep.animator = PerfAnimator.Analyze(root, descriptor, swaps);
            rep.textures = PerfTextures.CollectMaterials(materials, swaps);
            rep.textures.Sort((a, b) => b.pcMb.CompareTo(a.pcMb));

            sw.Stop();
            rep.seconds = sw.Elapsed.TotalSeconds;
            return rep;
        }

        // Affected transforms and collider count of one PhysBone, read through its serialised fields.
        static void PhysBoneCost(Component pb, out int transforms, List<UnityEngine.Object> colliders)
        {
            transforms = 0;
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
                {
                    var o = cp.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (o != null) colliders.Add(o);
                }
        }

        // Re-run when a switch in the window changes.
        internal static void Apply(PerfReport rep, bool includeSwaps, bool androidAdvice)
        {
            ApplyCounts(rep, includeSwaps);
            BuildEstimate(rep);
            rep.advice = PerfAdvice.Build(rep, androidAdvice);
            rep.adviceGoal = PerfLimits.Goal;
        }

        internal static void ApplyCounts(PerfReport rep, bool includeSwaps)
        {
            rep.includeSwaps = includeSwaps;
            float pcMb = 0, mobMb = 0;
            foreach (var t in rep.textures)
            {
                if (t.swapOnly && !includeSwaps) continue;
                pcMb += t.pcMb; mobMb += t.mobileMb;
            }
            Array.Copy(rep.pc, rep.mobile, rep.pc.Length);
            // Unity constraints are removed on Android, so only VRChat constraints count there.
            rep.mobile[(int)PerfMetric.Constraints] = rep.vrcConstraints;
            var a = rep.android;
            if (a.questKept)
            {
                rep.mobile[(int)PerfMetric.PhysBones] = a.keptPhysBones;
                rep.mobile[(int)PerfMetric.PhysBoneTransforms] = a.keptTransforms;
                rep.mobile[(int)PerfMetric.PhysBoneColliders] = a.keptColliders;
                rep.mobile[(int)PerfMetric.PhysBoneChecks] = a.keptChecks;
                rep.mobile[(int)PerfMetric.Contacts] = a.keptContacts;
            }
            rep.pc[(int)PerfMetric.TextureMemory] = pcMb;
            rep.mobile[(int)PerfMetric.TextureMemory] = mobMb;

            rep.pcWorst = rep.mobileWorst = PerfRank.Excellent;
            for (int i = 0; i < PerfLimits.MetricCount; i++)
            {
                var m = (PerfMetric)i;
                // Removed on Android: shown greyed in the window, never part of the Android rank.
                rep.pcRank[i] = rep.RankFor(m, rep.pc[i], false);
                rep.mobileRank[i] = rep.RankFor(m, rep.mobile[i], true);
                if (rep.pcRank[i] > rep.pcWorst) rep.pcWorst = rep.pcRank[i];
                if (rep.mobileRank[i] > rep.mobileWorst) rep.mobileWorst = rep.mobileRank[i];
            }
            if (rep.noReadWrite.Count > 0) rep.pcWorst = rep.mobileWorst = PerfRank.VeryPoor;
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

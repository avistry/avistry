using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed class PerfShaderGroup
    {
        internal string shader;
        internal readonly List<Material> materials = new List<Material>();
    }

    // What changes on Android: materials that need a Quest shader and the components VRChat removes there.
    // Reads only; objects tagged EditorOnly are skipped because they never reach the upload.
    internal sealed class PerfAndroidReport
    {
        internal readonly List<PerfShaderGroup> shaderGroups = new List<PerfShaderGroup>();
        internal int allowedMaterials, materialsNeedingQuestShader;
        internal int removedLights, removedAudio, removedUnityConstraints, removedCloth, removedColliders, removedRigidbodies;

        internal int RemovedTotal => removedLights + removedAudio + removedUnityConstraints + removedCloth + removedColliders + removedRigidbodies;

        // Set when VRCQuestTools' converter will remove some avatar dynamics at an Android upload; the kept counts then
        // replace the Android PhysBone, collider and contact numbers.
        internal bool questKept;
        internal int keptPhysBones, keptColliders, keptContacts;
        internal float keptTransforms, keptChecks;
    }

    internal static class PerfAndroid
    {
        const string QuestShaderPrefix = "VRChat/Mobile/";
        static readonly System.Lazy<HashSet<string>> s_allowedShaders = new System.Lazy<HashSet<string>>(() =>
        {
            try
            {
                var validation = Vrc.FindType("VRC.SDKBase.Validation.AvatarValidation");
                var names = validation?.GetField("ShaderWhiteList", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string[];
                return names?.Length > 0 ? new HashSet<string>(names, System.StringComparer.Ordinal) : null;
            }
            catch (System.Exception) { return null; }
        });

        internal static bool HasSdkShaderList => s_allowedShaders.Value != null;

        internal static bool AllowsShader(string name) => s_allowedShaders.Value?.Contains(name)
            ?? name.StartsWith(QuestShaderPrefix, System.StringComparison.Ordinal);

        internal static bool IsEditorOnly(Component c)
        {
            for (var t = c.transform; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        internal static int CountLive<T>(IEnumerable<T> components) where T : Component
        {
            int n = 0;
            foreach (var c in components) if (c != null && !IsEditorOnly(c)) n++;
            return n;
        }

        internal static PerfAndroidReport ScanShaders(IEnumerable<Material> materials)
        {
            var rep = new PerfAndroidReport();
            var byShader = new Dictionary<string, PerfShaderGroup>();
            foreach (var material in materials)
            {
                if (material == null) continue;
                var shader = material.shader;
                if (shader == null) continue;
                string name = shader.name;
                if (AllowsShader(name))
                {
                    rep.allowedMaterials++;
                    continue;
                }
                if (!byShader.TryGetValue(name, out var group))
                {
                    group = new PerfShaderGroup { shader = name };
                    byShader[name] = group;
                    rep.shaderGroups.Add(group);
                }
                group.materials.Add(material);
                rep.materialsNeedingQuestShader++;
            }
            rep.shaderGroups.Sort((a, b) => b.materials.Count.CompareTo(a.materials.Count));
            return rep;
        }

        internal static bool KeptByQuestTools(PerfReport rep, PerfMetric m) => rep.android.questKept &&
            (m == PerfMetric.PhysBones || m == PerfMetric.PhysBoneTransforms || m == PerfMetric.PhysBoneColliders
             || m == PerfMetric.PhysBoneChecks || m == PerfMetric.Contacts);

        /// <summary>Fills the kept counts on rep.android when VRCQuestTools will remove avatar dynamics at an Android upload.</summary>
        internal static void ReadQuestTools(PerfReport rep)
        {
            HashSet<Object> removed;
            try { removed = QuestRemoved(rep); }
            catch (System.Exception) { removed = null; }
            if (removed == null || removed.Count == 0) return;

            var a = rep.android;
            a.questKept = true;
            foreach (var pb in rep.physBones)
            {
                if (removed.Contains(pb.component)) continue;
                a.keptPhysBones++;
                a.keptTransforms += pb.transforms;
                // The converter clears a removed collider from the PhysBones it keeps.
                int colliders = 0;
                foreach (var c in pb.colliderRefs) if (!removed.Contains(c)) colliders++;
                a.keptChecks += (float)pb.transforms * colliders;
            }
            foreach (var c in rep.ComponentsOf(PerfMetric.PhysBoneColliders)) if (!removed.Contains(c)) a.keptColliders++;
            foreach (var c in rep.ComponentsOf(PerfMetric.Contacts)) if (!removed.Contains(c)) a.keptContacts++;
        }

        // Which dynamics VRCQuestTools removes is ToolUsage's answer; this only hands it the avatar's counted components.
        static HashSet<Object> QuestRemoved(PerfReport rep)
        {
            if (rep.root == null || !rep.hasDescriptor) return null;
            return ToolUsage.ForPerformance(rep.root).QuestRemovedDynamics(rep.physBones.Select(pb => pb.component),
                rep.ComponentsOf(PerfMetric.PhysBoneColliders), rep.ComponentsOf(PerfMetric.Contacts));
        }
    }
}

using System.Collections.Generic;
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
        internal int materialsNeedingQuestShader;
        internal int removedLights, removedAudio, removedUnityConstraints, removedCloth, removedColliders, removedRigidbodies;

        internal int RemovedTotal => removedLights + removedAudio + removedUnityConstraints + removedCloth + removedColliders + removedRigidbodies;
    }

    internal static class PerfAndroid
    {
        const string QuestShaderPrefix = "VRChat/Mobile/";

        internal static bool IsEditorOnly(Component c)
        {
            for (var t = c.transform; t != null; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        static int CountLive<T>(Transform root) where T : Component
        {
            int n = 0;
            foreach (var c in root.GetComponentsInChildren<T>(true)) if (c != null && !IsEditorOnly(c)) n++;
            return n;
        }

        internal static PerfAndroidReport Scan(Transform root, Renderer[] renderers)
        {
            var rep = new PerfAndroidReport();
            var byShader = new Dictionary<string, PerfShaderGroup>();
            var seen = new HashSet<Material>();
            foreach (var r in renderers)
            {
                if (r == null || IsEditorOnly(r)) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null || !seen.Add(m)) continue;
                    string name = m.shader.name;
                    if (name.StartsWith(QuestShaderPrefix, System.StringComparison.Ordinal)) continue;
                    if (!byShader.TryGetValue(name, out var g))
                    {
                        g = new PerfShaderGroup { shader = name };
                        byShader[name] = g;
                        rep.shaderGroups.Add(g);
                    }
                    g.materials.Add(m);
                    rep.materialsNeedingQuestShader++;
                }
            }
            rep.shaderGroups.Sort((a, b) => b.materials.Count.CompareTo(a.materials.Count));

            rep.removedLights = CountLive<Light>(root);
            rep.removedAudio = CountLive<AudioSource>(root);
            foreach (var c in root.GetComponentsInChildren<UnityEngine.Animations.IConstraint>(true))
                if (c is Component comp && comp != null && !IsEditorOnly(comp)) rep.removedUnityConstraints++;
            rep.removedCloth = CountLive<Cloth>(root);
            rep.removedColliders = CountLive<Collider>(root);
            rep.removedRigidbodies = CountLive<Rigidbody>(root);
            return rep;
        }
    }
}

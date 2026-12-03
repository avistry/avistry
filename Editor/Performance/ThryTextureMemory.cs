using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Avistry.Textures
{
    /// <summary>Reads Thry's current imported texture estimate without its session-wide mesh cache.</summary>
    internal static class ThryTextureMemory
    {
        internal const string Source = "Thry Avatar Performance Tools";
        internal const string Scope = "Current Unity imports. Includes hidden parts and base-layer material swaps when Thry reads them. Texture memory only, before upload processing.";

        internal readonly struct Reading
        {
            internal readonly long bytes;
            internal readonly BuildTarget activeBuildTarget;

            internal Reading(long bytes, BuildTarget activeBuildTarget)
            {
                this.bytes = bytes;
                this.activeBuildTarget = activeBuildTarget;
            }
        }

        static Type s_evaluatorType, s_vramType;
        static MethodInfo s_getMaterials, s_quickCalc, s_quality;

        internal static bool CanMeasureNow => !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling
            && !AnimationMode.InAnimationMode();

        internal static bool Available
        {
            get
            {
                Bind();
                return s_getMaterials != null && s_quickCalc != null;
            }
        }

        internal static bool TryMeasure(Transform root, out Reading reading)
        {
            reading = default;
            if (root == null || !CanMeasureNow) return false;
            var preview = default(Scene);
            GameObject probe = null;
            try
            {
                if (!Available ||
                    s_getMaterials.Invoke(null, new object[] { root.gameObject }) is not IEnumerable<Material>[] materialGroups ||
                    materialGroups.Length < 2 || materialGroups[1] == null) return false;
                var materials = materialGroups[1].Where(material => material != null).ToArray();
                var target = EditorUserBuildSettings.activeBuildTarget;
                if (materials.Length == 0)
                {
                    reading = new Reading(0, target);
                    return true;
                }

                // Thry's public calculator includes meshes. A meshless renderer retains its texture accounting and avoids touching that cache.
                preview = EditorSceneManager.NewPreviewScene();
                probe = EditorUtility.CreateGameObjectWithHideFlags("Avistry texture measurement", HideFlags.HideAndDontSave, typeof(SkinnedMeshRenderer));
                SceneManager.MoveGameObjectToScene(probe, preview);
                probe.GetComponent<SkinnedMeshRenderer>().sharedMaterials = materials;
                if (s_quickCalc.Invoke(null, new object[] { probe }) is not long bytes || bytes < 0) return false;
                reading = new Reading(bytes, target);
                return true;
            }
            catch (Exception) { return false; }
            finally
            {
                if (probe != null) Object.DestroyImmediate(probe);
                if (preview.IsValid()) EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        static void Bind()
        {
            // The calculator can load before the delayed package inventory refresh.
            var evaluator = CommunityTools.TypeOf("Thry.AvatarHelpers.AvatarEvaluator");
            var vram = CommunityTools.TypeOf("Thry.AvatarHelpers.TextureVRAM");
            if (evaluator == s_evaluatorType && vram == s_vramType) return;
            s_evaluatorType = evaluator;
            s_vramType = vram;
            s_getMaterials = PublicMethod(evaluator, "GetMaterials", typeof(IEnumerable<Material>[]), typeof(GameObject));
            s_quickCalc = PublicMethod(vram, "QuickCalc", typeof(long), typeof(GameObject));
            s_quality = PublicMethod(vram, "GetTextureQuality", null, typeof(long), typeof(bool));
        }

        internal static string TextureQuality(Reading reading)
        {
            bool android = reading.activeBuildTarget == BuildTarget.Android;
            if (!android && BuildPipeline.GetBuildTargetGroup(reading.activeBuildTarget) != BuildTargetGroup.Standalone) return null;
            Bind();
            try { return s_quality?.Invoke(null, new object[] { reading.bytes, android })?.ToString(); }
            catch (Exception) { return null; }
        }

        static MethodInfo PublicMethod(Type type, string name, Type result, params Type[] parameters)
        {
            try
            {
                var method = type?.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
                return method != null && (result == null ? method.ReturnType.IsEnum : method.ReturnType == result) ? method : null;
            }
            catch (Exception) { return null; }
        }
    }
}

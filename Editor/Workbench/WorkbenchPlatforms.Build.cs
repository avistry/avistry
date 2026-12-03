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
    internal sealed partial class WorkbenchPlatforms
    {
        sealed class BuildPreview : IDisposable
        {
            internal Transform source, processed;
            internal GameObject holder;
            internal Scene scene;
            internal string folder;
            internal BuildTarget target;
            internal string[] before, after;
            internal Feature[] switches;
            internal string[] switchLabels;
            internal WorkbenchPreviewRig rig;
            internal Bounds frame;

            public void Dispose()
            {
                try { rig?.Dispose(); }
                finally
                {
                    try
                    {
                        try { if (holder != null) Object.DestroyImmediate(holder); }
                        finally { if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene); }
                    }
                    finally
                    {
                        if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder) && !AssetDatabase.DeleteAsset(folder))
                            Debug.LogWarning("[Avistry] " + Loc.F("Unity could not remove the temporary preview folder {0}.", folder));
                    }
                }
            }
        }

        sealed class NdmfProcessor
        {
            internal MethodInfo canProcess, process;
            internal ConstructorInfo directory;
            internal PropertyInfo platform, successful, processedRoot;
        }

        static NdmfProcessor s_ndmf;
        static bool s_ndmfChecked;

        static NdmfProcessor Ndmf
        {
            get
            {
                if (!s_ndmfChecked)
                {
                    s_ndmf = FindNdmf();
                    s_ndmfChecked = true;
                }
                return s_ndmf;
            }
        }

        BuildPreview _build;
        bool _buildQuest;
        int _buildSwitch, _buildChoice;
        float _buildValue;
        Vector2 _buildOrbit;

        void CloseBuildPreview()
        {
            var preview = _build;
            if (preview == null) return;
            _build = null;
            try { preview.Dispose(); }
            finally { FeatureScanner.Invalidate(); }
        }

        void DrawBuildPreview(Action repaint)
        {
            if (_quest != null)
                _buildQuest = EditorGUILayout.ToggleLeft(Loc.T("Preview the paired Quest avatar"), _buildQuest);
            var root = _buildQuest && _quest != null ? _quest : _pc;
            if (_build != null && (_build.source != root || _build.target != EditorUserBuildSettings.activeBuildTarget))
            {
                Schedule(CloseBuildPreview, repaint);
                return;
            }
            if (Ndmf == null)
            {
                GUILayout.Label(Loc.T("Install a compatible NDM Framework version to inspect the processed avatar."), StudioGUI.Hint);
                return;
            }

            GUILayout.Label(Loc.F("{0} · Current build target: {1}", root.name, EditorUserBuildSettings.activeBuildTarget), StudioGUI.Hint);
            if (_build == null)
            {
                using (new EditorGUI.DisabledScope(!IsSceneAvatar(root)))
                {
                    if (GUILayout.Button(Loc.T("Run local preview…")) &&
                        StudioDialog.Ask(Loc.T("Run installed NDMF passes?"),
                            Loc.T("The installed passes run on a temporary avatar copy for the current Unity build target."),
                            Loc.T("Run preview"), Loc.T("Cancel")))
                        Schedule(() => StartBuildPreview(root), repaint);
                }
                return;
            }

            if (GUILayout.Button(Loc.T("Close processed preview"))) Schedule(CloseBuildPreview, repaint);
            for (int i = 0; i < _build.before.Length; i++)
                EditorGUILayout.LabelField(Loc.F("{0} → {1}", _build.before[i], _build.after[i]), EditorStyles.wordWrappedLabel);
            DrawBuildSwitches(repaint);

            Rect rect = GUILayoutUtility.GetRect(40, 260, GUILayout.ExpandWidth(true));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Orbit);
            if (Event.current.type == EventType.MouseDrag && Event.current.button == 0 && rect.Contains(Event.current.mousePosition))
            {
                Vector2 delta = Event.current.delta;
                _buildOrbit = new Vector2(_buildOrbit.x + delta.x * .5f, Mathf.Clamp(_buildOrbit.y + delta.y * .5f, -80f, 80f));
                Event.current.Use();
                repaint?.Invoke();
            }
            if (Event.current.type == EventType.Repaint)
            {
                var image = RenderBuildPreview(_build, rect, _buildOrbit);
                if (image != null) GUI.DrawTexture(rect, image, ScaleMode.StretchToFill, false);
            }
        }

        static RenderTexture RenderBuildPreview(BuildPreview preview, Rect rect, Vector2 orbit) =>
            preview.rig.RenderComparisonFrame(rect, preview.frame.center, Mathf.Max(.12f, preview.frame.extents.magnitude * 1.08f),
                orbit, WorkbenchPreviewRig.Lighting.Studio);

        void DrawBuildSwitches(Action repaint)
        {
            var features = _build.switches;
            if (features.Length == 0)
            {
                GUILayout.Label(Loc.T("No previewable switches were found in the processed controllers."), StudioGUI.Hint);
                return;
            }
            GUILayout.Label(Loc.T("Try a switch by sampling its visibility, material swaps and blend shapes."), StudioGUI.Hint);
            var labels = _build.switchLabels;
            labels[0] = Loc.T("Processed default");
            EditorGUI.BeginChangeCheck();
            int switchIndex = EditorGUILayout.Popup(Loc.T("Switch to try"), _buildSwitch, labels);
            int optionIndex = switchIndex == _buildSwitch ? _buildChoice : 0;
            float input = switchIndex == _buildSwitch ? _buildValue : 0f;
            Feature feature = switchIndex == 0 ? null : features[switchIndex - 1];
            float value = input;
            if (feature?.kind == FeatureKind.Switch)
            {
                input = EditorGUILayout.Toggle(Loc.T("Switch on"), input > .5f) ? 1f : 0f;
                value = input > .5f ? TogglePreview.OnValue(feature) : 0f;
            }
            else if (feature?.kind == FeatureKind.Slider)
                value = input = EditorGUILayout.Slider(Loc.T("Value"), input, 0f, 1f);
            else if (feature?.kind == FeatureKind.PickOne)
            {
                optionIndex = EditorGUILayout.Popup(Loc.T("Outfit choice"), optionIndex, feature.options.Select(o => o.label).ToArray());
                value = feature.options[optionIndex].optionValue;
            }
            if (EditorGUI.EndChangeCheck())
            {
                var session = _build;
                Schedule(() =>
                {
                    RefreshBuildFigure(session, feature, value);
                    _buildSwitch = switchIndex;
                    _buildChoice = optionIndex;
                    _buildValue = input;
                }, repaint);
            }
        }

        void StartBuildPreview(Transform root)
        {
            CloseBuildPreview();
            _build = ProcessPreview(root);
            _buildSwitch = _buildChoice = 0;
            _buildValue = 0;
            _buildOrbit = Vector2.zero;
        }

        static void RefreshBuildFigure(BuildPreview preview, Feature feature, float value)
        {
            var picks = feature == null ? Array.Empty<TogglePreview.ClipAt>() : TogglePreview.PickClips(feature, value).ToArray();
            var state = new SurfaceState(preview.processed, picks);
            var figure = state.WithPreview(() => new WorkbenchPreviewRig(preview.processed));
            preview.rig?.Dispose();
            preview.rig = figure;
        }

        static NdmfProcessor FindNdmf()
        {
            const BindingFlags PublicStatic = BindingFlags.Public | BindingFlags.Static;
            var processor = Vrc.FindType("nadena.dev.ndmf.AvatarProcessor");
            var provider = Vrc.FindType("nadena.dev.ndmf.platform.INDMFPlatformProvider");
            if (processor == null || provider == null) return null;
            var api = new NdmfProcessor
            {
                platform = Vrc.FindType("nadena.dev.ndmf.vrchat.VRChatPlatform")?.GetProperty("Instance", PublicStatic),
                canProcess = processor.GetMethod("CanProcessObject", new[] { typeof(GameObject) }),
                process = processor.GetMethod("ProcessAvatar", new[] { typeof(GameObject), provider }),
                directory = Vrc.FindType("nadena.dev.ndmf.OverrideTemporaryDirectoryScope")?.GetConstructor(new[] { typeof(string) }),
            };
            api.successful = api.process?.ReturnType.GetProperty("Successful");
            api.processedRoot = api.process?.ReturnType.GetProperty("AvatarRootObject");
            return api.canProcess != null && api.canProcess.IsStatic && api.canProcess.ReturnType == typeof(bool)
                && api.process != null && api.process.IsStatic && api.platform?.PropertyType == provider
                && api.directory != null && typeof(IDisposable).IsAssignableFrom(api.directory.DeclaringType)
                && api.successful?.PropertyType == typeof(bool) && api.processedRoot?.PropertyType == typeof(GameObject) ? api : null;
        }

        static BuildPreview ProcessPreview(Transform root)
        {
            var api = Ndmf;
            if (!IsSceneAvatar(root) || api == null)
                throw new InvalidOperationException(Loc.T("The avatar or its NDMF processor is unavailable."));

            var preview = new BuildPreview { source = root, target = EditorUserBuildSettings.activeBuildTarget };
            bool android = preview.target == BuildTarget.Android;
            preview.before = BuildNumbers(root, android);
            try
            {
                preview.scene = EditorSceneManager.NewPreviewScene();
                var holder = EditorUtility.CreateGameObjectWithHideFlags("Avistry processed preview", HideFlags.HideAndDontSave);
                preview.holder = holder;
                holder.SetActive(false);
                SceneManager.MoveGameObjectToScene(holder, preview.scene);
                var clone = Object.Instantiate(root.gameObject, holder.transform, true);
                clone.name = root.name;
                RequireIsolatedReferences(clone);
                if (!(bool)api.canProcess.Invoke(null, new object[] { clone }))
                    throw new InvalidOperationException(Loc.T("NDMF does not recognize this avatar copy."));
                string folderName = "Avistry Preview " + Guid.NewGuid().ToString("N");
                preview.folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", folderName));
                if (string.IsNullOrEmpty(preview.folder))
                    throw new InvalidOperationException(Loc.T("Unity could not create the temporary preview folder."));

                holder.SetActive(true);
                try
                {
                    using ((IDisposable)api.directory.Invoke(new object[] { preview.folder }))
                    {
                        object context;
                        try { context = api.process.Invoke(null, new[] { clone, api.platform.GetValue(null) }); }
                        catch (TargetInvocationException e)
                        {
                            throw new InvalidOperationException(Loc.T("NDMF could not process the preview. See the Unity Console."),
                                e.InnerException ?? e);
                        }
                        if (context == null || !(bool)api.successful.GetValue(context))
                            throw new InvalidOperationException(Loc.T("NDMF reported a processing error. See the Unity Console."));
                        if (!(api.processedRoot.GetValue(context) is GameObject result) || result == null || result == holder
                            || result.scene != preview.scene)
                            throw new InvalidOperationException(Loc.T("NDMF did not leave an avatar in the isolated preview scene."));
                        if (result.transform.parent != holder.transform) result.transform.SetParent(holder.transform, true);
                        preview.processed = result.transform;
                    }
                    preview.after = BuildNumbers(preview.processed, android);
                }
                finally { holder.SetActive(false); }
                var graph = FeatureScanner.ForRoot(preview.processed);
                preview.switches = graph == null || graph.failed ? Array.Empty<Feature>() : graph.features
                    .Where(f => CannotSample(f) == null && (f.kind != FeatureKind.PickOne || f.options.Count != 0)).ToArray();
                preview.switchLabels = new string[preview.switches.Length + 1];
                for (int i = 0; i < preview.switches.Length; i++)
                    preview.switchLabels[i + 1] = preview.switches[i].label;
                RefreshBuildFigure(preview, null, 0);
                preview.frame = preview.rig.Frame;
                return preview;
            }
            catch
            {
                preview.Dispose();
                throw;
            }
        }

        // A processor can follow scene references and can move unsaved assets into its generated asset container.
        static void RequireIsolatedReferences(GameObject clone)
        {
            foreach (var component in clone.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                using var serialized = new SerializedObject(component);
                using var property = serialized.GetIterator();
                var managed = new HashSet<long>();
                bool visitChildren = true;
                while (property.Next(visitChildren))
                {
                    visitChildren = property.propertyType != SerializedPropertyType.ManagedReference
                        || managed.Add(property.managedReferenceId);
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    Object reference = property.objectReferenceValue;
                    if (reference == null || EditorUtility.IsPersistent(reference)) continue;
                    var target = reference is Component part ? part.gameObject : reference as GameObject;
                    if (target == null)
                        throw new InvalidOperationException(Loc.T("Save the avatar's assets before running the processed preview."));
                    if (!target.transform.IsChildOf(clone.transform) && target != clone.transform.parent.gameObject)
                        throw new InvalidOperationException(Loc.T("A component references an object outside the avatar."));
                }
            }
        }

        static string[] BuildNumbers(Transform root, bool android)
        {
            var report = PerfScan.Run(root);
            PerfScan.ApplyCounts(report, includeSwaps: true);
            var descriptor = Vrc.DescriptorOn(root);
            var parameters = Vrc.ReadParams(Vrc.GetParameters(descriptor));
            var menus = Vrc.WalkMenu(Vrc.GetMenu(descriptor));
            return new[]
            {
                Loc.F("Estimated rank: {0}", PerfLimits.RankName(android ? report.mobileWorst : report.pcWorst)),
                Loc.F("{0:0} triangles", report.Value(PerfMetric.Triangles, android)),
                Loc.F("{0:0} material slots", report.Value(PerfMetric.MaterialSlots, android)),
                Loc.F("{0:0.##} MB textures", report.Value(PerfMetric.TextureMemory, android)),
                Loc.F("{0:0} PhysBones", report.Value(PerfMetric.PhysBones, android)),
                Loc.F("{0} menu items", menus.Where(p => !p.repeat).Sum(p => p.controls.Count)),
                Loc.F("{0} synced parameter bits", Vrc.SyncedBits(parameters)),
            };
        }
    }
}

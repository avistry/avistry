using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion
    {
        GameObject _garment;
        string _outfitName;
        bool _outfitDefaultOn;
        SkinnedMeshRenderer _fitPart;
        int _fitShape;
        string _fitMessage;
        WorkbenchPreviewRig _fitPreview;
        readonly List<ShapeTarget> _fitShapes = new List<ShapeTarget>();

        void ResetOutfit()
        {
            _garment = null;
            _fitPart = null;
            _fitShape = 0;
            _fitShapes.Clear();
            _fitMessage = null;
            _outfitName = "";
            _outfitDefaultOn = false;
        }

        void DrawOutfit()
        {
            StudioGUI.SubHead(Loc.T("Make a fitted outfit switch"));
            EditorGUILayout.HelpBox(Loc.T("Choose the clothing and body shapes it needs. Try both states before adding the switch."),
                MessageType.Info);

            var garment = (GameObject)EditorGUILayout.ObjectField(Loc.T("Garment"), _garment, typeof(GameObject), true);
            if (garment != _garment)
            {
                StopOutfitPreview();
                if (garment == null || garment.transform != _root && garment.transform.IsChildOf(_root))
                {
                    _garment = garment;
                    _outfitName = garment == null ? "" : garment.name;
                    _outfitDefaultOn = garment != null && garment.activeSelf;
                    _fitMessage = null;
                }
                else _fitMessage = Loc.T("The garment must be a child of the selected avatar.");
            }
            _outfitName = EditorGUILayout.TextField(Loc.T("Switch name"), _outfitName ?? "");
            _outfitDefaultOn = EditorGUILayout.Toggle(Loc.T("Wear by default"), _outfitDefaultOn);

            var part = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(Loc.T("Part with body shapes"),
                _fitPart, typeof(SkinnedMeshRenderer), true);
            if (part != _fitPart && (part == null || part.transform.IsChildOf(_root)))
            {
                _fitPart = part;
                _fitShape = 0;
            }
            DrawShapePicker(part != _fitPart);
            for (int i = 0; i < _fitShapes.Count; i++)
            {
                var fit = _fitShapes[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(fit.renderer == null ? fit.shape : fit.renderer.name + " / " + fit.shape);
                    if (GUILayout.Button(Loc.T("Remove"), EditorStyles.miniButton, GUILayout.Width(68)))
                    {
                        StopOutfitPreview();
                        _fitShapes.RemoveAt(i);
                        break;
                    }
                }
                using (var changed = new EditorGUI.ChangeCheckScope())
                {
                    fit.on = EditorGUILayout.Slider(Loc.T("Wearing"), fit.on, -100f, 100f);
                    fit.off = EditorGUILayout.Slider(Loc.T("Without"), fit.off, -100f, 100f);
                    if (changed.changed) StopOutfitPreview();
                }
            }

            var descriptor = Vrc.DescriptorOn(_root);
            if (_fitPreview != null && !CanUseFit()) StopOutfitPreview();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!CanUseFit() || EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    if (GUILayout.Button(Loc.T("Try wearing"))) PreviewFit(1f);
                    if (GUILayout.Button(Loc.T("Try without"))) PreviewFit(0f);
                }
                using (new EditorGUI.DisabledScope(_fitPreview == null))
                    if (GUILayout.Button(Loc.T("Stop preview"))) StopOutfitPreview();
            }
            if (_fitPreview != null)
            {
                var view = GUILayoutUtility.GetRect(20f, 245f, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint) DrawFace(_fitPreview, view, 0f, null, 1f);
            }
            using (new EditorGUI.DisabledScope(!CanUseFit() || descriptor == null || EditorUtility.IsPersistent(_root)
                || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button(Loc.T("Review and add switch"))) AddFit(descriptor);
            if (descriptor == null)
                EditorGUILayout.HelpBox(Loc.T("An avatar descriptor is needed to add the switch."), MessageType.Info);
            if (!string.IsNullOrEmpty(_fitMessage))
                EditorGUILayout.HelpBox(_fitMessage, MessageType.Info);
        }

        void DrawShapePicker(bool invalidPart)
        {
            if (invalidPart)
                EditorGUILayout.HelpBox(Loc.T("Choose a body part inside the selected avatar."), MessageType.Warning);
            var mesh = _fitPart == null ? null : _fitPart.sharedMesh;
            if (mesh == null || mesh.blendShapeCount == 0) return;
            var names = Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).ToArray();
            _fitShape = EditorGUILayout.Popup(Loc.T("Body shape"), Mathf.Clamp(_fitShape, 0, names.Length - 1), names);
            var shape = names[_fitShape];
            bool added = _fitShapes.Any(fit => fit.renderer == _fitPart && fit.shape == shape);
            using (new EditorGUI.DisabledScope(added))
            {
                if (!GUILayout.Button(Loc.T("Add body shape"), EditorStyles.miniButton)) return;
                StopOutfitPreview();
                _fitShapes.Add(new ShapeTarget
                {
                    renderer = _fitPart, shape = shape, off = _fitPart.GetBlendShapeWeight(_fitShape), on = 100f
                });
            }
        }

        bool CanUseFit() => ValidFit(_root, _garment, _outfitName, _fitShapes);

        static bool ValidFit(Transform root, GameObject garment, string name, IReadOnlyList<ShapeTarget> shapes) =>
            garment != null && !string.IsNullOrWhiteSpace(name) && CanAnimate(root, garment.transform)
            && shapes != null && shapes.Count > 0 && shapes.All(shape => shape != null && shape.renderer != null && CanAnimate(root, shape.renderer.transform)
                && shape.renderer.sharedMesh != null && shape.renderer.sharedMesh.GetBlendShapeIndex(shape.shape) >= 0
                && !float.IsNaN(shape.on) && !float.IsNaN(shape.off) && !float.IsInfinity(shape.on) && !float.IsInfinity(shape.off))
            && shapes.Select(shape => (shape.renderer, shape.shape)).Distinct().Count() == shapes.Count;

        static bool CanAnimate(Transform root, Transform part) => root != null && part != root && part.IsChildOf(root)
            && root.Find(AnimationUtility.CalculateTransformPath(part, root)) == part;

        internal static ToggleSpec FitSpec(Transform root, GameObject garment, string name, bool defaultOn, IReadOnlyList<ShapeTarget> shapes)
        {
            if (!ValidFit(root, garment, name, shapes)) throw new ArgumentException(Loc.T("Choose a garment and body shapes inside this avatar."));
            var spec = new ToggleSpec { kind = ToggleKind.Switch, name = name.Trim(), defaultOn = defaultOn };
            spec.targets.objects.Add(new ObjectTarget { go = garment });
            spec.targets.shapes.AddRange(shapes.Select(shape => new ShapeTarget
            {
                renderer = shape.renderer, shape = shape.shape, off = shape.off, on = shape.on,
            }));
            return spec;
        }

        void PreviewFit(float weight)
        {
            StopOutfitPreview();
            _fitMessage = null;
            try { _fitPreview = CreateFitPreview(_root, FitSpec(_root, _garment, _outfitName, _outfitDefaultOn, _fitShapes), weight > 0.5f); }
            catch (Exception e) { _fitMessage = e.Message; }
        }

        internal static WorkbenchPreviewRig CreateFitPreview(Transform root, ToggleSpec spec, bool wearing)
        {
            var build = ToggleBuilder.Build(spec, root, null);
            WorkbenchPreviewRig preview = null;
            try
            {
                if (!build.Ok) throw new InvalidOperationException(string.Join("\n", build.errors));
                preview = new WorkbenchPreviewRig(root);
                preview.Sample(WorkbenchPreviewRig.Pose.Original, build.clips[wearing ? 1 : 0].clip, 0f, null);
                return preview;
            }
            catch { preview?.Dispose(); throw; }
            finally { ToggleCreator.Discard(build); }
        }

        void StopOutfitPreview()
        {
            _fitPreview?.Dispose();
            _fitPreview = null;
        }

        void AddFit(Component descriptor)
        {
            StopOutfitPreview();
            var spec = FitSpec(_root, _garment, _outfitName, _outfitDefaultOn, _fitShapes);
            if (!ToggleCreator.UseModularAvatar(spec))
            {
                var page = Vrc.WalkMenu(Vrc.GetMenu(descriptor)).FirstOrDefault(candidate =>
                    !candidate.repeat && candidate.controls.Count < Vrc.MaxControlsPerPage);
                if (page == null)
                {
                    _fitMessage = Loc.T("The avatar needs a menu page with a free slot.");
                    return;
                }
                spec.menuPage = page.asset;
            }
            var plan = ToggleCreator.Plan(descriptor, spec);
            try
            {
                if (!plan.Ok)
                {
                    _fitMessage = string.Join("\n", plan.errors);
                    return;
                }
                string path = AnimationUtility.CalculateTransformPath(_garment.transform, _root);
                var weights = spec.targets.shapes.Select(shape => Loc.F("{0} · {1} · wearing {2:0.##}, without {3:0.##}",
                    AnimationUtility.CalculateTransformPath(shape.renderer.transform, _root), shape.shape, shape.on, shape.off));
                var details = ToggleCreator.Describe(descriptor, spec) + "\n\n" + Loc.F("Garment: {0}", path) + "\n" + string.Join("\n", weights);
                if (!StudioDialog.Ask(Loc.T("Add fitted outfit switch"), details, Loc.T("Add switch"), Loc.T("Cancel"))) return;
                _fitMessage = ToggleCreator.Create(descriptor, spec).message;
            }
            finally
            {
                ToggleCreator.Discard(plan);
            }
        }
    }
}

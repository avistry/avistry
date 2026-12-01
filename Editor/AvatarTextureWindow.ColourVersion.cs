using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // Saves the current recolour as new materials (named _ats, _ats_2, ...) so Create can swap between them.
        // The copies are made from the live recoloured material and the originals are then put back, so the
        // original Booth materials end up exactly as they were.
        internal string SaveColourVersion()
        {
            if (_material == null || _renderer == null || ByPart) return Loc.T("Choose a whole material first.");
            FinalizeRecolourIfIdle();
            if (!RecolourChanged) return Loc.T("Change a colour first, then save it as a version.");
            var part = _renderer;
            var root = TargetResolver.AvatarRoot(part);
            if (root == null || !QuickTargetStillMatches(part, _materialIndex, _material, _material.shader)) return QuickTargetChanged();
            var entries = _rcEntries.Where(e => e.material != null && !MaterialWriter.IsPoiyomiLocked(e.material)).ToList();
            if (entries.Count == 0)
                return Loc.T("None of the included materials can be saved: locked Poiyomi materials ignore colour changes until you unlock them.");

            EndStroke();
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            const string undoName = "Save colour version";
            Undo.SetCurrentGroupName(undoName);
            var copies = new List<Material>();
            var switchPairs = new List<(Renderer renderer, int slot, Material off, Material on)>();
            var made = new List<string>();
            string problem = null;
            try
            {
                foreach (var e in entries)
                {
                    var original = e.material;
                    var users = TargetResolver.FindMaterialUsers(root, original);
                    bool CanAssign() => this != null && original != null && users.SequenceEqual(TargetResolver.FindMaterialUsers(root, original));
                    string path = Exporter.CopyMaterial(original, users, CanAssign);
                    var copy = path == null ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (copy == null)
                    {
                        problem = Loc.T("A material copy could not be made, so nothing was changed.");
                        break;
                    }
                    made.Add(path);
                    copies.Add(copy);
                    foreach (var user in users)
                        if (user.renderer != null) switchPairs.Add((user.renderer, user.materialIndex, original, copy));
                }
                if (problem == null)
                {
                    MaterialWriter.FixPoiyomiKeywords(copies);
                    MaterialWriter.AfterLilToonEdit(copies);
                    foreach (var copy in copies)
                    {
                        GiveOwnMask(copy);
                        AssetDatabase.SaveAssetIfDirty(copy);
                    }

                    var recorded = entries.Select(e => (Object)e.material).Append(this).ToArray();
                    Undo.RecordObjects(recorded, undoName);
                    foreach (var e in entries)
                    {
                        Recolour.Restore(e);
                        if (e.family == ShaderFamily.LilToon && e.material.HasProperty("_BaseColor") && e.material.HasProperty("_Color"))
                            e.material.SetColor("_BaseColor", e.material.GetColor("_Color"));
                        EditorUtility.SetDirty(e.material);
                    }
                    _rcEntries.Clear();
                    _rc.hue = _rc.saturation = _rc.brightness = 0;
                    _rcMainTintOn = false;
                    _rcNeedsFinalize = false;
                    _needsRebuild = true;
                }
            }
            finally
            {
                Undo.FlushUndoRecordObjects();
                if (problem != null)
                {
                    Undo.RevertAllDownToGroup(group);
                    foreach (var p in made) AssetDatabase.DeleteAsset(p);
                }
                else
                {
                    Undo.SetCurrentGroupName(undoName);
                    Undo.CollapseUndoOperations(group);
                }
                Undo.IncrementCurrentGroup();
            }
            if (problem != null) return problem;

            Repaint();
            SceneView.RepaintAll();
            _lastSwitchDescriptor = Vrc.DescriptorOn(root);
            _lastSwitchPairs = switchPairs;
            string saved = copies.Count == 1
                ? Loc.T("Saved a colour version on 1 material. The originals are not changed.")
                : Loc.F("Saved a colour version on {0} materials. The originals are not changed.", copies.Count);
            Toast(saved, MessageType.Info, 8f, Loc.T("Make a switch"), MakeColourSwitch, null, null, group);
            return null;
        }

        // What the last save put on the avatar, so "Make a switch" can fill the Create tab with one swap per slot.
        [System.NonSerialized] Component _lastSwitchDescriptor;
        [System.NonSerialized] List<(Renderer renderer, int slot, Material off, Material on)> _lastSwitchPairs;

        bool PrepareColourSwitch()
        {
            if (_lastSwitchDescriptor == null || _lastSwitchPairs == null || _lastSwitchPairs.Count == 0) return false;
            FeaturesView.RequestColourSwitch(_lastSwitchDescriptor, _lastSwitchPairs);
            return true;
        }

        void MakeColourSwitch()
        {
            PrepareColourSwitch();
            Shell.Navigate(AvistryContext.Features, "Create");
        }

        // Opens Textures on this part's material and lands on Recolour, for the Create tab's hint.
        internal static void OpenOnRecolour(Renderer part, Material material)
        {
            AvistryContext.RequestEditTexture(part, material);
            // Queued after the request's own delayCall, so the part is already picked when the tab changes.
            EditorApplication.delayCall += () =>
            {
                // A refused or cancelled part change must not leave the window on Recolour for another part.
                var w = Shown();
                if (w != null && w._renderer == part && w._material == material) w.SetTab(Tab.Colour);
            };
        }

        // The partial-recolour mask file is rewritten by the next partial recolour, so each saved version keeps its own copy.
        void GiveOwnMask(Material copy)
        {
            string maskProp = RecolourMask.MaskProperty(copy);
            var mask = maskProp != null ? copy.GetTexture(maskProp) : null;
            if (mask == null || mask != _rcMask) return;
            string src = AssetDatabase.GetAssetPath(mask);
            string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(copy)).Replace("\\", "/");
            string dst = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + copy.name + "_mask.png");
            if (AssetDatabase.CopyAsset(src, dst)) copy.SetTexture(maskProp, AssetDatabase.LoadAssetAtPath<Texture>(dst));
        }

        // The part names count only when the part has one material, so a body mesh that also carries clothes does not hide them.
        string RecolourLeftOut(Material m)
        {
            if (m == null) return null;
            if (_rcLeftOut.TryGetValue(m, out var tag)) return tag;
            var root = TargetResolver.AvatarRoot(_renderer);
            var names = new List<string> { m.name };
            bool soleBody = false;
            if (root != null)
            {
                foreach (var user in TargetResolver.FindMaterialUsers(root, m))
                    if (user.renderer != null && user.renderer.sharedMaterials.Length == 1) names.Add(user.renderer.name);
                var body = BodyMesh(root);
                soleBody = body != null && body.sharedMaterials.Length == 1 && body.sharedMaterials[0] == m;
            }
            tag = Recolour.SkinOrEyes(m, names, soleBody);
            _rcLeftOut[m] = tag;
            return tag;
        }

        // The avatar descriptor is reached by name so the VRChat SDK stays an optional dependency.
        static SkinnedMeshRenderer BodyMesh(Transform root)
        {
            foreach (var c in root.GetComponents<Component>())
            {
                if (c == null || c.GetType().Name != "VRCAvatarDescriptor") continue;
                return c.GetType().GetField("VisemeSkinnedMesh")?.GetValue(c) as SkinnedMeshRenderer;
            }
            return null;
        }

    }
}

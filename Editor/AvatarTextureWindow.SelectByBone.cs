using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        const float DefaultBoneThreshold = 0.5f;

        bool CanSelectByBone => _uv != null && !_needsRebuild && _uv.HasSkin;

        internal HashSet<Transform> BoneSet(Transform root, bool includeChildren)
        {
            var set = new HashSet<Transform>();
            if (root == null) return set;
            if (includeChildren) foreach (var t in root.GetComponentsInChildren<Transform>(true)) set.Add(t);
            else set.Add(root);
            return set;
        }

        internal List<int> PiecesOnBone(Transform root, bool includeChildren, float threshold) =>
            _uv == null ? new List<int>() : _uv.IslandsOnBones(BoneSet(root, includeChildren), threshold);

        // Humanoid bones first, then every bone the part is skinned to.
        internal List<(string label, Transform bone)> BoneChoices()
        {
            var list = new List<(string, Transform)>();
            if (_uv == null) return list;
            var skin = _uv.SkinBones();
            var skinSet = new HashSet<Transform>(skin);
            bool Used(Transform t) => t.GetComponentsInChildren<Transform>(true).Any(skinSet.Contains);
            var animator = _renderer != null ? _renderer.GetComponentInParent<Animator>() : null;
            var listed = new HashSet<Transform>();
            if (animator != null && animator.isHuman)
                for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
                {
                    var t = animator.GetBoneTransform(b);
                    if (t == null || !listed.Add(t) || !Used(t)) continue;
                    list.Add((ObjectNames.NicifyVariableName(b.ToString()), t));
                }
            foreach (var t in skin)
                if (listed.Add(t)) list.Add((t.name, t));
            return list;
        }

        internal int ApplyBonePick(Transform bone, bool includeChildren, float threshold, bool add, bool remove)
        {
            var pieces = PiecesOnBone(bone, includeChildren, threshold);
            if (pieces.Count == 0)
            {
                Toast(Loc.T("No piece sits mostly on that bone. Try a lower weight or include the child bones."), MessageType.Info, 4f);
                return 0;
            }
            ApplySelection(pieces, add, remove);
            return pieces.Count;
        }

        void DrawSelectByBoneButton(Rect rect)
        {
            var content = new GUIContent(Loc.T("By bone…"), Loc.T("Select the pieces that move with a bone, such as an arm or the head."));
            StudioGUI.Count("select.byBone", rect);
            if (RectButtonWhy(rect, content, CanSelectByBone ? null : Loc.T("Pick a part that bends with a skeleton"), EditorStyles.miniButton))
                PopupWindow.Show(rect, new BonePopup(this));
        }

        sealed class BonePopup : PopupWindowContent
        {
            readonly AvatarTextureWindow _owner;
            readonly List<(string label, Transform bone)> _bones;
            Transform _bone;
            Transform _shownBone;
            bool _children = true;
            float _threshold = DefaultBoneThreshold;
            Vector2 _scroll;
            (Transform, bool, float) _countKey;
            int _count = -1;

            public BonePopup(AvatarTextureWindow owner) { _owner = owner; _bones = owner.BoneChoices(); }

            public override Vector2 GetWindowSize() => new Vector2(260f, 300f);

            public override void OnGUI(Rect rect)
            {
                if (_owner == null || _owner._uv == null) { editorWindow.Close(); return; }
                // The count line is decided during Layout so a click cannot change the control count mid-pass.
                if (Event.current.type == EventType.Layout) _shownBone = _bone;
                GUILayout.Label(Loc.T("Select the pieces on a bone"), EditorStyles.boldLabel);
                if (_bones.Count == 0) { GUILayout.Label(Loc.T("This part has no bones."), StudioGUI.Hint); return; }
                _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(150f));
                foreach (var (label, bone) in _bones)
                {
                    var r = GUILayoutUtility.GetRect(0f, 18f, GUILayout.ExpandWidth(true));
                    if (_bone == bone) EditorGUI.DrawRect(r, new Color(.24f, .48f, .9f, .35f));
                    if (GUI.Button(r, label, EditorStyles.label)) _bone = bone;
                }
                GUILayout.EndScrollView();
                _children = EditorGUILayout.ToggleLeft(Loc.T("Include child bones"), _children);
                _threshold = EditorGUILayout.Slider(new GUIContent(Loc.T("Weight"), Loc.T("How much of a face must follow the bone for it to count.")), _threshold, .1f, 1f);
                if (_shownBone != null)
                {
                    var key = (_shownBone, _children, _threshold);
                    if (_count < 0 || !key.Equals(_countKey)) { _count = _owner.PiecesOnBone(_shownBone, _children, _threshold).Count; _countKey = key; }
                    GUILayout.Label(_count == 1 ? Loc.T("1 piece on this bone") : Loc.F("{0} pieces on this bone", _count), StudioGUI.Hint);
                }
                using (new EditorGUI.DisabledScope(_shownBone == null || _count == 0))
                {
                    if (GUILayout.Button(new GUIContent(Loc.T("Select"), Loc.T("Shift adds to the selection, Ctrl takes away from it."))))
                    {
                        var e = Event.current;
                        _owner.ApplyBonePick(_bone, _children, _threshold, e.shift, e.control || e.command);
                        editorWindow.Close();
                        GUIUtility.ExitGUI();
                    }
                }
            }
        }
    }
}

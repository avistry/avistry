using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion
    {
        const string EyeSettings = "customEyeLookSettings";
        static readonly string[] s_eyeStates =
        {
            "eyesLookingStraight", "eyesLookingUp", "eyesLookingDown", "eyesLookingLeft", "eyesLookingRight"
        };
        static readonly string[] s_eyeDirections = { "Straight", "Up", "Down", "Left", "Right" };
        static readonly Vector2[] s_eyeTargets =
        {
            Vector2.zero, new Vector2(0f, 20f), new Vector2(0f, -20f), new Vector2(-25f, 0f), new Vector2(25f, 0f)
        };
        Transform _leftEye, _rightEye;
        Vector3 _leftAngles, _rightAngles;
        Vector2 _eyeTarget;
        float _eyeDistance = 8f;
        int _eyeDirection;
        bool _eyeEdits;

        void DrawEyes()
        {
            StudioGUI.SubHead(Loc.T("Eye alignment"));
            var descriptor = Vrc.DescriptorOn(_root);
            var configured = ReadEyes(descriptor, 0, out var neutralLeft, out var neutralRight, out var mappedLeft, out var mappedRight);
            var leftSource = EyePart(Loc.T("Left eye"), _leftEye, mappedLeft, HumanBodyBones.LeftEye);
            var rightSource = EyePart(Loc.T("Right eye"), _rightEye, mappedRight, HumanBodyBones.RightEye);
            if (leftSource != _leftEye || rightSource != _rightEye)
            {
                _leftEye = leftSource;
                _rightEye = rightSource;
                _eyeEdits = false;
            }
            if (_leftEye == null || _rightEye == null || _leftEye == _rightEye)
            {
                EditorGUILayout.HelpBox(Loc.T("Assign two different eye bones inside this avatar."), MessageType.Info);
                return;
            }

            var labels = System.Array.ConvertAll(s_eyeDirections, Loc.T);
            var direction = EditorGUILayout.Popup(Loc.T("Eye Look state"), _eyeDirection, labels);
            if (!_eyeEdits || direction != _eyeDirection) LoadEyeDirection(descriptor, direction);
            bool mapped = configured && mappedLeft == _leftEye && mappedRight == _rightEye;
            if (!mapped)
            {
                neutralLeft = _leftEye.localRotation;
                neutralRight = _rightEye.localRotation;
                EditorGUILayout.HelpBox(Loc.T("Enable bone-based Eye Look on the avatar and pick its configured eyes to save a state."),
                    MessageType.Info);
            }

            _eyeTarget.x = EditorGUILayout.Slider(Loc.T("Target left or right"), _eyeTarget.x, -55f, 55f);
            _eyeTarget.y = EditorGUILayout.Slider(Loc.T("Target up or down"), _eyeTarget.y, -40f, 40f);
            _eyeDistance = EditorGUILayout.Slider(Loc.T("Target distance"), _eyeDistance, 2f, 20f);
            FaceCameraControls();

            var rig = FaceRig();
            var left = rig.Find(_leftEye);
            var right = rig.Find(_rightEye);
            if (left == null || right == null) return;
            rig.Sample(WorkbenchPreviewRig.Pose.Original, null, 0f, null);

            Vector3 eyeCentre = (left.position + right.position) * 0.5f;
            float eyeSpacing = Vector3.Distance(left.position, right.position);
            float reach = Mathf.Max(0.08f, eyeSpacing * _eyeDistance);
            Vector3 target = eyeCentre + Quaternion.Euler(-_eyeTarget.y, _eyeTarget.x, 0f) * Vector3.forward * reach;
            _leftAngles = EditorGUILayout.Vector3Field(Loc.T("Left rotation"), _leftAngles);
            _rightAngles = EditorGUILayout.Vector3Field(Loc.T("Right rotation"), _rightAngles);
            left.localRotation = Quaternion.Euler(_leftAngles);
            right.localRotation = Quaternion.Euler(_rightAngles);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(Loc.T("Aim both at target")))
                {
                    _leftAngles = Aim(left, EyeAxis(left, neutralLeft), target).eulerAngles;
                    _rightAngles = Aim(right, EyeAxis(right, neutralRight), target).eulerAngles;
                }
                if (GUILayout.Button(Loc.T("Reset state preview"))) LoadEyeDirection(descriptor, _eyeDirection);
            }

            left.localRotation = Quaternion.Euler(_leftAngles);
            right.localRotation = Quaternion.Euler(_rightAngles);
            Vector3 leftAxis = EyeAxis(left, neutralLeft);
            Vector3 rightAxis = EyeAxis(right, neutralRight);
            float leftError = Vector3.Angle(leftAxis, target - left.position);
            float rightError = Vector3.Angle(rightAxis, target - right.position);
            EditorGUILayout.LabelField(Loc.F("Target error   Left {0:F1}°   Right {1:F1}°", leftError, rightError));
            if (Mathf.Abs(leftError - rightError) > 8f)
                EditorGUILayout.HelpBox(Loc.T("One eye is farther from the target. Check the rotation values before saving."),
                    MessageType.Warning);

            var view = GUILayoutUtility.GetRect(20f, 220f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                DrawFace(rig, view, _faceYaw, (eyeCentre + target * 0.25f) / 1.25f, 2.4f);
                EyeGuide(rig.Camera, view, left.position, left.position + leftAxis * reach * 0.4f, Loc.T("Left"), new Color(0.45f, 0.77f, 1f));
                EyeGuide(rig.Camera, view, right.position, right.position + rightAxis * reach * 0.4f, Loc.T("Right"), new Color(1f, 0.57f, 0.79f));
                EyeGuide(rig.Camera, view, null, target, Loc.T("Target"), new Color(1f, 0.91f, 0.38f));
            }

            bool canSave = mapped && !EditorUtility.IsPersistent(_root)
                && !EditorApplication.isPlayingOrWillChangePlaymode;
            using (new EditorGUI.DisabledScope(!canSave))
            {
                if (GUILayout.Button(Loc.T("Apply this Eye Look state")) && StudioDialog.Ask(Loc.T("Apply eye rotations"),
                    Loc.F("Update the selected avatar's '{0}' Eye Look state? Ctrl+Z restores it.", labels[_eyeDirection]),
                    Loc.T("Apply rotations"), Loc.T("Cancel")))
                    ApplyEyeState(descriptor, _leftEye, _rightEye, _eyeDirection, Quaternion.Euler(_leftAngles), Quaternion.Euler(_rightAngles));
            }
        }

        Transform EyePart(string label, Transform current, Transform configured, HumanBodyBones human)
        {
            if (current == null)
            {
                if (configured != null && configured.IsChildOf(_root)) current = configured;
                else
                {
                    var animator = _root.GetComponent<Animator>();
                    if (animator != null && animator.avatar != null && animator.isHuman)
                        current = animator.GetBoneTransform(human);
                }
            }

            var next = (Transform)EditorGUILayout.ObjectField(label, current, typeof(Transform), true);
            return next != null && next != _root && next.IsChildOf(_root) ? next : null;
        }

        void LoadEyeDirection(Component descriptor, int direction)
        {
            _eyeDirection = direction;
            _eyeTarget = s_eyeTargets[direction];
            _eyeDistance = 8f;
            var found = ReadEyes(descriptor, direction, out var l, out var r, out var mappedLeft, out var mappedRight)
                && mappedLeft == _leftEye && mappedRight == _rightEye;
            _leftAngles = found ? l.eulerAngles : _leftEye.localEulerAngles;
            _rightAngles = found ? r.eulerAngles : _rightEye.localEulerAngles;
            _eyeEdits = true;
        }

        static bool ReadEyes(Component descriptor, int direction, out Quaternion left, out Quaternion right,
            out Transform leftEye, out Transform rightEye)
        {
            left = right = Quaternion.identity;
            leftEye = rightEye = null;
            if (descriptor == null || direction < 0 || direction >= s_eyeStates.Length) return false;
            using (var serialized = new SerializedObject(descriptor))
            {
                var eye = serialized.FindProperty(EyeSettings);
                var state = eye?.FindPropertyRelative(s_eyeStates[direction]);
                var lp = state?.FindPropertyRelative("left");
                var rp = state?.FindPropertyRelative("right");
                leftEye = eye?.FindPropertyRelative("leftEye")?.objectReferenceValue as Transform;
                rightEye = eye?.FindPropertyRelative("rightEye")?.objectReferenceValue as Transform;
                var gazeMode = eye?.FindPropertyRelative("eyeGazeMode");
                if (serialized.FindProperty("enableEyeLook") is SerializedProperty enabled && !enabled.boolValue) return false;
                if (gazeMode?.propertyType == SerializedPropertyType.Enum && gazeMode.enumValueIndex >= 0
                    && gazeMode.enumValueIndex < gazeMode.enumNames.Length && gazeMode.enumNames[gazeMode.enumValueIndex] == "FaceTracking") return false;
                if (lp == null || rp == null || lp.propertyType != SerializedPropertyType.Quaternion
                    || rp.propertyType != SerializedPropertyType.Quaternion || leftEye == null || rightEye == null) return false;
                left = lp.quaternionValue.normalized;
                right = rp.quaternionValue.normalized;
                return true;
            }
        }

        internal static bool ApplyEyeState(Component descriptor, Transform leftEye, Transform rightEye, int direction, Quaternion leftRotation, Quaternion rightRotation)
        {
            if (descriptor == null || leftEye == null || rightEye == null || leftEye == rightEye
                || !leftEye.IsChildOf(descriptor.transform) || !rightEye.IsChildOf(descriptor.transform)
                || EditorUtility.IsPersistent(descriptor) || EditorApplication.isPlayingOrWillChangePlaymode
                || !ReadEyes(descriptor, direction, out _, out _, out var mappedLeft, out var mappedRight)
                || mappedLeft != leftEye || mappedRight != rightEye) return false;
            using (var serialized = new SerializedObject(descriptor))
            {
                var eye = serialized.FindProperty(EyeSettings);
                var state = eye.FindPropertyRelative(s_eyeStates[direction]);
                var left = state.FindPropertyRelative("left");
                var right = state.FindPropertyRelative("right");
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                string undoName = Loc.T("Set Eye Look rotations");
                Undo.SetCurrentGroupName(undoName);
                Undo.RecordObject(descriptor, undoName);
                left.quaternionValue = leftRotation;
                right.quaternionValue = rightRotation;
                bool changed = serialized.ApplyModifiedProperties();
                PrefabUtility.RecordPrefabInstancePropertyModifications(descriptor);
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(group);
                return changed;
            }
        }

        internal static Vector3 EyeAxis(Transform eye, Quaternion neutral)
        {
            var restWorld = eye.parent.rotation * neutral;
            return eye.rotation * (Quaternion.Inverse(restWorld) * Vector3.forward);
        }

        internal static Quaternion Aim(Transform eye, Vector3 axis, Vector3 target)
        {
            Vector3 direction = target - eye.position;
            if (direction.sqrMagnitude < 0.000001f) return eye.localRotation;
            var world = Quaternion.FromToRotation(axis, direction.normalized) * eye.rotation;
            return Quaternion.Inverse(eye.parent.rotation) * world;
        }

        static void EyeGuide(Camera camera, Rect rect, Vector3? start, Vector3 end, string label, Color colour)
        {
            if (!OnView(end, out var tip)) return;
            if (start.HasValue && OnView(start.Value, out var origin))
            {
                Handles.BeginGUI();
                using (new Handles.DrawingScope(colour)) Handles.DrawAAPolyLine(2f, origin, tip);
                Handles.EndGUI();
            }
            EditorGUI.DrawRect(new Rect(tip.x - 3f, tip.y - 3f, 6f, 6f), colour);
            GUI.Label(new Rect(tip.x + 5f, tip.y - 11f, Mathf.Min(52f, rect.xMax - tip.x), 20f), label, EditorStyles.whiteMiniLabel);

            bool OnView(Vector3 point, out Vector3 pixel)
            {
                Vector3 p = camera.WorldToViewportPoint(point);
                pixel = new Vector3(rect.x + rect.width * p.x, rect.yMax - rect.height * p.y, 0f);
                return p.z > 0f && p.x >= 0f && p.x <= 1f && p.y >= 0f && p.y <= 1f;
            }
        }
    }
}

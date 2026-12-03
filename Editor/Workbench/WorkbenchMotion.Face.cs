using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion
    {
        WorkbenchPreviewRig _faceRig;
        float _faceYaw;

        WorkbenchPreviewRig FaceRig()
        {
            if (_faceRig == null) _faceRig = new WorkbenchPreviewRig(_root);
            return _faceRig;
        }

        void ClearFaceRig()
        {
            _faceRig?.Dispose();
            _faceRig = null;
        }

        void ResetFace()
        {
            _leftEye = _rightEye = null;
            _eyeDirection = 0;
            _eyeEdits = false;
            _faceYaw = 0f;
            _expressionMesh = null;
            _activeShapes.Clear();
            _expressionSearch = "";
            _shapeCheck = null;
            _shapePage = 0;
            _expressionFrame = 0f;
            _clipA = _clipB = null;
            _gestures = null;
        }

        void FaceCameraControls()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _faceYaw = EditorGUILayout.Slider(Loc.T("Camera angle"), _faceYaw, -180f, 180f);
                if (GUILayout.Button(Loc.T("Refresh preview"), EditorStyles.miniButton, GUILayout.Width(106)))
                {
                    ClearFaceRig();
                    ClearExpressionClips();
                }
            }
        }

        static void DrawFace(WorkbenchPreviewRig rig, Rect view, float yaw, Vector3? centre, float zoom)
        {
            float radius = Mathf.Max(0.06f, rig.Frame.extents.magnitude / zoom);
            var image = rig.Render(view, centre ?? rig.Frame.center, radius, new Vector2(yaw, 0), WorkbenchPreviewRig.Lighting.Studio, false);
            if (image != null) GUI.DrawTexture(view, image, ScaleMode.StretchToFill);
        }
    }
}

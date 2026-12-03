using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchMotion : IDisposable
    {
        Transform _root;
        int _tab;
        WorkbenchPhysBoneView _physBones;

        internal void Draw(Transform root, Action repaint)
        {
            if (root != _root)
            {
                Dispose();
                _root = root;
                ResetOutfit();
                ResetFace();
            }
            if (_root == null)
            {
                EditorGUILayout.HelpBox(Loc.T("Choose an avatar first."), MessageType.Info);
                return;
            }

            var tab = StudioGUI.Segmented(_tab, new[]
            {
                new GUIContent(Loc.T("PhysBones")),
                new GUIContent(Loc.T("Outfit fit")),
                new GUIContent(Loc.T("Eyes")),
                new GUIContent(Loc.T("Expressions"))
            });
            if (tab != _tab)
            {
                StopOutfitPreview();
                ClearPhysBones();
                ClearFaceRig();
                _tab = tab;
            }

            switch (_tab)
            {
                case 0: (_physBones ??= new WorkbenchPhysBoneView()).Draw(_root, repaint); break;
                case 1: DrawOutfit(); break;
                case 2: DrawEyes(); break;
                case 3: DrawExpressions(); break;
            }
        }

        public void Dispose()
        {
            StopOutfitPreview();
            ClearPhysBones();
            ClearFaceRig();
            ClearExpressionClips();
        }

        void ClearPhysBones()
        {
            _physBones?.Dispose();
            _physBones = null;
        }
    }
}

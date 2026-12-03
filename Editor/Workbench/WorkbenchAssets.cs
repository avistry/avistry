using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    internal sealed partial class WorkbenchAssets
    {
        int _tab;
        string _assetMessage;

        internal void Draw(Transform root)
        {
            if (root == null) return;
            _tab = StudioGUI.Segmented(_tab, new[]
            {
                new GUIContent(Loc.T("Colour roles")),
                new GUIContent(Loc.T("Asset usage")),
                new GUIContent(Loc.T("Texture exports"))
            });
            try
            {
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                {
                    switch (_tab)
                    {
                        case 0: DrawColours(root); break;
                        case 1: DrawUsage(root); break;
                        case 2: DrawExports(); break;
                    }
                }
            }
            catch (Exception ex) when (!(ex is ExitGUIException))
            {
                _assetMessage = Loc.F("Could not complete the action ({0}).", ex.GetType().Name);
            }
            if (!string.IsNullOrEmpty(_assetMessage)) EditorGUILayout.HelpBox(_assetMessage, MessageType.Info);
        }
    }
}

using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        // The same ask-then-unlock as Recolour, for tools that need one Poiyomi material unlocked. True when it is unlocked now.
        bool UnlockForFeature(Material material, string purpose)
        {
            if (material == null) return false;
            if (!MaterialWriter.IsPoiyomiLocked(material)) return true;
            if (!ConfirmUnlock(new[] { material }, purpose)) return false;
            EditorUtility.DisplayProgressBar(Loc.T("Avistry"), Loc.T("Unlocking Poiyomi materials…"), 0.5f);
            try { MaterialWriter.UnlockPoiyomi(new[] { material }); }
            finally { EditorUtility.ClearProgressBar(); }
            if (!MaterialWriter.IsPoiyomiLocked(material)) return true;
            Toast(Loc.T("The material is still locked. Unlock it in the Poiyomi inspector."), MessageType.Warning, 6f);
            return false;
        }

        // A button for a locked Poiyomi material; the click runs later, outside the layout pass.
        void DrawUnlockButton(string tooltip, System.Action<bool> afterUnlock, string purpose)
        {
            using (new EditorGUI.DisabledScope(!MaterialWriter.CanUnlockPoiyomi))
                if (GUILayout.Button(new GUIContent(Msg.BtnUnlock, tooltip), EditorStyles.miniButton, GUILayout.Width(80)))
                {
                    var material = _material;
                    EditorApplication.delayCall += () =>
                    {
                        if (this == null || material != _material) return;
                        afterUnlock?.Invoke(UnlockForFeature(material, purpose));
                        Repaint();
                    };
                }
        }
    }
}

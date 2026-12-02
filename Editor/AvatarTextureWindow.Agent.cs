using UnityEditor;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [System.NonSerialized] AgentBar _agentBar;

        AgentBar HelperBar => _agentBar ??= new AgentBar();

        void AgentToast(string text) => Toast(text, MessageType.Info, 5f);

        internal void UndoHelperEdit()
        {
            if (!AgentApi.UndoLast(this, "undo_last").ok)
                Toast(Loc.T("Unity’s Edit menu shows which action Undo will take back."));
            Repaint();
        }
    }
}

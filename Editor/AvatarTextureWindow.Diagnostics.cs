using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow
    {
        [System.NonSerialized] bool _titleUnsaved;

        void RefreshWindowTitle()
        {
            _titleUnsaved = _unsaved && _recipe != null && _recipe.layers.Count > 0;
            string label = !ShowingTextures ? Loc.F("Avistry · {0}", ModuleBar.NameOf(Shell.Module))
                : _automationSandbox ? Loc.T("Avistry Textures (test)") : Loc.T("Avistry Textures");
            if (_titleUnsaved) label += " ●";
            if (UpdateCheck.IsDevBuild) label += " " + Loc.T("(dev)");
            titleContent = new GUIContent(label, DiagnosticsReport.Logo, Loc.F("Avistry {0}", Version));
        }

        string BuildDiagnostics() => DiagnosticsReport.Build(_renderer, _material, _slots);

        internal void ShowErrorDialog(string title, System.Exception e)
        {
            if (e is System.OperationCanceledException) return;
            if (SupportSession.LogSaveFailure(e)) OfferDiagnostics(title);
            else Toast(title, UnityEditor.MessageType.Error);
        }

        internal void OfferDiagnostics(string reason, UnityEditor.MessageType type = UnityEditor.MessageType.Error)
        {
            // Toasts draw on the texture canvas only; the module pages get Unity's window notification instead.
            if (!ShowingTextures)
            {
                ShowNotification(new GUIContent(reason), 8);
                return;
            }
            Toast(reason, type, 12f, Loc.T("Review report"), () => CopyDiagnosticsFlow(), Msg.BtnOpenConsole, OpenConsole);
        }

        [System.NonSerialized] string _uvMissingWarned;

        // Every rebuild of the same part would repeat this, so it shows once per part and channel.
        void WarnMissingUvChannel(int channel)
        {
            if (_uv == null || _uv.meshesMissingChannel.Count == 0 || _renderer == null) return;
            string key = _renderer.GetInstanceID() + ":" + channel;
            if (key == _uvMissingWarned) return;
            _uvMissingWarned = key;
            Toast(Loc.F("UV{0} is missing on {1}, so UV0 is used there.", channel, string.Join(", ", _uv.meshesMissingChannel)), UnityEditor.MessageType.Info, 5f);
        }

        internal string CopyDiagnosticsFlow()
        {
            string text = BuildDiagnostics();
            if (!DiagnosticsReport.SkipPreview) DiagnosticsWindow.Show(text);
            return text;
        }
    }
}

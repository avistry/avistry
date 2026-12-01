using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    partial class AvatarTextureWindow : IModuleHost
    {
        internal ModuleShell Shell
        {
            get
            {
                if (_shellState == null) _shellState = ModuleShellState.Create();
                return _shellState.Shell;
            }
        }

        internal bool ShowingTextures => _shellState == null || _shellState.Shell.ShowingTextures;

        NavEntry TexturesEntry => new NavEntry { module = AvistryContext.Textures, page = _tab.ToString() };

        float IModuleHost.Width => position.width;
        bool IModuleHost.Alive => this != null;

        void IModuleHost.Navigate(string module, string page, string focus) => Shell.Navigate(module, page, focus);
        ModuleShell IModuleHost.NavShell => Shell;

        void ActivateShell()
        {
            var shell = Shell;
            shell.TexturesUsable = e => !Enum.TryParse<Tab>(e.page, out var t) || TabAvailable(t, out _);
            shell.ShowTexturesPage = e =>
            {
                if (Enum.TryParse<Tab>(e.page, out var t) && t != _tab && TabAvailable(t, out _)) SetTab(t);
            };
            shell.ModuleChanged = OnModuleChanged;
            shell.Activate(this, AvistryContext.Textures);
        }

        void OnModuleChanged()
        {
            if (!ShowingTextures) PauseTextureInteraction();
            RefreshWindowTitle();
            SceneView.RepaintAll();
            Repaint();
        }

        // Navigation is normally applied on this window's next Layout. Calls from outside its OnGUI (opening the
        // window, edit requests, tests) apply it at once, as that Layout would.
        void ApplyNavNow()
        {
            var shell = Shell;
            shell.HandleNavInput(new Event { type = EventType.Layout });
            if (shell.ShowingTextures) shell.Observe(TexturesEntry);
        }

        internal void SwitchToTexturesNow()
        {
            if (ShowingTextures) return;
            Shell.Navigate(AvistryContext.Textures);
            ApplyNavNow();
        }

        // Ends anything half-done on the texture so nothing keeps drawing or listening while another module shows.
        void PauseTextureInteraction()
        {
            EndStroke();
            CancelSceneGradient();
            CancelMarquee();
            CancelGradientDrag();
            CancelImageDrag();
            CancelMixedMergePreview();
            SetPickForPaint(false);
            ClearScenePiecePreview();
            _eyedropperArmed = false;
            _scenePickArmed = false;
            if (_matchPick != MatchPick.None) CancelMatchPick();
            SceneView.RepaintAll();
        }

        // Uses a separate window already showing Animations & Toggles; otherwise switches this one, so Back returns
        // to the texture tab.
        void ShowFeatures(Component descriptor, string featureId)
        {
            var other = AvistryShellWindow.FindShowing(AvistryContext.Features);
            if (other != null && other != Shell && other.Host is EditorWindow w && w != null)
            {
                w.Show();
                w.Focus();
                other.ShowFeatures(descriptor, featureId);
                return;
            }
            Shell.ShowFeatures(descriptor, featureId);
        }

        // Another module picking an avatar changes what the Pick tab offers and notes.
        [InitializeOnLoadMethod]
        static void HookAvatarChanged() => AvistryContext.AvatarChanged += () =>
        {
            foreach (var w in s_open) if (w != null) w.Repaint();
        };

        [InitializeOnLoadMethod]
        static void HookEditRequests() => AvistryContext.EditTextureRequested += (r, m, t) =>
        {
            AvatarTextureWindow target = null;
            foreach (var w in s_open)
                if (w != null && !w._automationSandbox) { target = w; break; }
            if (target == null) target = Shown();
            target?.EditPart(r, m, t);
        };

        // Same path as picking the part and material by hand: the switch is confirmed first and can be undone.
        internal void EditPart(Renderer r, Material m, Texture tex = null)
        {
            if (r == null) return;
            SwitchToTexturesNow();
            int mi = m == null ? -1 : Array.IndexOf(r.sharedMaterials, m);
            if (r != _renderer)
            {
                if (!ConfirmTargetChange("part")) return;
                SetRenderer(r);
                if (mi > 0) _materialIndex = mi;
            }
            else if (mi >= 0 && mi != _materialIndex)
            {
                if (!ConfirmTargetChange("material")) return;
                Undo.RecordObject(this, "Change material");
                RememberSelectionBeforeSwitch();
                _materialIndex = mi;
                _slotIndex = 0;
                _slotChosenByUser = false;
                _selection.Clear();
                ClearFaceSelection();
                _needsRebuild = true;
            }
            else if (tex != null && _slots != null && CurrentSlot?.texture != tex)
            {
                int si = _slots.FindIndex(s => s.texture == tex);
                if (si >= 0)
                {
                    if (!ConfirmTargetChange("texture")) return;
                    Undo.RecordObject(this, "Change texture");
                    ChooseSlot(si);
                }
            }
            // Rebuild picks the slot that holds this texture, so a normal map or mask row opens that texture.
            if (tex != null && _needsRebuild) _pendingTexture = tex;
            Focus();
            Repaint();
        }
    }
}

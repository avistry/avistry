using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // A window that shows one Avistry module at a time, with the module bar on top. Animations & Toggles,
    // Performance, Modules and Updates are thin subclasses; each only names the module it opens on.
    internal abstract class AvistryShellWindow : EditorWindow, IModuleHost
    {
        [SerializeField] ModuleShell _shell = new ModuleShell();

        protected abstract string HomeModule { get; }
        protected abstract Vector2 MinSize { get; }

        internal ModuleShell Shell => _shell ??= new ModuleShell();

        public float Width => position.width;
        public bool Alive => this != null;

        public void Navigate(string module, string page = null, string focus = null) => Shell.Navigate(module, page, focus);
        public ModuleShell NavShell => Shell;

        protected virtual void OnEnable()
        {
            minSize = MinSize;
            Shell.ModuleChanged = RefreshTitle;
            Shell.Activate(this, HomeModule);
            RefreshTitle();
            SupportSession.Open(this);
        }

        protected virtual void OnDisable()
        {
            Shell.Deactivate();
            SupportSession.Close(this);
        }

        [NonSerialized] AgentBar _agentBar;

        void OnGUI()
        {
            var shell = Shell;
            var agent = _agentBar ??= new AgentBar();
            float agentH = agent.Height(position.width);
            var content = new Rect(0, ModuleBar.Height + agentH, position.width, position.height - ModuleBar.Height - agentH);
            agent.BlockInput(content, null);
            shell.HandleNavInput(Event.current);
            var bar = new Rect(0, 0, position.width, ModuleBar.Height);
            if (Event.current.type == EventType.Repaint) EditorStyles.toolbar.Draw(bar, false, false, false, false);
            shell.DrawBar(new Rect(0, 0, Mathf.Min(bar.width, shell.BarWidth(position.width)), ModuleBar.Height));
            ModuleBar.DrawRight(bar, shell);
            agent.Draw(new Rect(0, ModuleBar.Height, position.width, agentH), null, null,
                static () => AvatarTextureWindow.AutoFind(false));
            shell.DrawBody(content);
            AgentBar.DrawCover(content);
        }

        void RefreshTitle()
        {
            string title = Loc.F("Avistry · {0}", ModuleBar.NameOf(Shell.Module));
            if (UpdateCheck.IsDevBuild) title += " " + Loc.T("(dev)");
            titleContent = new GUIContent(title, DiagnosticsReport.Logo);
        }

        internal static Type WindowTypeFor(string id) =>
            id == AvistryContext.Features ? typeof(FeaturesWindow)
            : id == AvistryContext.Performance ? typeof(PerformanceWindow)
            : id == AvistryContext.Updates ? typeof(UpdatesWindow)
            : id == AvatarWorkbenchModule.Id ? typeof(AvatarWorkbenchWindow)
            : typeof(ModulesWindow);

        // Focuses a window already showing the module, else switches a window of the preferred type to it, else
        // opens one. ownWindow always opens a new window. Returns the shell now showing the module (null for Textures).
        internal static ModuleShell OpenModule(string id, Type preferred, bool ownWindow = false)
        {
            if (id == AvistryContext.Textures)
            {
                AvatarTextureWindow.Open(false);
                return null;
            }
            preferred ??= WindowTypeFor(id);
            AvistryShellWindow w;
            if (ownWindow)
            {
                w = (AvistryShellWindow)CreateInstance(preferred);
                w.Show();
            }
            else
            {
                var showing = FindShowing(id);
                if (showing != null)
                {
                    var host = (EditorWindow)showing.Host;
                    host.Show();
                    host.Focus();
                    return showing;
                }
                w = null;
                foreach (var o in Resources.FindObjectsOfTypeAll(preferred))
                    if (o is AvistryShellWindow x && x != null) { w = x; break; }
                if (w == null) w = (AvistryShellWindow)GetWindow(preferred);
                w.Show();
            }
            w.Focus();
            if (w.Shell.Module != id) w.Shell.Navigate(id);
            return w.Shell;
        }

        // A shell in any open Avistry window, the Textures window included, that is showing this module now.
        internal static ModuleShell FindShowing(string id)
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<AvistryShellWindow>())
                if (w != null && w.Shell.Module == id) return w.Shell;
            foreach (var s in Resources.FindObjectsOfTypeAll<ModuleShellState>())
            {
                if (s == null || s.Shell.Module != id || !(s.Shell.Host is AvatarTextureWindow t) || t == null || t.AutoSandbox) continue;
                return s.Shell;
            }
            return null;
        }
    }
}

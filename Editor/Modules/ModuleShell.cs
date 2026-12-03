using System;
using UnityEditor;
using UnityEngine;

namespace Avistry.Textures
{
    // A module drawn inside a host window. Activate and Deactivate take over what OnEnable and OnDisable did.
    internal interface IModuleView
    {
        void Activate(IModuleHost host);
        void Deactivate();
        void OnGUI(Rect r);
        string Page { get; }
        string Focus { get; }
        void Apply(string page, string focus);
    }

    // The module switcher and its history for one window. Navigate, Back and Forward only queue a change; it is
    // applied at the start of the next Layout so Layout and Repaint always draw the same controls.
    [Serializable]
    internal sealed class ModuleShell
    {
        [SerializeField] string _module = "";
        [SerializeField] ModuleHistory _history = new ModuleHistory();
        [SerializeField] FeaturesView _features;
        [SerializeField] PerformanceView _performance;
        [SerializeField] ModulesView _modules;
        [SerializeField] UpdatesView _updates;
        [SerializeField] UploadCheckView _upload;
        [SerializeField] AvatarWorkbenchView _workbench;

        [NonSerialized] IModuleHost _host;
        [NonSerialized] string _home, _activeView;
        [NonSerialized] bool _hasPending, _replaceNext;
        [NonSerialized] int _pendingStep;
        [NonSerialized] NavEntry _pending;
        [NonSerialized] float _noticeHeight;

        // The one transient message of the window. Layout decides whether it is shown, so the body never jumps mid-frame.
        [NonSerialized] StudioGUI.ToastSpec _toast;
        [NonSerialized] Action _toastAction, _toastUndo;
        [NonSerialized] bool _toastLive, _toastHover, _toastTicking;
        [NonSerialized] double _toastExpiry;
        [NonSerialized] float _toastHeight;

        // Set by the Textures window, which owns the Textures tabs.
        [NonSerialized] internal Func<NavEntry, bool> TexturesUsable;
        [NonSerialized] internal Action<NavEntry> ShowTexturesPage;
        [NonSerialized] internal Action ModuleChanged;

        internal string Module => _module;
        internal IModuleHost Host => _host;
        internal ModuleHistory History => _history ??= new ModuleHistory();
        internal bool ShowingTextures => _module == AvistryContext.Textures;
        internal bool HostsTextures => _home == AvistryContext.Textures;
        internal bool CanBack => History.CanBack(Usable);
        internal bool CanForward => History.CanForward(Usable);

        internal FeaturesView Features => _features ??= new FeaturesView();
        internal PerformanceView Performance => _performance ??= new PerformanceView();
        internal ModulesView Modules => _modules ??= new ModulesView();
        internal UpdatesView Updates => _updates ??= new UpdatesView();
        internal UploadCheckView UploadCheck => _upload ??= new UploadCheckView();

        // The page now shown, or null for Textures (its host window draws it). The shell bar asks it for header extras.
        internal IModuleView ActiveView => View(_module);

        IModuleView View(string id)
        {
            switch (id)
            {
                case AvistryContext.Features: return Features;
                case AvistryContext.Performance: return Performance;
                case AvistryContext.Modules: return Modules;
                case AvistryContext.Updates: return Updates;
                case AvistryContext.UploadCheck: return UploadCheck;
                case AvatarWorkbenchModule.Id: return _workbench ??= new AvatarWorkbenchView();
                default: return null;
            }
        }

        internal void Activate(IModuleHost host, string home)
        {
            _host = host;
            _home = home;
            if (string.IsNullOrEmpty(_module) || (!HostsTextures && _module == AvistryContext.Textures)
                || (_module != AvistryContext.Textures && View(_module) == null)) _module = home;
            ActivateView();
        }

        internal void Deactivate() => DeactivateView();

        void ActivateView()
        {
            if (_activeView == _module) return;
            DeactivateView();
            View(_module)?.Activate(_host);
            _activeView = _module;
        }

        void DeactivateView()
        {
            if (_activeView == null) return;
            View(_activeView)?.Deactivate();
            _activeView = null;
        }

        internal void Navigate(string module, string page = null, string focus = null)
        {
            _pending = new NavEntry { module = module, page = page, focus = focus };
            _pendingStep = 0;
            _hasPending = true;
            _host?.Repaint();
        }

        internal void Back() { _pendingStep = -1; _hasPending = true; _host?.Repaint(); }

        internal void Forward() { _pendingStep = 1; _hasPending = true; _host?.Repaint(); }

        // Opens the Features module here on this avatar and, when given, on that switch.
        internal void ShowFeatures(Component descriptor, string featureId)
        {
            Navigate(AvistryContext.Features);
            Features.Show(descriptor, featureId);
        }

        internal bool Usable(NavEntry e)
        {
            if (e.module == AvistryContext.Textures) return HostsTextures && (TexturesUsable == null || TexturesUsable(e));
            if (e.module == AvistryContext.Modules || e.module == AvistryContext.Updates || e.module == AvistryContext.UploadCheck) return true;
            var m = ModuleRegistry.Find(e.module);
            return m != null && m.Available && ModuleRegistry.IsEnabled(e.module);
        }

        // The Textures window records its own entries; other modules are recorded here.
        internal void Observe(NavEntry e)
        {
            History.Observe(e, _replaceNext);
            _replaceNext = false;
        }

        void ApplyPending()
        {
            if (!_hasPending) return;
            _hasPending = false;
            NavEntry e;
            if (_pendingStep == 0) e = _pending;
            else
            {
                if (!(_pendingStep < 0 ? History.TryBack(Usable, out e) : History.TryForward(Usable, out e))) return;
                // Going back never pushes; if the target has to be adjusted, the entry it lands on is rewritten.
                _replaceNext = true;
            }
            Apply(e);
        }

        void Apply(NavEntry e)
        {
            if (e.module == AvistryContext.Textures && !HostsTextures)
            {
                var fwd = e;
                EditorApplication.delayCall += () => AvatarTextureWindow.OpenOn(fwd);
                return;
            }
            if (e.module != AvistryContext.Textures && View(e.module) == null) return;
            if (e.module != _module)
            {
                ClearToast();
                _module = e.module;
                ActivateView();
                ModuleChanged?.Invoke();
            }
            if (e.module == AvistryContext.Textures) ShowTexturesPage?.Invoke(e);
            else View(e.module).Apply(e.page, e.focus);
            _host?.Repaint();
        }

        // Called first in the host's OnGUI. On Layout it applies the queued change and records where the window is.
        internal void HandleNavInput(Event e)
        {
            if (e.type == EventType.Layout)
            {
                ApplyPending();
                var v = View(_module);
                if (v != null) Observe(new NavEntry { module = _module, page = v.Page, focus = v.Focus });
                return;
            }
            if (EditorGUIUtility.editingTextField) return;
            int step = 0;
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseUp) && (e.button == 3 || e.button == 4) && GUIUtility.hotControl == 0)
            {
                if (e.type == EventType.MouseUp) step = e.button == 3 ? -1 : 1;
                e.Use();
            }
            else if (e.type == EventType.KeyDown)
            {
                if (e.alt && !e.control && !e.shift && !e.command)
                {
                    // Alt+1, 2, 3 jump to a module. Unity itself uses Ctrl+digit, so they do not clash.
                    string jump = ModuleBar.ModuleForAltKey(e.keyCode);
                    if (jump != null)
                    {
                        // Textures is always reachable: from another window it opens the Textures window.
                        if (jump == AvistryContext.Textures || Usable(new NavEntry { module = jump }))
                        {
                            if (jump != _module) Navigate(jump);
                            e.Use();
                        }
                        return;
                    }
                    step = e.keyCode == KeyCode.LeftArrow ? -1 : e.keyCode == KeyCode.RightArrow ? 1 : 0;
                }
                else if (Application.platform == RuntimePlatform.OSXEditor && e.command && !e.alt && !e.shift)
                    step = e.keyCode == KeyCode.LeftBracket ? -1 : e.keyCode == KeyCode.RightBracket ? 1 : 0;
                if ((step < 0 && !CanBack) || (step > 0 && !CanForward)) step = 0;
                if (step != 0) e.Use();
            }
            if (step < 0) Back();
            else if (step > 0) Forward();
        }

        // One text, at most one action and an Undo. A new toast replaces the one showing.
        internal void Toast(string text, MessageType type = MessageType.Info, string actionLabel = null, Action action = null, Action undo = null, float seconds = 5f)
        {
            // Textures draws its own toast, so a stored one would surface late on another page.
            if (string.IsNullOrEmpty(text) || ShowingTextures) return;
            _toast = new StudioGUI.ToastSpec { text = text, type = type, actionLabel = string.IsNullOrEmpty(actionLabel) || action == null ? null : actionLabel, canUndo = undo != null };
            _toastAction = action;
            _toastUndo = undo;
            _toastExpiry = EditorApplication.timeSinceStartup + Mathf.Max(1f, seconds);
            _toastLive = true;
            if (!_toastTicking)
            {
                _toastTicking = true;
                EditorApplication.update += ToastTick;
            }
            _host?.Repaint();
        }

        internal bool ToastShowing => _toastLive;

        void ClearToast()
        {
            _toastLive = false;
            _toastAction = _toastUndo = null;
            _host?.Repaint();
        }

        // Runs outside OnGUI, so hiding the strip never changes the controls of a pass already under way.
        // Hovering only pushes the end time back; it never changes the layout.
        void ToastTick()
        {
            if (!_toastLive || _host == null || !_host.Alive)
            {
                _toastLive = false;
                _toastTicking = false;
                EditorApplication.update -= ToastTick;
                return;
            }
            double now = EditorApplication.timeSinceStartup;
            if (_toastHover && _toastExpiry - now < 2.0) _toastExpiry = now + 2.0;
            if (now < _toastExpiry) return;
            ClearToast();
            _toastTicking = false;
            EditorApplication.update -= ToastTick;
        }

        internal float BarWidth(float windowWidth) => ModuleBar.Width(this, windowWidth);

        internal void DrawBar(Rect r) => ModuleBar.Draw(r, this);

        internal void DrawBody(Rect r)
        {
            if (ShowingTextures) return;
            var v = View(_module);
            if (v == null) return;
            // Decided on Layout only, so a notice that appears mid-frame cannot change the controls between events.
            if (Event.current.type == EventType.Layout) _noticeHeight = UpdateNotice.Height(r.width);
            float offer = LanguageOffer.HeightNow();
            if (offer > 0f)
            {
                GUILayout.BeginArea(new Rect(r.x, r.y, r.width, offer));
                LanguageOffer.Draw();
                GUILayout.EndArea();
                r.yMin += offer;
            }
            if (_noticeHeight > 0f)
            {
                UpdateNotice.Draw(new Rect(r.x, r.y, r.width, _noticeHeight));
                r.yMin += _noticeHeight;
            }
            if (Event.current.type == EventType.Layout) _toastHeight = _toastLive ? StudioGUI.ToastHeight : 0f;
            Rect toastRect = default;
            if (_toastHeight > 0f)
            {
                toastRect = new Rect(r.x + 4f, r.yMax - _toastHeight - 4f, r.width - 8f, _toastHeight);
                r.yMax -= _toastHeight + 6f;
            }
            GUILayout.BeginArea(r);
            v.OnGUI(new Rect(0, 0, r.width, r.height));
            GUILayout.EndArea();
            if (_toastHeight > 0f) DrawToast(toastRect);
        }

        void DrawToast(Rect r)
        {
            _toastHover = r.Contains(Event.current.mousePosition);
            var spec = _toast;
            switch (StudioGUI.ToastStrip(r, spec))
            {
                case StudioGUI.ToastHit.Action: { var a = _toastAction; ClearToast(); a?.Invoke(); break; }
                case StudioGUI.ToastHit.Undo: { var u = _toastUndo; ClearToast(); u?.Invoke(); break; }
                case StudioGUI.ToastHit.Close: ClearToast(); break;
            }
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace GlassDesktop
{
    /// Something the top bar can hold. It follows the theme and the settings by itself, and collapses when it is off or has nothing to show.
    /// Each bar makes its own items; what they read from is shared. Dispose when the bar closes. UI thread.
    public abstract class BarItem : Decorator, IDisposable
    {
        protected bool Disposed { get; private set; }
        internal BarButton Button; bool _on;

        protected BarItem() { VerticalAlignment = VerticalAlignment.Stretch; Theme.Changed += OnTheme; Settings.Changed += OnSettings; }
        void OnTheme() { Build(); if (Button != null) Button.On = _on; Update(); }
        void OnSettings() { Configure(); Update(); }

        /// Makes the visuals in the current theme.
        protected abstract void Build();
        /// Starts or stops the source, by the settings.
        protected virtual void Configure() { }
        /// Fills the visuals.
        protected abstract void Update();
        protected void Begin() { Build(); Configure(); Update(); }

        /// Keeps the button marked while its panel is open.
        public void SetOpen(bool on) { _on = on; if (Button != null) Button.On = on; }

        /// Physical pixels, for BarPanel.Toggle: the panel's right edge lines up with the item's, as far as the monitor allows.
        internal void Anchor(Action<double, double> to)
        {
            var src = PresentationSource.FromVisual(this) as HwndSource; if (src == null || to == null) return;
            var w = src.Handle; Native.RECT r; Native.GetWindowRect(w, out r); var scale = src.CompositionTarget.TransformToDevice.M11;
            var m = new Native.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO)) }; Native.GetMonitorInfo(Native.MonitorFromWindow(w, 2), ref m);
            to(Math.Min(m.rcMonitor.Right, PointToScreen(new Point(ActualWidth, 0)).X + BarPanel.PadRight * scale), r.Bottom);
        }
        /// For news that arrives on other threads.
        protected void Post(Action a) { if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if (!Disposed) a(); })); }

        public void Dispose() { if (Disposed) return; Disposed = true; Theme.Changed -= OnTheme; Settings.Changed -= OnSettings; Release(); }
        protected virtual void Release() { }
    }
}

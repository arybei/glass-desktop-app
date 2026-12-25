using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace GlassDesktop
{
    /// The last things copied, in memory only. Follows Settings.Current.ClipboardHistory by itself; off means not listening and nothing kept. UI thread.
    public sealed class ClipboardHistory : IDisposable
    {
        public const int MaxEntries = 50; internal const long MaxBytes = 100L << 20;
        readonly ClipboardWorker _worker; readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; readonly List<ClipData> _all = new List<ClipData>(); readonly long _cap; int _turn;
        public bool IsOn { get; private set; }
        public int Count => _all.Count;
        public event Action Changed;
        /// Newest first.
        internal IReadOnlyList<ClipData> Entries => _all;

        public ClipboardHistory() : this(ClipboardWorker.Shared, MaxBytes) { }
        internal ClipboardHistory(ClipboardWorker worker, long cap) { _worker = worker; _cap = cap; Settings.Changed += Follow; Follow(); }
        void Follow()
        {
            var on = Settings.Current.ClipboardHistory; if (on == IsOn) return; IsOn = on; var turn = ++_turn;
            if (on) _worker.Listen(d => _ui.BeginInvoke(new Action(() => { if (turn == _turn) Add(d); })));       // a copy read before "off" must not arrive after it
            else { _worker.Listen(null); _all.Clear(); }
            Changed?.Invoke();
        }
        internal void Add(ClipData d)
        {
            var i = _all.FindIndex(x => x.Key == d.Key); if (i >= 0) { d = _all[i]; _all.RemoveAt(i); }
            _all.Insert(0, d);
            for (var n = _all.Count - 1; n > 0 && (_all.Count > MaxEntries || _all.Sum(x => x.Bytes) > _cap); n--) if (!_all[n].Pinned) _all.RemoveAt(n);
            if (!d.Pinned && _all.Sum(x => x.Bytes) > _cap) _all.RemoveAt(0);      // pins alone fill the memory
            Changed?.Invoke();
        }
        internal void Pin(ClipData d, bool on) { if (!_all.Contains(d)) return; d.Pinned = on; Changed?.Invoke(); }
        internal void Remove(ClipData d) { if (_all.Remove(d)) Changed?.Invoke(); }
        /// Forgets everything that is not pinned.
        public void Clear() { if (_all.RemoveAll(x => !x.Pinned) > 0) Changed?.Invoke(); }
        /// Back on the clipboard and to the top of the list. done runs on the UI thread.
        internal void PutBack(ClipData d, Action<bool> done)
        {
            _worker.Write(d, ok => _ui.BeginInvoke(new Action(() => { if (ok && IsOn && _all.Contains(d)) Add(d); done(ok); })));
        }
        public void Dispose() { Settings.Changed -= Follow; IsOn = false; _turn++; _worker.Listen(null); _all.Clear(); }
    }
}

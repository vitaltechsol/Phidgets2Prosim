using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Application log sink: every line goes to the session file (<see cref="FileLogger"/>, immediately) and to a
    /// <see cref="LogView"/> on screen, errors in red.
    ///
    /// Log calls come from ProSim / Phidget callback threads. Marshalling each line to the UI thread with a synchronous
    /// Invoke made every caller wait for the UI (a light test fires ~200 outputs, each logging a line), so lines are
    /// queued here and appended to the view in batches by a UI timer. Lines logged before a view is attached
    /// (services are wired before the form's controls exist) stay queued until <see cref="Attach"/>.
    /// </summary>
    internal sealed class UiLog : IDisposable
    {
        /// <summary>The red of errors (the taskbar dot uses it too).</summary>
        public static readonly Color ErrorColor = Color.FromArgb(239, 68, 68);

        private const int FlushIntervalMs = 100;
        private const int MaxLinesPerFlush = 2000;

        private readonly ConcurrentQueue<KeyValuePair<string, bool>> _queue = new ConcurrentQueue<KeyValuePair<string, bool>>();
        private readonly StringBuilder _run = new StringBuilder();
        private readonly List<KeyValuePair<string, bool>> _runs = new List<KeyValuePair<string, bool>>();
        private LogView _view;
        private Timer _timer;

        /// <summary>Errors shown since the last Clear / Acknowledge (the log tab shows the count).</summary>
        public int UnseenErrors { get; private set; }

        /// <summary>Raised on the UI thread when <see cref="UnseenErrors"/> changes.</summary>
        public event Action UnseenErrorsChanged;

        private void SetUnseen(int n)
        {
            if (UnseenErrors == n) return;
            UnseenErrors = n;
            UnseenErrorsChanged?.Invoke();
        }

        /// <summary>Starts showing queued and future lines in <paramref name="view"/>. Call on the UI thread.</summary>
        public void Attach(LogView view)
        {
            _view = view;
            _timer = new Timer { Interval = FlushIntervalMs };
            _timer.Tick += (s, e) => Flush();
            _timer.Start();
        }

        public void Info(string message)
        {
            FileLogger.LogInfo(message);
            _queue.Enqueue(new KeyValuePair<string, bool>(DateTime.Now.ToLongTimeString() + ": " + message, false));
        }

        public void Error(string message)
        {
            FileLogger.LogError(message);
            _queue.Enqueue(new KeyValuePair<string, bool>(DateTime.Now.ToLongTimeString() + " - ** ERROR ** : " + message, true));
        }

        /// <summary>Empties the on-screen log (the session file is untouched).</summary>
        public void Clear()
        {
            _view?.Clear();
            SetUnseen(0);
        }

        /// <summary>Marks the errors as seen (the tab count and the taskbar dot go away); they stay red in the log.</summary>
        public void Acknowledge() => SetUnseen(0);

        // One append per flush, with consecutive lines of the same kind joined into one coloured run (errors are rare,
        // so a batch is usually a single run)
        private void Flush()
        {
            if (_view == null || _view.IsDisposed || _queue.IsEmpty) return;

            _runs.Clear();
            _run.Clear();
            bool runIsError = false;
            int errors = 0, n = 0;
            while (n < MaxLinesPerFlush && _queue.TryDequeue(out var item))
            {
                if (_run.Length > 0 && item.Value != runIsError)
                {
                    _runs.Add(new KeyValuePair<string, bool>(_run.ToString(), runIsError));
                    _run.Clear();
                }
                runIsError = item.Value;
                _run.Append(item.Key).Append('\n');
                if (item.Value) errors++;
                n++;
            }
            if (_run.Length > 0) _runs.Add(new KeyValuePair<string, bool>(_run.ToString(), runIsError));

            _view.Append(_runs);
            if (errors > 0) SetUnseen(UnseenErrors + errors);
        }

        public void Dispose()
        {
            _timer?.Stop();
            _timer?.Dispose();
        }
    }

    /// <summary>
    /// The on-screen log: read-only text with a colour per run (errors red, the rest in the view's ForeColor). Text can
    /// be selected and copied (Ctrl+C, or right-click > Copy). Appending keeps what the user selected and where they
    /// scrolled to; it follows new lines only while the view is scrolled to the bottom. Painting is held off during an
    /// append, so a batch costs one repaint; the undo buffer is off, so appended text is not kept twice.
    /// </summary>
    internal sealed class LogView : RichTextBox
    {
        private const int MaxChars = 400000;   // the oldest half is dropped past this, so appends stay cheap

        public static readonly Color ErrorTextColor = Color.FromArgb(248, 113, 113);   // UiLog.ErrorColor, lighter for the dark background

        public LogView()
        {
            ReadOnly = true;
            DetectUrls = false;
            HideSelection = false;
            ShortcutsEnabled = true;
            ScrollBars = RichTextBoxScrollBars.Vertical;

            var menu = new ContextMenuStrip();
            var copy = new ToolStripMenuItem("Copy", null, (s, e) => CopySelection()) { ShortcutKeyDisplayString = "Ctrl+C" };
            var all  = new ToolStripMenuItem("Select All", null, (s, e) => SelectAll()) { ShortcutKeyDisplayString = "Ctrl+A" };
            menu.Items.Add(copy);
            menu.Items.Add(all);
            menu.Opening += (s, e) => { copy.Enabled = SelectionLength > 0; all.Enabled = TextLength > 0; };
            ContextMenuStrip = menu;
        }

        // Plain text: the colours are of no use where a log is pasted
        private void CopySelection()
        {
            string text = SelectedText;
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)); } catch (ExternalException) { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.Insert)) { CopySelection(); e.Handled = e.SuppressKeyPress = true; return; }
            if (e.Control && e.KeyCode == Keys.A) { SelectAll(); e.Handled = e.SuppressKeyPress = true; return; }
            base.OnKeyDown(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SendMessage(Handle, EM_SETUNDOLIMIT, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Appends the runs (text, isError) in their colours. Call on the UI thread.</summary>
        public void Append(IReadOnlyList<KeyValuePair<string, bool>> runs)
        {
            if (runs == null || runs.Count == 0) return;
            if (!IsHandleCreated) { foreach (var r in runs) AppendRun(r.Key, r.Value); return; }

            int selStart = SelectionStart, selLength = SelectionLength;
            bool caretAtEnd = selLength == 0 && selStart >= TextLength;   // nothing selected, caret after the last line
            bool follow = selLength == 0 && IsAtBottom();   // selecting text holds the view still
            var scroll = new POINT();
            SendMessage(Handle, EM_GETSCROLLPOS, IntPtr.Zero, ref scroll);

            SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
                if (TextLength > MaxChars)
                {
                    // drop the oldest half, up to a line start
                    int cut = GetFirstCharIndexFromLine(GetLineFromCharIndex(TextLength - MaxChars / 2) + 1);
                    if (cut > 0)
                    {
                        ReadOnly = false;      // a read-only box ignores deleting (appending works)
                        Select(0, cut);
                        SelectedText = "";
                        ReadOnly = true;
                        selStart -= cut;
                        if (selStart < 0) { selLength = Math.Max(0, selLength + selStart); selStart = 0; }
                        follow = true;   // the view moved anyway
                    }
                }
                foreach (var r in runs) AppendRun(r.Key, r.Value);
                if (caretAtEnd) Select(TextLength, 0);
                else Select(selStart, selLength);   // the user's selection (or caret) stays put
                if (!follow) SendMessage(Handle, EM_SETSCROLLPOS, IntPtr.Zero, ref scroll);
            }
            finally
            {
                SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                if (follow) SendMessage(Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero);
                Invalidate();
            }
        }

        private void AppendRun(string text, bool error)
        {
            Select(TextLength, 0);
            SelectionColor = error ? ErrorTextColor : ForeColor;
            SelectedText = text;
        }

        // Scrolled to the bottom (or nothing to scroll): new lines are followed
        private bool IsAtBottom()
        {
            var si = new SCROLLINFO { cbSize = (uint)Marshal.SizeOf(typeof(SCROLLINFO)), fMask = SIF_ALL };
            if (!GetScrollInfo(Handle, SB_VERT, ref si) || si.nPage == 0) return true;
            return si.nPos + (int)si.nPage >= si.nMax - 2;
        }

        private const int WM_SETREDRAW = 0x000B, WM_VSCROLL = 0x0115, SB_BOTTOM = 7, SB_VERT = 1;
        private const int EM_SETUNDOLIMIT = 0x0400 + 82, EM_GETSCROLLPOS = 0x0400 + 221, EM_SETSCROLLPOS = 0x0400 + 222;
        private const uint SIF_ALL = 0x17;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct SCROLLINFO { public uint cbSize, fMask; public int nMin, nMax; public uint nPage; public int nPos, nTrackPos; }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref POINT lParam);
        [DllImport("user32.dll")] private static extern bool GetScrollInfo(IntPtr hwnd, int fnBar, ref SCROLLINFO lpsi);
    }
}

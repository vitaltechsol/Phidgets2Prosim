using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Application log sink: every line goes to the session file (<see cref="FileLogger"/>, immediately) and to a
    /// log <see cref="TextBox"/> on screen.
    ///
    /// Log calls come from ProSim / Phidget callback threads. Marshalling each line to the UI thread with a synchronous
    /// Invoke made every caller wait for the UI (a light test fires ~200 outputs, each logging a line), so lines are
    /// queued here and appended to the text box in batches by a UI timer. Lines logged before a text box is attached
    /// (services are wired before the form's controls exist) stay queued until <see cref="Attach"/>.
    /// </summary>
    internal sealed class UiLog : IDisposable
    {
        public static readonly Color InfoColor  = Color.FromArgb(14, 165, 233);
        public static readonly Color ErrorColor = Color.FromArgb(239, 68, 68);

        private const int FlushIntervalMs = 100;
        private const int MaxLinesPerFlush = 2000;
        private const int MaxChars = 400000;   // keep the box from growing (and slowing AppendText) without bound

        private readonly ConcurrentQueue<KeyValuePair<string, bool>> _queue = new ConcurrentQueue<KeyValuePair<string, bool>>();
        private TextBox _box;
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

        /// <summary>Starts showing queued and future lines in <paramref name="box"/>. Call on the UI thread.</summary>
        public void Attach(TextBox box)
        {
            _box = box;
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

        /// <summary>Empties the on-screen log (the session file is untouched) and resets the error colour.</summary>
        public void Clear()
        {
            if (_box == null) return;
            _box.ForeColor = InfoColor;
            _box.Text = string.Empty;
            SetUnseen(0);
        }

        /// <summary>Acknowledges errors: the text goes back to the normal colour until the next error.</summary>
        public void ResetErrorColor()
        {
            if (_box != null) _box.ForeColor = InfoColor;
            SetUnseen(0);
        }

        private void Flush()
        {
            if (_box == null || _box.IsDisposed || _queue.IsEmpty) return;

            var sb = new StringBuilder();
            int errors = 0;
            int n = 0;
            while (n < MaxLinesPerFlush && _queue.TryDequeue(out var item))
            {
                sb.Append(item.Key).Append(Environment.NewLine);
                if (item.Value) errors++;
                n++;
            }

            if (_box.TextLength > MaxChars)
                _box.Text = _box.Text.Substring(_box.TextLength - MaxChars / 2);
            if (errors > 0) _box.ForeColor = ErrorColor;
            _box.AppendText(sb.ToString());
            if (errors > 0) SetUnseen(UnseenErrors + errors);
        }

        public void Dispose()
        {
            _timer?.Stop();
            _timer?.Dispose();
        }
    }
}

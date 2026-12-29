using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The state of one "[▶ Test]  status" row in an editor: connecting, running, stopping, and the status line.
    /// The opening step registers how to undo each thing it did (release a running device, open a test channel...);
    /// those run in reverse when the test stops, when the opening fails, or when it is stopped while still connecting.
    /// While it runs, <see cref="Refresh"/> is raised a few times a second, and the test stops by itself once
    /// <see cref="StillValid"/> says no (e.g. another hub or port was picked).
    /// </summary>
    internal sealed class LiveTest
    {
        private readonly ModernButton _button;
        private readonly Label _status;
        private readonly Timer _timer;
        private Stack<Action> _undo;
        private readonly string _startText;
        private bool _starting;
        private volatile bool _cancelled;

        public LiveTest(ModernButton button, Label status, int refreshMs = 200, string startText = "Test")
        {
            _button = button;
            _status = status;
            _startText = startText;
            TestButtonStyle.Apply(button, startText);
            _timer = new Timer { Interval = refreshMs };
            _timer.Tick += (s, e) =>
            {
                if (!Running) return;
                if (StillValid != null && !StillValid()) { Stop(); return; }
                Refresh?.Invoke();
            };
        }

        public bool Running { get; private set; }
        public bool Busy => _starting || Running;
        /// <summary>Stopped while still connecting: the opening step can skip what is left to do.</summary>
        public bool Cancelled => _cancelled;

        /// <summary>Raised a few times a second while running (and once when it starts).</summary>
        public event Action Refresh;

        /// <summary>Checked before each refresh; false stops the test.</summary>
        public Func<bool> StillValid { get; set; }

        /// <summary>
        /// Stops the test when one of <paramref name="areas"/> is hidden or the form closes. Pass the editor and the page around it:
        /// WinForms does not raise VisibleChanged on a control when only a parent is hidden.
        /// </summary>
        public void StopWhenHidden(Form form, params Control[] areas)
        {
            foreach (var area in areas) area.VisibleChanged += (s, e) => { if (!area.Visible) Stop(); };
            form.FormClosing += (s, e) => Stop();
        }

        /// <summary>
        /// Starts the test: <paramref name="open"/> does the connecting and passes each undo step to the callback it gets.
        /// An exception from it is shown as "<paramref name="failure"/>: message". Does nothing while busy.
        /// </summary>
        public async Task StartAsync(Func<Action<Action>, Task> open, string failure = "Could not open motor")
        {
            if (Busy) return;
            var undo = new Stack<Action>();
            _starting = true;
            _cancelled = false;
            _button.Enabled = false;
            SetStatus("Connecting…", Theme.Warning);
            try
            {
                await open(undo.Push);
                if (_cancelled) throw new OperationCanceledException();   // stopped (switched away) while connecting

                _undo = undo;
                Running = true;
                TestButtonStyle.SetRunning(_button, true, _startText);
                _timer.Start();
                Refresh?.Invoke();
            }
            catch (Exception ex)
            {
                RunUndo(undo);
                if (ex is OperationCanceledException) SetStatus("Stopped", Theme.Muted);
                else SetStatus(failure + ": " + ex.Message, Theme.Danger);
            }
            finally
            {
                _starting = false;
                if (!_button.IsDisposed) _button.Enabled = true;
            }
        }

        /// <summary>Stops the test (or cancels one that is still connecting) and undoes what it did.</summary>
        public void Stop()
        {
            if (_starting) _cancelled = true;
            _timer.Stop();
            bool was = Running;
            Running = false;
            var undo = _undo;
            _undo = null;
            RunUndo(undo);
            if (_button.IsDisposed) return;
            TestButtonStyle.SetRunning(_button, false, _startText);
            if (was) SetStatus("Stopped", Theme.Muted);
        }

        private static void RunUndo(Stack<Action> undo)
        {
            if (undo == null) return;
            while (undo.Count > 0)
            {
                try { undo.Pop()(); } catch { /* the rest still runs */ }
            }
        }

        public void SetStatus(string text, Color color) => SetStatus(_status, text, color);

        /// <summary>Sets a test row's status line (all editors' test rows use this).</summary>
        public static void SetStatus(Label status, string text, Color color)
        {
            if (status == null || status.IsDisposed) return;
            if (status.Text != text) status.Text = text;
            status.ForeColor = color;
        }
    }
}

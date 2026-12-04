using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Phidgets2Prosim.Tests
{
    internal sealed class LogLine
    {
        public string Text;
        public bool IsError;
        public long AtMs;
        public override string ToString() => (IsError ? "[E] " : "[I] ") + Text;
    }

    /// <summary>Collects the Info/Error log events of a device (or of the device service) with timestamps.</summary>
    internal sealed class LogCapture
    {
        private readonly List<LogLine> _lines = new List<LogLine>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public LogCapture(PhidgetDevice d)
        {
            d.InfoLog += m => Add(m, false);
            d.ErrorLog += m => Add(m, true);
        }

        public LogCapture(PhidgetsDeviceService s)
        {
            s.InfoLog += m => Add(m, false);
            s.ErrorLog += m => Add(m, true);
        }

        private void Add(string m, bool err)
        {
            lock (_lines) _lines.Add(new LogLine { Text = m, IsError = err, AtMs = _clock.ElapsedMilliseconds });
        }

        public long NowMs => _clock.ElapsedMilliseconds;

        public List<LogLine> All { get { lock (_lines) return _lines.ToList(); } }
        public List<string> Info => All.Where(l => !l.IsError).Select(l => l.Text).ToList();
        public List<string> Errors => All.Where(l => l.IsError).Select(l => l.Text).ToList();
        public bool Any(string contains) => All.Any(l => l.Text.Contains(contains));
        public int Count(string contains) => All.Count(l => l.Text.Contains(contains));
        public void Clear() { lock (_lines) _lines.Clear(); }

        public bool WaitFor(Func<List<LogLine>, bool> cond, int timeoutMs = 3000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (cond(All)) return true;
                Thread.Sleep(10);
            }
            return cond(All);
        }

        public bool WaitForText(string contains, int timeoutMs = 3000) => WaitFor(l => l.Any(x => x.Text.Contains(contains)), timeoutMs);

        public override string ToString() => string.Join(Environment.NewLine, All.Select(l => l.ToString()));

        // ── Duty-cycle commands issued by PhidgetsOutput:  "<-- [port] Ch n: [ON (0.7)] | Ref: ..." ──

        private static readonly Regex DutyRx = new Regex(@"<-- \[(-?\d+)\] Ch (-?\d+): \[(ON|OFF) \(([^)]*)\)\]", RegexOptions.Compiled);

        public sealed class Duty
        {
            public bool On;
            public double Value;
            public long AtMs;
            public override string ToString() => (On ? "ON(" : "OFF(") + Value + ")@" + AtMs + "ms";
        }

        public List<Duty> Duties()
        {
            var list = new List<Duty>();
            foreach (var l in All)
            {
                var m = DutyRx.Match(l.Text);
                if (!m.Success) continue;
                double.TryParse(m.Groups[4].Value, NumberStyles.Float, CultureInfo.CurrentCulture, out double v);
                list.Add(new Duty { On = m.Groups[3].Value == "ON", Value = v, AtMs = l.AtMs });
            }
            return list;
        }
    }
}

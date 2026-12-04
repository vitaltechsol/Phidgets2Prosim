using System;
using System.Threading.Tasks;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// A PhidgetsOutput (indicator, audio or gate) with no hardware behind it. The class reports every duty-cycle command
    /// it issues through InfoLog, which is what the tests read back; ProSim values are fed in with HandleDataChangeAsync.
    /// </summary>
    internal sealed class OutputRig : IDisposable
    {
        public const string Ref1 = "system.indicators.I_TEST";
        public const string Ref2 = "system.gates.B_TEST2";
        public const string RefOff = "system.indicators.I_TEST_OFF";
        public const string GateRef1 = "system.gates.B_TEST";
        public const string GateRef2 = "system.gates.B_TEST2";
        public const string GateOff = "system.gates.B_TEST_OFF";

        public PhidgetsOutput Out { get; }
        public LogCapture Log { get; }
        public string PrimaryRef { get; }

        /// <summary>An indicator / audio style output (value-driven: 0 off, 1 dim, 2 on, 3/4 blink).</summary>
        public static OutputRig Indicator(string refOff = null, Action<PhidgetsOutput> configure = null)
            => new OutputRig(false, Ref1, refOff, null, "OR", configure);

        /// <summary>A gate output (boolean-driven, optionally combining two refs and an explicit off ref).</summary>
        public static OutputRig Gate(string ref2 = null, string refOff = null, string op = "OR", Action<PhidgetsOutput> configure = null)
            => new OutputRig(true, GateRef1, refOff, ref2, op, configure);

        private OutputRig(bool gate, string primary, string refOff, string ref2, string op, Action<PhidgetsOutput> configure)
        {
            PrimaryRef = primary;
            Out = new PhidgetsOutput(Sim.NextSerial(), -1, 0, primary, Sim.Connection, gate, refOff, ref2, op);
            Log = new LogCapture(Out);
            WaitUntilOpenReturned();
            configure?.Invoke(Out);
            Log.Clear();
        }

        /// <summary>
        /// The constructor starts Open() on a pool thread. Calling DigitalOutput.Close() while that Open() is still in
        /// flight can block forever inside Phidget22, so tests wait for it to return before touching the channel.
        /// </summary>
        private void WaitUntilOpenReturned()
        {
            var ch = R.Get<Phidget22.DigitalOutput>(Out, "digitalOutput");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000)
            {
                bool open;
                try { open = ch.IsOpen; } catch { open = false; }
                if (open) return;
                System.Threading.Thread.Sleep(5);
            }
        }

        /// <summary>ProSim reports a new value for the primary ref.</summary>
        public Task Value(object v) => Out.HandleDataChangeAsync(PrimaryRef, v);

        /// <summary>ProSim reports a new value for any ref the output listens to.</summary>
        public Task Value(string name, object v) => Out.HandleDataChangeAsync(name, v);

        public void Dispose()
        {
            // The native channel is deliberately left open: DigitalOutput.Close() can still block inside Phidget22 when it
            // races the Open() the constructor started. Only the managed side is torn down.
            try { R.Get<IDisposable>(Out, "_variableSubscription")?.Dispose(); } catch { }
            try { R.Get<System.Threading.CancellationTokenSource>(Out, "blinkCancellation")?.Cancel(); } catch { }
        }
    }
}

using System;
using System.Collections.Generic;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// Devices that write to ProSim keep one ref per name: a ProSim DataRef stays registered (and subscribed at ProSim,
    /// and re-subscribed on every reconnect) for the life of the connection, so making one per switch flip piled them up.
    /// A device that is closed forgets its refs, but they stay registered and are shared (disposing one crashed the SDK).
    /// </summary>
    public class ProSimRefReuseTests
    {
        private static bool Registered(ProSimSDK.DataRef d)
        {
            var refs = R.Get<System.Collections.IDictionary>(Sim.Connection, "_dataRefs");
            lock (refs) return refs.Contains(R.Get<int>(d, "channel"));
        }

        private static ProSimSDK.DataRef OnlyRef(PhidgetDevice d)
        {
            var refs = R.Get<Dictionary<string, ProSimSDK.DataRef>>(d, "_refs");
            Assert.Single(refs);
            foreach (var r in refs.Values) return r;
            return null;
        }

        [Fact]
        public void An_input_reuses_one_ref_for_every_flip_and_forgets_it_when_closed()
        {
            var input = Sim.Detached(() => new PhidgetsInput(Sim.NextSerial(), 0, 1, Sim.Connection, "system.switches.S_REUSE", 1, 0));
            for (int i = 0; i < 50; i++) R.Call(input, "WriteState", i % 2 == 0);
            Assert.Equal(1, input.WriteRefCount);

            var d = OnlyRef(input);
            Assert.True(Registered(d));
            input.Close();
            Assert.Equal(0, input.WriteRefCount);
            Assert.True(Registered(d));    // stays registered (never disposed)
        }

        [Fact]
        public void A_multi_input_reuses_one_ref_and_forgets_it_when_closed()
        {
            var multi = Sim.Detached(() => new PhidgetsMultiInput(Sim.NextSerial(), 0, new[] { 0, 1 }, Sim.Connection,
                "system.switches.S_MULTI_REUSE", new Dictionary<string, int> { { "01", 1 }, { "10", 2 } }));
            for (int i = 0; i < 20; i++) R.Call(multi, "UpdateRef", i % 3);
            Assert.Equal(1, multi.WriteRefCount);

            var d = OnlyRef(multi);
            multi.Close();
            Assert.Equal(0, multi.WriteRefCount);
            Assert.True(Registered(d));    // stays registered (never disposed)
        }

        [Fact]
        public void A_button_reuses_one_ref_for_every_press()
        {
            var b = new PhidgetsButton(0, "b", Sim.Connection, "system.switches.S_BUTTON_REUSE", 1, 0);
            for (int i = 0; i < 20; i++) { b.StateChangeOn(null, EventArgs.Empty); b.StateChangeOff(null, EventArgs.Empty); }
            Assert.Equal(1, b.WriteRefCount);
        }

        [Fact]
        public void A_voltage_input_switch_reuses_one_ref_and_forgets_it_when_disposed()
        {
            var vi = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "system.analog.A_REUSE",
                "system.switches.S_REUSE_ONOFF", new[] { 0.0, 1.0 }, new[] { 0.0, 10.0 }, InterpolationMode.Linear));
            for (int i = 0; i < 10; i++) R.Call(vi, "debouncedSwitch", i % 2);
            Assert.Equal(1, vi.WriteRefCount);

            var onOff = OnlyRef(vi);
            var main = R.Get<ProSimSDK.DataRef>(vi, "_dataRef");
            vi.Dispose();
            Assert.Equal(0, vi.WriteRefCount);
            Assert.True(Registered(onOff));
            Assert.True(Registered(main));
        }
    }
}

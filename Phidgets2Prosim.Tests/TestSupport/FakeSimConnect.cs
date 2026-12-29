using System;
using System.Collections.Generic;
using System.Linq;

namespace Phidgets2Prosim.Tests
{
    /// <summary>Flight Simulator, as far as the app can see it: remembers what was asked and sent, and sends what a test queues.</summary>
    internal sealed class FakeSimConnect : ISimConnectApi
    {
        public bool Running = true;
        public Exception OpenError;
        public int Opens, Closes;
        public readonly Queue<SimMessage> Messages = new Queue<SimMessage>();
        public readonly Dictionary<uint, string> Variables = new Dictionary<uint, string>();
        public readonly HashSet<uint> Requested = new HashSet<uint>();
        public readonly Dictionary<uint, string> Events = new Dictionary<uint, string>();
        public readonly List<string> Sent = new List<string>();      // "#69754 = 1", "A:x, unit = 0.5"
        public string Block;
        public int BlockSize;
        private uint _packet;

        public SimConnectAddress Address;

        public bool Open(IntPtr messageEvent, SimConnectAddress address)
        {
            Address = address;
            Opens++;
            if (OpenError != null) throw OpenError;
            if (Running) Messages.Enqueue(new SimMessage { Kind = SimMessageKind.Open, Text = "Test Simulator" });
            return Running;
        }

        public void Close() { Closes++; Variables.Clear(); Requested.Clear(); Events.Clear(); Messages.Clear(); Block = null; }

        public uint DefineVariable(uint id, string name, string unit) { Variables.Add(id, name + ", " + unit); return ++_packet; }
        public uint RequestVariable(uint id) { Requested.Add(id); return ++_packet; }
        public uint SetVariable(uint id, double value) { Sent.Add(Variables[id] + " = " + value.ToString(System.Globalization.CultureInfo.InvariantCulture)); return ++_packet; }
        public uint MapEvent(uint id, string name) { Events.Add(id, name); return ++_packet; }
        public uint SendEvent(uint id, uint data) { Sent.Add(Events[id] + " = " + (data > 0xFFFF ? "0x" + data.ToString("X8") : data.ToString())); return ++_packet; }
        public uint RequestBlock(string areaName, uint areaId, uint definitionId, uint requestId, int size) { Block = areaName; BlockSize = size; return ++_packet; }
        public uint SubscribeSystemEvent(uint id, string name) => ++_packet;
        public uint RequestSystemState(uint id, string name) => ++_packet;
        public SimMessage Next() => Messages.Count > 0 ? Messages.Dequeue() : null;

        // ── What a test makes the simulator say ──────────────────────────────────

        public void Value(string variable, double value) =>
            Messages.Enqueue(new SimMessage { Kind = SimMessageKind.SimVar, Id = Variables.Single(v => v.Value == variable).Key, Number = value });
        public void Data(byte[] block) => Messages.Enqueue(new SimMessage { Kind = SimMessageKind.ClientData, Id = 3, Block = block });
        public void Quit() => Messages.Enqueue(new SimMessage { Kind = SimMessageKind.Quit });
        public uint LastPacket => _packet;
    }
}

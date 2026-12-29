using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Phidgets2Prosim
{
    internal enum SimMessageKind { Other, Exception, Open, Quit, Lost, Event, EventFile, SimVar, SystemState, ClientData }

    /// <summary>One message from Flight Simulator.</summary>
    internal sealed class SimMessage
    {
        public SimMessageKind Kind;
        public uint Id;         // request or event the message belongs to; for an exception: the packet that caused it
        public uint Data;       // event data, or the exception code
        public double Number;   // SimVar
        public string Text;     // Open: the simulator's name; EventFile / SystemState: a path
        public byte[] Block;    // ClientData
    }

    /// <summary>
    /// The part of SimConnect the app uses. Every call that sends something returns the number of the packet it was sent
    /// in (0 when it could not be sent): Flight Simulator reports what it did not accept later, by that number.
    /// </summary>
    internal interface ISimConnectApi
    {
        /// <summary>Connects to Flight Simulator at <paramref name="address"/>. False while Flight Simulator is not running. Throws when SimConnect itself cannot be used.</summary>
        bool Open(IntPtr messageEvent, SimConnectAddress address);
        void Close();

        uint DefineVariable(uint id, string name, string unit);
        uint RequestVariable(uint id);
        uint SetVariable(uint id, double value);

        uint MapEvent(uint id, string name);
        uint SendEvent(uint id, uint data);

        /// <summary>Asks for the data block an aircraft broadcasts, now and each time it changes.</summary>
        uint RequestBlock(string areaName, uint areaId, uint definitionId, uint requestId, int size);

        uint SubscribeSystemEvent(uint id, string name);
        uint RequestSystemState(uint id, string name);

        /// <summary>The next message, or null when there is none.</summary>
        SimMessage Next();
    }

    /// <summary>SimConnect.dll (64-bit), called directly: the managed wrapper of the SDK would be one more file to ship.</summary>
    internal sealed class SimConnectApi : ISimConnectApi
    {
        private const string Dll = "SimConnect.dll";
        private const uint UserAircraft = 0, Unused = 0xFFFFFFFF;
        private const uint TypeFloat64 = 4;
        private const uint PeriodSimFrame = 3, BlockPeriodOnSet = 3, OnlyWhenChanged = 1;
        private const uint PriorityHighest = 1, GroupIsPriority = 0x10;

        private const int NoMessage = unchecked((int)0x80004005);

        private IntPtr _h;

        // ── Finding the DLL ──────────────────────────────────────────────────────

        private static bool _loaded;

        /// <summary>
        /// Loads SimConnect.dll from next to the app, or from an installed Flight Simulator SDK. Throws with a text for the
        /// user when there is none that can be used.
        /// </summary>
        private static void EnsureLoaded()
        {
            if (_loaded) return;
            if (IntPtr.Size != 8) throw new InvalidOperationException("SimConnect needs the app to run as a 64-bit program.");
            var tried = new List<string> { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Dll) };
            foreach (string v in new[] { "MSFS2024_SDK", "MSFS_SDK" })
            {
                string sdk = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrWhiteSpace(sdk)) tried.Add(Path.Combine(sdk, "SimConnect SDK", "lib", Dll));
            }
            foreach (string file in tried)
            {
                if (!File.Exists(file)) continue;
                // Once loaded by its path, the calls below find it by its name
                if (LoadLibrary(file) == IntPtr.Zero)
                    throw new InvalidOperationException($"{file} could not be loaded (error {Marshal.GetLastWin32Error()}). It must be the 64-bit version.");
                _loaded = true;
                return;
            }
            throw new InvalidOperationException(
                "SimConnect.dll was not found. Copy it from the Flight Simulator SDK (SimConnect SDK\\lib) to " + AppDomain.CurrentDomain.BaseDirectory);
        }

        // ── Calls ────────────────────────────────────────────────────────────────

        public bool Open(IntPtr messageEvent, SimConnectAddress address)
        {
            EnsureLoaded();
            Close();
            address.WriteTo(Environment.CurrentDirectory);
            return SimConnect_Open(out _h, "Phidgets2Prosim", IntPtr.Zero, 0, messageEvent, 0) >= 0 && _h != IntPtr.Zero;
        }

        public void Close()
        {
            if (_h == IntPtr.Zero) return;
            SimConnect_Close(_h);
            _h = IntPtr.Zero;
        }

        private uint Sent(int hresult) =>
            hresult >= 0 && SimConnect_GetLastSentPacketID(_h, out uint packet) >= 0 ? packet : 0;

        public uint DefineVariable(uint id, string name, string unit) =>
            Sent(SimConnect_AddToDataDefinition(_h, id, name, unit, TypeFloat64, 0, Unused));

        public uint RequestVariable(uint id) =>
            Sent(SimConnect_RequestDataOnSimObject(_h, id, id, UserAircraft, PeriodSimFrame, OnlyWhenChanged, 0, 0, 0));

        public uint SetVariable(uint id, double value) =>
            Sent(SimConnect_SetDataOnSimObject(_h, id, UserAircraft, 0, 0, sizeof(double), ref value));

        public uint MapEvent(uint id, string name) => Sent(SimConnect_MapClientEventToSimEvent(_h, id, name));

        public uint SendEvent(uint id, uint data) =>
            Sent(SimConnect_TransmitClientEvent(_h, UserAircraft, id, data, PriorityHighest, GroupIsPriority));

        public uint RequestBlock(string areaName, uint areaId, uint definitionId, uint requestId, int size)
        {
            if (SimConnect_MapClientDataNameToID(_h, areaName, areaId) < 0) return 0;
            if (SimConnect_AddToClientDataDefinition(_h, definitionId, 0, (uint)size, 0, Unused) < 0) return 0;
            return Sent(SimConnect_RequestClientData(_h, areaId, requestId, definitionId, BlockPeriodOnSet, OnlyWhenChanged, 0, 0, 0));
        }

        public uint SubscribeSystemEvent(uint id, string name) => Sent(SimConnect_SubscribeToSystemEvent(_h, id, name));
        public uint RequestSystemState(uint id, string name) => Sent(SimConnect_RequestSystemState(_h, id, name));

        // ── Messages ─────────────────────────────────────────────────────────────

        public SimMessage Next()
        {
            int hr = SimConnect_GetNextDispatch(_h, out IntPtr p, out uint size);
            // "Failed" only means there is no message; any other error (connection reset…) means the link is gone
            if (hr < 0 && hr != NoMessage) return new SimMessage { Kind = SimMessageKind.Lost };
            if (hr < 0 || p == IntPtr.Zero || size < 12) return null;
            var data = new byte[size];
            Marshal.Copy(p, data, 0, (int)size);
            return Decode(data);
        }

        /// <summary>Reads a message (SIMCONNECT_RECV…: packed structs that start with size, version and kind).</summary>
        internal static SimMessage Decode(byte[] d)
        {
            const int Payload = 40;   // SIMOBJECT_DATA and CLIENT_DATA: 10 numbers, then the data
            var m = new SimMessage();
            switch (U(d, 8))
            {
                case 1: m.Kind = SimMessageKind.Exception; m.Data = U(d, 12); m.Id = U(d, 16); break;
                case 2: m.Kind = SimMessageKind.Open; m.Text = Text(d, 12, 256); break;
                case 3: m.Kind = SimMessageKind.Quit; break;
                case 4: m.Kind = SimMessageKind.Event; m.Id = U(d, 16); m.Data = U(d, 20); break;
                case 6: m.Kind = SimMessageKind.EventFile; m.Id = U(d, 16); m.Text = Text(d, 24, 260); break;
                case 8:
                    if (d.Length < Payload + 8) break;
                    m.Kind = SimMessageKind.SimVar; m.Id = U(d, 12); m.Number = BitConverter.ToDouble(d, Payload);
                    break;
                case 15: m.Kind = SimMessageKind.SystemState; m.Id = U(d, 12); m.Text = Text(d, 24, 260); break;
                case 16:
                    if (d.Length < Payload) break;
                    m.Kind = SimMessageKind.ClientData; m.Id = U(d, 12);
                    m.Block = new byte[d.Length - Payload];
                    Buffer.BlockCopy(d, Payload, m.Block, 0, m.Block.Length);
                    break;
            }
            return m;
        }

        private static uint U(byte[] d, int at) => at + 4 <= d.Length ? BitConverter.ToUInt32(d, at) : 0;

        private static string Text(byte[] d, int at, int max)
        {
            int end = Math.Min(d.Length, at + max), n = at;
            while (n < end && d[n] != 0) n++;
            return n > at ? Encoding.Default.GetString(d, at, n - at) : "";
        }

        private static readonly string[] Exceptions =
        {
            "none", "error", "size mismatch", "unrecognized ID", "not open", "version mismatch", "too many groups",
            "name not recognized", "too many event names", "duplicate event ID", "too many maps", "too many objects", "too many requests",
            "invalid weather port", "invalid METAR", "no weather observation", "weather station not created", "weather station not removed",
            "invalid data type", "invalid data size", "data error", "invalid array", "object not created", "flight plan not loaded",
            "not possible for this object", "illegal operation", "already subscribed", "invalid value", "definition error", "duplicate ID",
            "invalid datum ID", "out of bounds", "already created",
        };

        public static string ExceptionName(uint code) => code < Exceptions.Length ? Exceptions[code] : "error " + code;

        // ── SimConnect.h ─────────────────────────────────────────────────────────

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibrary(string file);

        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_Open(out IntPtr h, string name, IntPtr window, uint userEvent, IntPtr eventHandle, uint configIndex);
        [DllImport(Dll)] private static extern int SimConnect_Close(IntPtr h);
        [DllImport(Dll)] private static extern int SimConnect_GetNextDispatch(IntPtr h, out IntPtr data, out uint size);
        [DllImport(Dll)] private static extern int SimConnect_GetLastSentPacketID(IntPtr h, out uint packet);
        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_AddToDataDefinition(IntPtr h, uint definition, string name, string unit, uint type, float epsilon, uint datum);
        [DllImport(Dll)] private static extern int SimConnect_RequestDataOnSimObject(IntPtr h, uint request, uint definition, uint obj, uint period, uint flags, uint origin, uint interval, uint limit);
        [DllImport(Dll)] private static extern int SimConnect_SetDataOnSimObject(IntPtr h, uint definition, uint obj, uint flags, uint count, uint unitSize, ref double data);
        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_MapClientEventToSimEvent(IntPtr h, uint id, string name);
        [DllImport(Dll)] private static extern int SimConnect_TransmitClientEvent(IntPtr h, uint obj, uint id, uint data, uint group, uint flags);
        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_MapClientDataNameToID(IntPtr h, string name, uint area);
        [DllImport(Dll)] private static extern int SimConnect_AddToClientDataDefinition(IntPtr h, uint definition, uint offset, uint sizeOrType, float epsilon, uint datum);
        [DllImport(Dll)] private static extern int SimConnect_RequestClientData(IntPtr h, uint area, uint request, uint definition, uint period, uint flags, uint origin, uint interval, uint limit);
        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_SubscribeToSystemEvent(IntPtr h, uint id, string name);
        [DllImport(Dll, CharSet = CharSet.Ansi)] private static extern int SimConnect_RequestSystemState(IntPtr h, uint request, string name);
    }
}

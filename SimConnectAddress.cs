using System;
using System.IO;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Where Flight Simulator runs: this PC, or the IP address and SimConnect port of another one. SimConnect.dll takes an
    /// address only from a file named SimConnect.cfg in the current folder (where config.yaml is), read at every connect.
    /// </summary>
    internal sealed class SimConnectAddress
    {
        public const int DefaultPort = 500;     // of the TCP entry in the SimConnect.xml that comes with Flight Simulator
        internal const string FileName = "SimConnect.cfg";
        private const string Signature = "; Written by Phidgets2Prosim";

        public string Host { get; }
        public int Port { get; }

        /// <summary>Flight Simulator on this PC: nothing to look up.</summary>
        public bool IsLocal => Host.Length == 0;

        public SimConnectAddress(string host, int port)
        {
            Host = (host ?? "").Trim();
            Port = port;
        }

        /// <summary>Reads what the user typed. False with a text for the user when it cannot be used.</summary>
        public static bool TryParse(string host, string port, out SimConnectAddress address, out string problem)
        {
            address = null; problem = null;
            host = (host ?? "").Trim();
            port = (port ?? "").Trim();
            int n = DefaultPort;
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown && host.Length > 0) problem = "This is not an IP address or PC name: " + host;
            else if (port.Length > 0 && (!int.TryParse(port, out n) || n < 1 || n > 65535)) problem = "The port must be a number from 1 to 65535.";
            if (problem != null) return false;
            address = new SimConnectAddress(host, n);
            return true;
        }

        /// <summary>Prepares <paramref name="folder"/> for the next connect. A SimConnect.cfg the user made is used as it is
        /// while no address is set, and kept as SimConnect.cfg.bak when one is.</summary>
        internal void WriteTo(string folder)
        {
            string file = Path.Combine(folder, FileName);
            string now = File.Exists(file) ? File.ReadAllText(file) : null;
            bool ours = now != null && now.StartsWith(Signature, StringComparison.Ordinal);
            if (IsLocal)
            {
                if (ours) File.Delete(file);
                return;
            }
            string wanted = string.Join("\r\n", Signature, "[SimConnect]",
                Uri.CheckHostName(Host) == UriHostNameType.IPv6 ? "Protocol=IPv6" : "Protocol=IPv4",
                "Address=" + Host, "Port=" + Port, "MaxReceiveSize=41088", "DisableNagle=0", "");
            if (now == wanted) return;
            if (now != null && !ours) File.Copy(file, file + ".bak", true);
            File.WriteAllText(file, wanted);
        }

        public override string ToString() => IsLocal ? "this PC" : Host + ":" + Port;
    }
}

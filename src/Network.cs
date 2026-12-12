using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.ComponentModel;

namespace NetSwitch {
    public sealed class Adapter {
        public string Id, Name, Description;
        public bool Link, V4, V6;
        public bool Ready { get { return Link && (V4 || V6); } }
        public static List<Adapter> Scan() {
            var result = new List<Adapter>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces()) {
                if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                Guid guid;
                if (!Guid.TryParse(n.Id, out guid)) continue;
                var a = new Adapter { Id = guid.ToString("D"), Name = n.Name, Description = n.Description, Link = n.OperationalStatus == OperationalStatus.Up };
                try {
                    var p = n.GetIPProperties();
                    foreach (var g in p.GatewayAddresses) {
                        if (g.Address.Equals(IPAddress.Any) || g.Address.Equals(IPAddress.IPv6Any)) continue;
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork) a.V4 = true;
                        if (g.Address.AddressFamily == AddressFamily.InterNetworkV6) a.V6 = true;
                    }
                } catch (NetworkInformationException) { }
                result.Add(a);
            }
            return result.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
    // Native structure layout from netioapi.h. Unlisted fields are retained in the
    // unmanaged buffer, so changing the metric does not reset other IP settings.
    public sealed class NativeMetric : IDisposable {
        const int Size = 168, AutomaticOffset = 44, SitePrefixOffset = 144, MetricOffset = 148;
        readonly IntPtr row = Marshal.AllocHGlobal(Size);
        readonly ushort family;
        [DllImport("iphlpapi.dll")] static extern void InitializeIpInterfaceEntry(IntPtr row);
        [DllImport("iphlpapi.dll")] static extern uint GetIpInterfaceEntry(IntPtr row);
        [DllImport("iphlpapi.dll")] static extern uint SetIpInterfaceEntry(IntPtr row);
        [DllImport("iphlpapi.dll")] static extern uint ConvertInterfaceGuidToLuid(ref Guid guid, out ulong luid);
        public NativeMetric(string id, int af) {
            try {
                family = (ushort)af;
                Guid g = Guid.Parse(id); ulong luid;
                Check(ConvertInterfaceGuidToLuid(ref g, out luid));
                InitializeIpInterfaceEntry(row);
                Marshal.WriteInt16(row, 0, (short)family);
                Marshal.WriteInt64(row, 8, unchecked((long)luid));
                Check(GetIpInterfaceEntry(row));
            } catch { Marshal.FreeHGlobal(row); throw; }
        }
        public bool Automatic { get { return Marshal.ReadByte(row, AutomaticOffset) != 0; } }
        public uint Metric { get { return unchecked((uint)Marshal.ReadInt32(row, MetricOffset)); } }
        public void Set(bool automatic, uint metric) {
            if (Automatic == automatic && (automatic || Metric == metric)) return;
            Marshal.WriteByte(row, AutomaticOffset, automatic ? (byte)1 : (byte)0);
            Marshal.WriteInt32(row, MetricOffset, unchecked((int)metric));
            if (family == 2) Marshal.WriteInt32(row, SitePrefixOffset, 0);
            Check(SetIpInterfaceEntry(row));
        }
        static void Check(uint code) { if (code != 0) throw new Win32Exception(unchecked((int)code)); }
        public void Dispose() { Marshal.FreeHGlobal(row); }
    }
}

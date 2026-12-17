using System;
using System.Runtime.InteropServices;

namespace NetSwitch {
    // Address and availability notifications can miss a link change when
    // another adapter stays online. Watch IPv4 and IPv6 interfaces as well.
    internal sealed class InterfaceWatch : IDisposable {
        delegate void Callback(IntPtr context, IntPtr row, int change);
        [DllImport("iphlpapi.dll")]
        static extern uint NotifyIpInterfaceChange(ushort family, Callback callback,
            IntPtr context, byte initial, out IntPtr handle);
        [DllImport("iphlpapi.dll")]
        static extern uint CancelMibChangeNotify2(IntPtr handle);

        readonly Callback callback;
        IntPtr handle;
        public bool Registered { get { return handle != IntPtr.Zero; } }
        public InterfaceWatch(Action notify) {
            callback = (context, row, change) => notify();
            if (NotifyIpInterfaceChange(0, callback, IntPtr.Zero, 0, out handle) != 0)
                handle = IntPtr.Zero;
        }
        public void Dispose() {
            if (Registered) CancelMibChangeNotify2(handle);
            GC.KeepAlive(callback);
            handle = IntPtr.Zero;
        }
    }
}

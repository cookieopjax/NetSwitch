using System;
using System.Threading;
using System.Windows.Forms;
using System.Security.Principal;

namespace NetSwitch {
    static class Program {
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string id = "Local\\NetSwitch-" + WindowsIdentity.GetCurrent().User.Value;
            bool first;
            using (var mutex = new Mutex(true, id, out first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-show")) {
                if (!first) { wake.Set(); return; }
                try {
                    Application.Run(new TrayApp(State.Load(), wake, Array.IndexOf(args, "--background") >= 0, false));
                } catch (Exception e) {
                    MessageBox.Show(e.Message, "NetSwitch 無法啟動", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}

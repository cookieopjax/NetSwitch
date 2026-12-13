using System;
using System.Threading;
using System.Windows.Forms;
using System.Security.Principal;

namespace NetSwitch {
    static class Program {
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "--apply-update") { Updater.Apply(args); return; }
            string id = "Local\\NetSwitch-" + WindowsIdentity.GetCurrent().User.Value;
            bool first;
            using (var mutex = new Mutex(true, id, out first))
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-show")) {
                if (!first) { wake.Set(); return; }
                try {
                    var app = new TrayApp(State.Load(), wake, Array.IndexOf(args, "--background") >= 0, false);
                    int readyIndex=Array.IndexOf(args,"--update-ready");
                    Guid token;
                    if(readyIndex>=0 && readyIndex+1<args.Length && Guid.TryParseExact(args[readyIndex+1],"N",out token)) {
                        try { using(var ready=EventWaitHandle.OpenExisting("Local\\NetSwitchInstalled-"+args[readyIndex+1])) ready.Set(); }
                        catch(WaitHandleCannotBeOpenedException) { }
                    }
                    Application.Run(app);
                } catch (Exception e) {
                    MessageBox.Show(e.Message, "NetSwitch 無法啟動", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}

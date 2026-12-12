using System;
using System.IO;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;

namespace NetSwitch {
    public static class Startup {
        const string Name = "NetSwitch";
        static dynamic Connect() {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect(); return service;
        }
        static string TaskName { get { return Name + "-" + WindowsIdentity.GetCurrent().User.Value; } }
        public static bool IsEnabled() {
            try { dynamic service = Connect(); dynamic task = service.GetFolder("\\").GetTask(TaskName); return task.Enabled; }
            catch { return false; }
        }
        // Existing users keep the same startup task; replace only the installed
        // binary when they explicitly launch a newer release after quitting the old one.
        public static void RefreshInstalledVersion() {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name, Name + ".exe");
            if (String.Equals(Application.ExecutablePath, path, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return;
            Version current, installed;
            if (Version.TryParse(FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion, out current) &&
                Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out installed) && current > installed)
                File.Copy(Application.ExecutablePath, path, true);
        }
        public static void Set(bool enabled) {
            dynamic service = Connect(); dynamic root = service.GetFolder("\\");
            if (!enabled) { if (IsEnabled()) root.DeleteTask(TaskName, 0); return; }
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Name);
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, Name + ".exe");
            if (!String.Equals(Application.ExecutablePath, path, StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, path, true);
            string sid = WindowsIdentity.GetCurrent().User.Value;
            dynamic task = service.NewTask(0);
            task.RegistrationInfo.Description = "NetSwitch 網路優先順序管理";
            task.Principal.UserId = sid;
            task.Principal.LogonType = 3;
            task.Principal.RunLevel = 1;
            task.Settings.Enabled = true;
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.ExecutionTimeLimit = "PT0S";
            task.Settings.MultipleInstances = 2;
            dynamic trigger = task.Triggers.Create(9);
            trigger.UserId = sid;
            trigger.Enabled = true;
            dynamic action = task.Actions.Create(0);
            action.Path = path;
            action.Arguments = "--background";
            action.WorkingDirectory = dir;
            root.RegisterTaskDefinition(TaskName, task, 6, sid, null, 3, null);
        }
    }
}

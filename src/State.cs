using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using System.ComponentModel;

namespace NetSwitch {
    public sealed class Choice { public string Id, Name; }
    public sealed class AdapterAlias { public string Id, Name; }
    public sealed class AdapterColor { public string Id, Key; }
    public sealed class SavedMetric { public string Id; public int Family; public bool Automatic; public uint Metric; }
    public sealed class State {
        public List<Choice> Order = new List<Choice>();
        public List<SavedMetric> Backup = new List<SavedMetric>();
        public List<AdapterAlias> Aliases = new List<AdapterAlias>();
        public List<AdapterColor> Colors = new List<AdapterColor>();
        public bool Enabled = true, StartupInitialized;
        public bool HideWaitingGateway = true, HideHyperV = true;
        public string Alias(string id) {
            var item = Aliases.FirstOrDefault(a => String.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
            return item == null ? null : item.Name;
        }
        public void SetAlias(string id, string name) {
            Aliases.RemoveAll(a => String.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
            if (!String.IsNullOrWhiteSpace(name)) Aliases.Add(new AdapterAlias { Id = id, Name = name.Trim() });
        }
        public string ColorKey(string id) {
            var item = Colors.FirstOrDefault(c => String.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            return item != null && NetworkPalette.Find(item.Key) != null ? item.Key : null;
        }
        public void SetColor(string id, string key) {
            if (String.IsNullOrEmpty(id) || NetworkPalette.Find(key) == null) throw new ArgumentException("無效的網路顏色設定。");
            Colors.RemoveAll(c => String.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            Colors.Add(new AdapterColor { Id = id, Key = key });
        }
        public bool EnsureColors() {
            bool changed = false;
            foreach (Choice choice in Order) {
                if (ColorKey(choice.Id) != null) continue;
                var used = new HashSet<string>(Order.Select(c => ColorKey(c.Id)).Where(k => k != null));
                string key = NetworkPalette.Defaults.FirstOrDefault(k => !used.Contains(k))
                    ?? NetworkPalette.Defaults[Order.IndexOf(choice) % NetworkPalette.Defaults.Length];
                SetColor(choice.Id,key); changed = true;
            }
            return changed;
        }
        public bool ShowAdapter(Adapter adapter) {
            if (Order.Any(c => String.Equals(c.Id, adapter.Id, StringComparison.OrdinalIgnoreCase))) return true;
            if (HideWaitingGateway && adapter.Link && !adapter.Ready) return false;
            if (HideHyperV && ((adapter.Name ?? "").StartsWith("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                (adapter.Description ?? "").IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            return true;
        }
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetSwitch");
        static readonly string FileName = Path.Combine(Folder, "settings.xml");
        public static State Load() {
            if (!File.Exists(FileName)) return new State();
            using (var f = File.OpenRead(FileName)) return (State)new XmlSerializer(typeof(State)).Deserialize(f);
        }
        public void Save() {
            Directory.CreateDirectory(Folder);
            string temp = FileName + ".new";
            using (var f = File.Create(temp)) new XmlSerializer(typeof(State)).Serialize(f, this);
            if (File.Exists(FileName)) File.Replace(temp, FileName, null); else File.Move(temp, FileName);
        }
    }
    public sealed class MetricManager {
        readonly State state;
        public MetricManager(State state) { this.state = state; }
        public string Reconcile(List<Adapter> adapters, string active, bool enabled) {
            var errors = new List<string>();
            var managed = enabled ? state.Order.Select(c => c.Id).ToList() : new List<string>();
            var present = new HashSet<string>(adapters.Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var b in state.Backup.ToArray()) {
                if (managed.Contains(b.Id) && enabled) continue;
                if (!present.Contains(b.Id)) continue;
                try {
                    using (var m = new NativeMetric(b.Id, b.Family)) m.Set(b.Automatic, b.Metric);
                    state.Backup.Remove(b); state.Save();
                } catch (Win32Exception e) { if (!Unavailable(e)) errors.Add("還原：" + e.Message); }
            }
            // Raise the chosen interface before changing backups; never disable interfaces.
            var ranked = managed.Where(id => id != active).ToList();
            if (active != null && managed.Contains(active)) ranked.Insert(0, active);
            foreach (string id in ranked) {
                if (!present.Contains(id)) continue;
                var a = adapters.First(x => x.Id == id);
                int rank = ranked.IndexOf(id);
                uint metric = id == active ? 1u : (uint)Math.Min(60000, 5000 * (rank + (active == null ? 1 : 0)));
                foreach (int af in new[] { 2, 23 }) {
                    try {
                        using (var m = new NativeMetric(id, af)) {
                            if (!m.Automatic && m.Metric == metric) continue;
                            if (!state.Backup.Any(b => b.Id == id && b.Family == af)) {
                                var backup = new SavedMetric { Id = id, Family = af, Automatic = m.Automatic, Metric = m.Metric };
                                state.Backup.Add(backup);
                                try { state.Save(); } catch { state.Backup.Remove(backup); throw; }
                            }
                            m.Set(false, metric);
                        }
                    } catch (Win32Exception e) { if (!Unavailable(e)) errors.Add(a.Name + "：" + e.Message); }
                }
            }
            return string.Join("；", errors.Distinct().ToArray());
        }
        static bool Unavailable(Win32Exception e) { return e.NativeErrorCode == 2 || e.NativeErrorCode == 1168 || e.NativeErrorCode == 50; }
    }
}

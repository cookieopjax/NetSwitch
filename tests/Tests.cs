using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using NetSwitch;

static class Tests {
    static int count;
    static DateTime t = new DateTime(2026,1,1);
    static string[] order = {"phone","wired","wifi"};
    static void Eq(string expected, string actual, string title) {
        if (expected != actual) throw new Exception(title + ": expected " + expected + ", got " + actual);
        count++; Console.WriteLine("PASS " + title);
    }
    static string At(PriorityPolicy p, double seconds, string[] ready, bool force = false) {
        return p.Update(order, new HashSet<string>(ready), t.AddSeconds(seconds), force);
    }
    [STAThread] static void Main(string[] args) {
        try { Run(args); }
        catch (Exception e) { Console.Error.WriteLine(e.GetType().FullName + ": " + e.Message); Console.Error.WriteLine(e.StackTrace); Environment.Exit(1); }
    }
    static void Run(string[] args) {
        if (args.Contains("--preview") || args.Contains("--render")) {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var s = new State { Order = new List<Choice> {new Choice {Id="phone",Name="iPhone USB"},new Choice {Id="wired",Name="乙太網路"}}};
            s.SetAlias("phone", "手機網路");
            s.SetAlias("wired", "有線網路");
            Console.WriteLine("Preview: creating form");
            var app = new TrayApp(s, null, false, true);
            Console.WriteLine("Preview: form created");
            if (args.Contains("--render")) {
                var timer = new Timer { Interval = 600 };
                timer.Tick += (sender,e) => {
                    timer.Stop();
                    Console.WriteLine("Preview: checking layout");
                    var form = Application.OpenForms[0];
                    CheckLayout(form);
                    var originalSize = form.Size;
                    form.Size = form.MinimumSize;
                    form.PerformLayout();
                    Console.WriteLine("Preview: rendering bitmap");
                    CheckLayout(form);
                    form.Size = originalSize;
                    form.PerformLayout();
                    using (var bitmap = new System.Drawing.Bitmap(form.Width,form.Height)) {
                        form.DrawToBitmap(bitmap, new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));
                        bitmap.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"preview.png"));
                    }
                    Application.ExitThread();
                };
                timer.Start();
            }
            Application.Run(app); return;
        }
        var p = new PriorityPolicy();
        Eq("wired", At(p,0,new[]{"wired","wifi"}), "initial backup");
        Eq("phone", At(p,1,new[]{"phone","wired","wifi"}), "first connection immediately preempts backup");
        Eq("wired", At(p,5,new[]{"wired","wifi"}), "immediate fallover");
        Eq("phone", At(p,6,new[]{"phone","wired","wifi"}), "first isolated reconnect immediate");
        Eq("wired", At(p,7,new[]{"wired","wifi"}), "second drop");
        Eq("wired", At(p,8,new[]{"phone","wired","wifi"}), "second reconnect");
        Eq("wired", At(p,10.9,new[]{"phone","wired","wifi"}), "second drop triggers 3 second backoff");
        Eq("phone", At(p,11,new[]{"phone","wired","wifi"}), "3 seconds elapsed");
        Eq("wifi", At(p,19,new[]{"wifi"}), "third priority");
        Eq("wifi", At(p,20,new[]{"phone","wired","wifi"}), "third drop hold");
        Eq("wifi", At(p,29.9,new[]{"phone","wired","wifi"}), "third drop triggers 10 second backoff");
        Eq("phone", At(p,30,new[]{"phone","wired","wifi"}), "10 seconds elapsed");
        Eq("wired", At(p,31,new[]{"wired","wifi"}), "fourth drop still falls over immediately");
        Eq("wired", At(p,32,new[]{"phone","wired","wifi"}), "fourth reconnect held");
        Eq("wired", At(p,61.9,new[]{"phone","wired","wifi"}), "30 second backoff");
        Eq("phone", At(p,62,new[]{"phone","wired","wifi"}), "30 seconds elapsed");
        Eq(null, At(p,63,new string[0]), "all down");
        Eq("phone", At(p,64,new[]{"phone","wired"}), "no alternative immediate");
        Eq("wired", At(p,65,new[]{"wired"}), "failover");
        Eq("phone", At(p,66,new[]{"phone","wired"},true), "manual immediate");
        Eq("wired", At(p,130,new[]{"wired"}), "isolated failure after quiet period");
        Eq("phone", At(p,131,new[]{"phone","wired"}), "quiet period restores immediate reconnect");
        Console.WriteLine("PASS " + count + " policy assertions.");
        var settings = new State();
        var waiting = new Adapter {Id = "waiting",Name = "Ethernet",Link = true};
        var virtualAdapter = new Adapter {Id = "virtual",Name = "vEthernet (Default Switch)",Description = "Hyper-V Virtual Ethernet Adapter",Link = true,V4 = true};
        Eq("False",settings.ShowAdapter(waiting).ToString(),"waiting gateway hidden by default");
        Eq("False",settings.ShowAdapter(virtualAdapter).ToString(),"Hyper-V hidden by default");
        settings.HideWaitingGateway = false;
        Eq("True",settings.ShowAdapter(waiting).ToString(),"waiting gateway filter off");
        settings.HideHyperV = false;
        Eq("True",settings.ShowAdapter(virtualAdapter).ToString(),"Hyper-V filter off");
        settings.HideWaitingGateway = true; settings.HideHyperV = true;
        settings.Order.Add(new Choice {Id = "waiting", Name = "Ethernet"});
        Eq("True",settings.ShowAdapter(waiting).ToString(),"managed adapter always visible");
        settings.SetAlias("waiting","  手機網路  ");
        Eq("手機網路",settings.Alias("waiting"),"alias trim");
        Eq("手機網路",settings.Alias("WAITING"),"alias by stable interface ID");
        using (var memory = new System.IO.MemoryStream()) {
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(State));
            serializer.Serialize(memory,settings);
            memory.Position = 0;
            var saved = (State)serializer.Deserialize(memory);
            Eq("手機網路",saved.Alias("waiting"),"alias saved and reloaded");
            Eq("True",saved.HideHyperV.ToString(),"filter preference saved and reloaded");
            saved.SetAlias("waiting","");
            Eq(null,saved.Alias("waiting"),"blank alias restores original");
        }
        using (var old = new System.IO.StringReader("<State><Enabled>true</Enabled><StartupInitialized>true</StartupInitialized></State>")) {
            var restored = (State)new System.Xml.Serialization.XmlSerializer(typeof(State)).Deserialize(old);
            Eq("True",restored.HideWaitingGateway.ToString(),"v1.0 settings migration default");
            Eq("True",(restored.Aliases != null).ToString(),"v1.0 settings migration aliases");
        }
        Console.WriteLine("PASS " + count + " total assertions.");
        Eq("手",TrayBadge.Initial("手機網路"),"CJK first character");
        Eq("有",TrayBadge.Initial("  有線網路  "),"trimmed CJK first character");
        Eq("W",TrayBadge.Initial("Wi-Fi"),"Latin first character");
        Eq("\U0001F4F1",TrayBadge.Initial("\U0001F4F1手機"),"Unicode first text element");
        Eq("",TrayBadge.Initial("  "),"empty name");
        using (var original = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath)) {
            string[] initials = {"", "手", "有", "W", "i", "乙"};
            using (var sheet = new System.Drawing.Bitmap(560, 225))
            using (var g = System.Drawing.Graphics.FromImage(sheet))
            using (var font = new System.Drawing.Font("Microsoft JhengHei UI", 10)) {
                g.Clear(System.Drawing.Color.White);
                g.DrawString("16 × 16 px　實際大小／放大預覽",font,System.Drawing.Brushes.Black,12,10);
                for (int i = 0; i < initials.Length; i++) {
                    int x = 15 + i * 90;
                    using (var bitmap = TrayBadge.Render(original, initials[i], 16)) {
                        g.DrawImageUnscaled(bitmap, x + 25, 42);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        g.DrawImage(bitmap,new System.Drawing.Rectangle(x,78,72,72),new System.Drawing.Rectangle(0,0,16,16),System.Drawing.GraphicsUnit.Pixel);
                    }
                    if (initials[i].Length > 0) using (var badge = TrayBadge.Create(original, initials[i])) {
                        if (badge.Handle == IntPtr.Zero) throw new Exception("No icon handle");
                    }
                    g.DrawString(initials[i] == "" ? "原圖示" : initials[i],font,System.Drawing.Brushes.Black,x,165);
                }
                sheet.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tray-preview.png"));
            }
        }
        Console.WriteLine("PASS " + count + " total assertions and native tray icon creation.");
        try {
            var adapters = Adapter.Scan();
            Console.WriteLine("Read-only adapter scan: " + adapters.Count);
            int reads = 0;
            foreach (var a in adapters) foreach (int af in new[]{2,23}) {
                try { using (var m = new NativeMetric(a.Id, af)) {
                    Console.WriteLine("Read " + a.Name + " AF " + af + " metric " + m.Metric + " automatic " + m.Automatic);
                    if (m.Metric > 1000000) throw new Exception("Invalid metric layout"); reads++;
                }} catch (System.ComponentModel.Win32Exception e) { Console.WriteLine("Read unavailable: " + e.NativeErrorCode); }
            }
            Console.WriteLine("Native metric reads: " + reads + " (no writes).");
        } catch (Exception e) { Console.WriteLine("Read-only scan unavailable: " + e.Message); }
    }
    static void CheckLayout(Control parent) {
        foreach (Control c in parent.Controls) {
            if (c is Button && !parent.ClientRectangle.Contains(c.Bounds))
                throw new Exception("Clipped button: " + c.Text + " " + c.Bounds + " parent " + parent.ClientRectangle);
            CheckLayout(c);
        }
    }
}

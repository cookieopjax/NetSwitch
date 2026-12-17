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
        if (args.Contains("--check-update")) {
            var latest=Updater.Check();
            Console.WriteLine(latest==null ? "No newer release" : "Update available: "+latest.Tag+" "+latest.Sha256);
            return;
        }
        if (args.Contains("--preview") || args.Contains("--render")) {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var s = new State { Order = new List<Choice> {new Choice {Id="phone",Name="iPhone USB"},new Choice {Id="wired",Name="乙太網路"}}};
            s.SetAlias("phone", "手機網路");
            s.SetAlias("wired", "有線網路");
            s.SetColor("phone", "purple");
            s.SetColor("wired", "green");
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
                    var colorButton = FindButton(form,"設定顏色");
                    var settingsButton = FindButton(form,"設定");
                    Eq("True",(colorButton.Image.Width>=14 && settingsButton.Image.Width>=14).ToString(),"both dropdown arrows use larger bitmap");
                    var networkList=(ListView)typeof(TrayApp).GetField("list",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(app);
                    Eq("True",(networkList.GetItemRect(0).Height>=24).ToString(),"network rows are taller");
                    Eq("26",networkList.SmallImageList.ImageSize.Width.ToString(),"rank swatch includes spacing");
                    colorButton.PerformClick();
                    var menu = (ContextMenuStrip)typeof(TrayApp).GetField("colorMenu", System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(app);
                    var orange = menu.Items.OfType<ToolStripMenuItem>().First(i=>i.Text=="琥珀橙");
                    orange.PerformClick(); menu.Close();
                    Eq("orange",s.ColorKey("phone"),"UI color menu updates selected network");
                    var badgeKey = typeof(TrayApp).GetField("badgeColor", System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                    Eq("orange",(string)badgeKey.GetValue(app),"active network icon changes immediately");
                    FindButton(form,"暫停自動切換").PerformClick();
                    Eq("neutral",(string)badgeKey.GetValue(app),"pause changes tray to neutral");
                    FindButton(form,"恢復自動切換").PerformClick();
                    Eq("orange",(string)badgeKey.GetValue(app),"resume restores active color");
                    var simulated = (List<Adapter>)typeof(TrayApp).GetField("adapters", System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(app);
                    var tick = typeof(TrayApp).GetMethod("Tick", System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                    simulated.First(a=>a.Id=="phone").Link=false; tick.Invoke(app,null);
                    Eq("green",(string)badgeKey.GetValue(app),"failover changes icon to backup network color");
                    simulated.First(a=>a.Id=="phone").Link=true; tick.Invoke(app,null);
                    Eq("orange",(string)badgeKey.GetValue(app),"reconnect restores preferred network color");
                    simulated.First(a=>a.Id=="phone").Link=false; simulated.First(a=>a.Id=="wired").Link=false; tick.Invoke(app,null);
                    Eq("neutral",(string)badgeKey.GetValue(app),"all networks offline changes icon to neutral");
                    Application.ExitThread();
                };
                timer.Start();
            }
            Application.Run(app); return;
        }
        var schedule = new ScanSchedule();
        Eq("True",schedule.Due(0,true).ToString(),"startup scan");
        Eq("False",schedule.Due(40,true).ToString(),"coalesce notification burst");
        Eq("True",schedule.Due(200,false).ToString(),"deferred signal is retained");
        Eq("True",schedule.Due(400,false).ToString(),"check gateway after link-up");
        Eq("True",schedule.Due(1000,false).ToString(),"second gateway check");
        Eq("True",schedule.Due(2500,false).ToString(),"last gateway check");
        int idleScans=0;
        for(long ms=2700;ms<=62500;ms+=200) if(schedule.Due(ms,false)) idleScans++;
        Eq("12",idleScans.ToString(),"one minute of stable network");
        Eq("True",schedule.Due(62501,true).ToString(),"unplug immediately after fallback scan");
        Eq("True",schedule.Due(62701,true).ToString(),"reconnect promptly triggers another scan");
        var missed = new ScanSchedule();
        Eq("True",missed.Due(0,false).ToString(),"initial scan without a notification");
        Eq("False",missed.Due(4999,false).ToString(),"no full scan while idle before fallback");
        Eq("True",missed.Due(5000,false).ToString(),"fallback catches a missing network notification");
        missed.Changed(5000);
        Eq("True",missed.Due(5200,false).ToString(),"gateway recheck after a change detected by fallback");
        using (var monitor = new InterfaceWatch(delegate {}))
            Eq("True",monitor.Registered.ToString(),"IP interface watcher registration");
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
        using (var original = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath))
        using (var red = TrayBadge.Render(original, "rose", 16))
        using (var green = TrayBadge.Render(original, "green", 16)) {
            var redPixel = red.GetPixel(3, 8);
            var greenPixel = green.GetPixel(3, 8);
            Eq("True", (redPixel.R > redPixel.G && greenPixel.G > greenPixel.R).ToString(), "tray fills use selected network color");
        }
        var colors = new State { Order = new List<Choice> { new Choice { Id="phone" }, new Choice { Id="wired" } } };
        Eq("True",colors.EnsureColors().ToString(),"existing managed adapters receive colors");
        Eq("blue",colors.ColorKey("phone"),"first default color");
        Eq("green",colors.ColorKey("wired"),"second default color distinct");
        Eq("False",colors.EnsureColors().ToString(),"existing colors never overwritten");
        colors.SetColor("PHONE","purple");
        colors.Order.Reverse();
        Eq("purple",colors.ColorKey("phone"),"color persists when priorities change");
        colors.SetAlias("phone","手機");
        Eq("purple",colors.ColorKey("phone"),"rename does not affect color");
        using (var memory = new System.IO.MemoryStream()) {
            var serializer = new System.Xml.Serialization.XmlSerializer(typeof(State));
            serializer.Serialize(memory,colors); memory.Position=0;
            var restored=(State)serializer.Deserialize(memory);
            Eq("purple",restored.ColorKey("phone"),"color survives serialization");
        }
        using (var old = new System.IO.StringReader("<State><Order><Choice><Id>old</Id><Name>Old</Name></Choice></Order></State>")) {
            var restored=(State)new System.Xml.Serialization.XmlSerializer(typeof(State)).Deserialize(old);
            restored.EnsureColors();
            Eq("blue",restored.ColorKey("old"),"v1.4 settings migrate with a color");
        }
        Eq("neutral",NetworkPalette.Resolve(null).Key,"inactive interface uses neutral color");
        Eq("neutral",NetworkPalette.Resolve("invalid").Key,"invalid color resolves safely");
        Eq("7",NetworkPalette.Colors.Select(c=>c.Fill.ToArgb()).Distinct().Count().ToString(),"seven distinct preset colors");
        try { colors.SetColor("phone","invalid"); throw new Exception("Invalid preset accepted"); }
        catch(ArgumentException) { Eq("purple",colors.ColorKey("phone"),"invalid preset preserves assigned color"); }
        using (var original = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath)) {
            var palette = NetworkPalette.Colors.Concat(new[] {NetworkPalette.Neutral}).ToArray();
            using (var sheet = new System.Drawing.Bitmap(760, 220))
            using (var g = System.Drawing.Graphics.FromImage(sheet))
            using (var font = new System.Drawing.Font("Microsoft JhengHei UI", 10)) {
                g.Clear(System.Drawing.Color.White);
                g.DrawString("系統匣色票｜16 × 16 px 實際大小與放大預覽",font,System.Drawing.Brushes.Black,12,10);
                using (var dark = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(35,39,46))) g.FillRectangle(dark,0,60,760,31);
                for (int i = 0; i < palette.Length; i++) {
                    int x = 12 + i * 94;
                    using (var bitmap = TrayBadge.Render(original, palette[i].Key, 16)) {
                        g.DrawImageUnscaled(bitmap, x + 30, 35);
                        g.DrawImageUnscaled(bitmap, x + 30, 67);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                        g.DrawImage(bitmap,new System.Drawing.Rectangle(x+9,106,64,64),new System.Drawing.Rectangle(0,0,16,16),System.Drawing.GraphicsUnit.Pixel);
                    }
                    using (var badge = TrayBadge.Create(original, palette[i].Key)) {
                        if (badge.Handle == IntPtr.Zero) throw new Exception("No icon handle");
                    }
                    g.DrawString(palette[i].Name,font,System.Drawing.Brushes.Black,x+6,182);
                }
                sheet.Save(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tray-preview.png"));
            }
        }
        Console.WriteLine("PASS " + count + " total assertions and native tray icon creation.");
        string digest = new string('a',64);
        string releaseJson = "{\"tag_name\":\"v1.7.0\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\"NetSwitch-1.7.exe\",\"state\":\"uploaded\",\"size\":55296,\"digest\":\"sha256:"+digest+"\",\"browser_download_url\":\"https://github.com/cookieopjax/NetSwitch/releases/download/v1.7.0/NetSwitch-1.7.exe\"}]}";
        var release=Updater.ParseLatest(releaseJson,new Version(1,6));
        Eq("v1.7.0",release.Tag,"newer stable release selected");
        var patchRelease=Updater.ParseLatest(releaseJson.Replace("v1.7.0","v1.6.1").Replace("NetSwitch-1.7.exe","NetSwitch-1.6.1.exe"),new Version(1,6,0,0));
        Eq("NetSwitch-1.6.1.exe",patchRelease.AssetName,"patch release full-version executable accepted");
        var perfJson=releaseJson.Replace("v1.7.0","v1.6.2").Replace("NetSwitch-1.7.exe","NetSwitch-1.6.2.exe");
        Eq("NetSwitch-1.6.2.exe",Updater.ParseLatest(perfJson,new Version(1,6,1,0)).AssetName,"1.6.1 accepts the performance update");
        Eq("True",(Updater.ParseLatest(perfJson,new Version(1,6,2,0))==null).ToString(),"1.6.2 does not offer itself again");
        Eq(digest,release.Sha256,"SHA-256 digest captured");
        Eq("55296",release.Size.ToString(),"release asset size captured");
        Eq("True",(Updater.ParseLatest(releaseJson,new Version(1,7,0,0))==null).ToString(),"same version not offered");
        Eq("True",(Updater.ParseLatest(releaseJson,new Version(1,8))==null).ToString(),"downgrade not offered");
        Eq("True",(Updater.ParseLatest(releaseJson.Replace("\"prerelease\":false","\"prerelease\":true"),new Version(1,6))==null).ToString(),"prerelease ignored");
        Eq("True",(Updater.ParseLatest(releaseJson.Replace("\"draft\":false","\"draft\":true"),new Version(1,6))==null).ToString(),"draft ignored");
        RejectUpdate(()=>Updater.ParseLatest(releaseJson.Replace("github.com/cookieopjax","example.com/cookieopjax"),new Version(1,6)),"reject foreign download host");
        RejectUpdate(()=>Updater.ParseLatest(releaseJson.Replace(digest,"bad"),new Version(1,6)),"reject missing or invalid digest");
        RejectUpdate(()=>Updater.ParseLatest(releaseJson.Replace("55296","999999999"),new Version(1,6)),"reject oversized asset");
        RejectUpdate(()=>Updater.ParseLatest(releaseJson.Replace("NetSwitch-1.7.exe","Other.exe"),new Version(1,6)),"reject incompatible asset");
        string self=Application.ExecutablePath;
        string actual=Updater.HashFile(self); long size=new System.IO.FileInfo(self).Length;
        Updater.VerifyFile(self,actual,size,Updater.Current);
        Eq("True",Updater.ValidDigest(actual).ToString(),"real executable passes SHA-256 and product/version checks");
        RejectUpdate(()=>Updater.VerifyFile(self,new string('0',64),size,Updater.Current),"reject tampered digest");
        RejectUpdate(()=>Updater.VerifyFile(self,actual,size+1,Updater.Current),"reject truncated or oversized file");
        RejectUpdate(()=>Updater.VerifyFile(self,actual,size,new Version(99,0)),"reject wrong executable version");
        string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NetSwitchTest-"+Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        string oldFile=System.IO.Path.Combine(folder,"old"), newFile=System.IO.Path.Combine(folder,"new"), backup=System.IO.Path.Combine(folder,"backup");
        try {
            System.IO.File.WriteAllText(oldFile,"old"); System.IO.File.WriteAllText(newFile,"new");
            Updater.ReplaceFile(newFile,oldFile,backup);
            Eq("new",System.IO.File.ReadAllText(oldFile),"replacement installs new file");
            Eq("old",System.IO.File.ReadAllText(backup),"replacement retains previous file for rollback");
            System.IO.File.Delete(oldFile); System.IO.File.WriteAllText(newFile,"first");
            Updater.ReplaceFile(newFile,oldFile,backup);
            Eq("first",System.IO.File.ReadAllText(oldFile),"portable first install creates target");
        } finally {
            foreach(string file in new[]{oldFile,newFile,backup}) if(System.IO.File.Exists(file)) System.IO.File.Delete(file);
            System.IO.Directory.Delete(folder,false);
        }
        Console.WriteLine("PASS "+count+" total assertions including updater.");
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
    static void RejectUpdate(Action action,string title) {
        try { action(); throw new Exception("Unexpectedly accepted: "+title); }
        catch(System.IO.InvalidDataException) { Eq("True","True",title); }
    }
    static void CheckLayout(Control parent) {
        foreach (Control c in parent.Controls) {
            if (c is Button && !parent.ClientRectangle.Contains(c.Bounds))
                throw new Exception("Clipped button: " + c.Text + " " + c.Bounds + " parent " + parent.ClientRectangle);
            CheckLayout(c);
        }
    }
    static Button FindButton(Control parent, string text) {
        foreach (Control c in parent.Controls) {
            var b = c as Button;
            if (b != null && b.Text == text) return b;
            var nested = FindButton(c,text); if(nested != null) return nested;
        }
        return null;
    }
}

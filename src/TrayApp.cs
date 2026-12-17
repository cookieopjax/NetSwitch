using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Forms;

namespace NetSwitch {
    public sealed class TrayApp : ApplicationContext {
        static readonly Color Ink = Color.FromArgb(25, 40, 59);
        static readonly Color Muted = Color.FromArgb(98, 114, 132);
        static readonly Color Blue = Color.FromArgb(22, 102, 200);
        readonly State state;
        readonly MetricManager metrics;
        readonly PriorityPolicy policy = new PriorityPolicy();
        readonly EventWaitHandle wake;
        readonly bool preview;
        readonly Form window;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly System.Windows.Forms.Timer timer;
        readonly ListView list;
        readonly Label activeLabel, statusLabel;
        readonly Button prefer, up, down, manage, rename, toggle, startup, settingsButton, colorButton;
        readonly ContextMenuStrip settingsMenu, colorMenu;
        readonly ImageList colorImages = new ImageList();
        readonly Dictionary<string,Bitmap> swatches = new Dictionary<string,Bitmap>();
        readonly List<Bitmap> rowSwatches = new List<Bitmap>();
        readonly Bitmap dropdownArrow = MakeDropdownArrow();
        readonly Icon icon;
        Icon badgeIcon;
        string badgeColor = null;
        List<Adapter> adapters = new List<Adapter>();
        string lastSignature = "", error = "", startupError = "", topology = "";
        DateTime lastApply = DateTime.MinValue;
        DateTime nextUpdateCheck = DateTime.UtcNow.AddSeconds(5);
        ReleaseInfo availableUpdate;
        bool updateBusy, downloading;
        bool forced, exiting, running, startupOn;
        readonly ScanSchedule scans = new ScanSchedule();
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly InterfaceWatch interfaces;
        bool networkChanged = true;
        int scanQueued;

        public TrayApp(State settings, EventWaitHandle wake, bool background, bool preview) {
            state = settings; this.wake = wake; this.preview = preview;
            if (state.EnsureColors() && !preview) state.Save();
            metrics = new MetricManager(state);
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            window = new Form { Text = "NetSwitch", Icon = icon, Size = new Size(670, 420), MinimumSize = new Size(600, 360),
                StartPosition = FormStartPosition.CenterScreen, BackColor = Color.White, ForeColor = Ink,
                Font = new Font("Microsoft JhengHei UI", 10), MaximizeBox = false };
            window.FormClosing += (s, e) => { if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; window.Hide(); } };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12), ColumnCount = 1, RowCount = 4 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            window.Controls.Add(layout);
            var card = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, BackColor = Color.FromArgb(237, 245, 255), Padding = new Padding(12, 7, 12, 7), Margin = new Padding(0, 4, 0, 10) };
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 56)); card.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            activeLabel = new Label { Text = "正在取得網路資訊…", Font = new Font("Microsoft JhengHei UI", 13, FontStyle.Bold), ForeColor = Blue, Dock = DockStyle.Fill, AutoEllipsis = true };
            statusLabel = new Label { Text = "", Dock = DockStyle.Fill, ForeColor = Muted, AutoEllipsis = true };
            card.Controls.Add(activeLabel, 0, 0); card.Controls.Add(statusLabel, 0, 1); layout.Controls.Add(card, 0, 0);
            list = new ListView { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false,
                HideSelection = false, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true };
            colorImages.ColorDepth = ColorDepth.Depth32Bit;
            colorImages.ImageSize = new Size(26,24);
            foreach (var color in NetworkPalette.Colors.Concat(new[] { NetworkPalette.Neutral })) {
                var swatch = NetworkPalette.Swatch(color.Key);
                swatches.Add(color.Key, swatch);
                var rowSwatch = NetworkPalette.RowSwatch(color.Key);
                rowSwatches.Add(rowSwatch);
                colorImages.Images.Add(color.Key, rowSwatch);
            }
            list.SmallImageList = colorImages;
            list.Columns.Add("順序", 78); list.Columns.Add("網路介面", 282); list.Columns.Add("狀態", 120); list.Columns.Add("顏色", 104);
            list.Resize += (s,e) => { list.Columns[1].Width = Math.Max(160, list.ClientSize.Width - 318); };
            list.SelectedIndexChanged += (s,e) => UpdateButtons();
            list.DoubleClick += (s,e) => { if (SelectedId != null) Prefer(SelectedId); };
            layout.Controls.Add(list, 0, 1);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 6, 0, 0) };
            prefer = MakeButton("設為首選", 108, true, () => Prefer(SelectedId));
            up = MakeButton("上移", 64, false, () => Move(-1));
            down = MakeButton("下移", 64, false, () => Move(1));
            manage = MakeButton("加入管理", 104, false, Manage);
            rename = MakeButton("重新命名", 104, false, Rename);
            buttons.Controls.AddRange(new Control[] { prefer, up, down, manage, rename }); layout.Controls.Add(buttons, 0, 2);
            var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(3, 0, 3, 0), Padding = new Padding(0, 3, 0, 3) };
            toggle = MakeButton("暫停自動切換", 138, false, Toggle);
            startup = MakeButton("開機啟動", 132, false, ToggleStartup);
            settingsMenu = new ContextMenuStrip { Font = window.Font };
            colorMenu = new ContextMenuStrip { Font = window.Font, ShowImageMargin = true, ShowCheckMargin = true };
            colorButton = MakeButton("設定顏色", 116, false, OpenColorMenu);
            settingsButton = MakeButton("設定", 90, false, OpenSettings);
            foreach(var dropdown in new[]{colorButton,settingsButton}) {
                dropdown.Image=dropdownArrow;
                dropdown.ImageAlign=ContentAlignment.MiddleRight;
                dropdown.TextImageRelation=TextImageRelation.TextBeforeImage;
                dropdown.Padding=new Padding(2,0,6,0);
            }
            options.Controls.AddRange(new Control[] { toggle, startup, colorButton, settingsButton }); layout.Controls.Add(options, 0, 3);
            menu = new ContextMenuStrip { Font = new Font("Microsoft JhengHei UI", 10) };
            menu.Opening += (s,e) => BuildMenu();
            tray = new NotifyIcon { Visible = true, Icon = icon, Text = "NetSwitch", ContextMenuStrip = menu };
            tray.MouseClick += (s,e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
            tray.BalloonTipClicked += (s,e) => { if (availableUpdate != null && !updateBusy) StartUpdate(); };
            GC.KeepAlive(window.Handle);
            if (!preview) {
                try {
                    if (!state.StartupInitialized) {
                        Startup.Set(true); state.StartupInitialized = true; state.Save();
                    }
                    startupOn = Startup.IsEnabled();
                    if (startupOn) Startup.RefreshInstalledVersion();
                } catch (Exception e) { startupError = "開機啟動設定失敗：" + e.Message; }
                NetworkChange.NetworkAddressChanged += Changed;
                NetworkChange.NetworkAvailabilityChanged += Availability;
                interfaces = new InterfaceWatch(QueueNetworkScan);
            }
            timer = new System.Windows.Forms.Timer { Interval = 200 };
            timer.Tick += (s,e) => { if (wake != null && wake.WaitOne(0)) ShowWindow(); Poll(false); if (!preview && DateTime.UtcNow >= nextUpdateCheck && !updateBusy) CheckUpdate(false); };
            Poll(true); timer.Start();
            if (!background || state.Order.Count == 0) ShowWindow();
        }
        Button MakeButton(string text, int width, bool primary, Action click) {
            var b = new Button { Text = text, Width = width, Height = 34, FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Blue : Color.White, ForeColor = primary ? Color.White : Ink, Margin = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderColor = primary ? Blue : Color.FromArgb(211, 220, 230);
            b.Click += (s,e) => Perform(click); return b;
        }
        static Bitmap MakeDropdownArrow() {
            var bitmap=new Bitmap(16,16,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(bitmap)) {
                g.Clear(Color.Transparent);
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var brush=new SolidBrush(Ink))
                    g.FillPolygon(brush,new[]{new Point(2,5),new Point(14,5),new Point(8,12)});
            }
            return bitmap;
        }
        void Perform(Action action) {
            try { action(); Tick(); }
            catch (Exception e) { MessageBox.Show(window, e.Message, "NetSwitch", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        void Changed(object sender, EventArgs e) { QueueNetworkScan(); }
        void Availability(object sender, NetworkAvailabilityEventArgs e) { QueueNetworkScan(); }
        void Poll(bool signal) {
            if (exiting || (preview && !signal)) return;
            if (signal) networkChanged = true;
            var now = DateTime.UtcNow;
            bool due = scans.Due(clock.ElapsedMilliseconds, signal);
            if (due || (!preview && !interfaces.Registered && now - lastApply >= TimeSpan.FromSeconds(1)) ||
                (policy.ReturnAt.HasValue && now >= policy.ReturnAt.Value)) Tick();
            else if (policy.ReturnAt.HasValue && window.Visible) RefreshView(now);
        }
        void QueueNetworkScan() {
            if (exiting || !window.IsHandleCreated || Interlocked.CompareExchange(ref scanQueued, 1, 0) != 0) return;
            try {
                window.BeginInvoke(new Action(() => {
                    Interlocked.Exchange(ref scanQueued, 0);
                    Poll(true);
                }));
            } catch (InvalidOperationException) { Interlocked.Exchange(ref scanQueued, 0); }
        }
        void ShowWindow() { if (!window.Visible) window.Show(); window.WindowState = FormWindowState.Normal; window.Activate(); }
        string SelectedId { get { return list.SelectedItems.Count == 0 ? null : list.SelectedItems[0].Tag as string; } }
        Choice Find(string id) { return state.Order.FirstOrDefault(c => c.Id == id); }
        Choice GetChoice(string id) {
            var a = adapters.FirstOrDefault(x => x.Id == id);
            return new Choice { Id = id, Name = a == null ? id : a.Name };
        }
        void Prefer(string id) {
            if (id == null) return;
            Choice c = Find(id) ?? GetChoice(id); state.Order.Remove(c); state.Order.Insert(0, c);
            state.Enabled = true; forced = true; Save();
        }
        void Move(int delta) {
            Choice c = Find(SelectedId); if (c == null) return;
            int i = state.Order.IndexOf(c), j = i + delta;
            if (j < 0 || j >= state.Order.Count) return;
            state.Order.RemoveAt(i); state.Order.Insert(j, c); forced = true; Save();
        }
        void Manage() {
            string id = SelectedId; if (id == null) return;
            Choice c = Find(id);
            if (c == null) state.Order.Add(GetChoice(id)); else state.Order.Remove(c);
            forced = true; Save();
        }
        void Toggle() { state.Enabled = !state.Enabled; policy.Reset(); forced = true; Save(); }
        void ToggleStartup() {
            if (preview) return;
            Startup.Set(!startupOn); startupOn = Startup.IsEnabled(); state.StartupInitialized = true; startupError = ""; Save();
        }
        void Save() { state.EnsureColors(); if (!preview) state.Save(); lastApply = DateTime.MinValue; lastSignature = ""; networkChanged = true; }
        string OriginalNameOf(string id) {
            var a = adapters.FirstOrDefault(x => x.Id == id);
            var c = Find(id);
            return a != null ? a.Name : c != null ? c.Name : id;
        }
        string NameOf(string id) { return state.Alias(id) ?? OriginalNameOf(id); }
        void SaveDisplay() { if (!preview) state.Save(); lastSignature = ""; }
        void Rename() {
            string id = SelectedId; if (id == null) return;
            using (var dialog = new Form { Text = "重新命名網路", StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(400, 158), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, BackColor = Color.White, ForeColor = Ink, Font = window.Font }) {
                var original = new Label { Text = "原始名稱：" + OriginalNameOf(id), Location = new Point(16, 14), Size = new Size(365, 26), AutoEllipsis = true };
                var input = new TextBox { Text = NameOf(id), Location = new Point(16, 45), Width = 365, MaxLength = 80 };
                var note = new Label { Text = "僅在 NetSwitch 顯示；留空可恢復原始名稱。", Location = new Point(16, 79), Size = new Size(365, 23), ForeColor = Muted, Font = new Font(window.Font.FontFamily, 9) };
                var ok = new Button { Text = "儲存", DialogResult = DialogResult.OK, Location = new Point(205, 113), Size = new Size(84, 32), BackColor = Blue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
                var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(297, 113), Size = new Size(84, 32), FlatStyle = FlatStyle.Flat };
                cancel.FlatAppearance.BorderColor = Color.FromArgb(211, 220, 230);
                dialog.Controls.AddRange(new Control[] { original, input, note, ok, cancel }); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                dialog.Shown += (s,e) => { input.Focus(); input.SelectAll(); };
                if (dialog.ShowDialog(window) != DialogResult.OK) return;
                string name = input.Text.Trim();
                state.SetAlias(id, name == OriginalNameOf(id) ? "" : name); SaveDisplay();
            }
        }
        void OpenSettings() { BuildSettingsMenu(); settingsMenu.Show(settingsButton, new Point(0, settingsButton.Height + 2)); }
        void OpenColorMenu() {
            string id = SelectedId; if (id == null) return;
            colorMenu.Items.Clear();
            colorMenu.Items.Add(new ToolStripMenuItem(NameOf(id)) { Enabled = false });
            colorMenu.Items.Add(new ToolStripSeparator());
            foreach (var color in NetworkPalette.Colors) {
                string key = color.Key;
                colorMenu.Items.Add(new ToolStripMenuItem(color.Name, swatches[key], (s,e) => Perform(() => {
                    state.SetColor(id,key); SaveDisplay();
                })) { Checked = state.ColorKey(id) == key });
            }
            colorMenu.Show(colorButton,new Point(0,colorButton.Height + 2));
        }
        void BuildSettingsMenu() {
            settingsMenu.Items.Clear();
            settingsMenu.Items.Add(new ToolStripMenuItem("隱藏等待閘道的介面", null, (s,e) => Perform(() => { state.HideWaitingGateway = !state.HideWaitingGateway; SaveDisplay(); })) { Checked = state.HideWaitingGateway });
            settingsMenu.Items.Add(new ToolStripMenuItem("隱藏 Hyper-V 介面", null, (s,e) => Perform(() => { state.HideHyperV = !state.HideHyperV; SaveDisplay(); })) { Checked = state.HideHyperV });
            settingsMenu.Items.Add(new ToolStripSeparator());
            settingsMenu.Items.Add(new ToolStripMenuItem("已加入管理的介面保持顯示") { Enabled = false });
            settingsMenu.Items.Add(new ToolStripSeparator());
            settingsMenu.Items.Add(UpdateMenuItem());
            settingsMenu.Items.Add(new ToolStripMenuItem("目前版本 v" + Updater.Current.ToString(3)) { Enabled = false });
        }
        ToolStripMenuItem UpdateMenuItem() {
            string text = downloading ? "正在下載更新…" : updateBusy ? "正在檢查更新…" :
                availableUpdate != null ? "立即更新至 " + availableUpdate.Tag : "檢查更新";
            return new ToolStripMenuItem(text,null,(s,e)=>UpdateAction()) { Enabled = !updateBusy };
        }
        void UpdateAction() {
            if (updateBusy) return;
            if (availableUpdate != null) StartUpdate(); else CheckUpdate(true);
        }
        void PostToUi(Action action) {
            if (exiting || window.IsDisposed) return;
            try { window.BeginInvoke(new Action(()=>{ if(!exiting)action(); })); }
            catch (InvalidOperationException) { }
        }
        void CheckUpdate(bool interactive) {
            if (updateBusy || preview || exiting) return;
            updateBusy = true; downloading = false;
            nextUpdateCheck = DateTime.UtcNow.AddHours(12);
            ThreadPool.QueueUserWorkItem(_=>{
                ReleaseInfo result=null; string failure=null;
                try { result=Updater.Check(); }
                catch(Exception e) { failure=e.Message; }
                PostToUi(()=>{
                    updateBusy=false;
                    if(failure!=null) {
                        nextUpdateCheck=DateTime.UtcNow.AddHours(1);
                        if(interactive) MessageBox.Show(window,"無法檢查更新："+failure,"NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        return;
                    }
                    bool newNotice=result!=null && (availableUpdate==null || availableUpdate.Tag!=result.Tag);
                    availableUpdate=result;
                    RefreshView(DateTime.UtcNow);
                    if(result==null) {
                        if(interactive) MessageBox.Show(window,"目前已是最新版本 v"+Updater.Current.ToString(3),"NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    } else if(interactive) {
                        if(MessageBox.Show(window,"發現新版 "+result.Tag+"。立即下載並更新？","NetSwitch 更新",MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes) StartUpdate();
                    } else if(newNotice) {
                        tray.BalloonTipTitle="NetSwitch 有新版 "+result.Tag;
                        tray.BalloonTipText="點選通知即可下載並更新，原有設定會保留。";
                        tray.BalloonTipIcon=ToolTipIcon.Info; tray.ShowBalloonTip(6000);
                    }
                });
            });
        }
        void StartUpdate() {
            if (updateBusy || preview || exiting || availableUpdate==null) return;
            ReleaseInfo release=availableUpdate;
            updateBusy=true; downloading=true;
            RefreshView(DateTime.UtcNow);
            ThreadPool.QueueUserWorkItem(_=>{
                string path=null,failure=null;
                try { path=Updater.Download(release); } catch(Exception e) { failure=e.Message; }
                PostToUi(()=>{
                    if(failure!=null) {
                        updateBusy=false; downloading=false; RefreshView(DateTime.UtcNow);
                        MessageBox.Show(window,"下載更新失敗："+failure,"NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Warning); return;
                    }
                    try {
                        state.Save();
                        ThreadPool.QueueUserWorkItem(__=>{
                            string launchError=null;
                            try { Updater.StartInstaller(path,release.Sha256); }
                            catch(Exception e) { launchError=e.Message; }
                            PostToUi(()=>{
                                if(launchError!=null) {
                                    updateBusy=false; downloading=false; RefreshView(DateTime.UtcNow);
                                    MessageBox.Show(window,"無法啟動更新："+launchError,"NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                                } else {
                                    // Keep routing backups intact while the new process takes over.
                                    ExitApp();
                                }
                            });
                        });
                    } catch(Exception e) {
                        updateBusy=false; downloading=false; RefreshView(DateTime.UtcNow);
                        MessageBox.Show(window,"無法啟動更新："+e.Message,"NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }
                });
            });
        }
        void Tick() {
            if (running || exiting) return;
            running = true;
            try {
                bool changed = networkChanged; networkChanged = false;
                var now = DateTime.UtcNow;
                {
                    if (!preview) adapters = Adapter.Scan();
                    else if (adapters.Count == 0) adapters = new List<Adapter> {
                        new Adapter { Id = "phone", Name = "iPhone USB", Description = "Apple Mobile Device Ethernet", Link = true, V4 = true },
                        new Adapter { Id = "wired", Name = "乙太網路", Description = "Intel Ethernet", Link = true, V4 = true },
                        new Adapter { Id = "wifi", Name = "Wi-Fi", Description = "Wireless adapter", Link = false },
                        new Adapter { Id = "waiting", Name = "乙太網路 3", Description = "USB Ethernet", Link = true },
                        new Adapter { Id = "virtual", Name = "vEthernet (Default Switch)", Description = "Hyper-V Virtual Ethernet Adapter", Link = true }
                    };
                }
                string newTopology = string.Join("|", adapters.Select(a => a.Id + a.Link + a.V4 + a.V6));
                if (newTopology != topology) { topology = newTopology; changed = true; scans.Changed(clock.ElapsedMilliseconds); }
                string before = policy.Active;
                var order = state.Order.Select(x => x.Id).ToList();
                var ready = new HashSet<string>(adapters.Where(a => a.Ready).Select(a => a.Id), StringComparer.OrdinalIgnoreCase);
                string active = state.Enabled ? policy.Update(order, ready, now, forced) : null; forced = false;
                if (!preview && (now - lastApply > TimeSpan.FromMilliseconds(700) || changed || before != active)) {
                    error = metrics.Reconcile(adapters, active, state.Enabled); lastApply = now;
                }
                RefreshView(now);
            } catch (Exception e) {
                error = e.Message; lastApply = DateTime.UtcNow; RefreshView(DateTime.UtcNow);
            } finally { running = false; }
        }
        void RefreshView(DateTime now) {
            var signature = string.Join("|", state.Order.Select(x => x.Id)) + ";" + string.Join("|", adapters.Select(a => a.Id + a.Name + a.Link + a.V4 + a.V6)) + ";" + policy.Active + ";" + state.Enabled + ";" + error;
            if (lastSignature != signature) {
                string selected = SelectedId;
                list.BeginUpdate(); list.Items.Clear();
                foreach (Choice c in state.Order) AddRow(c.Id, (state.Order.IndexOf(c) + 1).ToString());
                foreach (Adapter a in adapters.Where(x => Find(x.Id) == null && state.ShowAdapter(x))) AddRow(a.Id, "—");
                foreach (ListViewItem item in list.Items) if ((string)item.Tag == selected) item.Selected = true;
                if (list.SelectedItems.Count == 0 && list.Items.Count > 0) list.Items[0].Selected = true;
                list.EndUpdate(); lastSignature = signature;
            }
            string headline, status;
            if (!state.Enabled) { headline = "自動切換已暫停"; status = "使用 Windows 原始路由設定"; }
            else if (state.Order.Count == 0) { headline = "尚未設定優先順序"; status = "選取網路並加入管理"; }
            else if (policy.Active == null) { headline = "等待可用網路"; status = "偵測連線中，恢復後自動切換"; }
            else { headline = (error.Length == 0 ? "使用中  " : "選定  ") + NameOf(policy.Active); status = "自動切換已啟用"; }
            if (state.Enabled && policy.ReturnAt.HasValue) status = "等待 " + NameOf(policy.Pending) + " 穩定：" + Math.Max(0, Math.Ceiling((policy.ReturnAt.Value - now).TotalSeconds)) + " 秒";
            if (error.Length > 0) status = "設定未完成：" + error;
            else if (startupError.Length > 0) status = startupError;
            if (downloading) status="正在下載更新，完成後將重新啟動…";
            else if (availableUpdate!=null && error.Length==0 && startupError.Length==0 && !policy.ReturnAt.HasValue)
                status += "　｜　有新版 " + availableUpdate.Tag;
            activeLabel.Text = headline; statusLabel.Text = status;
            tray.Text = Cut("NetSwitch · " + (availableUpdate==null ? "" : "有新版 "+availableUpdate.Tag+" · ") + headline, 63);
            RefreshTrayBadge();
            toggle.Text = state.Enabled ? "暫停自動切換" : "恢復自動切換";
            startup.Text = startupOn ? "開機啟動：開" : "開機啟動：關";
            UpdateButtons();
        }
        static string Cut(string value, int max) { return value.Length > max ? value.Substring(0, max) : value; }
        void RefreshTrayBadge() {
            string key = state.Enabled && policy.Active != null && error.Length == 0
                ? state.ColorKey(policy.Active) ?? "neutral" : "neutral";
            if (key == badgeColor) return;
            Icon next = null;
            try {
                next = TrayBadge.Create(icon, key);
                tray.Icon = next ?? icon;
            } catch {
                if (next != null) next.Dispose();
                next = null;
                tray.Icon = icon;
            }
            if (badgeIcon != null) badgeIcon.Dispose();
            badgeIcon = next; badgeColor = key;
        }
        void AddRow(string id, string rank) {
            var a = adapters.FirstOrDefault(x => x.Id == id);
            string status = a == null ? "未連接" : !a.Link ? "未連線" : !a.Ready ? "等待閘道" : "可用";
            if (state.Enabled && policy.Active == id && a != null && a.Ready) status = error.Length == 0 ? "使用中" : "選定";
            string key = state.ColorKey(id);
            string colorName = key == null ? "未設定" : NetworkPalette.Resolve(key).Name;
            var row = new ListViewItem(new[] { rank, NameOf(id), status, colorName }) { Tag = id, ImageKey = key ?? "neutral", ToolTipText = OriginalNameOf(id) + (a == null ? "" : "\n" + a.Description) + "\n顏色：" + colorName, ForeColor = a != null && a.Ready ? Ink : Muted };
            if (state.Enabled && policy.Active == id) { row.BackColor = Color.FromArgb(237, 245, 255); row.ForeColor = Blue; }
            list.Items.Add(row);
        }
        void UpdateButtons() {
            if (prefer == null || manage == null || rename == null || colorButton == null) return;
            string id = SelectedId; var c = Find(id); int i = c == null ? -1 : state.Order.IndexOf(c);
            prefer.Enabled = id != null; manage.Enabled = id != null; rename.Enabled = id != null;
            colorButton.Enabled = id != null;
            up.Enabled = i > 0; down.Enabled = i >= 0 && i < state.Order.Count - 1;
            manage.Text = c == null ? "加入管理" : "移除管理";
        }
        void BuildMenu() {
            menu.Items.Clear();
            menu.Items.Add(new ToolStripMenuItem("開啟 NetSwitch", null, (s,e) => ShowWindow()));
            menu.Items.Add(new ToolStripSeparator());
            foreach (var a in adapters.Where(a => a.Ready).OrderBy(a => Find(a.Id) == null ? int.MaxValue : state.Order.IndexOf(Find(a.Id)))) {
                string id = a.Id;
                menu.Items.Add(new ToolStripMenuItem("優先使用 " + NameOf(id), null, (s,e) => Perform(() => Prefer(id))) { Checked = policy.Active == id && state.Enabled });
            }
            if (!adapters.Any(a => a.Ready)) menu.Items.Add(new ToolStripMenuItem("目前沒有可用網路") { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("自動切換", null, (s,e) => Perform(Toggle)) { Checked = state.Enabled });
            menu.Items.Add(new ToolStripMenuItem("開機啟動", null, (s,e) => Perform(ToggleStartup)) { Checked = startupOn });
            menu.Items.Add(UpdateMenuItem());
            menu.Items.Add(new ToolStripMenuItem("結束 NetSwitch", null, (s,e) => Quit()));
        }
        void Quit() {
            if (downloading) { MessageBox.Show(window,"正在下載更新，請稍候。","NetSwitch"); return; }
            if (!preview) {
                try {
                    string message = metrics.Reconcile(Adapter.Scan(), null, false);
                    if (message.Length > 0) { MessageBox.Show(message, "部分原始網路設定無法還原"); return; }
                    if (state.Backup.Count > 0 && MessageBox.Show("部分網路介面尚未連接，無法立即還原其設定。重新連接後可開啟 NetSwitch 並暫停自動切換進行還原。仍要結束？", "NetSwitch", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                } catch (Exception e) { MessageBox.Show(e.Message, "原始網路設定無法還原"); return; }
            }
            ExitApp();
        }
        void ExitApp() {
            exiting = true; timer.Stop(); tray.Visible = false;
            if (!preview) { NetworkChange.NetworkAddressChanged -= Changed; NetworkChange.NetworkAvailabilityChanged -= Availability; interfaces.Dispose(); }
            tray.Dispose(); if (badgeIcon != null) badgeIcon.Dispose(); settingsMenu.Dispose(); colorMenu.Dispose(); window.Close(); window.Dispose(); colorImages.Dispose(); foreach (var b in swatches.Values) b.Dispose(); foreach(var b in rowSwatches) b.Dispose(); dropdownArrow.Dispose(); icon.Dispose(); ExitThread();
        }
    }
}

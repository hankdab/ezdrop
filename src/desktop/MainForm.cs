using System.Diagnostics;

namespace Ezdrop;

sealed class MainForm : Form
{
    readonly Session session;
    readonly System.Windows.Forms.Timer usbTimer = new() { Interval = 700 };
    UsbAdapter? adapterState;
    bool watching, paused, adapterChanged, configuring;
    bool Installed => File.Exists(Path.Combine(session.Base, "Manage-ezdrop.ps1"));

    readonly ForegroundDiscovery foregroundDiscovery;
    readonly Label adapter;
    readonly Label stateText = new(), sendHint = new(), emptyText = new(), recvTitle = new(), recvDetail = new(), steps = new(), noRecent = new();
    readonly Dot dot = new();
    readonly Switch toggle = new();
    readonly Bar bar = new() { Visible = false };
    readonly TransferView transfer;
    readonly Dot footerDot = new();
    readonly Label nearby = new();
    readonly System.Windows.Forms.Timer flashTimer = new() { Interval = 5000 };
    readonly System.Windows.Forms.Timer stallTimer = new() { Interval = 5000 };
    readonly NotifyIcon tray = new();
    readonly ContextMenuStrip trayMenu = new();
    readonly TransferFeedback feedback;
    readonly ToolStripMenuItem listen = new("试听提示音");
    string? incoming, flash;
    long inReceived, inTotal;
    readonly Pill sendTab = new(), receiveTab = new(), turnOn = new(), showAll = new();
    readonly IconButton refresh = new(), gear = new(), minimize = new(), close = new();
    readonly Pill help = new();
    readonly DropZone drop = new();
    readonly Panel sendPage = new(), receivePage = new(), empty = new(), recent = new();
    readonly FlowLayoutPanel list = new() { AutoScroll = true, WrapContents = true };
    readonly TextBox activity = new();
    readonly ActivityWindow activityWindow;
    readonly ContextMenuStrip menu = new() { Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()) };
    readonly ToolStripMenuItem recoverItem = new("修复蓝牙…"), stopItem = new("暂停隔空投送");
    readonly ToolStripMenuItem fasterItem = new("兼容传输模式") { CheckOnClick = true };
    readonly ToolStripMenuItem matchItem = new("跟随手机信道") { CheckOnClick = true };
    static readonly TimeSpan LostGrace = TimeSpan.FromSeconds(60);
    readonly List<DeviceRow> rows = [];
    readonly HashSet<string> known = [];
    ReceiveCard? consent, completed, example;
    readonly SearchPulse pulse = new();
    readonly Label searchState = new();
    readonly Pill review = new();
    readonly System.Windows.Forms.Timer searchClock = new() { Interval = 70 };
    readonly ToolTip tips = new();
    readonly ToolStripMenuItem trayToggle = new();
    readonly ToolStripMenuItem trayReview = new("查看接收请求…") { Visible = false };
    readonly Pill pendingReview = new() { Text = "查看接收请求", AccessibleName = "查看接收请求，Ctrl + R",
        Bounds = new Rectangle(24, 127, 400, 38), Radius = 10, Visible = false };
    string? searchMessage;
    long scanStart;
    bool pasting, searched;
    ClipboardSelection? clipboard;
    int previewRevision;
    readonly HashSet<string> pictures = new(StringComparer.OrdinalIgnoreCase) { ".jpg",".jpeg",".png",".gif",".bmp",".heic",".webp",".tif",".tiff" };
    CancellationTokenSource? sendCancel;
    bool discoveryRequested;
    DeviceRow? sendingRow;
    internal SelectedFile[] Files { get; private set; } = [];
    bool busy, closing, closed, startupFailed, restoring;
    readonly bool demo;

    public MainForm(bool preview = false)
    {
        demo = preview;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
        Text = "ezdrop"; FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(448, 728);
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen; BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.UI(10); DoubleBuffered = true;

        // Header and window chrome.
        var title = new Label { Text = "ezdrop", Font = Theme.Semibold(14), Bounds = new Rectangle(20, 12, 87, 36), TextAlign = ContentAlignment.MiddleLeft };
        dot.Bounds = new Rectangle(110, 25, 11, 11);
        stateText.Bounds = new Rectangle(126, 14, 160, 32); stateText.Font = Theme.UI(10.5f);
        stateText.TextAlign = ContentAlignment.MiddleLeft;
        stateText.ForeColor = Theme.Text; stateText.AutoEllipsis = true;
        Glyph(gear, "", "设置", new Rectangle(292, 12, 36, 36));
        Glyph(minimize, "", "最小化到托盘", new Rectangle(344, 12, 36, 36));
        Glyph(close, "", "收起到托盘", new Rectangle(397, 12, 36, 36));
        gear.Font = Theme.Icons(15); minimize.Font = close.Font = Theme.Icons(12);
        gear.Ink = minimize.Ink = close.Ink = Theme.Text;
        Controls.AddRange([title, dot, stateText, gear, minimize, close]);
        foreach (var c in new Control[] { this, title, stateText }) Theme.Drag(this, c);

        var tabs = new Surface { Bounds = new Rectangle(21, 72, 406, 51), Radius = 16, BackColor = Theme.Raised, Border = Theme.Border };
        Tab(sendTab, "发送", "", new Rectangle(5, 4, 198, 43)); Tab(receiveTab, "接收", "", new Rectangle(203, 4, 198, 43));
        tabs.Controls.AddRange([sendTab, receiveTab]); Controls.Add(tabs);

        // Keep the footer and device row in view on 768p screens and high-DPI displays.
        const AnchorStyles bottom = AnchorStyles.Bottom | AnchorStyles.Left;
        const AnchorStyles stretch = bottom | AnchorStyles.Top;
        sendPage.Bounds = receivePage.Bounds = new Rectangle(0, 142, 448, 534);
        sendPage.Anchor = receivePage.Anchor = stretch;
        drop.Bounds = new Rectangle(17, 0, 414, 284); drop.Anchor = stretch;
        drop.AccessibleName = "选择要发送的文件，或按 Ctrl + V 粘贴";
        ResetDrop();
        nearby.Text = "附近设备"; nearby.Font = Theme.Semibold(15);
        nearby.Bounds = new Rectangle(20, 306, 122, 34); nearby.TextAlign = ContentAlignment.MiddleLeft;
        Glyph(refresh, "", "重新查找设备", new Rectangle(390, 306, 36, 36));
        refresh.Font = Theme.Icons(15); refresh.Ink = Theme.Text;
        searchState.Bounds = new Rectangle(142,307,240,32); searchState.TextAlign=ContentAlignment.MiddleRight;
        searchState.ForeColor=Theme.Secondary; searchState.Font=Theme.UI(10);
        review.Bounds = new Rectangle(308, 12, 92, 31); review.Text = "查看清单"; review.Font = Theme.UI(9.5f);
        review.Fill = Theme.Surface; review.Ink = Theme.Accent; review.Visible = false;
        list.Bounds = empty.Bounds = new Rectangle(20, 353, 408, 142); Theme.DarkScroll(list);
        pulse.Bounds = new Rectangle(172, 5, 64, 64);
        emptyText.Bounds = new Rectangle(4, 70, 400, 60); emptyText.TextAlign = ContentAlignment.MiddleCenter; emptyText.ForeColor = Theme.Secondary; emptyText.Font = Theme.UI(10.5f);
        turnOn.Text = "开启隔空投送"; turnOn.Bounds = new Rectangle(114, 90, 180, 40);
        empty.Controls.AddRange([pulse, emptyText, turnOn]);
        sendHint.Bounds = new Rectangle(20, 493, 408, 40); sendHint.ForeColor = Theme.Secondary; sendHint.Font = Theme.UI(9.5f);
        sendHint.AutoEllipsis = true; sendHint.TextAlign = ContentAlignment.MiddleCenter; sendHint.UseMnemonic = false;
        drop.Controls.Add(review);
        transfer = new TransferView(drop) { Dock = DockStyle.Fill, Visible = false };
        sendHint.TextChanged += (_, _) => {
            transfer.Detail = sendHint.Text;
            transfer.AccessibleName = sendHint.Text;
            transfer.Invalidate();
        };
        sendPage.Controls.AddRange([transfer, drop, nearby, searchState, refresh, empty, list, sendHint]);
        foreach (var c in new Control[] { nearby, searchState, refresh, empty, list, sendHint }) c.Anchor = bottom;

        // Receive page.
        var card = new Surface { Bounds = new Rectangle(20, 0, 408, 112), Radius = 18 };
        recvTitle.Bounds = new Rectangle(20, 20, 305, 30); recvTitle.Font = Theme.Semibold(14);
        recvDetail.Bounds = new Rectangle(20, 52, 305, 40); recvDetail.ForeColor = Theme.Secondary; recvDetail.Font = Theme.UI(9.5f);
        toggle.Bounds = new Rectangle(337, 40, 54, 32); toggle.AccessibleName = "接收开关";
        bar.Bounds = new Rectangle(20, 87, 304, 6);
        card.Controls.AddRange([recvTitle, recvDetail, toggle, bar]);
        steps.Bounds = new Rectangle(24, 124, 400, 44); steps.ForeColor = Theme.Secondary; steps.Font = Theme.UI(9.5f);
        var recentTitle = new Label { Text = "最近收到", Font = Theme.Semibold(11), Bounds = new Rectangle(28, 176, 200, 26), TextAlign = ContentAlignment.MiddleLeft };
        showAll.Text = "打开文件夹"; showAll.Bounds = new Rectangle(328, 174, 100, 30); showAll.Fill = Theme.Raised; showAll.Ink = Theme.Text; showAll.Radius = 10; showAll.Font = Theme.UI(9);
        recent.Bounds = new Rectangle(22, 218, 404, 308); recent.Anchor = stretch; recent.AutoScroll = true;
        noRecent.Text = "收到的文件会显示在这里。"; noRecent.Bounds = new Rectangle(0, 40, 404, 40); noRecent.TextAlign = ContentAlignment.MiddleCenter; noRecent.ForeColor = Theme.Secondary; noRecent.Font = Theme.UI(9.5f);
        recent.Controls.Add(noRecent);
        receivePage.Controls.AddRange([card, steps, pendingReview, recentTitle, showAll, recent]);
        Controls.AddRange([sendPage, receivePage]);

        // Footer.
        var rule = new Panel { Bounds = new Rectangle(17, 676, 414, 1), BackColor = Theme.Border, Anchor = bottom };
        footerDot.Bounds = new Rectangle(22, 696, 11, 11); footerDot.Anchor = bottom;
        adapter = new Label { Text = "隔空投送", Font = Theme.UI(11), ForeColor = Theme.Text, Bounds = new Rectangle(38, 685, 295, 33), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, Anchor = bottom };
        help.Glyph = ""; help.Text = "帮助"; help.AccessibleName = "使用帮助"; help.Font = Theme.UI(11);
        help.Bounds = new Rectangle(347, 684, 89, 36); help.Fill = Theme.Back; help.Ink = Theme.Text; help.Anchor = bottom;
        Controls.AddRange([rule, footerDot, adapter, help]);
        foreach (var item in new Control[] { refresh, gear, minimize, close, help }) tips.SetToolTip(item, item.AccessibleName);
        tips.SetToolTip(refresh, "查找附近设备 30 秒（F5）");
        tips.SetToolTip(pendingReview, "查看文件并决定是否接收（Ctrl + R）");
        refresh.AccessibleDescription = "按 F5 查找附近设备 30 秒";
        tips.SetToolTip(review, "查看或移除待发送的文件，不会删除原件");
        tips.SetToolTip(toggle, "暂停或开启隔空投送收发");
        searchClock.Tick += (_, _) => {
            int remaining = Math.Max(0, 30-(int)((Environment.TickCount64-scanStart)/1000));
            searchState.Text = remaining == 0 ? "正在结束查找" : $"正在查找 · {remaining} 秒";
            if (pulse.Visible && pulse.Scanning) pulse.Invalidate();
        };

        var profileItem = new ToolStripMenuItem("名称与机型…"); var openFiles = new ToolStripMenuItem("打开接收文件夹");
        var exportLogs = new ToolStripMenuItem("导出诊断日志…"); var openLogs = new ToolStripMenuItem("打开日志文件夹"); var activityItem = new ToolStripMenuItem("运行记录");
        menu.Items.AddRange([profileItem, new ToolStripSeparator(), openFiles, activityItem, openLogs, exportLogs, new ToolStripSeparator(), matchItem, fasterItem, recoverItem, stopItem]);
        foreach (ToolStripItem item in menu.Items) item.ForeColor = Theme.Text;

        activity.Multiline = true; activity.ReadOnly = true; activity.ScrollBars = ScrollBars.Vertical; activity.BorderStyle = BorderStyle.None;
        activity.ForeColor = Theme.Text; activity.Font = Theme.UI(9); activity.AccessibleName = "传输记录"; Theme.DarkScroll(activity);
        activityWindow = new ActivityWindow(activity);
        ResumeLayout();

        try { session = new Session(preview); }
        catch (Exception e) { throw new IOException("ezdrop 组件不完整，请检查本地安装包。", e); }
        feedback = new TransferFeedback(PlayCue);
        foregroundDiscovery = new ForegroundDiscovery(FindOnce);
        foregroundDiscovery.Failed += error => UI(() => {
            searchMessage = error is BluetoothBusyException ? "蓝牙广播未就绪" : "查找中断";
            discoveryRequested = false; searched = true; UpdateControls();
            Append(error.Message);
            sendHint.Text = error is BluetoothBusyException ? "蓝牙广播未就绪，可在设置中点“修复蓝牙”。" : "暂时无法查找设备，请点重新查找。";
        });
        fasterItem.Checked = session.CompatibleSending;
        fasterItem.Click += (_, _) => {
            try {
                session.SetCompatibleSending(fasterItem.Checked);
                sendHint.Text = fasterItem.Checked ? "已启用兼容模式，下次启动时生效。" : "已选择标准速度，下次启动时生效。";
            } catch (Exception e) { fasterItem.Checked = session.CompatibleSending; MessageBox.Show(this, e.Message, "ezdrop"); }
        };
        matchItem.Checked = session.MatchChannel;
        matchItem.Click += (_, _) => {
            try {
                session.SetMatchChannel(matchItem.Checked);
                sendHint.Text = matchItem.Checked ? "已启用跟随手机信道，下次启动时生效。" : "已使用固定信道，下次启动时生效。";
            } catch (Exception e) { matchItem.Checked = session.MatchChannel; MessageBox.Show(this, e.Message, "ezdrop"); }
        };
        session.Log += line => UI(() => Append(line)); session.Changed += () => UI(UpdateControls);
        session.DeviceFound += device => {
            int owner = session.Generation;
            UI(() => { if (session.Running && session.Generation == owner) AddDevice(device); });
        };
        session.DeviceRemoved += address => {
            int owner = session.Generation;
            UI(() => { if (session.Generation == owner) RemoveDevice(address); });
        };
        session.SendProgress += (sent, total) => UI(() => { if (sendingRow != null) {
            transfer.Progress = total > 0 ? Math.Clamp((double)sent / total, 0, .99) : 0;
            sendHint.Text = $"正在发送 {transfer.Progress:0%}";
            transfer.Invalidate();
        } });
        session.SendStatus += text => UI(() => { if (sendingRow != null) sendHint.Text = text; });
        session.AskReceived += ask => {
            int owner = session.Generation;
            UI(() => { if (!closing && session.Running && session.Generation == owner) ShowAsk(ask); });
        };
        session.AskExpired += id => UI(() => { if (consent?.Id == id) consent.Expire(); });
        void CurrentReceipt(Action apply) {
            int generation = session.Generation;
            UI(() => {
                if (!closing && session.Running && generation == session.Generation) apply();
            });
        }
        session.TransferSaved += (id, path) => CurrentReceipt(() => {
            string? title = feedback.FinishReceive(id, true);
            if (title == null) return;
            Finish("已收到 " + title); RefreshRecent();
            example?.Expire(); completed?.Expire();
            if (consent == null) {
                var card = completed = ReceiveCard.Completed(title, () => {
                    if (Path.GetDirectoryName(path) == session.Downloads && Directory.Exists(path)) Open(path);
                    else OpenDownloads();
                });
                card.FormClosed += (_, _) => { if (completed == card) completed = null; };
                card.Show();
            }
        });
        session.TransferFailed += (id, reason) => CurrentReceipt(() => {
            if (feedback.FinishReceive(id, false) != null) Finish(reason);
        });
        session.TransferProgress += (id, _, received, total) => CurrentReceipt(() => {
            if (feedback.Progress(id, Environment.TickCount64) is not string title) return;
            incoming = title; inReceived = received; inTotal = total; flash = null; UpdateControls();
        });
        flashTimer.Tick += (_, _) => { flashTimer.Stop(); flash = null; UpdateControls(); };
        // The sender may cancel after approval without telling us; the receiver gives up after 120 s.
        stallTimer.Tick += (_, _) => {
            if (!demo && feedback.Expire(Environment.TickCount64)) Finish("传输未完成，请重新发送。");
            foreach (var row in rows.Where(r => r != sendingRow && DateTime.Now - r.LostAt > LostGrace).ToArray()) DropRow(row);
        };
        stallTimer.Start();

        sendTab.Click += (_, _) => ShowTab(true); receiveTab.Click += (_, _) => ShowTab(false);
        gear.Click += (_, _) => {
            using var preferences = new PreferencesDialog(session);
            preferences.Changed += ApplyAppearance;
            preferences.ShowDialog(this);
            UpdateControls();
            if (preferences.Advanced) menu.Show(gear, new Point(0, gear.Height));
        };
        profileItem.Click += (_, _) => EditProfile();
        review.Click += (_, _) => ReviewFiles();
        transfer.Cancel.Click += (_, _) => {
            if (sendCancel == null) return;
            feedback.CancelSend();
            transfer.Cancel.Enabled = false;
            sendHint.Text = "正在取消…";
            sendCancel.Cancel();
        };
        drop.Paste += async () => await PasteAsync();
        minimize.Click += (_, _) => HideToTray();
        close.Click += (_, _) => HideToTray();
        tray.Icon = SystemIcons.Application; tray.Text = "ezdrop · 隔空投送";
        trayMenu.Items.Add("打开 ezdrop", null, (_, _) => RestoreWindow());
        trayReview.Click += (_, _) => ReviewPending();
        pendingReview.Click += (_, _) => ReviewPending();
        trayMenu.Items.Add(trayReview);
        trayMenu.Items.Add("打开接收文件夹", null, (_, _) => OpenDownloads());
        trayToggle.Click += async (_, _) => await Toggle();
        trayMenu.Items.Add(trayToggle);
        trayMenu.Items.Add("预览收件提示", null, (_, _) => PreviewNotification());
        listen.DropDownItems.Add("传输成功", null, (_, _) => Chime.Play(Cue.Success));
        listen.DropDownItems.Add("传输失败", null, (_, _) => Chime.Play(Cue.Failure));
        trayMenu.Items.Add(listen);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("退出", null, (_, _) => Close());
        tray.ContextMenuStrip = trayMenu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreWindow(); };
        help.Click += (_, _) => MessageBox.Show(this,
            "在 iPhone 上选择“分享 → 隔空投送 → " + (session.Running ? session.ActiveName : session.Name) + "”。在电脑上核对来源后点“接收”，也可以在 ezdrop 中按 Ctrl + R 查看请求。\n\n" +
            "从电脑发送时，先在 iPhone 上开启“所有人，10 分钟”并保持解锁。选择文件或按 F5 查找 30 秒，点设备头像发送。每次最多 100 个文件，总计不超过 1 GiB。\n\n" +
            "可按 Ctrl + V 粘贴截图或文件。安装版支持在资源管理器中右键投送，Windows 11 可从“显示更多选项”进入。\n\n" +
            "最小化或关闭窗口后，ezdrop 会留在托盘等待来件。单击托盘图标打开窗口，右键选择“退出”可停止服务。", "使用帮助");
        toggle.Click += async (_, _) => await Toggle();
        turnOn.Click += async (_, _) => await Toggle();
        refresh.Click += (_, _) => RequestDiscovery();
        drop.Click += (_, _) => Choose();
        drop.FilesDropped += OpenSelection;
        showAll.Click += (_, _) => OpenDownloads(); openFiles.Click += (_, _) => OpenDownloads();
        openLogs.Click += (_, _) => { if (session.LogDirectory.Length > 0) Open(session.LogDirectory); else Append("开启隔空投送后即可查看日志。"); };
        exportLogs.Click += (_, _) => ExportLogs();
        activityItem.Click += (_, _) => { if (!activityWindow.Visible) activityWindow.Show(this); activityWindow.Activate(); };
        stopItem.Click += async (_, _) => await Toggle();
        recoverItem.Click += async (_, _) => await Work(async () => { await RecoverPrompt(); });
        FormClosing += async (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (configuring) {
                sendHint.Text = "请等待网卡配置完成后再退出。";
                if (!Visible) tray.ShowBalloonTip(3000, "ezdrop", sendHint.Text, ToolTipIcon.Info);
                return;
            }
            if (closing) return;
            if (e.CloseReason == CloseReason.UserClosing && !ConfirmInterrupt("退出应用")) return;
            closing = true; feedback.Disconnected(intentional: true); Chime.Stop(); consent?.Expire(); completed?.Expire(); example?.Expire(); usbTimer.Stop(); searchClock.Stop(); Enabled = false; tray.Visible = false;
            await Task.Yield();
            try {
                sendCancel?.Cancel();
                await foregroundDiscovery.StopAsync();
                await session.StopAsync();
                try { await session.WaitForRecoveryAsync(); }
                catch (Exception error) { Append(error.Message); }
            }
            catch (Exception error) { MessageBox.Show(error.Message, "退出状态"); }
            closed = true; Close();
        };
        Append("正在准备隔空投送。接收文件前会请你确认。");
        ShowTab(true);
        UpdateControls();
        Shown += async (_, _) => {
            if (demo) return;
            tray.Visible = true;
            RefreshRecent();
            watching = true;
            adapterState = UsbAdapter.Current();
            if (adapterState is { Configured: false }) UpdateControls();
            else await Work(ToggleCore, quiet: true);
        };
        usbTimer.Tick += async (_, _) => {
            if (busy || session.Working || configuring || closing || !session.WaitForRecoveryAsync().IsCompleted) return;
            usbTimer.Stop();
            var current = UsbAdapter.Current();
            if (current == null || (!adapterChanged && adapterState == current)) return;
            adapterChanged = false;
            adapterState = current;
            if (paused) { UpdateControls(); return; }
            await Work(async () => {
                startupFailed = false;
                if (session.Running || !current.Configured) discoveryRequested = false;
                sendCancel?.Cancel();
                await foregroundDiscovery.StopAsync();
                if (session.Running) await session.StopAsync("网卡连接已变化");
                ClearDevices();
                sendHint.Text = current.Configured ? "网卡已连接，正在准备收发…" : "网卡连接已变化，当前传输已停止。";
                if (!current.Configured || closing) return;
                await PrepareCard(current);
                if (!closing && UsbAdapter.Current() == current) {
                    await session.StartAsync();
                    sendHint.Text = Files.Length == 0 || discoveryRequested ? "" : "网卡已就绪，点刷新查找设备。";
                }
            }, quiet: true);
        };
        VisibleChanged += (_, _) => UpdateDiscovery();
        Resize += (_, _) => {
            if (WindowState == FormWindowState.Minimized && Visible && !closing && !restoring) HideToTray();
            else UpdateDiscovery();
        };
        FormClosed += (_, _) => { clipboard?.Dispose(); tips.Dispose(); searchClock.Dispose(); usbTimer.Dispose(); foregroundDiscovery.Dispose(); tray.Dispose(); trayMenu.Dispose(); flashTimer.Dispose(); stallTimer.Dispose(); activityWindow.Dispose(); };
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x1a && watching && !closing && Preferences.Appearance == "system") BeginInvoke(ApplyAppearance);
        if (m.Msg != 0x219 || !watching || closing || IsDisposed || Disposing) return; // WM_DEVICECHANGE
        if (m.WParam != 7 && m.WParam != 0x8000 && m.WParam != 0x8004) return;
        var now = UsbAdapter.Current();
        if (now == null || now == adapterState) return;
        adapterChanged = true;
        if (!configuring && !paused && session.Working && !session.Running) session.CancelStart();
        usbTimer.Stop();
        usbTimer.Start();
    }

    async Task PrepareCard(UsbAdapter card)
    {
        if (!Installed && card.Configured) return;
        configuring = true;
        try {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
                { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                Path.Combine(session.Base, Installed ? "Manage-ezdrop.ps1" : @"scripts\Setup-Rtl8821CU.ps1"),
                "-Action", Installed ? "Attach" : "Configure",
                "-LauncherPid", Environment.ProcessId.ToString(), "-ExpectedId", card.Id })
                start.ArgumentList.Add(arg);
            if (Installed) start.ArgumentList.Add("-Quiet");
            if (card.Configured) start.ArgumentList.Add("-ReuseOnly");
            using var child = Process.Start(start)!;
            await child.WaitForExitAsync();
            if (child.ExitCode != 0) throw new IOException("网卡准备失败。请确认只插入一块网卡，并断开它的普通 Wi-Fi 后重试。");
            adapterState = UsbAdapter.Current();
            if (adapterState is not { Configured: true } || adapterState.Id != card.Id)
                throw new IOException("请等待 Windows 识别网卡后重试。");
            adapterChanged = false;
        } finally { configuring = false; }
    }

    protected override CreateParams CreateParams
    {
        // WS_MINIMIZEBOX lets the taskbar button minimize/restore the borderless window.
        get { var p = base.CreateParams; p.Style |= 0x20000; return p; }
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Chrome(this); }
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.FromControl(this).WorkingArea;
        FitWindow(area, area.Height);
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        var area = Screen.FromControl(this).WorkingArea;
        FitWindow(area, area.Height);
    }
    internal void FitWindow(Rectangle area, int available)
    {
        int height = Math.Clamp(available - (int)(12*this.K()), (int)(600*this.K()), (int)(728*this.K()));
        if (ClientSize.Height == height) return;
        ClientSize = new Size(ClientSize.Width, height);
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top,area.Bottom-Height));
    }

    static void Glyph(IconButton button, string glyph, string name, Rectangle bounds) { button.Glyph = glyph; button.AccessibleName = name; button.Bounds = bounds; }
    static void Tab(Pill tab, string text, string glyph, Rectangle bounds) { tab.Text = text; tab.Glyph = glyph; tab.Bounds = bounds; tab.Radius = 13; tab.IsTab = true; tab.Font = Theme.UI(14.5f); }

    void ShowTab(bool send)
    {
        sendPage.Visible = send; receivePage.Visible = !send;
        foreach (var (tab, on) in new[] { (sendTab, send), (receiveTab, !send) })
        {
            if (tab.Selected != on) {
                using var old = tab.Font;
                tab.Font = on ? Theme.Semibold(14.5f) : Theme.UI(14.5f);
            }
            tab.Selected = on;
            tab.AccessibleName = on ? tab.Text + "，已选中" : tab.Text;
            tab.Invalidate();
        }
        UpdateDiscovery();
    }
    void ReviewPending()
    {
        var prompt = consent;
        if (closing || prompt is not { Pending: true }) return;
        RestoreWindow();
        if (consent == prompt && Enabled) prompt.Review(this);
    }
    void UpdateRequestActions()
    {
        bool pending = consent is { Pending: true };
        steps.Visible = !pending;
        pendingReview.Visible = trayReview.Visible = pending;
    }
    void ShowAsk(Ask ask)
    {
        // A sender may abandon a previously accepted request without sending bytes.
        if (consent != null) { session.Answer(ask.Id, false); return; }
        example?.Expire(); completed?.Expire();
        PlayCue(Cue.Request);
        int generation = session.Generation;
        var prompt = consent = new ReceiveCard(ask, accept => {
            if (consent?.Id != ask.Id) return;
            // A tiny file may finish while this card is still sliding out.
            consent = null;
            UpdateRequestActions();
            if (closing || generation != session.Generation) return;
            session.Answer(ask.Id, accept);
            string title = ask.Files.Length == 1 ? ask.Files[0] : ask.Files.Length + " 个文件";
            if (accept) {
                feedback.Accepted(ask.Id, title, Environment.TickCount64);
                incoming = title; inReceived = 0; inTotal = ask.Bytes;
                flash = null;
                if (Visible && WindowState != FormWindowState.Minimized && sendCancel == null && Files.Length == 0) ShowTab(false);
                UpdateControls();
            }
            Append((accept ? "已同意接收 " : "已拒绝 ") + title + "，来自 " + ask.Sender + "。");
        });
        prompt.FormClosed += (_, _) => {
            if (consent != prompt) return;
            consent = null;
            if (!closing && !IsDisposed) UpdateRequestActions();
        };
        UpdateRequestActions();
        prompt.Show();
    }
    void PlayCue(Cue cue)
    {
        if (!closing && !demo && !IsDisposed && Chime.Play(cue)) session.SoundRequested(cue);
    }
    void ApplyAppearance()
    {
        if (closing || IsDisposed) return;
        Theme.Initialize(false);
        if (!Preferences.Sound) Chime.Stop();
        foreach (ToolStripItem item in menu.Items) item.ForeColor = Theme.Text;
        activity.BackColor = Theme.Raised; activity.ForeColor = Theme.Text;
        UpdateControls();
    }
    void Finish(string message) { if (!feedback.Receiving) incoming = null; flash = message; flashTimer.Stop(); flashTimer.Start(); UpdateControls(); }
    static string Bytes(long bytes) => bytes < 1 << 20 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / 1048576.0:0.#} MB";
    void EditProfile()
    {
        using var dialog = new ProfileDialog(session);
        if (dialog.ShowDialog(this) == DialogResult.OK) Append("隔空投送名称已改为 " + session.Name + (session.Running ? "，重新开启后生效。" : "."));
    }
    int recentRevision;
    async void RefreshRecent()
    {
        if (demo) return;
        int revision = ++recentRevision;
        var files = await Task.Run(() => RecentRow.Latest(session.Downloads));
        if (closing || IsDisposed || revision != recentRevision) return;
        foreach (var row in recent.Controls.OfType<RecentRow>().ToArray()) row.Dispose();
        float k = this.K();
        for (int i = 0; i < files.Length; i++)
        {
            var row = new RecentRow(files[i]) { Location = new Point(0, i * 68) };
            row.Scale(new SizeF(k, k));
            recent.Controls.Add(row);
            row.LoadThumbnail(files[i]);
        }
        noRecent.Visible = files.Length == 0;
    }
    void ResetDrop()
    {
        ++previewRevision;
        drop.ClearPreviews();
        drop.HasFiles = false; drop.Count = 0;
        drop.Title = "拖入文件或点击选择"; drop.Sub = "";
        drop.AccessibleName = "选择要发送的文件，或按 Ctrl + V 粘贴";
        drop.Invalidate();
    }

    void Choose()
    {
        if (pasting || sendCancel != null || closing) return;
        using var dialog = new OpenFileDialog { Title = "选择文件（最多 100 个，总计不超过 1 GiB）", CheckFileExists = true, Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) SetFiles(dialog.FileNames);
    }

    internal void OpenSelection(string[] paths)
    {
        if (closing || IsDisposed) return;
        if (sendCancel != null || consent != null || pasting || !Enabled) {
            if (!demo) {
                if (tray.Visible) tray.ShowBalloonTip(3200, "ezdrop", "请先完成当前操作，再选择新的文件。", ToolTipIcon.Info);
                else MessageBox.Show(this, "当前操作尚未完成，原清单将保留。请稍后再选择文件。", "ezdrop");
            }
            return;
        }
        if (!demo) RestoreWindow();
        ShowTab(true);
        SetFiles(paths);
    }

    void ReviewFiles()
    {
        if (sendCancel != null || pasting || Files.Length == 0) return;
        var snapshot = Files;
        using var dialog = new SelectionDialog(Files);
        if (dialog.ShowDialog(this) != DialogResult.OK || Files != snapshot) return;
        if (dialog.Paths.Length == Files.Length) return;
        if (dialog.Paths.Length == 0) ClearSelection();
        else SetFiles(dialog.Paths);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.R) && consent is { Pending: true }) { ReviewPending(); return true; }
        if (keyData == Keys.F5 && !demo && sendPage.Visible && refresh.Enabled && !pasting && !closing) {
            RequestDiscovery(); return true;
        }
        if (keyData == (Keys.Control | Keys.V) && !demo) { _ = PasteAsync(); return true; }
        if (keyData == (Keys.Control | Keys.O)) { ShowTab(true); Choose(); return true; }
        if (keyData == Keys.Escape && sendPage.Visible && Files.Length > 0 && sendCancel == null) { ClearSelection(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal async Task PasteAsync(Func<IDataObject?>? source = null)
    {
        if (pasting || closing || sendCancel != null || consent != null || (demo && source == null)) return;
        ShowTab(true);
        pasting = true;
        ClearSelection();
        var next = new ClipboardSelection();
        sendHint.Text = "正在读取剪贴板…";
        try {
            var paths = await (source == null ? next.ReadAsync() : next.ReadAsync(source));
            if (closing || IsDisposed) return;
            pasting = false;
            SetFiles(paths);
            if (Files.Length != 0) clipboard = next;
        } catch (IOException error) { if (!closing && !IsDisposed) sendHint.Text = error.Message; }
        finally {
            if (clipboard != next) next.Dispose();
            pasting = false;
            if (!closing && !IsDisposed) UpdateControls();
        }
    }

    internal void ClearSelection()
    {
        if (sendCancel != null) return;
        Files = [];
        clipboard?.Dispose(); clipboard = null;
        searched = discoveryRequested = false;
        sendHint.Text = "";
        transfer.Progress = 0;
        foreach (var row in rows) row.SetDelivered(false);
        ResetDrop(); UpdateControls();
    }
    internal void SetFiles(string[] paths)
    {
        if (sendCancel != null || pasting || closing) return;
        ClearSelection();
        try { Files = SelectedFile.Read(paths); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            sendHint.Text = e is IOException ? e.Message : "无法读取文件，请重新选择。";
            return;
        }
        drop.Title = SelectionTitle();
        transfer.Total = Bytes(Files.Sum(f => f.Bytes));
        drop.Sub = transfer.Total + " · 点击更换文件";
        drop.AccessibleName = drop.Title + "，" + transfer.Total + "，点按更换文件";
        drop.HasFiles = true; drop.Count = Files.Length;
        drop.Invalidate(); UpdateControls(); RequestDiscovery();
        if (IsHandleCreated) _ = LoadPreviewsAsync(Files, previewRevision);
    }

    // Decode one at a time, and ignore stale results after selection changes.
    async Task LoadPreviewsAsync(SelectedFile[] files, int revision)
    {
        foreach (var photo in files.Where(f => pictures.Contains(Path.GetExtension(f.Path)) && f.Bytes <= (16L << 20)).Take(3)) {
            if (closing || IsDisposed || revision != previewRevision) return;
            try {
                var image = await Task.Run(() => {
                    using var input = new FileStream(photo.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    if (input.Length > (16L << 20)) return null;
                    using var source = Image.FromStream(input);
                    if ((long)source.Width * source.Height > 40_000_000) return null;
                    double ratio = Math.Min(1d, 480d / Math.Max(source.Width, source.Height));
                    return new Bitmap(source, new Size(Math.Max(1, (int)(source.Width * ratio)), Math.Max(1, (int)(source.Height * ratio))));
                });
                if (image == null) continue;
                if (IsDisposed || closing || revision != previewRevision) { image.Dispose(); return; }
                drop.Previews.Add(image);
                drop.Invalidate(); transfer.Invalidate();
            } catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
                or OutOfMemoryException or InvalidOperationException or System.Runtime.InteropServices.ExternalException or NotSupportedException) {
                // A file without a supported thumbnail remains shareable.
            }
        }
    }

    string SelectionTitle() => Files.Length == 1 ? Path.GetFileName(Files[0].Path) :
        Files.All(f => pictures.Contains(Path.GetExtension(f.Path))) ? $"{Files.Length} 张照片" : $"{Files.Length} 个文件";
    async Task Toggle()
    {
        if (busy || session.Working || closing || (session.Running && !ConfirmInterrupt("暂停隔空投送"))) return;
        paused = session.Running;
        if (!paused) {
            adapterState = UsbAdapter.Current();
            if (adapterState is { Single: false }) { UpdateControls(); return; }
            if (adapterState is { Configured: false } card) {
                string restore = Installed ? "可在开始菜单恢复。" : "可使用安装助手恢复。";
                if (MessageBox.Show(this, "将这块 RTL8821CU 配置为隔空投送网卡？配置后它不能用于普通 Wi-Fi，" + restore,
                    "配置网卡", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                await Work(async () => { await PrepareCard(card); if (!closing) await ToggleCore(); });
                return;
            }
        }
        await Work(ToggleCore);
    }
    async Task ToggleCore()
    {
        startupFailed = false;
        bool stopping = session.Running;
        if (stopping) { discoveryRequested = false; feedback.Disconnected(intentional: true); }
        sendCancel?.Cancel();
        ClearDevices();
        await foregroundDiscovery.StopAsync();
        if (stopping) await session.StopAsync();
        else await session.StartAsync();
    }
    void HideToTray()
    {
        if (closing || IsDisposed) return;
        if (!demo) tray.Visible = true;
        if (activityWindow.Visible) activityWindow.Hide();
        Hide();
    }
    internal void RestoreWindow()
    {
        if (closing || restoring || IsDisposed) return;
        restoring = true;
        try {
            // While hidden, changing WindowState only updates the managed state.
            // Show first so WinForms also restores the native minimized window.
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        } finally { restoring = false; }
    }
    void PreviewNotification()
    {
        if (closing || consent != null || completed != null || example != null || incoming != null) return;
        var mock = new Ask("preview", "示例 iPhone · 预览", ["旅行照片.jpg", "海边.jpg"], 3_400_000) { Kind = "phone" };
        var card = example = new ReceiveCard(mock, _ => {});
        card.FormClosed += (_, _) => { if (example == card) example = null; };
        card.Show();
    }
    void RequestDiscovery()
    {
        discoveryRequested = true;
        searchMessage = null;
        searched = false;
        UpdateDiscovery(refresh: true);
    }
    internal static (string Message, string Hint) DiscoveryFeedback(string result) => result switch {
        "timeout" => ("检测到附近信号，连接超时", "请让设备靠近并保持解锁，按 F5 重试。"),
        "refused" => ("附近设备暂未接受连接", "请在 iPhone 上开启“所有人，10 分钟”，再按 F5。"),
        "unconfirmed" => ("检测到附近信号，尚未确认设备", "请保持 iPhone 解锁，点刷新重试。"),
        "verified" => ("设备已离开", "请靠近后重新查找。"),
        _ => ("暂未发现附近设备", "请确认 iPhone 已开启 Wi-Fi 和蓝牙，再点刷新。")
    };
    async Task FindOnce(CancellationToken token)
    {
        sendHint.Text = "正在准备蓝牙广播…";
        await session.WakeAsync(token);
        token.ThrowIfCancellationRequested();
        discoveryRequested = false;
        var result = DiscoveryFeedback(session.LastScanResult);
        searchMessage = result.Message;
        searched = true; UpdateControls();
        sendHint.Text = session.LastScanResult == "verified" && rows.Count > 0
            ? "点设备头像即可投送。" : result.Hint;
    }
    // The receive tab and tray stay usable throughout a send.
    async Task SendTo(DeviceRow row)
    {
        if (pasting || closing) return;
        if (sendCancel != null) return;
        var target = row.Device;
        if (Files.Length == 0) { Choose(); if (Files.Length == 0) return; }
        if (!rows.Contains(row) || !target.SameRecipient(row.Device) || !session.Running) {
            sendHint.Text = "设备已变化，请重新选择。"; PlayCue(Cue.Failure); return;
        }
        var files = Files;
        string title = SelectionTitle(), name = target.Name;
        discoveryRequested = false;
        row.SetDelivered(false);
        sendHint.Text = "正在准备发送…";
        feedback.BeginSend();
        sendCancel = new CancellationTokenSource(); sendingRow = row; transfer.Progress = 0; transfer.Cancel.Enabled = true; UpdateControls();
        try
        {
            await foregroundDiscovery.StopAsync();
            if (session.Scanning) {
                try { await session.ScanAsync(); } catch (OperationCanceledException) { }
            }
            if (row.LostAt != null || DateTime.UtcNow - row.VerifiedAt > TimeSpan.FromSeconds(10))
            {
                var fresh = await Reacquire(row, sendCancel.Token);
                if (fresh == null) { sendHint.Text = "暂时无法连接 " + name + "。请解锁手机并开启“所有人，10 分钟”后重试。"; return; }
                sendingRow = row = fresh; UpdateControls();
            }
            sendCancel.Token.ThrowIfCancellationRequested();
            if (!row.Device.SameRecipient(target) || !rows.Contains(row)) throw new IOException("设备已变化，请重新选择。");
            sendHint.Text = "等待对方接收…";
            await session.SendAsync(target, files, sendCancel.Token);
            feedback.FinishSend(true);
            if (IsDisposed || closing || row.IsDisposed) return;
            row.SetDelivered(true);
            transfer.Progress = 1;
            sendHint.Text = name + " 已接收 " + title + "。";
        }
        catch (BluetoothBusyException) { feedback.FinishSend(false); await RecoverPrompt(); }
        catch (OperationCanceledException) { sendHint.Text = !row.Device.SameRecipient(target) ? "设备名称已变化，请重新选择接收设备。" : "已取消发送。"; Append("已取消向 " + name + " 发送。"); }
        catch (Exception e) { sendHint.Text = e.Message; Append(e.Message); }
        finally { feedback.FinishSend(false); sendCancel.Dispose(); sendCancel = null; sendingRow = null; if (!IsDisposed) UpdateControls(); }
    }
    void ExportLogs()
    {
        if (session.LogDirectory.Length == 0) { Append("开启隔空投送后可导出诊断日志。"); return; }
        using var dialog = new SaveFileDialog { Title = "导出诊断日志", Filter = "诊断压缩包 (*.zip)|*.zip",
            FileName = "ezdrop-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { DiagnosticExport.Write(session.LogDirectory, dialog.FileName); Append("诊断日志已保存到 " + dialog.FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, "无法导出日志，请换一个文件名或位置。\n\n" + e.Message, "ezdrop"); }
    }

    void OpenDownloads() { Directory.CreateDirectory(session.Downloads); Open(session.Downloads); }

    void UI(Action action) { if (IsDisposed || Disposing) return; if (InvokeRequired) { try { BeginInvoke(action); } catch (InvalidOperationException) { } } else action(); }
    void Append(string text) { if (activity.TextLength > 24000) activity.Text = activity.Text[^12000..]; activity.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine); }
    void UpdateControls()
    {
        bool running = session.Running || demo, working = session.Working;
        string shown = running ? session.ActiveName : session.Name;
        adapter.Text = running ? "本机 · " + shown : working ? "首次准备约需 50 秒" : "插入网卡，即可开启";
        fasterItem.Enabled = matchItem.Enabled = !running && !working && !busy;
        dot.Color = footerDot.Color = running ? Theme.Green : working ? Theme.Orange : Theme.Off; dot.Invalidate(); footerDot.Invalidate();
        stateText.Text = running ? "已就绪" : session.Status;
        tips.SetToolTip(stateText, running ? "附近设备看到的名称为 " + shown : session.Status);
        recvTitle.Text = running ? "随时可以接收" : working ? session.Status : "隔空投送已暂停";
        recvDetail.Text = running ? $"手机上显示为 {shown}" : "插入网卡后开启，即可收发文件。";
        if (!running && !demo) {
            feedback.Disconnected(intentional: paused || closing);
            incoming = null;
            consent?.Expire();
            if (rows.Count > 0) { sendCancel?.Cancel(); ClearDevices(); return; }
        }
        bar.Visible = incoming != null; recvDetail.Height = (int)((incoming != null ? 26 : 40) * this.K());
        if (incoming != null)
        {
            // Received bytes are the compressed archive, so hold at 99% until the file is saved.
            double done = inTotal > 0 ? Math.Min(0.99, (double)inReceived / inTotal) : 0;
            recvTitle.Text = "正在接收…";
            recvDetail.Text = $"{incoming} · {Bytes(Math.Min(inReceived, inTotal))} / {Bytes(inTotal)}";
            bar.Value = done; bar.Invalidate();
            stateText.Text = $"接收中 · {done:P0}"; dot.Color = Theme.Accent; dot.Invalidate();
        }
        else if (flash != null && running) recvTitle.Text = flash;
        steps.Text = running ? "在 iPhone 上点「分享 → 隔空投送」，选择上方电脑名称。\n核对来件后，在电脑上点「接收」。" : "开启隔空投送后，收起窗口也能接收文件。";
        recvTitle.AutoEllipsis = true; recvTitle.UseMnemonic = false; recvDetail.AutoEllipsis = true; recvDetail.UseMnemonic = false;
        toggle.On = running; toggle.Enabled = stopItem.Enabled = !busy && !working; toggle.Invalidate();
        toggle.AccessibleName = running ? "隔空投送，已开启，点按暂停收发" : "隔空投送，已暂停，点按开启收发";
        stopItem.Visible = running;
        turnOn.Enabled = !busy && !working; turnOn.Visible = !running && !working;
        turnOn.Text = startupFailed ? "重新尝试" : "开启隔空投送";
        refresh.Enabled = recoverItem.Enabled = !busy && !session.Scanning && running && sendCancel == null;
        bool transmitting = sendingRow != null;
        if (transmitting) adapter.Text = "正在发送文件…";
        else if (incoming != null) adapter.Text = "正在接收文件…";
        transfer.Target = sendingRow?.Device;
        transfer.Visible = transmitting;
        transfer.Invalidate();
        drop.Enabled = !pasting && !transmitting;
        drop.Visible = nearby.Visible = refresh.Visible = searchState.Visible = sendHint.Visible = !transmitting;
        review.Visible = !transmitting && Files.Length > 0;
        listen.Enabled = Preferences.Sound;
        trayToggle.Text = running ? "暂停隔空投送" : "开启隔空投送";
        trayToggle.Enabled = !busy && !working;
        bool scanning = session.Scanning && !transmitting && discoveryRequested && sendPage.Visible && Visible && WindowState != FormWindowState.Minimized;
        if (scanning && !searchClock.Enabled) {
            scanStart = Environment.TickCount64;
            pulse.Scanning = Theme.AnimationsEnabled;
            searchClock.Interval = pulse.Scanning ? 70 : 500;
            searchClock.Start(); sendHint.Text = "";
            searchState.Text = "正在查找 · 30 秒";
        } else if (!scanning) {
            searchClock.Stop();
            searchState.Text = running && searched ? "查找已结束" : "";
        }
        if (!scanning) pulse.Scanning = false;
        pulse.Invalidate();
        empty.Visible = !transmitting && rows.Count == 0; list.Visible = !transmitting && rows.Count > 0;
        emptyText.Text = working ? "正在准备隔空投送…\n网卡初始化约需 50 秒，请稍候"
            : running ? "请保持 iPhone 解锁\n并开启“所有人，10 分钟”"
            : startupFailed ? "设备未能就绪\n请重新插入网卡，再点“重新尝试”"
            : "隔空投送已暂停\n开启后即可选择文件投送";
        if (!running && !working && !paused && adapterState is { Configured: false } card) {
            stateText.Text = recvTitle.Text = card == UsbAdapter.Missing ? "等待插入网卡" :
                card == UsbAdapter.Multiple ? "请只保留一块网卡" : "网卡待配置";
            emptyText.Text = recvDetail.Text = card == UsbAdapter.Missing ?
                "插入 RTL8821CU 网卡后自动继续" : card == UsbAdapter.Multiple ?
                "检测到多块 RTL8821CU，请只保留一块" : "配置后，这块网卡将专用于隔空投送";
            turnOn.Visible = card.Single;
            turnOn.Text = "配置这块网卡";
            adapter.Text = configuring ? "正在配置网卡…" : "支持 RTL8821CU · 0BDA:C820";
        }
        if (running && !scanning) {
            emptyText.Text = searched ? searchMessage ?? "暂未发现附近设备" :
                Files.Length == 0 ? "选择文件或点刷新，查找附近设备 30 秒" : "点右侧刷新按钮查找设备";
        }
        pulse.Visible = running;
        emptyText.Top = (int)((running ? 68 : turnOn.Visible ? 20 : 42)*this.K());
        int columns = Math.Min(3, rows.Count);
        int space = rows.Count > 3 ? list.Width - SystemInformation.VerticalScrollBarWidth : list.Width;
        int cell = columns <= 2 ? (int)(186*this.K()) : space/3;
        int inset = Math.Max(0,(space-columns*cell)/2);
        if (list.Padding.Left != inset) { list.AutoScrollPosition = Point.Empty; list.Padding = new Padding(inset,0,0,0); }
        foreach (var row in rows) {
            row.Width = Math.Max(1,cell-row.Margin.Horizontal);
            row.Enabled = !transmitting && !pasting && running && (!busy || session.Scanning);
        }
        foreach (Control c in new Control[] { turnOn, refresh }) c.Invalidate();
        UpdateDiscovery();
    }
    void UpdateDiscovery(bool refresh = false)
    {
        if (foregroundDiscovery == null) return;
        bool visible = Visible && WindowState != FormWindowState.Minimized && sendPage.Visible;
        if (!visible && IsHandleCreated) {
            if (discoveryRequested) { sendHint.Text = ""; emptyText.Text = Files.Length == 0 ? "选择文件后将查找附近设备" : "点击刷新，再次查找设备"; }
            discoveryRequested = false;
            searchClock.Stop();
            if (pulse.Scanning) { pulse.Scanning = false; pulse.Invalidate(); searchState.Text = ""; }
        }
        foregroundDiscovery.SetActive(!demo && !closing && !busy && session.Running && visible &&
            discoveryRequested && !pasting && sendCancel == null, refresh);
    }
    async Task<bool> RecoverPrompt()
    {
        if (MessageBox.Show(this, "蓝牙广播暂时不可用，是否尝试修复？\n\n先尝试恢复广播。需要重启蓝牙时会另行询问。", "修复蓝牙广播", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
        try {
            sendHint.Text = "正在修复蓝牙并恢复服务…";
            try { await session.RecoverAsync(); }
            catch (RadioCycleRequiredException) {
                if (closing || !session.Running || MessageBox.Show(this,
                    "蓝牙广播仍被占用。是否关闭再开启系统蓝牙？耳机、键盘和鼠标等蓝牙设备会暂时断开。",
                    "重启蓝牙", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) {
                    sendHint.Text = "未重启蓝牙。"; return false;
                }
                await session.RecoverAsync(allowRadioCycle: true);
            }
            if (sendCancel == null) sendHint.Text = rows.Count > 0 ? "点设备头像即可投送。" : "修复完成，请重新开启手机的“所有人，10 分钟”。";
            return true;
        } catch (Exception e) { Append(e.Message); MessageBox.Show(this, e.Message, "ezdrop"); return false; }
    }
    async Task Work(Func<Task> action, bool quiet = false)
    {
        busy = true; UpdateControls();
        try { await action(); }
        catch (BluetoothBusyException) { if (quiet) { sendHint.Text = "蓝牙广播暂时不可用，可在设置中尝试修复。"; Append(sendHint.Text); } else await RecoverPrompt(); }
        catch (OperationCanceledException) { Append("操作已取消。"); }
        catch (Exception e) {
            Append(e.Message);
            if (quiet) { startupFailed = !session.Running; sendHint.Text = "准备未完成，可重试或在设置中查看运行记录。"; }
            else MessageBox.Show(this, e.Message, "ezdrop", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        finally { busy = false; if (!IsDisposed) UpdateControls(); }
    }
    void AddDevice(Device device)
    {
        if (!known.Add(device.Address + ":" + device.Port))
        {
            var r = rows.Single(r => r.Device.Address == device.Address && r.Device.Port == device.Port);
            if (!r.Device.SameRecipient(device)) {
                if (sendingRow == r) sendCancel?.Cancel();
                sendHint.Text = "发现设备名称变化，请重新选择接收设备。";
            }
            r.Verified(device);
            return;
        }
        var row = new DeviceRow(device);
        row.Scale(new SizeF(this.K(), this.K())); // created after the form's DPI scaling pass
        row.Click += async (_, _) => await SendTo(row);
        rows.Add(row); list.Controls.Add(row);
        Append("已发现 " + device.Name);
        UpdateControls();
    }
    // The radio forgets an idle phone within seconds; keep its row (marked) so Send can wake it.
    void RemoveDevice(string address)
    {
        foreach (var row in rows.Where(row => row.Device.Address == address)) row.SetLost(true);
    }
    void DropRow(DeviceRow row)
    {
        known.Remove(row.Device.Address + ":" + row.Device.Port);
        list.Controls.Remove(row); rows.Remove(row); row.Dispose();
        UpdateControls();
    }
    // Wake an out-of-range phone and wait for it to answer again; returns the row to send to, or null.
    async Task<DeviceRow?> Reacquire(DeviceRow row, CancellationToken token)
    {
        sendHint.Text = "正在重新连接，请保持手机解锁…";
        if (session.Scanning) await session.ScanAsync().WaitAsync(token);
        var requested = DateTime.UtcNow;
        using var lookup = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task scan = session.WakeAsync(lookup.Token);
        DeviceRow? Fresh() => rows.FirstOrDefault(r => r.VerifiedAt >= requested && r.Device.Address == row.Device.Address && r.Device.Port == row.Device.Port);
        try {
            while (!scan.IsCompleted && Fresh() == null) {
                token.ThrowIfCancellationRequested();
                await Task.WhenAny(scan, Task.Delay(250, token));
            }
        } finally {
            lookup.Cancel();
            try { await scan; } catch (OperationCanceledException) when (lookup.IsCancellationRequested) { }
        }
        token.ThrowIfCancellationRequested();
        return Fresh();
    }
    bool Transferring => !demo && (feedback.Receiving || sendCancel != null);
    bool ConfirmInterrupt(string action) => !Transferring || MessageBox.Show(this,
        $"文件正在传输，{action}会取消当前传输。\n\n是否继续？", "ezdrop", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
    void ClearDevices()
    {
        known.Clear();
        foreach (var row in rows) row.Dispose();
        rows.Clear(); UpdateControls();
    }
    // Preview-only: populate a device row, or switch to the Receive tab.
    internal void Demo(Device? device) { if (device != null) AddDevice(device); else ShowTab(false); }
    internal void DemoSearchResult(string? result)
    {
        if (!demo) throw new InvalidOperationException("Preview mode only.");
        searched = result != null;
        (searchMessage, sendHint.Text) = result == null ? (null, "") : DiscoveryFeedback(result);
        UpdateControls();
    }
    internal void DemoProgress() { incoming = "旅行视频.mp4"; inReceived = 3_100_000; inTotal = 6_846_469; UpdateControls(); }
    internal async Task DemoSendProgressAsync()
    {
        if (!demo) throw new InvalidOperationException("Preview mode only.");
        incoming = null; ShowTab(true);
        ResetDrop();
        drop.Title = "3 张照片"; transfer.Total = "8.6 MB"; drop.HasFiles = true; drop.Count = 3;
        string sample = Path.Combine(AppContext.BaseDirectory, "sample-sunset.png");
        if (File.Exists(sample)) {
            var file = SelectedFile.Read([sample])[0];
            await LoadPreviewsAsync([file, file, file], previewRevision);
            if (drop.Previews.Count != 3) throw new IOException("Demo thumbnails missing.");
        }
        transfer.Progress = 0.62;
        sendHint.Text = "正在发送 62%";
        sendingRow = rows.FirstOrDefault();
        UpdateControls();
    }
    static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}

using System.Security.Principal;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ezdrop;

static class Program
{
    [DllImport("user32.dll")]
    static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint handle, int command);

    [DllImport("user32.dll")]
    static extern bool IsIconic(nint handle);

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Theme.Initialize(args.Contains("--dark"), args.Contains("--render") && !args.Contains("--dark"));
        if (args is ["--shell-self-test"]) return ShellTests.Run();
        if (args is ["--shell-drop", ..]) return ShellDropTarget.Run();
        if (args is ["--share", .. var selection]) return ShellSelection.Forward(selection);
        if (args.Contains("--configure-driver") || args.Contains("--restore-driver")) {
            var setup = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(AppContext.BaseDirectory, "scripts", "Setup-Rtl8821CU.ps1"), "-Action", args.Contains("--restore-driver") ? "Restore" : "Configure", "-LauncherPid", Environment.ProcessId.ToString() }) setup.ArgumentList.Add(arg);
            using var process = Process.Start(setup)!; process.WaitForExit();
            MessageBox.Show(process.ExitCode == 0 ? "网卡配置完成。" : "网卡配置失败，请关闭应用并检查安装日志。", "隔空投送设置");
            return process.ExitCode;
        }
        if (args.Contains("--self-test")) return Checks.Run();
        if (args.Contains("--recovery-test")) return Checks.Recovery().GetAwaiter().GetResult();
        if (args.Contains("--lifecycle-soak-test")) return Checks.Lifecycle(10).GetAwaiter().GetResult();
        if (args.Contains("--lifecycle-test")) return Checks.Lifecycle().GetAwaiter().GetResult();
        using var single = new Mutex(true, "Local\\ezdrop.Desktop", out bool first);
        using var showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ezdrop.ShowWindow");
        if (!first && !args.Contains("--render")) { showWindow.Set(); return 0; }
        if (!args.Contains("--render") && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        { MessageBox.Show("请打开 ezdrop.exe，并允许管理员权限以使用隔空投送。", "ezdrop"); return 1; }
        using var form = new MainForm(preview: args.Contains("--render"));
        if (args.Contains("--render"))
        {
            Control.CheckForIllegalCrossThreadCalls = true;
            Exception? failure = null;
            // Use the actual STA message loop for async thumbnails, timers, tray and close.
            form.Shown += async (_, _) => {
                await Task.Yield();
                try {
                    bool HasHistory(Control control) => control is RecentRow || control.Controls.Cast<Control>().Any(HasHistory);
                    if (HasHistory(form)) throw new IOException("Public previews must not contain transfer history.");
                    void Save(string name)
                    {
                        form.PerformLayout();
                        using var bitmap = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory, name));
                    }
                    Save("preview.png");
                    if (args.Contains("--demo"))
                    {
                        using var sheet = args.Contains("--dark") ? null : new PreviewSheet();
                        form.DemoSearchResult("timeout"); Save("preview-timeout.png");
                        form.DemoSearchResult("none"); Save("preview-empty.png");
                        form.DemoSearchResult(null);
                        form.Demo(Device.Validate("小林的 iPhone", "fe80::1", 8770) with { Kind="phone" });
                        form.Demo(Device.Validate("MacBook Air", "fe80::2", 8770) with { Kind="laptop" });
                        Save("preview-devices.png");
                        sheet?.Render(form, new Rectangle(57,88,507,824));
                        var area = Screen.FromControl(form).WorkingArea;
                        form.FitWindow(area, (int)(612*form.K()));
                        Save("preview-devices-small.png");
                        form.FitWindow(area, area.Height);
                        form.SetFiles([Path.Combine(AppContext.BaseDirectory, "settings.json"), Path.Combine(AppContext.BaseDirectory, "ezdrop.dll")]);
                        Save("preview-batch.png");
                        form.Demo(null);
                        Save("preview-receive.png");
                        form.DemoProgress(); Save("preview-progress.png");
                        await form.DemoSendProgressAsync().WaitAsync(TimeSpan.FromSeconds(8));
                        var view = form.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<TransferView>()).Single();
                        if (!view.Visible || view.Target == null || !view.Cancel.Visible || !view.ClientRectangle.Contains(view.Cancel.Bounds))
                            throw new InvalidOperationException("Transfer controls are missing.");
                        Save("preview-send-progress.png");
                        if (sheet != null) {
                            Theme.Initialize(true);
                            sheet.Render(form, new Rectangle(597,88,507,824));
                            Theme.Initialize(false,forceLight:true);
                        }
                        form.FitWindow(Screen.FromControl(form).WorkingArea, (int)(612*form.K()));
                        Save("preview-send-small.png");
                        foreach (var action in new[] { "最小化到托盘", "收起到托盘" }) {
                            form.Controls.OfType<IconButton>().Single(b => b.AccessibleName == action).PerformClick();
                            await Task.Yield();
                            if (form.Visible || form.IsDisposed) throw new InvalidOperationException("Tray action failed.");
                            form.RestoreWindow();
                            if (!form.Visible || !view.Visible) throw new InvalidOperationException("Transfer state lost on restore.");
                        }
                        // The shell can minimize our HWND without clicking either custom button.
                        // A hidden WinForms window may still have the native WS_MINIMIZE flag.
                        for (int i = 0; i < 2; i++) {
                            ShowWindow(form.Handle, 6 /* SW_MINIMIZE */);
                            await Task.Yield();
                            if (form.Visible || form.IsDisposed) throw new InvalidOperationException("Shell minimize did not enter the tray.");
                            form.RestoreWindow();
                            await Task.Yield();
                            if (!form.Visible || IsIconic(form.Handle) || form.WindowState != FormWindowState.Normal ||
                                !Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(form.Bounds)) ||
                                !view.Visible || !view.ClientRectangle.Contains(view.Cancel.Bounds))
                                throw new InvalidOperationException("First tray activation did not restore a usable transfer window.");
                        }
                        foreach (var (dialog, name) in new (Form, string)[] {
                            (new ReceiveCard(new Ask("demo", "小林的 iPhone", ["旅行照片.HEIC", "海边.HEIC"], 3_400_000) { Kind = "phone" }, _ => {}), "preview-consent.png"),
                            (new RequestReview(new Ask("demo", "小林的 iPhone", ["旅行照片.HEIC", "海边.HEIC"], 3_400_000)), "preview-review.png"),
                            (ReceiveCard.Completed("已收到 2 个文件", () => {}), "preview-completed.png"),
                            (new PreferencesDialog(new Session(preview: true),preview: true), "preview-settings.png"),
                            (new SelectionDialog([new SelectedFile("旅行照片.jpg",3_611_124,0), new SelectedFile("海边.jpg",4_762_820,0)]), "preview-selection.png"),
                            (new ProfileDialog(new Session(preview: true)), "preview-profile.png") })
                        {
                            using var scope = dialog;
                            if (dialog is ReceiveCard) form.Hide();
                            else if (!form.Visible) form.RestoreWindow();
                            var foreground = GetForegroundWindow();
                            if (dialog is not ReceiveCard) dialog.StartPosition = FormStartPosition.CenterScreen;
                            dialog.Show(); await Task.Yield();
                            var slide = Stopwatch.StartNew();
                            while (dialog is ReceiveCard { Sliding: true }) {
                                if (slide.ElapsedMilliseconds > 2000) throw new TimeoutException("Card did not finish sliding.");
                                await Task.Delay(10);
                            }
                            if (dialog is ReceiveCard && GetForegroundWindow() == dialog.Handle && foreground != dialog.Handle)
                                throw new InvalidOperationException($"{name} grabbed the foreground.");
                            using var shot = new Bitmap(dialog.Width, dialog.Height);
                            dialog.DrawToBitmap(shot, new Rectangle(Point.Empty, dialog.Size));
                            shot.Save(Path.Combine(AppContext.BaseDirectory, name));
                            if (dialog is ReceiveCard card && name == "preview-consent.png") {
                                // Non-activating notification buttons intentionally reject PerformClick.
                                int before = card.Height;
                                card.ToggleFiles();
                                if (card.Height <= before) throw new InvalidOperationException("Attachment list did not open.");
                                card.ToggleFiles();
                                if (card.Height != before) throw new InvalidOperationException("Attachment list did not close.");
                            }
                            if (name == "preview-settings.png") sheet?.Render(dialog,new Rectangle(1135,139,402,287));
                            if (name == "preview-consent.png") sheet?.Render(dialog,new Rectangle(1135,496,406,305));
                        }
                        sheet?.Save();
                        // Drive the real modal loop with a synthetic request. No
                        // receiver process or real consent is involved in demos.
                        foreach (var decision in new[] { DialogResult.Yes, DialogResult.No, DialogResult.Abort }) {
                            var answers = new List<bool>();
                            using var toast = new ReceiveCard(new Ask("fixture", "示例手机", ["测试.txt"], 4), answers.Add);
                            toast.Show();
                            void Review(DialogResult action)
                            {
                                bool checkedFocus = false;
                                form.BeginInvoke(() => {
                                    var dialog = Application.OpenForms.OfType<RequestReview>().Single();
                                    checkedFocus = dialog.ActiveControl is ListBox && dialog.AcceptButton == null;
                                    if (action == DialogResult.Abort) toast.Expire();
                                    else if (action == DialogResult.Cancel) dialog.Close();
                                    else dialog.Controls.OfType<Pill>().Single(b => b.DialogResult == action).PerformClick();
                                });
                                toast.Review(form);
                                if (!checkedFocus) throw new InvalidOperationException("Review must focus the list without a default answer.");
                            }
                            Review(DialogResult.Cancel);
                            if (answers.Count != 0 || !toast.Pending) throw new InvalidOperationException("Closing review answered the request.");
                            Review(decision);
                            toast.Review(form);
                            if (toast.Pending || (decision == DialogResult.Abort ? answers.Count != 0
                                : answers.Count != 1 || answers[0] != (decision == DialogResult.Yes)))
                                throw new InvalidOperationException("Request review resolved incorrectly.");
                        }
                    }
                } catch (Exception error) { failure = error; }
                finally { form.Close(); }
            };
            Application.Run(form);
            if (failure != null) { Console.Error.WriteLine(failure); return 1; }
            return 0;
        }
        using var shellStop = new CancellationTokenSource();
        var stopToken = shellStop.Token;
        form.Shown += (_, _) => _ = Task.Run(() => ShellSelection.ListenAsync(ShellSelection.PipeName,
            paths => form.BeginInvoke(() => form.OpenSelection(paths)), stopToken), stopToken);
        var reopen = ThreadPool.RegisterWaitForSingleObject(showWindow, (_, _) => {
            try { if (form.IsHandleCreated && !form.IsDisposed) form.BeginInvoke(form.RestoreWindow); }
            catch (InvalidOperationException) { }
        }, null, Timeout.Infinite, false);
        try { Application.Run(form); }
        finally { shellStop.Cancel(); reopen.Unregister(null); }
        return 0;
    }
}

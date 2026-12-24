using System.Diagnostics;

namespace Ezdrop;

static class Checks
{
    static void Assert(bool condition, string name) { if (!condition) throw new Exception(name); }
    public static int Run()
    {
        try
        {
            CheckSounds();
            ForegroundLifecycle().GetAwaiter().GetResult();
            string logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ezdrop", "path-check-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(logs);
            try {
                string physical = Session.PhysicalDirectory(logs);
                Assert(Directory.Exists(physical), "physical log directory exists");
                Assert(Directory.GetFiles(physical).Length == 0, "path marker cleaned up");
                var check = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
                check.Environment["EZDROP_LOG_CHECK"] = physical;
                foreach (var arg in new[] { "-NoProfile", "-Command", "if (-not (Test-Path -LiteralPath $env:EZDROP_LOG_CHECK)) { exit 1 }" }) check.ArgumentList.Add(arg);
                using var child = Process.Start(check)!;
                Assert(child.WaitForExit(10000), "helper path check completed");
                Assert(child.ExitCode == 0, "PowerShell can access the resolved log directory");
                string blockedLog = Path.Combine(logs, "blocked.log");
                Directory.CreateDirectory(blockedLog);
                Assert(!Session.TryAppendLog(blockedLog, "test"), "unwritable diagnostic path is handled without crashing");
                Directory.Delete(blockedLog);
            } finally { Directory.Delete(logs); }
            Assert(Session.Identity(Convert.FromHexString("00FF8F35EA6E")).Address == "fe80::2ff:8fff:fe35:ea6e", "TAP identity");
            Assert(Session.PeerAddress("peer added da:2e:a6:70:d2:7 name=phone device_class=2 version=0xa0 valid=1") == "fe80::d82e:a6ff:fe70:d207", "single-digit MAC parsing");
            Assert(Session.PeerAddress("peer added broken name=x") == null, "malformed peer");
            Assert(Session.PeerAddress("peer removed da:2e:a6:70:d2:7 name=x") == null, "removed peer");
            Assert(Device.Validate("phone", "fe80::123%48", 8770).Address == "fe80::123", "scope handling");
            foreach (var ip in new[] { "::1", "192.168.1.2", "garbage" })
            {
                bool refused = false; try { Device.Validate("bad", ip, 8770); } catch (ArgumentException) { refused = true; }
                Assert(refused, "non-AWDL endpoint refused");
            }
            Assert(Session.FriendlyLine("receiver", "{\"received\":\"photo.jpg\",\"bytes\":123}") == "已收到 photo.jpg（123 字节）。", "receipt display");
            Assert(Session.FriendlyLine("link", "peer channels: 6 149") == null, "technical lines stay in logs");
            Assert(Session.FriendlyLine("link", "channel matched 149 -> 36 (peer slots: 149=2 36=6, peers=1)")!.Contains("信道 36"), "channel match shown");
            Assert(Session.FriendlyLine("link", "channel matched 36 -> 149 (peer slots: 149=0 36=0, peers=0)")!.Contains("149"), "return to 149 shown");
            Assert(Session.FriendlyLine("link", "channel match reverted 36 -> 149 (peer slots: 149=2 36=1, peers=1)")!.Contains("未改善"), "revert shown");
            Assert(Session.FriendlyLine("recovery", "Bluetooth AirDrop advertising started without switching Bluetooth off.") != null, "soft recovery shown");
            var exportRoot = Directory.CreateTempSubdirectory("ezdrop-export-check-");
            try {
                File.WriteAllText(Path.Combine(exportRoot.FullName, "sender.log"), "transfer evidence");
                string publisherLog = Path.Combine(exportRoot.FullName, "recovery-bluetooth-soft.stdout.log");
                File.WriteAllText(publisherLog, "airdrop state=Started error=Success\nairdrop state=Waiting error=ResourceInUse\n");
                Assert(!Session.PublisherLogStarted(publisherLog), "old Started does not hide a current blocked publisher");
                File.AppendAllText(publisherLog, "airdrop state=Started error=Success\n");
                Assert(Session.PublisherLogStarted(publisherLog), "latest Started is recognized");
                File.Delete(publisherLog);
                File.WriteAllText(Path.Combine(exportRoot.FullName, "key.pem"), "do not export");
                File.WriteAllText(Path.Combine(exportRoot.FullName, "photo.jpg"), "do not export");
                string archive = Path.Combine(exportRoot.FullName, "report.zip");
                DiagnosticExport.Write(exportRoot.FullName, archive);
                using (var zip = System.IO.Compression.ZipFile.OpenRead(archive)) {
                    Assert(zip.GetEntry("sender.log") != null && zip.GetEntry("manifest.json") != null, "export contains evidence and manifest");
                    Assert(zip.Entries.Count == 2, "export excludes keys and received files");
                }
                using (var huge = new FileStream(Path.Combine(exportRoot.FullName, "sender.log"), FileMode.Create)) huge.SetLength(65L * 1024 * 1024);
                string bounded = Path.Combine(exportRoot.FullName, "bounded.zip");
                DiagnosticExport.Write(exportRoot.FullName, bounded);
                using (var zip = System.IO.Compression.ZipFile.OpenRead(bounded)) Assert(zip.GetEntry("sender.log")!.Length == 64L * 1024 * 1024, "export is bounded while logs grow");
            } finally {
                string owned = Path.GetFullPath(exportRoot.FullName);
                Assert(owned.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) && exportRoot.Name.StartsWith("ezdrop-export-check-"), "cleanup remains in the owned temporary directory");
                Directory.Delete(owned, true);
            }
            var session = new Session();
            int devices = 0;
            session.DeviceFound += _ => devices++;
            const string deviceEvent = "{\"event\":\"device\",\"name\":\"phone\",\"address\":\"fe80::123\",\"port\":8770}";
            session.ProcessHelperLine("discovery", deviceEvent, session.Generation - 1);
            session.ProcessHelperLine("receiver", deviceEvent, session.Generation);
            Assert(devices == 0, "old-session and wrong-source device events rejected");
            session.ProcessHelperLine("discovery", deviceEvent, session.Generation);
            Assert(devices == 1, "current discovery device accepted");
            const string timeoutEvent = """{"event":"scan-result","status":"timeout"}""";
            session.ProcessHelperLine("receiver", timeoutEvent, session.Generation);
            session.ProcessHelperLine("discovery", timeoutEvent, session.Generation - 1);
            Assert(session.LastScanResult == "none", "ignore stale and wrong-source scan summaries");
            session.ProcessHelperLine("discovery", timeoutEvent, session.Generation);
            Assert(session.LastScanResult == "timeout" && devices == 1, "a timeout is not a verified peer");
            var hints = new[] { "timeout", "refused", "none", "unconfirmed" }.Select(MainForm.DiscoveryFeedback).ToArray();
            Assert(hints.Select(h => h.Message).Distinct().Count() == 4 && !hints[0].Hint.Contains("所有人"), "specific discovery guidance");
            session.ProcessHelperLine("discovery", "{\"event\":\"device\",\"name\":null,\"address\":\"fe80::123\",\"port\":8770}", session.Generation);
            Assert(devices == 1, "null device names rejected without crashing");
            session.ProcessHelperLine("discovery", "{\"event\":\"device\",\"name\":\"phone\",\"address\":\"fe80::123\",\"port\":4294967296}", session.Generation);
            Assert(devices == 1, "overflowing helper fields rejected without crashing");
            string? receipt = null;
            session.Log += value => receipt = value;
            session.ProcessHelperLine("receiver", """{"received":"photo.jpg","bytes":123}""", session.Generation);
            Assert(receipt == "已收到 photo.jpg（123 字节）。", "non-event receipt reaches the activity log");
            Ask? request = null;
            session.AskReceived += ask => request = ask;
            const string askJson = """{"event":"ask","id":"sample","sender":"Mock","files":["one.jpg"],"bytes":10}""";
            session.ProcessHelperLine("sender", askJson, session.Generation);
            Assert(request == null, "only the receiver can initiate a consent prompt");
            session.ProcessHelperLine("receiver", askJson, session.Generation);
            Assert(request is { Kind: "unknown", Bytes: 10 }, "requests without a model keep a generic avatar");
            session.ProcessHelperLine("receiver", askJson.Replace("{", "{\"kind\":\"phone\","), session.Generation);
            Assert(request is { Kind: "phone" }, "request carries sender avatar");
            string? sendStatus = null;
            session.SendStatus += value => sendStatus = value;
            session.ProcessHelperLine("sender", "{\"event\":\"send-trace\",\"phase\":\"http-body-written\",\"endpoint\":\"/Upload\"}", session.Generation);
            Assert(sendStatus?.Contains("正在保存") == true, "all bytes queued is not shown as completed before the phone responds");
            string? receiveFailure = null;
            session.ReceiveFailed += reason => receiveFailure = reason;
            session.ProcessHelperLine("receiver", "Could not save transfer: OSError", session.Generation);
            Assert(receiveFailure?.Contains("磁盘空间") == true, "save failures clear receive progress with an actionable reason");
            string? removedAddress = null;
            session.DeviceRemoved += address => removedAddress = address;
            session.ProcessHelperLine("link", "peer removed da:2e:a6:70:d2:7 name=phone", session.Generation);
            Assert(removedAddress == "fe80::d82e:a6ff:fe70:d207", "removed native peer reaches the device list");
            var earlyExit = new ProcessStartInfo(session.Python) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "-E", "-s", "-c", "raise SystemExit(17)" }) earlyExit.ArgumentList.Add(arg);
            using (var failed = Process.Start(earlyExit)!) {
                bool exactFailure = false;
                try { Session.AwaitReadyAsync(new TaskCompletionSource().Task, failed, "test receiver", TimeSpan.FromSeconds(5), default).GetAwaiter().GetResult(); }
                catch (IOException e) { exactFailure = e.Message.Contains("test receiver") && e.Message.Contains("17"); }
                Assert(exactFailure, "early helper exit identifies the stage and exit code");
            }
            var idle = new ProcessStartInfo(session.Python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-E", "-s", "-u", "-X", "utf8", "-c", "import time; print('ready', flush=True); time.sleep(30)" }) idle.ArgumentList.Add(arg);
            using var sleeper = new Process { StartInfo = idle };
            var childReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            sleeper.OutputDataReceived += (_, e) => { if (e.Data == "ready") childReady.TrySetResult(); };
            sleeper.Start(); sleeper.BeginOutputReadLine();
            try {
                childReady.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                bool timeout = false;
                try { Session.AwaitReadyAsync(new TaskCompletionSource().Task, sleeper, "test readiness", TimeSpan.FromMilliseconds(30), default).GetAwaiter().GetResult(); }
                catch (TimeoutException e) { timeout = e.Message.Contains("test readiness"); }
                Assert(timeout, "a live unready helper reports its exact stage");
                using var cancellation = new CancellationTokenSource();
                var waiting = session.ExitAsync(sleeper, cancellation.Token);
                cancellation.Cancel();
                bool cancelled = false;
                try { waiting.GetAwaiter().GetResult(); } catch (OperationCanceledException) { cancelled = true; }
                Assert(cancelled && sleeper.HasExited, "cancellation reaps the owned child before returning");
            } finally { if (!sleeper.HasExited) { sleeper.Kill(true); sleeper.WaitForExit(); } }
            using (var jobChild = Process.Start(idle)!) {
                using (var job = new HelperJob()) job.Attach(jobChild);
                Assert(jobChild.WaitForExit(5000), "session job releases an orphaned helper");
            }
            session.StopFile = Path.Combine(logs, "missing", "stop.request");
            session.StopAsync().GetAwaiter().GetResult();
            session.StopAsync().GetAwaiter().GetResult();
            Assert(!session.Working && !session.Running && session.StopFile == "", "missing stop path cannot leave session busy");
            const string cardId = @"USB\VID_0BDA&PID_C820&MI_02\one";
            const string otherId = @"USB\VID_0BDA&PID_C820&MI_00\one";
            Assert(UsbAdapter.Select([otherId], _ => "WinUSB") == UsbAdapter.Missing, "Bluetooth ignored");
            Assert(UsbAdapter.Select([cardId, otherId], _ => "winusb").Configured, "configured Wi-Fi recognized");
            Assert(UsbAdapter.Select([cardId], _ => "RtlWlanu") is { Single: true, Configured: false }, "new Wi-Fi needs setup");
            Assert(UsbAdapter.Select([cardId, cardId + "2"], _ => "WinUSB") == UsbAdapter.Multiple, "ambiguous cards blocked");
            Assert(UsbAdapter.Current() != null, "USB PnP enumeration available");
            using (var preview = new MainForm(preview: true)) {
                string first = Path.Combine(AppContext.BaseDirectory, "settings.json");
                string second = Path.Combine(AppContext.BaseDirectory, "ezdrop.dll");
                void Pump(Task task) {
                    var limit = Environment.TickCount64 + 8000;
                    while (!task.IsCompleted && Environment.TickCount64 < limit) { Application.DoEvents(); Thread.Sleep(5); }
                    Assert(task.IsCompleted, "paste did not return to UI thread");
                    task.GetAwaiter().GetResult();
                }
                preview.OpenSelection([first,second]);
                Assert(preview.Files.Select(f => f.Path).SequenceEqual([first,second]), "Explorer selection is staged only");
                Pump(preview.PasteAsync(() => {
                    var image = new Bitmap(24, 24);
                    image.SetPixel(4, 3, Color.Magenta);
                    var data = new DataObject();
                    data.SetImage(image);
                    return data;
                }));
                string shot = preview.Files.Single().Path;
                using (var png = new Bitmap(shot)) Assert(png.GetPixel(4,3).ToArgb() == Color.Magenta.ToArgb(), "pasted image content");
                Pump(preview.PasteAsync(() => new DataObject(DataFormats.FileDrop, new[] { first, second })));
                Assert(!File.Exists(shot) && preview.Files.Length == 2, "replacing pasted screenshot cleans temporary PNG");
                Pump(preview.PasteAsync(() => new DataObject(DataFormats.Text, "ignored")));
                Assert(preview.Files.Length == 0 && File.Exists(first) && File.Exists(second), "bad paste clears stale selection but leaves originals intact");
                preview.SetFiles([first, second]);
                Assert(preview.Files.Length == 2, "multi-file selection");
                preview.SetFiles([first, first]);
                Assert(preview.Files.Length == 0, "duplicate names clear previous selection");
                preview.SetFiles([first]);
                preview.SetFiles([second, logs]);
                Assert(preview.Files.Length == 0, "missing file clears previous selection");
                preview.SetFiles([first]);
                preview.SetFiles([AppContext.BaseDirectory]);
                Assert(preview.Files.Length == 0, "folder clears previous selection");
                preview.SetFiles(Enumerable.Repeat(first, 101).ToArray());
                Assert(preview.Files.Length == 0, "batch cap");
                var phone = Device.Validate("phone", "fe80::1", 8770);
                preview.Demo(phone);
                preview.Demo(phone with { Name = "新手机" });
                var row = preview.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<FlowLayoutPanel>())
                    .SelectMany(p => p.Controls.OfType<DeviceRow>()).Single();
                Assert(row.Device.Name == "新手机" && row.Text == "新手机" && row.AccessibleName!.Contains("新手机"), "recipient label and accessible name updated together");
                row.SetLost(true);
                Assert(row.AccessibleDescription!.Contains("重新连接"), "offline recipient is announced");
                row.Verified(phone);
                row.SetDelivered(true);
                Assert(row.AccessibleDescription == "已发送", "delivery is announced");
                Assert(new Session(preview: true).Name == "我的电脑", "previews ignore the local profile");
                var mock = new Ask("review-test", "示例手机", ["一.txt", "二.txt"], 42);
                using var review = new RequestReview(mock);
                Assert(review.ActiveControl is ListBox list && list.Items.Count == 2 && review.AcceptButton == null,
                    "keyboard review defaults to the file list, without implicit consent");
                Assert(review.CancelButton is Button { DialogResult: DialogResult.Cancel } &&
                    review.Controls.OfType<Pill>().Count(b => b.DialogResult == DialogResult.Yes) == 1, "explicit consent only");
                int answers = 0;
                using var prompt = new ReceiveCard(mock, _ => answers++);
                prompt.Expire();
                prompt.Review(preview);
                Assert(!prompt.Pending && answers == 0, "expired requests cannot be reopened or accepted");
            }
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "self-test.txt"), "PASS: bundled sounds, correlated transfer status, quiet cancellation, Explorer staging, paste and screenshot cleanup, batch selection, USB detection, job cleanup, idempotent stop, renamed device; foreground-only discovery lifecycle; stage-specific helper readiness/early exit, bounded diagnostic export, identity/endpoints, malformed/old-session events, save/device removal, owned-child cancellation/output drain.\n");
            return 0;
        }
        catch (Exception e) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "self-test.txt"), e.ToString()); return 1; }
    }
    static void CheckSounds()
    {
        foreach (Cue cue in Enum.GetValues<Cue>()) {
            using var wav = Chime.Open(cue);
            using var player = new System.Media.SoundPlayer(wav);
            player.Load();
            Assert(player.IsLoadCompleted && wav.Length > 10000, "valid sound " + cue);
        }
        var cues = new List<Cue>();
        var feedback = new TransferFeedback(cues.Add);
        var session = new Session();
        session.TransferProgress += (id, _, _, _) => feedback.Progress(id, 120_000);
        session.TransferSaved += (id, _) => feedback.FinishReceive(id, true);
        session.TransferFailed += (id, _) => feedback.FinishReceive(id, false);
        void Input(string line) => session.ProcessHelperLine("receiver", line, session.Generation);
        const string saved = """{"event":"transfer-saved","id":"a","path":"received"}""";
        const string failed = """{"event":"transfer-failed","id":"b","code":"save_failed"}""";
        feedback.Accepted("a", "batch", 0);
        Input("Transfer connection failed: timeout");
        Input(failed);
        Input("""{"event":"progress","id":"a","name":"batch","received":2,"total":2}""");
        session.ProcessHelperLine("sender", saved, session.Generation);
        session.ProcessHelperLine("receiver", saved, session.Generation-1);
        Assert(!feedback.Expire(131_000) && cues.Count == 0, "progress and unrelated errors stay quiet");
        Input(saved); Input(saved);
        feedback.Accepted("b","one", 0);
        Input(failed); Input(failed);
        Assert(cues.SequenceEqual([Cue.Success, Cue.Failure]), "exactly one terminal cue per batch");
        cues.Clear();
        feedback.BeginSend(); feedback.CancelSend(); feedback.FinishSend(false);
        feedback.BeginSend(); feedback.Disconnected(true); feedback.FinishSend(false);
        feedback.Disconnected(false);
        Assert(cues.Count == 0, "explicit cancel, pause and idle disconnect stay quiet");
        feedback.BeginSend(); feedback.FinishSend(true); feedback.FinishSend(false);
        feedback.BeginSend(); feedback.FinishSend(false);
        feedback.Accepted("timeout","a",0);
        Assert(feedback.Expire(131_000) && !feedback.Expire(132_000), "single timeout");
        feedback.BeginSend(); feedback.Disconnected(false); feedback.FinishSend(false);
        Assert(cues.SequenceEqual([Cue.Success, Cue.Failure, Cue.Failure, Cue.Failure]), "complete, failed, timeout, disconnected");
    }
    static async Task ForegroundLifecycle()
    {
        int entered = 0, exited = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var discovery = new ForegroundDiscovery(async token => {
            int call = Interlocked.Increment(ref entered);
            (call == 1 ? first : second).TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Interlocked.Increment(ref exited); }
        });
        discovery.SetActive(false);
        Assert(entered == 0, "hidden recipient panel never starts discovery");
        discovery.SetActive(true);
        await first.Task.WaitAsync(TimeSpan.FromSeconds(5));
        discovery.SetActive(true);
        Assert(entered == 1, "repeated UI updates do not duplicate a scan");
        await discovery.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(exited == 1, "hiding panel cancels and drains its scan");
        discovery.SetActive(true);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await discovery.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(entered == 2 && exited == 2, "reopening creates a fresh cancellable scan");

        int scans = 0;
        using var finite = new ForegroundDiscovery(_ => { Interlocked.Increment(ref scans); return Task.CompletedTask; });
        finite.SetActive(true);
        await finite.Current.WaitAsync(TimeSpan.FromSeconds(5));
        finite.SetActive(true);
        await finite.Current.WaitAsync(TimeSpan.FromSeconds(5));
        Assert(scans == 1, "a visible idle panel stays idle after one completed scan");
        finite.SetActive(true, refresh: true);
        await finite.Current.WaitAsync(TimeSpan.FromSeconds(5));
        Assert(scans == 2, "manual refresh runs exactly one additional scan");
    }
    public static async Task<int> Lifecycle(int cycles = 2)
    {
        var report = new List<string>(); var session = new Session();
        try
        {
            for (int i = 0; i < cycles; i++)
            {
                await session.StartAsync(); Assert(session.Running, "receiver readiness");
                report.Add("Ready " + session.LogDirectory); await Task.Delay(2000);
                await session.StopAsync(); Assert(!session.Running, "stopped");
                Assert(Process.GetProcessesByName("awdl_link").Length == 0 && Process.GetProcessesByName("devourer-bridge").Length == 0, "radio processes cleaned up");
                report.Add("Stop and cleanup passed.");
            }
            await session.StartAsync();
            var scanning = session.ScanAsync();
            await Task.Delay(500);
            await session.StopAsync();
            try { await scanning; } catch (OperationCanceledException) { }
            Assert(Process.GetProcessesByName("awdl_link").Length == 0 && Process.GetProcessesByName("devourer-bridge").Length == 0, "stop during discovery cleanup");
            report.Add("Stop during discovery passed.");
            return 0;
        }
        catch (Exception e) { report.Add(e.ToString()); return 1; }
        finally { report.Add("Session: " + session.LogDirectory); await session.StopAsync(); File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "lifecycle-test.txt"), report); }
    }
    public static async Task<int> Recovery()
    {
        var report = new List<string>(); var session = new Session();
        session.Log += line => { lock (report) report.Add(line); };
        int baseline = Process.GetProcessesByName("bleprobe").Length;
        try {
            await session.StartAsync();
            await session.RecoverAsync();
            Assert(File.ReadAllText(Path.Combine(session.LogDirectory, "recovery.log")).Contains("advertiser_pid="), "publisher ownership transferred");
            report.Add("Session: " + session.LogDirectory);
            await session.StopAsync();
            Assert(Process.GetProcessesByName("bleprobe").Length == baseline, "owned BLE publisher cleaned up");
            report.Add("PASS: Bluetooth publisher started, services restored, publisher adopted and cleaned up.");
            return 0;
        } catch (Exception e) { lock (report) report.Add(e.ToString()); return 1; }
        finally {
            await session.StopAsync();
            await session.WaitForRecoveryAsync().ContinueWith(_ => { });
            await session.StopAsync();
            lock (report) File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "recovery-test.txt"), report);
        }
    }

}

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ezdrop;

sealed class BluetoothBusyException() : IOException("蓝牙广播暂时不可用，修复可能短暂断开蓝牙配件。");

record Ask(string Id, string Sender, string[] Files, long Bytes)
{
    public string Kind { get; init; } = "unknown";
}

record Device(string Name, string Address, int Port)
{
    public string Kind { get; init; } = "unknown";
    public bool SameRecipient(Device other) => Name == other.Name && Address == other.Address && Port == other.Port;
    public override string ToString() => Name;
    public static Device Validate(string name, string address, int port)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("缺少设备名称。");
        if (!IPAddress.TryParse(address, out var ip) || !ip.IsIPv6LinkLocal || port is < 1 or > 65535)
            throw new ArgumentException("设备的隔空投送地址无效。");
        return new Device(string.Concat(name.EnumerateRunes().Take(100)), ip.ToString().Split('%')[0], port);
    }
}

sealed record SelectedFile(string Path, long Bytes, long Ticks)
{
    internal static SelectedFile[] Read(string[] paths)
    {
        if (paths.Length is < 1 or > 100) throw new IOException("每次请选择 1～100 个文件。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = 1L << 30;
        return paths.Select(path => {
            var f = new FileInfo(path);
            if (!f.Exists) throw new IOException("只支持普通文件，请移除文件夹和已失效的文件。");
            if (f.Name.StartsWith("._", StringComparison.Ordinal)) throw new IOException("请移除以 ._ 开头的系统文件。");
            if (!names.Add(f.Name)) throw new IOException("包含同名文件，请改名或分批发送。");
            if (f.Length > remaining) throw new IOException("文件总大小超过 1 GiB，请分批发送。");
            remaining -= f.Length;
            return new SelectedFile(f.FullName, f.Length, f.LastWriteTimeUtc.Ticks);
        }).ToArray();
    }
}

sealed class RadioCycleRequiredException() : IOException("蓝牙广播仍被占用。");

sealed class Session
{
    public event Action<string>? Log;
    public event Action? Changed;
    public event Action<Device>? DeviceFound;
    public event Action<string>? DeviceRemoved;
    public event Action<Ask>? AskReceived;
    public event Action<string>? AskExpired, Saved;
    public event Action<string, long, long>? Progress;
    // Only these correlated events belong to a particular accepted prompt.
    // Plain helper log lines can refer to unrelated HTTP connections.
    public event Action<string, string>? TransferSaved, TransferFailed;
    public event Action<string, string, long, long>? TransferProgress;
    public event Action<long, long>? SendProgress;
    public event Action<string>? SendStatus;
    public event Action<string>? ReceiveFailed;
    public readonly string Base = AppContext.BaseDirectory;
    public readonly string Downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "ezdrop");
    public string LogDirectory { get; private set; } = "";
    public string Status { get; private set; } = "正在准备";
    public bool Running { get; private set; }
    public bool Working { get; private set; }
    public string LastScanResult { get; private set; } = "none";
    public string Python { get; }
    public string RadioWidth { get; } = "20";
    public string Address { get; private set; } = "";
    public string Sid { get; private set; } = "";
    public int IfIndex { get; private set; }
    readonly SemaphoreSlim gate = new(1, 1);
    readonly List<Process> owned = [];
    readonly HashSet<string> candidates = [];
    readonly object sync = new();
    CancellationTokenSource cancel = new();
    TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource linkReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal string StopFile { get; set; } = "";
    Process? link, bridge, advertiser, receiver;
    Task? recovery;
    TaskCompletionSource<bool>? bluetoothReady;
    bool advertising;
    string? publisherStatusLog;
    readonly SemaphoreSlim bluetoothGate = new(1, 1);
    int generation;
    public int Generation => generation;
    string? senderError;
    bool sessionWriteFailed;
    string startupStage = "setup";
    Task? activeScan;
    HelperJob? job;

    internal static bool TryAppendLog(string path, string text)
    {
        try {
            var log = new FileInfo(path);
            if (log.Exists && log.Length >= (8L << 20)) File.Move(path, path + ".1", true);
            File.AppendAllText(path, text, Encoding.UTF8);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    void ReportWriteFailure()
    {
        if (sessionWriteFailed) return;
        sessionWriteFailed = true;
        Log?.Invoke("无法写入会话文件，请检查磁盘空间和文件夹权限；日志可能不完整。");
    }

    void Diagnostic(string kind, object detail)
    {
        if (LogDirectory.Length == 0) return;
        lock (sync) {
            if (!TryAppendLog(Path.Combine(LogDirectory, "diagnostics.jsonl"), JsonSerializer.Serialize(new {
                utc = DateTimeOffset.UtcNow, tick_ms = Environment.TickCount64, kind, detail
            }) + Environment.NewLine)) ReportWriteFailure();
        }
    }

    internal void SoundRequested(Cue cue) => Diagnostic("ui-sound", new { cue = cue.ToString() });

    void StartupStage(string stage)
    {
        startupStage = stage;
        Diagnostic("startup-stage", new { stage });
    }

    internal static async Task AwaitReadyAsync(Task readiness, Process child, string stage, TimeSpan timeout, CancellationToken token)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task exited = child.WaitForExitAsync(ended.Token);
        Task deadline = Task.Delay(timeout, ended.Token);
        try {
            await Task.WhenAny(readiness, exited, deadline);
            token.ThrowIfCancellationRequested();
            if (child.HasExited) throw new IOException($"{stage}：组件已退出，错误码 {child.ExitCode}。");
            if (!readiness.IsCompleted) throw new TimeoutException($"{stage}：等待超过 {timeout.TotalSeconds:0} 秒，组件尚未就绪。");
            await readiness;
        } finally { ended.Cancel(); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool WaitNamedPipe(string name, uint milliseconds);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, StringBuilder path, uint length, uint flags);

    public static string PhysicalDirectory(string directory)
    {
        // Packaged launchers can redirect AppData while an elevated PowerShell helper sees the real path.
        using var marker = new FileStream(Path.Combine(directory, ".path-" + Guid.NewGuid().ToString("N")),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite, 1, FileOptions.DeleteOnClose);
        var path = new StringBuilder(32768);
        uint length = GetFinalPathNameByHandle(marker.SafeFileHandle, path, (uint)path.Capacity, 0);
        if (length == 0 || length >= path.Capacity)
            throw new IOException("无法访问日志目录。", new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        string resolved = path.ToString();
        if (resolved.StartsWith(@"\\?\UNC\")) resolved = @"\\" + resolved[8..];
        else if (resolved.StartsWith(@"\\?\")) resolved = resolved[4..];
        return Path.GetDirectoryName(resolved)!;
    }

    public Session(bool preview = false)
    {
        var config = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Base, "settings.json")))!;
        Python = Path.GetFullPath(config["PythonExe"], Base);
        RadioWidth = config.GetValueOrDefault("RadioWidth", "20");
        if (RadioWidth is not ("20" or "80")) throw new IOException("无线带宽配置无效，请检查设置。");
        if (preview) { Name = ActiveName = "我的电脑"; return; }
        try
        {
            var profile = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ProfileFile))!;
            Name = CleanName(profile["name"]);
            if (Models.Any(m => m.Model == profile["model"])) Model = profile["model"];
            CompatibleSending = profile.GetValueOrDefault("compatibleSending", "true") == "true";
            MatchChannel = profile.GetValueOrDefault("matchChannel") == "true";
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or ArgumentException) { }
    }

    public static (string Address, string Sid) Identity(byte[] mac)
    {
        if (mac.Length != 6 || (mac[0] & 1) != 0) throw new ArgumentException("虚拟网卡地址无效。");
        byte[] ip = [0xfe, 0x80, 0, 0, 0, 0, 0, 0, (byte)(mac[0] ^ 2), mac[1], mac[2], 0xff, 0xfe, mac[3], mac[4], mac[5]];
        return (new IPAddress(ip).ToString(), Convert.ToHexString(mac).ToLowerInvariant());
    }

    public static string? PeerAddress(string line)
    {
        var match = Regex.Match(line, @"^peer added ([0-9a-fA-F:]+) ");
        if (!match.Success) return null;
        try { return Identity(match.Groups[1].Value.Split(':').Select(x => Convert.ToByte(x, 16)).ToArray()).Address; }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) { return null; }
    }

    void SetStatus(string status) { Status = status; Changed?.Invoke(); }
    void Line(string source, string line)
    {
        lock (sync)
        {
            if (LogDirectory.Length > 0 && !TryAppendLog(Path.Combine(LogDirectory, source + ".log"), line + Environment.NewLine)) ReportWriteFailure();
            var peer = source == "link" ? PeerAddress(line) : null;
            bool peersChanged = peer != null && candidates.Add(peer);
            if (source == "link" && peer != null) Diagnostic("peer-heard", new { peer });
            if (source == "link" && line.StartsWith("peer removed ")) {
                var removed = PeerAddress("peer added " + line["peer removed ".Length..]);
                if (removed != null) {
                    peersChanged |= candidates.Remove(removed);
                    Diagnostic("peer-expired", new { removed });
                    DeviceRemoved?.Invoke(removed);
                }
            }
            if (peersChanged && Scanning) WriteCandidates();
        }
        if (line.StartsWith("metrics ") || line.StartsWith("startup step=")) Diagnostic(source + "-metrics", new { line });
        if (source == "bluetooth") {
            if (line.Contains("state=Started error=Success")) { advertising = true; bluetoothReady?.TrySetResult(true); }
            if (line.Contains("error=ResourceInUse") || line.Contains("state=Aborted") || line.Contains("state=Stopped")) { advertising = false; bluetoothReady?.TrySetResult(false); }
        }
        if (source == "receiver" && line.Contains(" receiving on [")) ready.TrySetResult();
        if (source == "link" && line.StartsWith("service_port=")) linkReady.TrySetResult();
        if (source == "receiver" && line.StartsWith("Saved transfer to ")) Saved?.Invoke(line["Saved transfer to ".Length..]);
        if (source == "receiver") {
            if (line.StartsWith("Could not save transfer")) ReceiveFailed?.Invoke("无法保存文件，请检查磁盘空间和文件夹权限。");
            else if (line.StartsWith("Refused malformed transfer")) ReceiveFailed?.Invoke("传输已拒绝，可查看日志了解详情。");
            else if (line.StartsWith("Transfer connection failed")) ReceiveFailed?.Invoke("传输连接已中断，请重新发送。");
        }
        if (source == "sender") {
            if (line.StartsWith("Preparing file")) SendStatus?.Invoke("正在准备文件…");
            else if (line.StartsWith("Waiting for the phone")) SendStatus?.Invoke("正在连接 iPhone，请保持解锁并开启“所有人”…");
            else if (line.StartsWith("Requesting approval")) SendStatus?.Invoke("请在 iPhone 上点“接受”。");
        }
        if (line.StartsWith('{'))
        {
            try
            {
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                string? askId = root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                    ? id.GetString() : null;
                // JSON object member order is not significant. Some helper lines are
                // plain transfer statistics without an event.
                switch (root.TryGetProperty("event", out var eventType) ? eventType.GetString() : null)
                {
                    case "scan-result" when source == "discovery":
                        LastScanResult = root.GetProperty("status").GetString() switch {
                            "none" => "none", "verified" => "verified", "refused" => "refused",
                            "timeout" => "timeout", _ => "unconfirmed"
                        };
                        break;
                    case "device" when source == "discovery":
                        var found = Device.Validate(root.GetProperty("name").GetString()!, root.GetProperty("address").GetString()!, root.GetProperty("port").GetInt32());
                        if (root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String)
                            found = found with { Kind = kind.GetString() ?? "unknown" };
                        Diagnostic("device-verified", found);
                        DeviceFound?.Invoke(found);
                        break;
                    case "ask" when source == "receiver":
                        AskReceived?.Invoke(new Ask(root.GetProperty("id").GetString()!, root.GetProperty("sender").GetString()!,
                            root.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToArray(), root.GetProperty("bytes").GetInt64()) {
                                Kind = root.TryGetProperty("kind", out var senderKind) && senderKind.ValueKind == JsonValueKind.String
                                    ? senderKind.GetString() ?? "unknown" : "unknown"
                            });
                        break;
                    case "progress" when source == "receiver":
                        var name = root.GetProperty("name").GetString();
                        long received = root.GetProperty("received").GetInt64(), total = root.GetProperty("total").GetInt64();
                        if (name == null || received < 0 || total < 0) break;
                        Progress?.Invoke(name, received, total);
                        if (!string.IsNullOrWhiteSpace(askId)) TransferProgress?.Invoke(askId, name, received, total);
                        break;
                    case "transfer-saved" when source == "receiver" && !string.IsNullOrWhiteSpace(askId):
                        var path = root.GetProperty("path").GetString();
                        if (!string.IsNullOrWhiteSpace(path)) TransferSaved?.Invoke(askId, path);
                        break;
                    case "transfer-failed" when source == "receiver" && !string.IsNullOrWhiteSpace(askId):
                        string? reason = root.GetProperty("code").GetString() switch {
                            "save_failed" => "无法保存文件，请检查磁盘空间和文件夹权限。",
                            "malformed" => "传输已拒绝，可查看日志了解详情。",
                            "connection" => "传输连接已中断，请重新发送。",
                            _ => null
                        };
                        if (reason != null) TransferFailed?.Invoke(askId, reason);
                        break;
                    case "send-progress" when source == "sender":
                        SendProgress?.Invoke(root.GetProperty("sent").GetInt64(), root.GetProperty("total").GetInt64());
                        break;
                    case "send-trace" when source == "sender":
                        if (root.GetProperty("phase").GetString() == "http-body-written" && root.GetProperty("endpoint").GetString() == "/Upload")
                            SendStatus?.Invoke("手机正在保存文件…");
                        break;
                    case "send-error" when source == "sender":
                        string? message = root.TryGetProperty("code", out var code) ? code.GetString() switch {
                            "peer_changed" => "接收设备名称已变化，请刷新并重新选择。",
                            "selection_changed" => "文件已变化或包含重名文件，请重新选择。",
                            "peer_refused" => "手机拒绝了传输，请确认后重试。",
                            "connection_reset" => "连接已中断，请检查手机上的文件是否完整。",
                            "not_listening" => "手机暂未开启接收，请重新开启“所有人，10 分钟”。",
                            "timeout" => "连接超时，请保持手机靠近并解锁后重试。",
                            "file_missing" => "文件已移动或删除，请重新选择。",
                            "disk_full" => "磁盘空间不足，无法准备文件。",
                            "access_denied" => "无法访问文件或网络，请检查权限。",
                            "tls" => "安全连接失败，请重新查找设备后重试。",
                            _ => "发送失败，请重试或查看诊断日志。"
                        } : "发送失败，请重试或查看诊断日志。";
                        if (!string.IsNullOrWhiteSpace(message)) senderError = new string(message.Where(c => !char.IsControl(c)).Take(300).ToArray());
                        break;
                    case "ask-expired" when source == "receiver":
                        AskExpired?.Invoke(root.GetProperty("id").GetString()!);
                        break;
                }
            }
            catch (Exception e) when (e is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException) { Log?.Invoke("已忽略无效的组件消息。"); }
        }
        var friendly = FriendlyLine(source, line);
        if (friendly != null) Log?.Invoke(friendly);
    }

    public static string? FriendlyLine(string source, string line)
    {
        if (source == "receiver" && line.StartsWith("{\"received\":")) {
            try {
                using var json = JsonDocument.Parse(line);
                return $"已收到 {json.RootElement.GetProperty("received").GetString()}（{json.RootElement.GetProperty("bytes").GetInt64():N0} 字节）。";
            } catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return "已收到文件，可在接收文件夹中查看。"; }
        }
        if (source == "receiver" && line.Contains(" receiving on [")) return "已准备好接收 iPhone 的文件。";
        if (source == "receiver" && line.Contains("POST /Ask") && line.Contains("200")) return "已同意接收文件。";
        if (source == "receiver" && line.Contains("POST /Ask") && line.Contains("403")) return "已拒绝接收文件。";
        if (line.StartsWith("Refused malformed transfer")) return "已拒绝异常传输，可查看日志了解详情。";
        if (source == "sender" && line.StartsWith("Requesting approval")) return "请在接收设备上点“接受”。";
        if (source == "discovery" && line.StartsWith("Discovery finished")) return "本轮查找已结束。需要再次查找时请点刷新。";
        if (source == "link" && line.StartsWith("channel match reverted ")) return "切换信道未改善连接，已回到信道 149。";
        if (source == "link" && line.StartsWith("channel matched ")) {
            var to = line.Split(' ').ElementAtOrDefault(4);
            return to == "149" ? "已回到信道 149。" : $"已切换到手机使用的信道 {to}。";
        }
        if (line.Contains("state=Started error=Success")) return "蓝牙广播已开启。";
        if (line.Contains("error=ResourceInUse")) return "蓝牙广播被占用，可在设置中尝试修复。";
        if (source == "recovery" && line.StartsWith("Restored")) return "设备连接服务已恢复。";
        if (source == "recovery" && line.StartsWith("Bluetooth AirDrop advertising started")) return "蓝牙广播已恢复。";
        if (source == "recovery" && line.StartsWith("Advertising still blocked")) return "蓝牙仍被占用，正在重新开启蓝牙。";
        if (line.StartsWith("Traceback")) return "操作失败，可打开日志查看详情。";
        return null;
    }

    Process Launch(string executable, IEnumerable<string> args, string source, bool critical = false, bool input = false)
    {
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Base,
            StandardOutputEncoding = utf8, StandardErrorEncoding = utf8, RedirectStandardInput = input, StandardInputEncoding = input ? utf8 : null };
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        start.Environment["PYTHONUTF8"] = "1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        int session = generation;
        process.OutputDataReceived += (_, e) => { if (e.Data != null) ProcessHelperLine(source, e.Data, session); };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) ProcessHelperLine(source, e.Data, session); };
        process.Exited += (_, _) => {
            if (session != generation) return;
            try { Diagnostic("helper-exit", new { source, pid = process.Id, code = process.ExitCode }); }
            catch (InvalidOperationException) { return; }
            if (critical && Running && session == generation) _ = StopAsync("连接已结束，请重新开启隔空投送。");
        };
        lock (sync) {
            cancel.Token.ThrowIfCancellationRequested();
            process.Start();
            try {
                job!.Attach(process);
                owned.Add(process);
                process.BeginOutputReadLine(); process.BeginErrorReadLine();
            } catch {
                owned.Remove(process);
                try { if (!process.HasExited) process.Kill(true); } finally { process.Dispose(); }
                throw;
            }
        }
        Diagnostic("helper-start", new { source, pid = process.Id, executable });
        return process;
    }

    internal void ProcessHelperLine(string source, string line, int ownerGeneration)
    {
        lock (sync) { if (ownerGeneration == generation) Line(source, line); }
    }

    string Engine(string file) => Path.Combine(Base, "engine", file);
    string Script(string file) => Path.Combine(Base, "airdrop", file);
    string[] Common() => ["--address", Address, "--ifindex", IfIndex.ToString(), "--sid", Sid];
    string[] Profile() => ["--name", Name, "--model", Model];
    // The app is elevated: ignore PYTHON* variables and the user site directory, which any user process can set.
    static readonly string[] PythonFlags = ["-E", "-s", "-u", "-X", "utf8"];

    // ReceiverModelName reports a model identifier. The peer chooses its own artwork.
    public static readonly (string Label, string Model)[] Models =
        [("MacBook", "MacBookPro18,3"), ("iMac", "iMac21,1"), ("Mac mini", "Macmini9,1"), ("Mac Studio", "Mac13,1")];
    public string Name { get; private set; } = "Windows PC";
    public string ActiveName { get; private set; } = "Windows PC"; // the name the running receiver advertises
    public string Model { get; private set; } = "MacBookPro18,3";
    // Unicast data (mostly TCP ACKs while receiving) goes out at 54 Mbit/s; at 12 Mbit/s the
    // ACKs took most of the phone's time on our channel. Compatible sending falls back to 12.
    public bool CompatibleSending { get; private set; } = true;
    // Retune between 149 and 36 to follow where the phone actually spends its AWDL slots.
    public bool MatchChannel { get; private set; }
    static string ProfileFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ezdrop", "profile.json");
    public static string CleanName(string name) => new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim() is var clean && clean.Length is >= 1 and <= 40 ? clean : throw new ArgumentException("名称请输入 1～40 个字符。");
    public void SaveProfile(string name, string model)
    {
        if (!Models.Any(m => m.Model == model)) throw new ArgumentException("请选择一个有效的设备机型。");
        Name = CleanName(name); Model = model;
        Directory.CreateDirectory(Path.GetDirectoryName(ProfileFile)!);
        File.WriteAllText(ProfileFile, JsonSerializer.Serialize(new Dictionary<string, string> { ["name"] = Name, ["model"] = Model, ["compatibleSending"] = CompatibleSending ? "true" : "false", ["matchChannel"] = MatchChannel ? "true" : "false" }));
        Changed?.Invoke();
    }

    public void Answer(string id, bool accept)
    {
        var json = JsonSerializer.Serialize(new { id, accept });
        lock (sync) try { if (receiver is { HasExited: false }) { receiver.StandardInput.WriteLine(json); receiver.StandardInput.Flush(); } } catch (IOException) { }
    }

    public void SetCompatibleSending(bool enabled)
    {
        if (Running || Working) throw new InvalidOperationException("请先暂停隔空投送，再调整传输速度。");
        bool previous = CompatibleSending;
        CompatibleSending = enabled;
        try { SaveProfile(Name, Model); }
        catch { CompatibleSending = previous; throw; }
    }

    public void SetMatchChannel(bool enabled)
    {
        if (Running || Working) throw new InvalidOperationException("请先暂停隔空投送，再调整无线设置。");
        bool previous = MatchChannel;
        MatchChannel = enabled;
        try { SaveProfile(Name, Model); }
        catch { MatchChannel = previous; throw; }
    }

    public async Task StartAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (Running) return;
            Working = true; SetStatus("正在检查设备…");
            cancel.Dispose(); cancel = new(); recovery = null;
            lock (sync) { ++generation; candidates.Clear(); sessionWriteFailed = false; }
            LogDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ezdrop", "logs", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(LogDirectory);
            LogDirectory = PhysicalDirectory(LogDirectory);
            StartupStage("setup");
            foreach (var file in new[] { Python, Engine("awdl_link.exe"), Engine("devourer-bridge.exe"), Engine("bleprobe\\bleprobe.exe"), Script("service.py") })
                if (!File.Exists(file)) throw new IOException("缺少运行组件：" + file);
            if (Process.GetProcessesByName("awdl_link").Length > 0 || Process.GetProcessesByName("devourer-bridge").Length > 0)
                throw new IOException("另一个隔空投送实例正在运行，请先关闭它。");
            var adapter = NetworkInterface.GetAllNetworkInterfaces().SingleOrDefault(n => n.Name.Equals("awdl0", StringComparison.OrdinalIgnoreCase))
                ?? throw new IOException("缺少虚拟网卡，请先完成安装。");
            (Address, Sid) = Identity(adapter.GetPhysicalAddress().GetAddressBytes());
            IfIndex = adapter.GetIPProperties().GetIPv6Properties()!.Index;
            Diagnostic("session", new { version = typeof(Session).Assembly.GetName().Version?.ToString(), Address, IfIndex, MatchChannel, CompatibleSending, python = Python });
            StartupStage("bridge pipe");
            StopFile = Path.Combine(LogDirectory, "stop.request");
            string pipe = @"\\.\pipe\ezdrop-" + Guid.NewGuid().ToString("N");
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            linkReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
            SetStatus("正在准备网卡，约需 50 秒…");
            job = new HelperJob();
            bridge = Launch(Engine("devourer-bridge.exe"), [pipe, "--width" + RadioWidth], "radio", true);
            bool available = false;
            for (int i = 0; i < 60; i++)
            {
                cancel.Token.ThrowIfCancellationRequested();
                if (bridge.HasExited) throw new IOException("无法启动网卡，请检查连接并重试。");
                if (WaitNamedPipe(pipe, 50)) { available = true; break; }
                await Task.Delay(100, cancel.Token);
            }
            if (!available) throw new IOException("网卡尚未就绪，请重试。");
            StartupStage("radio initialization");
            link = Launch(Engine("awdl_link.exe"), [pipe, "149", "managed", "--fixed", .. (MatchChannel ? new[] { "--match-channel" } : []), "--data-rate", CompatibleSending ? "12" : "54", "--tap", "awdl0", "--probe", "--service-port", "8771", "--stop-file", StopFile], "link", true, input: true);
            await AwaitReadyAsync(linkReady.Task, link, startupStage, TimeSpan.FromSeconds(100), cancel.Token);
            StartupStage("TAP IPv6 address");
            bool addressReady = false;
            for (int i = 0; i < 200; i++)
            {
                cancel.Token.ThrowIfCancellationRequested();
                if (link.HasExited) throw new IOException("无法打开网卡，请确认已插入并完成驱动配置。");
                adapter = NetworkInterface.GetAllNetworkInterfaces().Single(n => n.Name.Equals("awdl0", StringComparison.OrdinalIgnoreCase));
                if (adapter.OperationalStatus == OperationalStatus.Up && adapter.GetIPProperties().UnicastAddresses.Any(a => a.Address.ToString().Split('%')[0] == Address && a.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred))
                { addressReady = true; break; }
                await Task.Delay(100, cancel.Token);
            }
            if (!addressReady) throw new IOException("虚拟网卡未取得网络地址，请重试。");
            SetStatus("正在开启收发服务…");
            StartupStage("HTTPS receiver");
            var receiver = this.receiver = Launch(Python, [.. PythonFlags, Script("service.py"), .. Common(), .. Profile(), "--seconds", "0", "--ui-consent"], "receiver", true, input: true);
            await AwaitReadyAsync(ready.Task, receiver, startupStage, TimeSpan.FromSeconds(20), cancel.Token);
            if (receiver.HasExited || link.HasExited || bridge.HasExited) throw new IOException("启动过程中连接已中断，请重试。");
            Launch(Python, [.. PythonFlags, Script("announce.py"), .. Common(), "--seconds", "0"], "announcer", true, input: true);
            StartupStage("ready");
            Running = true; Working = false;
            ActiveName = Name;
            SetStatus("已就绪 · " + Name);
            Log?.Invoke("在 iPhone 上选择：分享 → 隔空投送 → " + Name + "，再在电脑上确认接收。");
        }
        catch (OperationCanceledException) { await CleanupAsync(); SetStatus("已取消启动"); throw; }
        catch (Exception error) {
            Diagnostic("startup-failed", new { stage = startupStage, error = error.ToString() });
            await CleanupAsync(); SetStatus("启动未完成，请重试");
            throw new IOException($"启动未完成：{error.Message}\n日志位置：{LogDirectory}", error);
        }
        finally { Working = false; Changed?.Invoke(); gate.Release(); }
    }

    internal void CancelStart() => cancel.Cancel();

    public async Task StopAsync(string status = "已暂停")
    {
        cancel.Cancel(); await gate.WaitAsync();
        try { await CleanupAsync(); SetStatus(status); }
        finally { gate.Release(); }
    }

    async Task CleanupAsync()
    {
        Running = false; Working = true; Changed?.Invoke();
        cancel.Cancel();
        Process[] children;
        lock (sync) { ++generation; children = owned.ToArray(); owned.Clear(); }
        try {
            try {
                if (StopFile.Length > 0) await File.WriteAllTextAsync(StopFile, "ezdrop requested shutdown");
            } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {
                Log?.Invoke("停止文件不可写，正在直接关闭组件。");
            }
            try { link?.StandardInput.Close(); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
            async Task Reap(Process child)
            {
                try {
                    if (!child.HasExited && (child == link || child == bridge)) {
                        try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8)); }
                        catch (TimeoutException) { }
                    }
                    if (!child.HasExited) child.Kill(true);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException) {
                    Log?.Invoke("组件清理：" + e.Message);
                }
            }
            await Task.WhenAll(children.Select(Reap));
            if (activeScan != null) {
                try { await activeScan; } catch (Exception e) { if (e is not OperationCanceledException) Log?.Invoke(e.Message); }
            }
        } finally {
            job?.Dispose(); job = null;
            foreach (var child in children) child.Dispose();
            activeScan = null; Scanning = false;
            advertising = false; publisherStatusLog = null;
            link = bridge = advertiser = receiver = null; StopFile = ""; Working = false;
            Changed?.Invoke();
        }
    }

    void Release(Process process)
    {
        lock (sync) { if (owned.Remove(process)) process.Dispose(); }
    }

    internal async Task<int> ExitAsync(Process process, CancellationToken extra = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token, extra);
        var token = linked.Token;
        try {
            await process.WaitForExitAsync(token);
            token.ThrowIfCancellationRequested();
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (InvalidOperationException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException) {
            try {
                if (!process.HasExited) process.Kill(true);
                await process.WaitForExitAsync();
                process.WaitForExit(); // Drain output before another operation can reuse its UI/error state.
            } catch (InvalidOperationException) { }
            throw;
        } finally { Release(process); }
    }

    public Task ScanAsync(CancellationToken token = default)
    {
        lock (sync) {
            if (activeScan is { IsCompleted: false }) return activeScan;
            return activeScan = ScanCoreAsync(token);
        }
    }

    async Task ScanCoreAsync(CancellationToken token)
    {
        if (!Running) throw new InvalidOperationException("请先开启隔空投送。");
        LastScanResult = "none";
        Scanning = true; Changed?.Invoke();
        try {
        lock (sync) WriteCandidates();
        List<string> args = [.. PythonFlags, Script("desktop_discover.py"), .. Common(), "--seconds", "30", "--candidates-file", Path.Combine(LogDirectory, "candidates.json")];
        var process = Launch(Python, args, "discovery");
        if (await ExitAsync(process, token) != 0) throw new IOException("查找设备失败，请重试或查看日志。");
        Diagnostic("scan-complete", new { generation, result = LastScanResult });
        Log?.Invoke(LastScanResult switch {
            "verified" => "已确认附近设备。",
            "timeout" => "本轮查找连接超时。",
            "refused" => "附近设备拒绝了接收连接。",
            "none" => "本轮未检测到附近设备。",
            _ => "检测到附近信号，未能确认设备。"
        });
        } finally { Scanning = false; Changed?.Invoke(); }
    }

    public bool Scanning { get; private set; }

    void WriteCandidates()
    {
        try { File.WriteAllText(Path.Combine(LogDirectory, "candidates.json"), JsonSerializer.Serialize(candidates.Take(32))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ReportWriteFailure(); }
    }

    internal static bool PublisherLogStarted(string path)
    {
        try {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            source.Seek(Math.Max(0, source.Length - 8192), SeekOrigin.Begin);
            using var reader = new StreamReader(source, Encoding.UTF8);
            string tail = reader.ReadToEnd();
            int state = tail.LastIndexOf("airdrop state=", StringComparison.Ordinal);
            return state >= 0 && tail.AsSpan(state).StartsWith("airdrop state=Started error=Success", StringComparison.Ordinal);
        } catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    async Task EnsureAdvertiserAsync(CancellationToken operation)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token, operation);
        var token = linked.Token;
        await bluetoothGate.WaitAsync(token);
        try {
            if (advertiser != null && !advertiser.HasExited && advertising) {
                if (publisherStatusLog == null || PublisherLogStarted(publisherStatusLog)) return;
                advertising = false;
                Diagnostic("advertising-lost", new { reason = "retained publisher no longer reports Started" });
            }
            publisherStatusLog = null;
            for (int attempt = 0; attempt < 2; attempt++) {
                if (advertiser != null && !advertiser.HasExited) { advertiser.Kill(true); await advertiser.WaitForExitAsync(); }
                if (advertiser != null) { Release(advertiser); advertiser = null; }
                token.ThrowIfCancellationRequested();
                advertising = false;
                bluetoothReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
                advertiser = Launch(Engine("bleprobe\\bleprobe.exe"), ["publish-airdrop", "3600"], "bluetooth");
                try { if (await bluetoothReady.Task.WaitAsync(TimeSpan.FromSeconds(5), token)) return; }
                catch (TimeoutException) { }
                await Task.Delay(500, token);
            }
            throw new BluetoothBusyException();
        } finally { bluetoothGate.Release(); }
    }
    public async Task WakeAsync(CancellationToken token = default)
    {
        if (!Running) throw new InvalidOperationException("请先开启隔空投送。");
        await EnsureAdvertiserAsync(token);
        token.ThrowIfCancellationRequested();
        await ScanAsync(token);
    }

    public async Task SendAsync(Device device, SelectedFile[] files, CancellationToken token = default)
    {
        if (!Running) throw new InvalidOperationException("请先开启隔空投送。");
        Device.Validate(device.Name, device.Address, device.Port);
        if (!files.SequenceEqual(SelectedFile.Read(files.Select(f => f.Path).ToArray())))
            throw new IOException("文件已变化，请重新选择。");
        await EnsureAdvertiserAsync(token);
        token.ThrowIfCancellationRequested();
        senderError = null;
        var process = Launch(Python, [.. PythonFlags, Script("send.py"), "--selection-stdin", "--peer", device.Address, "--port", device.Port.ToString(), .. Common(), .. Profile()], "sender", input: true);
        var completion = ExitAsync(process, token);
        try {
            using var stdin = process.StandardInput;
            await stdin.WriteAsync(JsonSerializer.Serialize(new { name = device.Name, files }));
        } catch (Exception e) when (e is IOException or InvalidOperationException) {
            await completion;
            throw new IOException("无法提交文件列表，请重新选择。", e);
        }
        if (await completion != 0) throw new IOException(senderError ?? "发送失败，请重试或查看日志。");
        Log?.Invoke(device.Name + " 已确认接收文件。");
    }

    public Task RecoverAsync(bool allowRadioCycle = false)
    {
        if (!Running) throw new InvalidOperationException("请先开启隔空投送。");
        return recovery = RecoverCoreAsync(allowRadioCycle);
    }
    async Task RecoverCoreAsync(bool allowRadioCycle)
    {
        if (advertiser != null && !advertiser.HasExited) { advertiser.Kill(true); await advertiser.WaitForExitAsync(); }
        if (advertiser != null) Release(advertiser);
        advertiser = null;
        // Do not put this process in the kill-on-stop list: its finally block restores services.
        // A result file avoids inheritable stdout pipes being held open by the long-lived publisher.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(Base, "RecoverBluetooth.ps1"), "-BleExe", Engine("bleprobe\\bleprobe.exe"), "-LogDirectory", LogDirectory }) start.ArgumentList.Add(arg);
        if (allowRadioCycle) start.ArgumentList.Add("-AllowRadioCycle");
        using var process = Process.Start(start)!;
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2)); }
        catch (TimeoutException)
        {
            // Its finally block restores services; a hang there needs the user to check them.
            process.Kill(true);
            throw new IOException("蓝牙修复超过两分钟，可查看修复日志。");
        }
        string log = Path.Combine(LogDirectory, "recovery.log");
        if (File.Exists(log)) foreach (var line in File.ReadAllLines(log)) {
            var friendly = FriendlyLine("recovery", line);
            if (friendly != null) Log?.Invoke(friendly);
        }
        if (process.ExitCode == 3) throw new RadioCycleRequiredException();
        if (process.ExitCode != 0) throw new IOException("蓝牙修复失败，请查看修复日志。");
        using var result = JsonDocument.Parse(File.ReadAllText(Path.Combine(LogDirectory, "recovery-result.json")));
        if (!result.RootElement.GetProperty("services_restored").GetBoolean()) throw new IOException("蓝牙服务尚未恢复，请检查系统蓝牙状态。");
        int pid = result.RootElement.GetProperty("publisher_pid").GetInt32();
        var child = Process.GetProcessById(pid);
        if (!string.Equals(child.MainModule?.FileName, Engine("bleprobe\\bleprobe.exe"), StringComparison.OrdinalIgnoreCase)) {
            child.Dispose();
            throw new IOException("蓝牙修复返回了异常结果。");
        }
        bool adopted = false;
        try {
            string statusPath = result.RootElement.GetProperty("publisher_log").GetString()!;
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(statusPath)), Path.GetFullPath(LogDirectory), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(statusPath).StartsWith("recovery-bluetooth", StringComparison.Ordinal)
                || !PublisherLogStarted(statusPath)) throw new IOException("蓝牙广播未能恢复，请查看日志。");
            lock (sync) {
                if (Running && job != null) { job.Attach(child); advertiser = child; advertising = true; publisherStatusLog = statusPath; owned.Add(child); adopted = true; }
            }
        } finally {
            if (!adopted) {
                try { if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); } }
                finally { child.Dispose(); }
            }
        }
    }
    public Task WaitForRecoveryAsync() => recovery ?? Task.CompletedTask;
}

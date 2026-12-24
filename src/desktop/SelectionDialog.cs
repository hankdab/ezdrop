namespace Ezdrop;

// Editing this snapshot never opens, modifies or deletes a file.
sealed class SelectionDialog : DarkDialog
{
    readonly List<SelectedFile> pending;
    readonly FlowLayoutPanel list = new() {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
        AccessibleName = "待发送文件", TabIndex = 1
    };
    readonly ToolTip tips = new() { InitialDelay = 350, AutoPopDelay = 12000, ShowAlways = true };
    readonly Label summary, empty;
    readonly Pill clear;

    // Until the user clicks Done, even a caller reading Paths after Cancel sees the original list.
    public string[] Paths { get; private set; }

    public SelectionDialog(SelectedFile[] files) : base(410, 164 + Math.Clamp(files.Length, 1, 5) * 64)
    {
        pending = [.. files];
        Paths = files.Select(file => file.Path).ToArray();
        Text = "发送清单";
        var heading = Caption(Text, Theme.Semibold(14), Theme.Text, new Rectangle(18, 14, 322, 30), ContentAlignment.MiddleLeft);
        Theme.Drag(this, heading);
        var close = new IconButton {
            Glyph = "\uE8BB", AccessibleName = "取消更改并关闭", Ink = Theme.Text,
            Bounds = new Rectangle(360, 12, 32, 32), DialogResult = DialogResult.Cancel, TabIndex = 5
        };
        summary = Caption("", Theme.UI(9.5f), Theme.Secondary, new Rectangle(19, 46, 278, 26), ContentAlignment.MiddleLeft);
        clear = new Pill {
            Text = "清空", AccessibleName = "清空发送清单", Bounds = new Rectangle(320, 43, 72, 30),
            Font = Theme.UI(9.5f), Radius = 9, Fill = Theme.Raised, Ink = Theme.Text, TabIndex = 2
        };
        clear.Click += (_, _) => {
            pending.Clear();
            list.SuspendLayout();
            foreach (var row in list.Controls.Cast<Control>().ToArray()) row.Dispose();
            list.ResumeLayout();
            UpdateSummary();
        };

        list.Bounds = new Rectangle(18, 84, 374, ClientSize.Height - 164);
        list.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom;
        Theme.DarkScroll(list);
        empty = Caption("清单已清空，原文件仍保留在电脑上。", Theme.UI(10), Theme.Secondary, list.Bounds);
        empty.Anchor = list.Anchor;
        var cancel = MakeButton("取消", false, new Rectangle(18, list.Bottom + 18, 181, 42));
        cancel.DialogResult = DialogResult.Cancel;
        cancel.TabIndex = 3;
        var done = MakeButton("完成", true, new Rectangle(211, list.Bottom + 18, 181, 42));
        done.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        done.TabIndex = 0;
        done.Click += (_, _) => {
            Paths = pending.Select(file => file.Path).ToArray();
            DialogResult = DialogResult.OK;
        };
        Controls.AddRange([heading, close, summary, clear,
            new Panel { BackColor = Theme.Border, Bounds = new Rectangle(18, 83, 374, 1) },
            list, empty,
            new Panel { BackColor = Theme.Border, Bounds = new Rectangle(18, list.Bottom, 374, 1), Anchor = done.Anchor },
            cancel, done]);
        AcceptButton = done;
        CancelButton = cancel;
        UpdateSummary();
        Done();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Measure in device pixels after the dialog has inherited the owner's DPI.
        int Px(int units) => (int)Math.Round(units * this.K());
        int width = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - Px(2);
        int nameWidth = width - Px(104);
        list.SuspendLayout();
        foreach (var file in pending) {
            string name = Path.GetFileName(file.Path);
            string glyph = Path.GetExtension(name).ToLowerInvariant() switch {
                ".png" or ".jpg" or ".jpeg" or ".heic" or ".gif" or ".webp" => "\uE91B",
                ".mov" or ".mp4" or ".m4v" or ".avi" => "\uE714",
                _ => "\uE8A5"
            };
            var title = new Label {
                Text = name, UseMnemonic = false, UseCompatibleTextRendering = true,
                AutoSize = true, MaximumSize = new Size(nameWidth, 0),
                Location = new Point(Px(40), Px(9)), ForeColor = Theme.Text, Font = Theme.UI(10)
            };
            int nameHeight = Math.Max(Px(22), title.GetPreferredSize(new Size(nameWidth, 0)).Height);
            int height = nameHeight + Px(42);
            var row = new Panel { Size = new Size(width, height), Margin = Padding.Empty, AccessibleName = name };
            var icon = Caption(glyph, Theme.Icons(15), Theme.Secondary, new Rectangle(0, 0, Px(34), height));
            var size = Caption(FormatSize(file.Bytes), Theme.UI(9), Theme.Secondary,
                new Rectangle(Px(38), Px(10) + nameHeight, nameWidth, Px(22)), ContentAlignment.MiddleLeft);
            var remove = new Pill {
                Text = "移除", AccessibleName = "从清单移除 " + name,
                Bounds = new Rectangle(width - Px(54), (height - Px(32)) / 2, Px(54), Px(32)),
                Font = Theme.UI(9), Fill = Theme.Surface, Ink = Theme.Accent, Radius = 9
            };
            remove.Click += (_, _) => {
                pending.Remove(file);
                row.Dispose();
                UpdateSummary();
            };
            row.Controls.AddRange([icon, title, size, remove]);
            foreach (var control in new Control[] { row, icon, title, size }) tips.SetToolTip(control, file.Path);
            list.Controls.Add(row);
        }
        // For short lists include wrapped names without making the user scroll.
        int content = list.Controls.Cast<Control>().Sum(row => row.Height);
        int extra = Math.Clamp(content, Px(64), Px(320)) - list.Height;
        if (extra != 0) {
            ClientSize = new Size(ClientSize.Width, ClientSize.Height + extra);
            Top -= extra / 2;
        }
        list.ResumeLayout();
    }

    void UpdateSummary()
    {
        summary.Text = $"{pending.Count} 个文件 · {FormatSize(pending.Sum(file => file.Bytes))}";
        clear.Enabled = list.Visible = pending.Count > 0;
        empty.Visible = pending.Count == 0;
    }

    static string FormatSize(long bytes) => bytes < 1024 ? $"{bytes} B" :
        bytes < 1 << 20 ? $"{bytes / 1024d:0.#} KB" : $"{bytes / 1048576d:0.#} MB";

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }
}

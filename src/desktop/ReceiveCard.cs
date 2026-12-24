using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Ezdrop;

// A keystroke meant for another app must never be interpreted as consent.
sealed class ReceiveCard : Form
{
    sealed class CardButton : Pill
    {
        public CardButton()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }
    }

    sealed class Sheet : Panel
    {
        public Sheet() => DoubleBuffered = true;
    }

    readonly Sheet sheet = new();
    readonly System.Windows.Forms.Timer timer = new();
    readonly ToolTip hints = new() { InitialDelay = 250, ShowAlways = true };
    readonly Label remaining;
    readonly long deadline;
    readonly Panel files = new() { AutoScroll = true, BackColor = Theme.Back, Visible = false };
    readonly CardButton secondary = new() { Fill = Theme.Raised, Ink = Theme.Text };
    readonly CardButton primary = new();
    readonly Action<bool> answer;
    readonly Action? toggleFiles;
    internal void ToggleFiles() => toggleFiles?.Invoke();
    readonly int count;
    readonly Screen display;
    long started;
    bool expanded, finished;
    readonly Ask? request;
    RequestReview? review;
    internal bool Pending => request != null && !finished && !IsDisposed && Environment.TickCount64 < deadline;
    public string Id { get; }
    public bool Sliding { get; private set; }

    public ReceiveCard(Ask ask, Action<bool> answer) : this(ask, ask.Sender, answer) { }

    public static ReceiveCard Completed(string title, Action reveal) =>
        new(null, title, open => { if (open) reveal(); });

    ReceiveCard(Ask? ask, string title, Action<bool> action)
    {
        Id = ask?.Id ?? "";
        request = ask;
        answer = action;
        count = ask?.Files.Length ?? 0;
        deadline = Environment.TickCount64 + (ask == null ? 7000 : 55000);
        display = Screen.FromPoint(Cursor.Position);
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Text = ask == null ? "ezdrop · 接收完成" : "ezdrop · 接收请求";
        AccessibleRole = AccessibleRole.Alert;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        Font = Theme.UI(10);
        ClientSize = new Size(370, 278);
        Location = display.WorkingArea.Location;
        sheet.Bounds = ClientRectangle;
        Controls.Add(sheet);

        Label Caption(string text, Font font, Color ink, Rectangle bounds)
        {
            var label = new Label {
                Text = text, Font = font, ForeColor = ink, Bounds = bounds,
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true
            };
            sheet.Controls.Add(label);
            return label;
        }
        Caption("ezdrop", Theme.Semibold(14), Theme.Text, new Rectangle(20, 15, 145, 32));
        remaining = Caption("", Theme.UI(9), Theme.Orange, new Rectangle(192, 17, 122, 28));
        remaining.TextAlign = ContentAlignment.MiddleRight;
        var close = new CardButton {
            Text = "\uE8BB", Font = Theme.Icons(11), Ink = Theme.Text, Fill = Theme.Surface,
            AccessibleName = ask == null ? "关闭" : "拒绝并关闭", Bounds = new Rectangle(320, 15, 32, 32)
        };
        close.Click += (_, _) => Resolve(false);
        sheet.Controls.Add(close);
        sheet.Controls.Add(new Panel { BackColor = Theme.Border, Bounds = new Rectangle(16, 62, 338, 1) });
        sheet.Controls.Add(files);

        if (ask != null) {
            var icon = new Panel { Bounds = new Rectangle(30, 89, 82, 82) };
            icon.Paint += (_, e) => {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Artwork.Device(e.Graphics, new RectangleF(1, 1, icon.Width - 2, icon.Height - 2), ask.Kind, false);
            };
            sheet.Controls.Add(icon);
            var heading = Caption(title, Theme.Semibold(16), Theme.Text, new Rectangle(134, count > 1 ? 93 : 80, 218, 34));
            hints.SetToolTip(heading, title);
            string size = ask.Bytes < 1 << 20 ? $"{ask.Bytes / 1024.0:0.#} KB" : $"{ask.Bytes / 1048576.0:0.#} MB";
            if (count > 1) {
                var summary = Caption($"想分享 {count} 个文件", Theme.UI(13), Theme.Secondary, new Rectangle(134,128,178,32));
                summary.Cursor = Cursors.Hand;
                var details = new CardButton {
                    Text = "\uE70D", Fill = Theme.Surface, Ink = Theme.Secondary, Font = Theme.Icons(10),
                    AccessibleName = "查看全部文件", Radius = 8, Bounds = new Rectangle(312,128,32,32)
                };
                hints.SetToolTip(summary, $"{size} · 查看文件清单");
                hints.SetToolTip(details, "展开或收起文件清单");
                toggleFiles = () => {
                    if (finished || Sliding) return;
                    expanded = !expanded;
                    details.Text = expanded ? "\uE70E" : "\uE70D";
                    details.AccessibleName = expanded ? "收起文件清单" : "查看全部文件";
                    summary.Text = expanded ? $"{count} 个文件 · {size}" : $"想分享 {count} 个文件";
                    Arrange();
                };
                summary.Click += (_, _) => ToggleFiles();
                details.Click += (_, _) => ToggleFiles();
                sheet.Controls.Add(details);
                files.AccessibleName = "分享的文件";
                Theme.DarkScroll(files);
                for (int i = 0; i < count; i++) {
                    var item = new Label {
                        Text = ask.Files[i], AutoSize = true, UseMnemonic = false, Font = Theme.UI(9.5f),
                        Location = new Point(6, 5 + i * 26), ForeColor = Theme.Text
                    };
                    hints.SetToolTip(item, ask.Files[i]);
                    files.Controls.Add(item);
                }
            } else if (count == 1) {
                Caption($"想分享 1 个文件 · {size}", Theme.UI(11), Theme.Secondary, new Rectangle(134,115,218,28));
                var filename = Caption(ask.Files[0], Theme.UI(10), Theme.Secondary, new Rectangle(134,145,218,26));
                hints.SetToolTip(filename, ask.Files[0]);
            }
        } else {
            remaining.Text = "接收完成";
            remaining.ForeColor = Theme.SuccessText;
            var heading = Caption(title, Theme.Semibold(12), Theme.Text, new Rectangle(20, 77, 330, 30));
            hints.SetToolTip(heading, title);
        }
        secondary.Text = ask == null ? "关闭" : "拒绝";
        primary.Text = ask == null ? "在文件夹中查看" : "接收";
        secondary.Font = primary.Font = Theme.Semibold(count == 0 ? 11 : 13);
        secondary.Click += (_, _) => Resolve(false);
        primary.Click += (_, _) => Resolve(true);
        sheet.Controls.AddRange([secondary, primary]);
        timer.Tick += (_, _) => Tick();
        ResumeLayout();
    }

    protected override bool ShowWithoutActivation => true;
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible || !IsHandleCreated || Disposing || IsDisposed) return;
        // Form.TopMost makes WinForms call SetFocus after ShowWithoutActivation.
        // Change only the native z-order, keeping the previous app's input focus.
        const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
        SetWindowPos(Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0,
            SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    protected override CreateParams CreateParams
    {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        base.WndProc(ref m);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.Chrome(this);
    }
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Arrange();
        Slide();
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (Visible) Arrange();
    }

    void Arrange()
    {
        int Px(int x) => (int)Math.Round(x * this.K());
        var area = display.WorkingArea;
        int margin = Px(20);
        int top = Px(count == 0 ? 122 : 210);
        int footer = Px(48) + margin;
        int listHeight = 0;
        if (expanded) {
            int space = area.Height - 2 * margin - top - footer;
            int desired = Px(26 * Math.Min(count, 5) + 6);
            if (files.Controls.Cast<Control>().Any(c => c.Right > Width - 2 * margin - SystemInformation.VerticalScrollBarWidth))
                desired += SystemInformation.HorizontalScrollBarHeight;
            listHeight = Math.Clamp(desired, 0, Math.Max(0, space));
        }
        sheet.SuspendLayout();
        int height = top + listHeight + footer;
        SetBounds(area.Right - Width - margin, area.Bottom - height - margin, Width, height);
        sheet.Size = ClientSize;
        files.SetBounds(margin, top - Px(10), Width - 2 * margin, listHeight);
        files.Visible = expanded;
        int gap = Px(14), width = (Width - 2 * margin - gap) / 2;
        secondary.SetBounds(margin, top + listHeight, width, Px(48));
        primary.SetBounds(margin + width + gap, top + listHeight, width, Px(48));
        sheet.ResumeLayout();
    }

    void Slide()
    {
        Sliding = Theme.AnimationsEnabled;
        started = Environment.TickCount64;
        timer.Interval = Sliding ? 15 : 250;
        timer.Start();
        Tick();
    }

    void Tick()
    {
        long now = Environment.TickCount64;
        if (Sliding) {
            // The native window stays inside its monitor for the entire transition.
            // Clip its moving content so the next monitor never sees a stray window.
            double t = Math.Clamp((now - started) / (finished ? 155d : 210d), 0, 1);
            double offset = finished ? t * t * t : Math.Pow(1 - t, 3);
            int x = (int)Math.Round(Width * offset);
            if (t < 1) {
                using var path = Theme.Round(new RectangleF(x, 0, Width, Height), 12 * this.K());
                var clip = new Region(path);
                clip.Intersect(ClientRectangle);
                Region = clip;
                sheet.Left = x;
                return;
            }
            Sliding = false;
            if (!finished) {
                sheet.Left = 0;
                Region = null;
                timer.Interval = 250;
            }
        }
        if (finished) { Expire(); return; }
        long left = deadline - now;
        if (left <= 0) { Resolve(false); return; }
        if (count == 0 || left > 10000) return;
        remaining.Text = $"剩余 {(left + 999) / 1000} 秒";
    }

    // The toast stays non-activating. Only an explicit user action in ezdrop
    // opens a keyboard-accessible review bound to this exact request.
    internal void Review(Form owner)
    {
        if (!Pending || request == null || review != null) return;
        using var dialog = new RequestReview(request);
        review = dialog;
        DialogResult choice;
        try { choice = dialog.ShowDialog(owner); }
        finally { review = null; }
        if (!Pending || choice is not (DialogResult.Yes or DialogResult.No)) return;
        Resolve(choice == DialogResult.Yes, reviewed: true);
    }

    void Resolve(bool yes, bool reviewed = false)
    {
        if (finished || (Sliding && !reviewed) || IsDisposed) return;
        finished = true;
        timer.Stop();
        review?.Close();
        try { answer(yes && Environment.TickCount64 < deadline); }
        finally { if (!IsDisposed) Slide(); }
    }

    public void Expire()
    {
        if (IsDisposed || Disposing) return;
        finished = true;
        Sliding = false;
        timer.Stop();
        review?.Close();
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) {
            finished = true;
            Sliding = false;
            timer.Dispose();
            hints.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class RequestReview : DarkDialog
{
    internal RequestReview(Ask request) : base(410, 328)
    {
        Text = "查看接收请求";
        var title = Caption(request.Sender, Theme.Semibold(14), Theme.Text,
            new Rectangle(20, 12, 326, 35), ContentAlignment.MiddleLeft);
        title.AccessibleName = "发送方，" + request.Sender;
        var close = new IconButton { Glyph = "\uE8BB", AccessibleName = "返回，暂不决定",
            Bounds = new Rectangle(356, 14, 34, 34), DialogResult = DialogResult.Cancel, TabIndex = 3 };
        string size = request.Bytes < 1 << 20 ? $"{request.Bytes / 1024.0:0.#} KB" : $"{request.Bytes / 1048576.0:0.#} MB";
        var summary = Caption($"{request.Files.Length} 个文件 · {size}　请先确认来源", Theme.UI(10), Theme.Secondary,
            new Rectangle(20, 47, 370, 30), ContentAlignment.MiddleLeft);
        var well = new Surface { Bounds = new Rectangle(20, 85, 370, 153), BackColor = Theme.Well, Radius = 12, TabIndex = 0 };
        var files = new ListBox { AccessibleName = "待接收文件", TabIndex = 0, IntegralHeight = false,
            HorizontalScrollbar = true, BorderStyle = BorderStyle.None, BackColor = Theme.Well,
            ForeColor = Theme.Text, Bounds = new Rectangle(13, 12, 344, 129), Font = Theme.UI(10.5f) };
        files.GotFocus += (_, _) => { well.Border = Theme.Accent; well.Invalidate(); };
        files.LostFocus += (_, _) => { well.Border = Color.Empty; well.Invalidate(); };
        Theme.DarkScroll(files);
        well.Controls.Add(files);
        files.Items.AddRange(request.Files);
        var reject = MakeButton("拒绝", false, new Rectangle(20, 260, 178, 46));
        var accept = MakeButton("接收", true, new Rectangle(212, 260, 178, 46));
        reject.TabIndex = 1; reject.DialogResult = DialogResult.No;
        accept.TabIndex = 2; accept.DialogResult = DialogResult.Yes;
        Controls.AddRange([title, summary, well, reject, accept, close]);
        // Enter on the initial file list and Escape must never authorize receipt.
        CancelButton = close;
        ActiveControl = files;
        Done();
    }
}

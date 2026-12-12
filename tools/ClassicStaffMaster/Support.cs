using System.Text.Json;

namespace ClassicStaffMaster;

// What is remembered between runs (per Windows user). NEVER a password or a key.
public class StaffSettings
{
    public string Host { get; set; } = "103.234.116.64";
    public string Port { get; set; } = "1521";
    public string Service { get; set; } = "CLASSICDEV";
    public string User { get; set; } = "CLASSICNEW";

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClassicStaffMaster");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static StaffSettings Load()
    {
        try { return JsonSerializer.Deserialize<StaffSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }
}

// appsettings.json next to the exe: the switches that need a deliberate config change
public class StaffConfig
{
    public bool AllowSecretDecode { get; set; }
    public string SecretEncKey { get; set; } = "";

    public bool CanDecode => AllowSecretDecode && SecretEncKey.Length >= 32;

    public static StaffConfig Load()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            return JsonSerializer.Deserialize<StaffConfig>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip }) ?? new();
        }
        catch { return new(); }   // missing / broken file = everything off
    }
}

// puts a secret on the clipboard and removes it again after a minute, if nothing else has replaced it
public static class ClipboardGuard
{
    public static void Copy(string text)
    {
        Clipboard.SetText(text);
        var ctx = SynchronizationContext.Current;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(60));
            ctx?.Post(_ => { try { if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear(); } catch { } }, null);
        });
    }
}

// slim white toolbar: 1px border, hover tint, red tint for the Delete button
sealed class ToolbarRenderer : ToolStripProfessionalRenderer
{
    public ToolStripItem? Danger { get; init; }
    public ToolbarRenderer() => RoundedEdges = false;
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Color.White);
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(Color.FromArgb(214, 219, 227));
        e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }
    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
        using var b = new SolidBrush(e.Item == Danger ? Color.FromArgb(253, 226, 226) : Color.FromArgb(232, 238, 247));
        e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
    }
    // the mode badge: a label with its own background
    protected override void OnRenderLabelBackground(ToolStripItemRenderEventArgs e)
    {
        using var b = new SolidBrush(e.Item.BackColor);
        e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Pen(Color.FromArgb(214, 219, 227));
        e.Graphics.DrawLine(p, e.Item.Width / 2, 6, e.Item.Width / 2, e.Item.Height - 6);
    }
}

static class Ui
{
    public static void Btn(Button b) { b.AutoSize = true; b.AutoSizeMode = AutoSizeMode.GrowAndShrink; b.Padding = new Padding(12, 4, 12, 4); b.Margin = new Padding(4, 4, 8, 4); }

    // toolbar button: icon (Segoe MDL2 Assets glyph) + label, light tint on hover (red for delete)
    public static ToolStripButton Tool(string text, int glyph, bool enabled = false) => new()
    {
        Text = text, Tag = glyph, Enabled = enabled, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, TextImageRelation = TextImageRelation.ImageBeforeText,
        ImageScaling = ToolStripItemImageScaling.None, AutoToolTip = false, Padding = new Padding(4, 6, 4, 6), Margin = new Padding(0)
    };

    public static Bitmap Glyph(int code, int size, Color color)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var f = new Font("Segoe MDL2 Assets", size * 0.8f, GraphicsUnit.Pixel);
        using var b = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(((char)code).ToString(), f, b, new RectangleF(0, 0, size, size), sf);
        return bmp;
    }

    public static string FirstLine(string s) => s.Split('\n')[0].Trim();

    public static Form Dialog(string title, Font font) => new()
    {
        Text = title, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
        ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AutoScaleDimensions = new SizeF(96F, 96F),
        AutoScaleMode = AutoScaleMode.Dpi, Font = font, Padding = new Padding(14, 12, 14, 12)
    };

    // label | control rows
    public static TableLayoutPanel Grid(int controlWidth)
    {
        var t = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Dock = DockStyle.Top };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, controlWidth));
        return t;
    }

    public static void Put(TableLayoutPanel t, string label, Control c)
    {
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 10, 8) }, 0, t.RowCount);
        c.Dock = DockStyle.Fill; c.Margin = new Padding(0, 4, 0, 4);
        t.Controls.Add(c, 1, t.RowCount); t.RowCount++;
    }
}

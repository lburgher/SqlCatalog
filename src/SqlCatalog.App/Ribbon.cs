// ============================================================
//  Ribbon.cs
//
//  A ribbon-style toolbar for the tabs: groups of large buttons
//  (picture above the text), each group with its caption underneath
//  and a line between groups. Typically two groups per tab:
//  "Whole list" and "Selected row" (the second is greyed out while
//  no row is selected).
//
//    var ribbon = new Ribbon();
//    var list = ribbon.Group("Whole list");
//    list.Add("New", Glyph.New, (_, _) => New());
//
//  The pictures are the standard Windows icons from the "Segoe Fluent
//  Icons" font (Windows 11) or "Segoe MDL2 Assets" (Windows 10), drawn
//  when the app starts. Without either font the buttons show text only.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace SqlCatalog.App;

/// <summary>Standard Windows icon glyphs (Segoe Fluent Icons / Segoe MDL2 Assets code points).</summary>
internal static class Glyph
{
    public const char New = '';          // Add
    public const char Edit = '';
    public const char Rename = '';
    public const char Duplicate = '';    // Copy
    public const char Delete = '';
    public const char OpenFolder = '';
    public const char Test = '';         // Connect
    public const char TestAll = '';      // Checklist
    public const char Json = '';         // Code
    public const char Import = '';
    public const char Export = '';
    public const char Set = '';          // Permissions (key)
    public const char Clear = '';
    public const char View = '';
    public const char Save = '';
    public const char Undo = '';
    public const char ColorSet = '\uE790';     // Color (palette)
    public const char Reverse = '\uE8AB';      // Switch
}

internal sealed class Ribbon : FlowLayoutPanel
{
    private static readonly Color Back = Color.FromArgb(245, 247, 250);

    public Ribbon()
    {
        Dock = DockStyle.Top;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = false;
        BackColor = Back;
        Padding = new Padding(2, 2, 2, 0);
        Margin = new Padding(0, 0, 0, 8);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(205, 212, 222));
        e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    public RibbonGroup Group(string caption)
    {
        var g = new RibbonGroup(caption);
        Controls.Add(g);
        return g;
    }
}

internal sealed class RibbonGroup : TableLayoutPanel
{
    private readonly ToolStrip _strip;

    public RibbonGroup(string caption)
    {
        ColumnCount = 1;
        RowCount = 2;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0, 0, 6, 0);
        Padding = new Padding(2, 0, 8, 2);

        int icon;                                              // 24 px at 100 %, larger on scaled screens
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) icon = (int)Math.Round(24 * g.DpiX / 96f);
        _strip = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Dock = DockStyle.None,
            AutoSize = true,
            CanOverflow = false,
            BackColor = Color.Transparent,
            ImageScalingSize = new Size(icon, icon),
            Renderer = new FlatRenderer(),
            Font = Ui.Font,
            Padding = new Padding(0)
        };
        Controls.Add(_strip, 0, 0);
        var label = new Label
        {
            Text = caption,
            AutoSize = true,
            Anchor = AnchorStyles.None,
            ForeColor = Ui.Muted,
            Font = Ui.Small,
            Margin = new Padding(0, 0, 0, 2)
        };
        Controls.Add(label, 0, 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(205, 212, 222));
        e.Graphics.DrawLine(pen, Width - 1, 6, Width - 1, Height - 6);      // line between groups
    }

    /// <summary>Adds a large button (picture above text).</summary>
    public ToolStripButton Add(string text, char glyph, EventHandler click, Color? color = null, string? tip = null)
    {
        var img = Icons.Get(glyph, color ?? Icons.Blue);
        var b = new ToolStripButton(text, img, click)
        {
            DisplayStyle = img == null ? ToolStripItemDisplayStyle.Text : ToolStripItemDisplayStyle.ImageAndText,
            TextImageRelation = TextImageRelation.ImageAboveText,
            ImageScaling = ToolStripItemImageScaling.SizeToFit,
            AutoSize = true,
            Padding = new Padding(8, 4, 8, 2),
            Margin = new Padding(1, 2, 1, 0),
            ToolTipText = tip ?? text
        };
        _strip.Items.Add(b);
        return b;
    }

    /// <summary>Greys out (or brings back) every button in the group.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new bool Enabled
    {
        get => _strip.Enabled;
        set => _strip.Enabled = value;
    }

    /// <summary>No border or background, just the buttons' own highlight.</summary>
    private sealed class FlatRenderer : ToolStripProfessionalRenderer
    {
        public FlatRenderer() { RoundedEdges = false; }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { }
    }
}

/// <summary>Draws the standard Windows icon glyphs into pictures, once each.</summary>
internal static class Icons
{
    public static readonly Color Blue = Color.FromArgb(0, 95, 184);
    public static readonly Color Red = Color.FromArgb(196, 43, 28);
    public static readonly Color Green = Color.FromArgb(16, 124, 16);

    private static readonly Dictionary<(char, int), Bitmap?> Cache = new();
    private static string? _family;
    private static bool _looked;

    private static string? Family
    {
        get
        {
            if (_looked) return _family;
            _looked = true;
            using var fonts = new InstalledFontCollection();
            var names = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _family = new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }.FirstOrDefault(names.Contains);
            return _family;
        }
    }

    /// <summary>A 48 px picture of the glyph (the toolbar shrinks it), or null when no icon font is installed.</summary>
    public static Bitmap? Get(char glyph, Color color)
    {
        var key = (glyph, color.ToArgb());
        if (Cache.TryGetValue(key, out var bmp)) return bmp;
        bmp = null;
        if (Family != null)
        {
            const int size = 48;
            bmp = new Bitmap(size, size);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var font = new Font(Family, 30f, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(color);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph.ToString(), font, brush, new RectangleF(0, 0, size, size), fmt);
        }
        Cache[key] = bmp;
        return bmp;
    }
}

// ============================================================
//  Ui.cs
//
//  Fonts, colors and small helpers shared by the SqlCatalog editor's
//  windows. Same look as SqlDance: Segoe UI, outlined tabs, plain
//  buttons with room around the text.
//
//  2026-12-04  LDB/Claude - Original
//  2026-12-04  LDB/Claude - Bold column headings (lists and grids); windows remember
//                            their place and size (WindowLayout)
// ============================================================

namespace SqlCatalog.App;

internal static class Ui
{
    public static readonly Font Font = new("Segoe UI", 10f);
    public static readonly Font Bold = new("Segoe UI", 10f, FontStyle.Bold);
    public static readonly Font Small = new("Segoe UI", 9f);
    public static readonly Font Mono = new("Consolas", 10f);

    public static readonly Color Muted = Color.FromArgb(95, 100, 110);
    public static readonly Color Good = Color.FromArgb(25, 120, 45);
    public static readonly Color Bad = Color.FromArgb(185, 40, 30);
    public static readonly Color Warn = Color.FromArgb(160, 95, 0);
    public static readonly Color HintBack = Color.FromArgb(255, 250, 225);

    /// <summary>The SqlCatalog icon for title bars.</summary>
    public static readonly Icon? AppIcon = LoadIcon();

    private static Icon? LoadIcon()
    {
        try
        {
            using var s = typeof(Ui).Assembly.GetManifestResourceStream("SqlCatalog.ico");
            return s == null ? null : new Icon(s);
        }
        catch { return null; }
    }

    /// <summary>
    /// Sets the usual look of a dialog window. A resizable one also remembers its place and size
    /// (under <paramref name="layoutKey"/>, default: the window's class name).
    /// </summary>
    public static void Dialog(Form f, string title, int width, int height, string? layoutKey = null)
    {
        WindowLayout.Remember(f, layoutKey ?? f.GetType().Name);
        f.Text = title;
        f.Font = Font;
        f.Icon = AppIcon;
        f.StartPosition = FormStartPosition.CenterParent;
        f.FormBorderStyle = FormBorderStyle.Sizable;
        f.MinimizeBox = false;
        f.ShowInTaskbar = false;
        f.ClientSize = new Size(width, height);
        f.MinimumSize = new Size(Math.Min(width, 480), Math.Min(height, 300));
        f.AutoScaleMode = AutoScaleMode.Dpi;
    }

    public static Button Button(string text, EventHandler? click = null, int width = 0)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 3, 10, 3),
            Margin = new Padding(0, 0, 8, 0),
            UseVisualStyleBackColor = true
        };
        if (width > 0) b.MinimumSize = new Size(width, 0);       // at least this wide; as tall as its text needs
        if (click != null) b.Click += click;
        return b;
    }

    /// <summary>A row of buttons, left to right.</summary>
    public static FlowLayoutPanel ButtonRow(params Control[] buttons)
    {
        var p = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 4, 0, 8)
        };
        p.Controls.AddRange(buttons);
        return p;
    }

    /// <summary>OK / Cancel at the bottom right of a dialog.</summary>
    public static FlowLayoutPanel OkCancel(Form f, string okText = "OK", Func<bool>? onOk = null)
    {
        var ok = Button(okText, width: 100);
        var cancel = Button("Cancel", width: 100);
        cancel.DialogResult = DialogResult.Cancel;
        ok.Click += (_, _) =>
        {
            if (onOk == null || onOk()) { f.DialogResult = DialogResult.OK; f.Close(); }
        };
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        var p = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 8, 0, 8)
        };
        p.Controls.Add(cancel);
        p.Controls.Add(ok);
        return p;
    }

    public static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Muted,
        Font = Small,
        Margin = new Padding(3, 0, 3, 8),
        MaximumSize = new Size(640, 0)
    };

    public static ListView List(params (string Title, int Width)[] columns)
    {
        var lv = new ListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false,
            GridLines = true,
            Dock = DockStyle.Fill,
            Font = Font
        };
        foreach (var (title, width) in columns) lv.Columns.Add(title, width);
        lv.ColumnClick += (_, e) => SortBy(lv, e.Column);
        BoldHeadings(lv);
        return lv;
    }

    /// <summary>Draws the list's column headings in bold (the rows are drawn as usual).</summary>
    public static void BoldHeadings(ListView lv)
    {
        lv.OwnerDraw = true;
        lv.DrawColumnHeader += (_, e) =>
        {
            e.DrawBackground();
            var r = new Rectangle(e.Bounds.X + 5, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 8), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", Bold, r, SystemColors.ControlText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        };
        lv.DrawItem += (_, e) => e.DrawDefault = true;
        lv.DrawSubItem += (_, e) => e.DrawDefault = true;
    }

    /// <summary>
    /// Lets the given combo-box columns take a typed value too (one not in the list): the value is added
    /// to the column's list when the cell is left.
    /// </summary>
    public static void EditableCombos(DataGridView g, params int[] columns)
    {
        g.EditingControlShowing += (_, e) =>
        {
            if (e.Control is ComboBox cb && g.CurrentCell != null && columns.Contains(g.CurrentCell.ColumnIndex))
                cb.DropDownStyle = ComboBoxStyle.DropDown;
        };
        g.CellValidating += (_, e) =>
        {
            if (!columns.Contains(e.ColumnIndex) || g.Columns[e.ColumnIndex] is not DataGridViewComboBoxColumn col) return;
            string text = Convert.ToString(e.FormattedValue)?.Trim() ?? "";
            if (text.Length == 0) return;
            if (!col.Items.Cast<object>().Any(i => string.Equals(i?.ToString(), text, StringComparison.OrdinalIgnoreCase)))
                col.Items.Add(text);
            if (g.CurrentCell != null && g.CurrentCell.ColumnIndex == e.ColumnIndex && g.CurrentCell.RowIndex == e.RowIndex)
                g.CurrentCell.Value = col.Items.Cast<object>().First(i => string.Equals(i?.ToString(), text, StringComparison.OrdinalIgnoreCase));
        };
    }

    /// <summary>Bold column headings for a grid.</summary>
    public static void StyleGrid(DataGridView g)
    {
        g.ColumnHeadersDefaultCellStyle.Font = Bold;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
    }

    /// <summary>Click a column heading to sort by it; click again to reverse.</summary>
    private static void SortBy(ListView lv, int column)
    {
        int dir = lv.Tag is (int c, int d) && c == column ? -d : 1;
        lv.Tag = (column, dir);
        lv.ListViewItemSorter = new Sorter(column, dir);
        lv.Sort();
    }

    private sealed class Sorter(int column, int dir) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            string a = (x as ListViewItem)?.SubItems.Count > column ? ((ListViewItem)x!).SubItems[column].Text : "";
            string b = (y as ListViewItem)?.SubItems.Count > column ? ((ListViewItem)y!).SubItems[column].Text : "";
            int r = double.TryParse(a, out var na) && double.TryParse(b, out var nb)
                ? na.CompareTo(nb) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            return r * dir;
        }
    }

    /// <summary>Re-selects the row whose Tag is <paramref name="key"/> (after a refresh).</summary>
    public static void Select(ListView lv, string? key)
    {
        if (key == null) return;
        foreach (ListViewItem item in lv.Items)
            if (string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                item.Focused = true;
                item.EnsureVisible();
                return;
            }
    }

    public static string? SelectedKey(ListView lv) => lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Name : null;

    // ---- Messages -------------------------------------------------------------------

    public static void Info(IWin32Window? owner, string text, string title = "SqlCatalog") =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Error(IWin32Window? owner, string text, string title = "SqlCatalog") =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static bool Ask(IWin32Window? owner, string text, string title = "SqlCatalog") =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    public static DialogResult AskYesNoCancel(IWin32Window? owner, string text, string title = "SqlCatalog") =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

    /// <summary>Opens a file in the program Windows uses for .json files (Notepad if there is none).</summary>
    public static void OpenFile(IWin32Window owner, string file)
    {
        if (!File.Exists(file)) { Error(owner, $"The file is not there (yet):\r\n{file}"); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true }); }
        catch
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true }); }
            catch (Exception ex) { Error(owner, "Could not open the file: " + ex.Message); }
        }
    }

    /// <summary>Opens a folder in Explorer (creating it if needed).</summary>
    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch { /* nothing to do */ }
    }

    // ---- Colors ---------------------------------------------------------------------

    public static Color? ParseHex(string? hex)
    {
        if (!SqlCatalogService.IsHex(hex)) return null;
        string h = hex!.Trim();
        return Color.FromArgb(Convert.ToInt32(h.Substring(1, 2), 16), Convert.ToInt32(h.Substring(3, 2), 16), Convert.ToInt32(h.Substring(5, 2), 16));
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---- Tabs (as in SqlDance) --------------------------------------------------------

    private static readonly Color TabBack = Color.FromArgb(230, 234, 241);
    private static readonly Color TabHover = Color.FromArgb(242, 245, 250);
    private static readonly Color TabBorder = Color.FromArgb(150, 160, 178);
    private static readonly Color TabAccent = Color.FromArgb(0, 102, 204);
    private static readonly Color TabText = Color.FromArgb(55, 60, 70);

    public static void StyleTabs(TabControl tabs)
    {
        tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        tabs.Padding = new Point(18, 7);
        int hover = -1;

        tabs.MouseMove += (_, e) =>
        {
            int i = -1;
            for (int k = 0; k < tabs.TabCount; k++)
                if (tabs.GetTabRect(k).Contains(e.Location)) { i = k; break; }
            if (i == hover) return;
            hover = i;
            tabs.Invalidate();
        };
        tabs.MouseLeave += (_, _) => { if (hover < 0) return; hover = -1; tabs.Invalidate(); };

        tabs.DrawItem += (_, e) =>
        {
            var g = e.Graphics;
            var r = tabs.GetTabRect(e.Index);
            bool sel = e.Index == tabs.SelectedIndex;
            if (!sel) r = new Rectangle(r.X, r.Y + 2, r.Width, r.Height - 2);

            using (var fill = new SolidBrush(sel ? SystemColors.Window : e.Index == hover ? TabHover : TabBack))
                g.FillRectangle(fill, r);
            using (var pen = new Pen(TabBorder))
            {
                g.DrawLine(pen, r.Left, r.Bottom, r.Left, r.Top);
                g.DrawLine(pen, r.Left, r.Top, r.Right - 1, r.Top);
                g.DrawLine(pen, r.Right - 1, r.Top, r.Right - 1, r.Bottom);
                if (!sel) g.DrawLine(pen, r.Left, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
            }
            if (sel)
                using (var bar = new SolidBrush(TabAccent))
                    g.FillRectangle(bar, r.Left + 1, r.Top + 1, r.Width - 2, 3);

            TextRenderer.DrawText(g, tabs.TabPages[e.Index].Text, sel ? Bold : Font, r,
                sel ? SystemColors.ControlText : TabText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        };
    }
}

/// <summary>A one-line text question (a new name, for example).</summary>
internal sealed class TextPrompt : Form
{
    private readonly ComboBox _box = new() { DropDownStyle = ComboBoxStyle.DropDown, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 6, 0, 0) };

    public string Value => _box.Text.Trim();

    private TextPrompt(string title, string label, string initial, Func<string, string?>? check, IEnumerable<string>? suggestions)
    {
        foreach (var s in suggestions ?? Enumerable.Empty<string>()) _box.Items.Add(s);
        Ui.Dialog(this, title, 560, 190);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        _box.Text = initial;
        // The prompt on top, the box below it across the whole width (a flow panel used to wrap
        // the box into a narrow column beside a two-line prompt).
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var prompt = new Label { Text = label, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        panel.Controls.Add(prompt, 0, 0);
        panel.Controls.Add(_box, 0, 1);
        panel.Resize += (_, _) => prompt.MaximumSize = new Size(Math.Max(100, panel.ClientSize.Width - panel.Padding.Horizontal), 0);
        Controls.Add(panel);
        Controls.Add(Ui.OkCancel(this, onOk: () =>
        {
            if (check?.Invoke(Value) is { } problem) { Ui.Error(this, problem); return false; }
            return true;
        }));
        Shown += (_, _) => { _box.SelectAll(); _box.Focus(); };
    }

    /// <summary>
    /// Asks; returns the text, or null when cancelled. <paramref name="check"/> returns a problem or null.
    /// With <paramref name="suggestions"/> the box is a drop-down (typing something else is still allowed).
    /// </summary>
    public static string? Ask(IWin32Window owner, string title, string label, string initial = "", Func<string, string?>? check = null,
                              IEnumerable<string>? suggestions = null)
    {
        using var f = new TextPrompt(title, label, initial, check, suggestions);
        return f.ShowDialog(owner) == DialogResult.OK ? f.Value : null;
    }
}

/// <summary>A window that shows a block of text (results, lists of changes).</summary>
internal sealed class TextReport : Form
{
    public TextReport(string title, string text, int width = 760, int height = 460)
    {
        Ui.Dialog(this, title, width, height);
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Dock = DockStyle.Fill, Font = Ui.Mono, Text = text, BackColor = SystemColors.Window
        };
        var close = Ui.Button("Close", width: 100);
        close.DialogResult = DialogResult.OK;
        AcceptButton = close;
        CancelButton = close;
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(8) };
        bottom.Controls.Add(close);
        Controls.Add(box);
        Controls.Add(bottom);
        Shown += (_, _) => { box.SelectionLength = 0; close.Focus(); };
    }

    public static void Show(IWin32Window owner, string title, string text)
    {
        using var f = new TextReport(title, text);
        f.ShowDialog(owner);
    }
}

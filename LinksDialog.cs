using System.Windows.Forms;

namespace Dlss5HighNr;

/// <summary>Simple manager for the quick links used by the auto-link address bar.</summary>
internal sealed class LinksDialog : Form
{
    private readonly AppSettings _set;
    private readonly ListBox _list = new();
    private readonly TextBox _name = new();
    private readonly TextBox _keyword = new();
    private readonly TextBox _url = new();
    private readonly Button _add = new();
    private readonly Button _delete = new();
    private readonly Button _close = new();
    private int _editing = -1;

    public LinksDialog(AppSettings set, string? seedUrl = null)
    {
        _set = set;
        Text = "Quick links · auto-link dictionary";
        Size = new Size(620, 420);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bar2;
        ForeColor = Theme.Text;
        Font = Theme.Ui;
        KeyPreview = true;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(14),
            BackColor = Theme.Bar2,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 120f));

        _list.Dock = DockStyle.Fill;
        _list.BackColor = Theme.Panel;
        _list.ForeColor = Theme.Text;
        _list.BorderStyle = BorderStyle.None;
        _list.DrawMode = DrawMode.OwnerDrawFixed;
        _list.ItemHeight = 24;
        _list.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= _set.Links.Count) return;
            var l = _set.Links[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            e.Graphics.Clear(sel ? Theme.PanelHover : Theme.Panel);
            TextRenderer.DrawText(e.Graphics, $"{l.Name}  [{l.Keyword}]", _list.Font, e.Bounds,
                sel ? Theme.AccentEdge : Theme.Text,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        _list.SelectedIndexChanged += (_, _) => LoadSelected();

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4,
            BackColor = Theme.Bar2,
            Padding = new Padding(12, 0, 0, 0),
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 82f));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++) form.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));

        AddField(form, 0, "Name", _name);
        AddField(form, 1, "Keyword", _keyword);
        AddField(form, 2, "Link", _url);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Theme.Bar2,
            Margin = new Padding(12, 0, 0, 0),
        };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_delete);
        buttons.Controls.Add(_add);

        form.Controls.Add(buttons, 0, 3);
        form.SetColumnSpan(buttons, 2);

        root.Controls.Add(_list, 0, 0);
        root.Controls.Add(form, 1, 0);
        Controls.Add(root);

        StyleButton(_add, "Save link", true);
        StyleButton(_delete, "Delete");
        StyleButton(_close, "Done");

        _add.Click += (_, _) => SaveLink();
        _delete.Click += (_, _) => DeleteLink();
        _close.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        _url.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveLink(); } };

        RefreshList();

        if (!string.IsNullOrWhiteSpace(seedUrl) && seedUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            _url.Text = seedUrl;
            try
            {
                var host = new Uri(seedUrl).Host.Replace("www.", "");
                string kw = host.Split('.')[0].ToLowerInvariant();
                _keyword.Text = kw;
                _name.Text = host;
            }
            catch { _name.Text = "New link"; }
        }
    }

    private static void AddField(TableLayoutPanel parent, int row, string label, TextBox box)
    {
        parent.Controls.Add(new Label
        {
            Text = label,
            ForeColor = Theme.Muted,
            Font = Theme.Ui,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.Bar2,
        }, 0, row);

        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Theme.Panel;
        box.ForeColor = Theme.Text;
        box.Font = Theme.Ui;
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0, 4, 8, 4);
        parent.Controls.Add(box, 1, row);
    }

    private static void StyleButton(Button b, string text, bool accent = false)
    {
        b.Text = text;
        b.Size = new Size(100, 30);
        b.Margin = new Padding(6, 0, 0, 0);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = accent ? Theme.AccentDark : Theme.Panel;
        b.ForeColor = Theme.Text;
        b.Cursor = Cursors.Hand;
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var l in _set.Links) _list.Items.Add($"{l.Name} [{l.Keyword}]");
        _list.SelectedIndex = _editing >= 0 && _editing < _set.Links.Count ? _editing : -1;
    }

    private void LoadSelected()
    {
        _editing = _list.SelectedIndex;
        if (_editing < 0 || _editing >= _set.Links.Count)
        {
            _name.Text = _keyword.Text = _url.Text = "";
            return;
        }
        var l = _set.Links[_editing];
        _name.Text = l.Name;
        _keyword.Text = l.Keyword;
        _url.Text = l.Url;
    }

    private void SaveLink()
    {
        string name = _name.Text.Trim();
        string keyword = _keyword.Text.Trim().ToLowerInvariant().Replace(" ", "");
        string url = _url.Text.Trim();
        if (name.Length == 0) name = keyword;
        if (keyword.Length == 0) keyword = name.ToLowerInvariant().Replace(" ", "");
        if (url.Length == 0)
        {
            MessageBox.Show("Enter a link URL (https://...).", "Quick links", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!url.Contains("://")) url = "https://" + url;

        if (_editing >= 0 && _editing < _set.Links.Count)
            _set.Links[_editing] = new QuickLink { Name = name, Keyword = keyword, Url = url };
        else
            _set.Links.Add(new QuickLink { Name = name, Keyword = keyword, Url = url });

        _editing = -1;
        _name.Text = _keyword.Text = _url.Text = "";
        RefreshList();
        _set.Save();
    }

    private void DeleteLink()
    {
        if (_editing < 0 || _editing >= _set.Links.Count) return;
        _set.Links.RemoveAt(_editing);
        _editing = -1;
        _name.Text = _keyword.Text = _url.Text = "";
        RefreshList();
        _set.Save();
    }
}

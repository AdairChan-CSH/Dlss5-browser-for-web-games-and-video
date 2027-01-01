using System.Drawing;
using System.Drawing.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Dlss5HighNr;

/// <summary>
/// Smart "link place": address box with live link autocomplete from your own saved links
/// and visit history, plus keyword shortcuts. Navigates only on Enter / Go / suggestion click.
/// </summary>
internal sealed class OmniBox : RoundPanel
{
    public event Action<string>? NavigateRequested;

    private readonly TextBox _input = new();
    private readonly SuggestionPopup _popup = new();
    private readonly List<Suggestion> _suggestions = new();
    private readonly AppSettings _set;
    private int _selected = -1;
    private bool _updating;

    public OmniBox(AppSettings settings)
    {
        _set = settings;
        Radius = 9;
        FillColor = Theme.Panel;
        BorderColor = Theme.Line;
        BackColor = Theme.Panel;
        Controls.Add(_input);

        _input.BorderStyle = BorderStyle.None;
        _input.BackColor = Theme.Panel;
        _input.ForeColor = Theme.Text;
        _input.Font = Theme.UiBig;
        _input.PlaceholderText = "Type or paste a link  ·  autocomplete, then Enter";
        _input.ShortcutsEnabled = true;

        _input.TextChanged += (_, _) => { if (!_updating) RefreshSuggestions(); };
        _input.KeyDown += (_, e) => HandleInputKey(e);
        _input.Enter += (_, _) => { BorderColor = Theme.Accent; Invalidate(); RefreshSuggestions(); };
        _input.Leave += (_, _) =>
        {
            BorderColor = Theme.Line;
            Invalidate();
            BeginInvoke(new Action(() => { if (!_input.Focused) _popup.HidePopup(); }));
        };

        Layout += (_, _) => PlaceInput();
        _popup.Picked += idx => Accept(idx);

        Disposed += (_, _) => _popup.Close();
    }

    public string TextValue
    {
        get => _input.Text;
        set => SetText(value);
    }

    public bool FocusInput()
    {
        bool ok = _input.Focus();
        _input.SelectAll();
        return ok;
    }

    public void RememberNavigation(string url) => _set.Remember(url);

    public void ReloadSuggestions() => RefreshSuggestions();

    private void PlaceInput()
    {
        int h = _input.PreferredHeight;
        int w = ClientSize.Width;
        _input.SetBounds(13, Math.Max(0, (ClientSize.Height - h) / 2), Math.Max(20, w - 26), h);
    }

    private void SetText(string value)
    {
        _updating = true;
        _input.Text = value;
        _input.SelectionStart = value.Length;
        _updating = false;
    }

    private void HandleInputKey(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down)
        {
            e.SuppressKeyPress = true;
            if (_popup.Visible && _suggestions.Count > 0)
            {
                _selected = (_selected + 1) % _suggestions.Count;
                ShowSuggestions();
            }
            else RefreshSuggestions();
            return;
        }

        if (e.KeyCode == Keys.Up)
        {
            e.SuppressKeyPress = true;
            if (_popup.Visible && _suggestions.Count > 0)
            {
                _selected = _selected <= 0 ? _suggestions.Count - 1 : _selected - 1;
                ShowSuggestions();
            }
            return;
        }

        if (e.KeyCode == Keys.Escape)
        {
            if (_popup.Visible)
            {
                e.SuppressKeyPress = true;
                _popup.HidePopup();
            }
            return;
        }

        if (e.KeyCode == Keys.Tab && _set.InlineAutocomplete && _input.SelectedText.Length > 0)
        {
            e.SuppressKeyPress = true;
            _input.SelectionStart = _input.Text.Length;
            _input.SelectionLength = 0;
            _popup.HidePopup();
            return;
        }

        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            Accept(_selected >= 0 && _popup.Visible ? _selected : -1);
        }
    }

    private void RefreshSuggestions()
    {
        BuildSuggestions(_input.Text.Trim());
        ShowSuggestions();
        TryInlineComplete();
    }

    private void BuildSuggestions(string query)
    {
        _suggestions.Clear();
        _selected = -1;

        if (string.IsNullOrWhiteSpace(query))
        {
            foreach (var l in _set.Links.Take(8))
                _suggestions.Add(new Suggestion(l.Name ?? l.Url ?? "", l.Url ?? "", l.Keyword ?? ""));
            foreach (var u in _set.History.Where(u => _suggestions.All(s => s.Url != u)).Take(Math.Max(0, 8 - _suggestions.Count)))
                _suggestions.Add(new Suggestion(u, u, ""));
            return;
        }

        string q = query.ToLowerInvariant();
        var ranked = new List<(int score, Suggestion s)>();

        foreach (var l in _set.Links)
        {
            string kw = (l.Keyword ?? "").ToLowerInvariant();
            string name = (l.Name ?? "").ToLowerInvariant();
            string url = (l.Url ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(name)) name = url;
            int score = -1;
            if (kw == q || name == q) score = 0;
            else if (kw.StartsWith(q)) score = 10 + kw.Length;
            else if (name.StartsWith(q)) score = 30 + name.Length;
            else if (url.Contains(q)) score = 60 + url.Length;
            else if (name.Contains(q) || kw.Contains(q)) score = 90 + name.Length;
            if (score >= 0) ranked.Add((score, new Suggestion(l.Name ?? l.Url ?? "", l.Url ?? "", kw)));
        }

        foreach (var url in _set.History)
        {
            string u = url.ToLowerInvariant();
            int score = -1;
            if (u.StartsWith(q)) score = 20 + u.Length;
            else if (u.Contains(q)) score = 100 + u.Length;
            if (score >= 0) ranked.Add((score, new Suggestion(url, url, "")));
        }

        foreach (var item in ranked.OrderBy(x => x.score).Take(8))
            _suggestions.Add(item.s);
    }

    private void TryInlineComplete()
    {
        if (!_set.InlineAutocomplete) return;
        string q = _input.Text.Trim();
        if (q.Length < 2 || q.Contains('/') || q.Contains(' ') || q.Contains(':')) return;
        if (_suggestions.Count == 0) return;

        var best = _suggestions[0];
        string candidate = !string.IsNullOrEmpty(best.Keyword) &&
                           best.Keyword.StartsWith(q, StringComparison.OrdinalIgnoreCase)
            ? best.Keyword
            : best.Title.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? best.Title : "";
        if (candidate.Length <= q.Length) return;

        _updating = true;
        _input.Text = candidate;
        _input.Select(q.Length, candidate.Length - q.Length);
        _updating = false;
    }

    private void ShowSuggestions()
    {
        if (!_input.Focused || _suggestions.Count == 0)
        {
            _popup.HidePopup();
            return;
        }

        _popup.SetItems(_suggestions, _selected);
        var p = PointToScreen(new Point(0, Height + 4));
        _popup.ShowPopup(this, p, Width);
    }

    private void Accept(int index)
    {
        string raw = index >= 0 && index < _suggestions.Count
            ? _suggestions[index].Url
            : _input.Text;

        string url = Resolve(raw);
        RememberNavigation(url);
        SetText(url);
        _popup.HidePopup();
        NavigateRequested?.Invoke(url);
    }

    /// <summary>Turns a saved keyword, bare domain or search phrase into a navigable URL.</summary>
    public string Resolve(string? input)
    {
        string text = (input ?? "").Trim();
        if (text.Length == 0) return AppSettings.BlankUrl;

        if (string.Equals(text, "about:blank", StringComparison.OrdinalIgnoreCase))
            return AppSettings.BlankUrl;

        foreach (var l in _set.Links)
        {
            if (string.Equals(l.Keyword, text, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(l.Name, text, StringComparison.OrdinalIgnoreCase))
                return l.Url;
        }

        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return text;

        if (Regex.IsMatch(text, @"^[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+(/.*)?$", RegexOptions.CultureInvariant))
            return "https://" + text;

        var kwMatch = _set.Links.FirstOrDefault(l =>
            !string.IsNullOrWhiteSpace(l.Keyword) &&
            l.Keyword.StartsWith(text, StringComparison.OrdinalIgnoreCase));
        if (kwMatch != null) return kwMatch.Url;

        return "https://duckduckgo.com/?q=" + Uri.EscapeDataString(text);
    }

    internal sealed record Suggestion(string Title, string Url, string Keyword);

    /// <summary>Borderless, non-activating dark dropdown that floats above WebView2.</summary>
    private sealed class SuggestionPopup : Form
    {
        private readonly List<Suggestion> _items = new();
        private int _selected = -1;

        public event Action<int>? Picked;

        public SuggestionPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bar2;
            DoubleBuffered = true;
            MinimumSize = new Size(100, 0);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public void SetItems(List<Suggestion> items, int selected)
        {
            _items.Clear();
            _items.AddRange(items);
            _selected = selected;
            Size = new Size(Size.Width, 8 + _items.Count * 38 + 6);
            Invalidate();
        }

        public void ShowPopup(IWin32Window owner, Point pos, int width)
        {
            Size = new Size(width, 8 + _items.Count * 38 + 6);
            Location = pos;
            if (!Visible) Show(owner);
            else BringToFront();
            Invalidate();
        }

        public void HidePopup() => Hide();

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int idx = (e.Y - 8) / 38;
            if (idx >= 0 && idx < _items.Count) Picked?.Invoke(idx);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = (e.Y - 8) / 38;
            if (idx >= 0 && idx < _items.Count && idx != _selected)
            {
                _selected = idx;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Theme.Bar2);

            using var border = new Pen(Theme.Line2);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

            for (int i = 0; i < _items.Count; i++)
            {
                var r = new Rectangle(5, 8 + i * 38, Width - 10, 36);
                bool sel = i == _selected;
                using var path = Theme.Rounded(r, 7);
                using (var brush = new SolidBrush(sel ? Theme.PanelHover : Theme.Bar2))
                    g.FillPath(brush, path);
                if (sel)
                {
                    using var pen = new Pen(Theme.AccentDark);
                    g.DrawPath(pen, path);
                }

                var item = _items[i];
                string title = string.IsNullOrWhiteSpace(item.Keyword)
                    ? item.Title
                    : $"{item.Title}   [{item.Keyword}]";
                const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                                             TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
                TextRenderer.DrawText(g, title, Theme.UiBold, new Rectangle(r.X + 12, r.Y, r.Width - 24, 19),
                    sel ? Theme.AccentEdge : Theme.Text, flags);
                TextRenderer.DrawText(g, item.Url, Theme.UiSmall, new Rectangle(r.X + 12, r.Y + 18, r.Width - 24, 16),
                    Theme.Muted, flags);
            }
        }
    }
}

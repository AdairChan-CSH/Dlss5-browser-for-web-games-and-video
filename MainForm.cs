using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Dlss5HighNr;

/// <summary>
/// Full-featured dark WebView2 browser/viewer for playing browser web games with
/// the desktop DLSS High NR filter and a smart auto-link address bar.
/// No fixed home page: starts blank, focuses the link box, remembers your last page.
/// </summary>
public sealed class MainForm : Form
{
    private const int RowTop = 0;
    private const int RowWeb = 1;
    private const int RowFind = 2;
    private const int RowDl = 3;
    private const int TopHeight = 96;

    private readonly AppSettings _set = AppSettings.Load();
    private readonly DlssFilterController _filter;

    // ---- layout ----------------------------------------------------------
    private readonly TableLayoutPanel _root = new();
    private readonly Panel _top = new();
    private readonly TableLayoutPanel _row1 = new();
    private readonly TableLayoutPanel _row2 = new();
    private readonly Panel _searchWrap = new();
    private readonly FlowLayoutPanel _navFlow = new();
    private readonly FlowLayoutPanel _actFlow = new();
    private readonly FlowLayoutPanel _chips = new();
    private readonly FlowLayoutPanel _nrStrip = new();
    private readonly Panel _host = new();
    private readonly Panel _findBar = new();
    private readonly Panel _dlBar = new();
    private readonly FlowLayoutPanel _dlList = new();
    private readonly Panel _navLine = new();

    // ---- header controls -------------------------------------------------
    private readonly BrandMark _brand = new();
    private readonly OmniBox _omni;
    private readonly PillButton _go = new();
    private readonly PillButton _back;
    private readonly PillButton _fwd;
    private readonly PillButton _reload;
    private readonly PillButton _home;
    private readonly PillButton _mute;
    private readonly PillButton _fullscreen;
    private readonly PillButton _menuBtn;
    private readonly PillButton _nrToggle = new();
    private readonly DarkSlider _nrSlider = new();
    private readonly Label _nrValue = new();

    // ---- find bar --------------------------------------------------------
    private readonly RoundPanel _findBox = new();
    private readonly TextBox _findInput = new();
    private readonly PillButton _findPrev;
    private readonly PillButton _findNext;
    private readonly PillButton _findCase;
    private readonly PillButton _findClose;

    // ---- downloads bar ---------------------------------------------------
    private readonly Label _dlTitle = new();
    private readonly PillButton _dlOpen;
    private readonly PillButton _dlClose;

    // ---- browser + overlay ----------------------------------------------
    private readonly WebView2 _web = new();
    private readonly Panel _overlay = new();
    private readonly FlowLayoutPanel _ovStack = new();
    private readonly Label _ovSub = new();
    private readonly PulseBar _ovPulse = new();
    private readonly PillButton _ovRetry = new();

    // ---- misc ------------------------------------------------------------
    private readonly ToolTip _tips = new() { InitialDelay = 450, ReshowDelay = 120, AutoPopDelay = 6000 };
    private readonly ToastForm _toast = new();
    private readonly ShortcutFilter _keyFilter;
    private readonly System.Windows.Forms.Timer _navTimer = new() { Interval = 55 };
    private MenuItemSet _menu = null!;

    private bool _initialized;
    private bool _firstLoadDone;
    private bool _userFullscreen;
    private bool _pageFullscreen;
    private bool _fsActive;
    private bool _findOpen;
    private bool _dlBarOpen = true;
    private bool _uaTweaked;
    private Rectangle _preFsBounds;
    private FormWindowState _preFsState = FormWindowState.Normal;
    private float _navFrac;
    private int _selfTestPhase;
    private double _zoom;
    private string _curUrl = AppSettings.BlankUrl;
    private string _failUrl = AppSettings.BlankUrl;
    private string? _pendingUrl;

    public MainForm()
    {
        Text = AppSettings.AppTitle;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui;
        DoubleBuffered = true;
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        _zoom = Math.Clamp(_set.Zoom <= 0 ? 1.0 : _set.Zoom, 0.25, 3.0);
        _filter = new DlssFilterController(_set);
        _filter.StateChanged += () => SyncNrUi();
        _filter.Message += msg => ShowToast(msg);

        int w = Math.Max(900, _set.W);
        int h = Math.Max(560, _set.H);
        Size = new Size(w, h);
        if (_set.X >= 0 && _set.Y >= 0 &&
            Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(_set.X + 40, _set.Y + 40))))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(_set.X, _set.Y);
        }

        _home = MakeIcon("\uE80F", "Front page 1  (" + AppSettings.DefaultUrl + ")", () => Navigate(AppSettings.DefaultUrl));
        _back = MakeIcon("\uE72B", "Back  (Alt+Left)", GoBack);
        _fwd = MakeIcon("\uE72A", "Forward  (Alt+Right)", GoForward);
        _reload = MakeIcon("\uE72C", "Reload  (F5)", Reload);
        _mute = MakeIcon("\uE767", "Mute audio  (Ctrl+M)", ToggleMute);
        _fullscreen = MakeIcon("\uE740", "Fullscreen  (F11)", ToggleFullscreen);
        _menuBtn = MakeIcon("\uE712", "Menu", ShowMenu);

        _findPrev = MakePill("Prev", 62, 26, FindPrev);
        _findNext = MakePill("Next", 62, 26, FindNext);
        _findCase = MakePill("Aa", 34, 26, ToggleFindCase);
        _findClose = MakePill("\uE711", 30, 26, HideFind, Theme.Icon);
        _dlOpen = MakePill("Open folder", 94, 24, OpenDownloadsFolder);
        _dlClose = MakePill("\uE711", 30, 24, () => { _dlBarOpen = false; UpdateLayoutForMode(); }, Theme.Icon);

        _omni = new OmniBox(_set);
        _omni.NavigateRequested += url => Navigate(url);
        _omni.TextValue = "";

        _nrSlider.Value = _filter.Nr;
        _nrSlider.ValueChanged += v => _filter.SetNr(v, false);
        _nrSlider.MouseUp += (_, _) => { if (_filter.Enabled) _filter.SetNr(_nrSlider.Value); };
        _nrSlider.KeyUp += (_, _) => { if (_filter.Enabled) _filter.SetNr(_nrSlider.Value); };
        _nrToggle.Click += (_, _) => _filter.Toggle();

        Log.Write("ctor: building ui");
        BuildUi();
        BuildMenu();
        SyncNrUi();
        LoadWindowIcon();
        Log.Write("ctor: done");
        _keyFilter = new ShortcutFilter(HandleShortcut);
        Application.AddMessageFilter(_keyFilter);

        _navTimer.Tick += (_, _) => AdvanceNavLine();
        Load += (_, _) => ApplyDarkTitleBar();
    }

    // =====================================================================
    //  UI construction
    // =====================================================================

    private PillButton MakeIcon(string glyph, string tip, Action onClick)
    {
        var b = new PillButton
        {
            Text = glyph,
            Font = Theme.Icon,
            Size = new Size(36, 30),
            Margin = new Padding(2, 7, 2, 7),
            Radius = 8,
            BackColor = Theme.Bar,
            DrawBorder = false,
            Ghost = true,
        };
        b.Click += (_, _) => onClick();
        _tips.SetToolTip(b, tip);
        return b;
    }

    private static PillButton MakePill(string text, int width, int height, Action onClick, Font? font = null)
    {
        var b = new PillButton
        {
            Text = text,
            Font = font ?? Theme.Ui,
            Size = new Size(width, height),
            Margin = new Padding(0, 0, 6, 0),
            Radius = 7,
            BackColor = Theme.Panel,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void BuildUi()
    {
        _root.Dock = DockStyle.Fill;
        _root.BackColor = Theme.Bg;
        _root.Margin = new Padding(0);
        _root.Padding = new Padding(0);
        _root.ColumnCount = 1;
        _root.RowCount = 4;
        _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _root.RowStyles.Add(new RowStyle(SizeType.Absolute, TopHeight));
        _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0f));
        _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0f));

        BuildTopBar();
        BuildHost();
        BuildFindBar();
        BuildDownloadBar();

        _root.Controls.Add(_top, 0, RowTop);
        _root.Controls.Add(_host, 0, RowWeb);
        _root.Controls.Add(_findBar, 0, RowFind);
        _root.Controls.Add(_dlBar, 0, RowDl);
        Controls.Add(_root);
    }

    private void BuildTopBar()
    {
        _top.Dock = DockStyle.Fill;
        _top.Margin = new Padding(0);
        _top.BackColor = Theme.Bar;

        // ---- row 1: brand / nav / link place / actions ----
        _row1.Dock = DockStyle.None;
        _row1.Height = 58;
        _row1.BackColor = Theme.Bar;
        _row1.Margin = new Padding(0);
        _row1.Padding = new Padding(10, 7, 10, 7);
        _row1.ColumnCount = 4;
        _row1.RowCount = 1;
        _row1.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168f));
        _row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 172f));
        _row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _row1.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 172f));

        _brand.Dock = DockStyle.Fill;
        _brand.Margin = new Padding(0);

        _navFlow.Dock = DockStyle.Fill;
        _navFlow.WrapContents = false;
        _navFlow.Margin = new Padding(0);
        _navFlow.Padding = new Padding(0);
        _navFlow.BackColor = Theme.Bar;
        _navFlow.Controls.Add(_back);
        _navFlow.Controls.Add(_fwd);
        _navFlow.Controls.Add(_reload);
        _navFlow.Controls.Add(_home);

        // auto-link address place
        _searchWrap.Dock = DockStyle.Fill;
        _searchWrap.Margin = new Padding(6, 0, 6, 0);
        _searchWrap.BackColor = Theme.Bar;
        _searchWrap.Layout += (_, _) => PlaceSearch();

        _omni.Dock = DockStyle.Fill;
        _omni.Margin = new Padding(0);

        _go.Text = "Go";
        _go.Font = Theme.UiBold;
        _go.Size = new Size(42, 32);
        _go.Margin = new Padding(0);
        _go.Radius = 8;
        _go.BackColor = Theme.Panel;
        _go.Click += (_, _) => Navigate(_omni.TextValue);

        _searchWrap.Controls.Add(_omni);
        _searchWrap.Controls.Add(_go);

        _actFlow.Dock = DockStyle.Fill;
        _actFlow.FlowDirection = FlowDirection.RightToLeft;
        _actFlow.WrapContents = false;
        _actFlow.Margin = new Padding(0);
        _actFlow.Padding = new Padding(0);
        _actFlow.BackColor = Theme.Bar;
        _actFlow.Controls.Add(_menuBtn);
        _actFlow.Controls.Add(_fullscreen);
        _actFlow.Controls.Add(_mute);
        _actFlow.Controls.Add(MakeIcon("\uE896", "Downloads  (Ctrl+J)", ToggleDownloads));

        _row1.Controls.Add(_brand, 0, 0);
        _row1.Controls.Add(_navFlow, 1, 0);
        _row1.Controls.Add(_searchWrap, 2, 0);
        _row1.Controls.Add(_actFlow, 3, 0);

        // ---- row 2: link tools + DLSS High NR strip ----
        _row2.Dock = DockStyle.None;
        _row2.Height = 36;
        _row2.BackColor = Theme.Bar2;
        _row2.Margin = new Padding(0);
        _row2.Padding = new Padding(10, 3, 10, 5);
        _row2.ColumnCount = 2;
        _row2.RowCount = 1;
        _row2.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        _row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _row2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 344f));

        _chips.Dock = DockStyle.Fill;
        _chips.WrapContents = false;
        _chips.Margin = new Padding(0);
        _chips.Padding = new Padding(0);
        _chips.BackColor = Theme.Bar2;
        _chips.Controls.Add(MakeChip("Paste & Go", PasteAndGo));
        _chips.Controls.Add(MakeChip("Front 2", () => Navigate(AppSettings.DefaultUrl2)));
        _chips.Controls.Add(MakeChip("Add Link", () => AddCurrentLink()));
        _chips.Controls.Add(MakeChip("Links", ManageLinks));
        _chips.Controls.Add(MakeChip("Screenshot", Screenshot));

        _nrStrip.Dock = DockStyle.Fill;
        _nrStrip.WrapContents = false;
        _nrStrip.FlowDirection = FlowDirection.RightToLeft;
        _nrStrip.Margin = new Padding(0);
        _nrStrip.Padding = new Padding(0);
        _nrStrip.BackColor = Theme.Bar2;

        _nrToggle.Text = "DLSS NR: OFF";
        _nrToggle.Font = Theme.UiBold;
        _nrToggle.Size = new Size(116, 26);
        _nrToggle.Margin = new Padding(0);
        _nrToggle.Radius = 7;
        _nrToggle.BackColor = Theme.Panel;
        _tips.SetToolTip(_nrToggle, "Start / stop desktop DLSS High NR filter  (F9)");

        _nrValue.Text = "1.00";
        _nrValue.Font = Theme.UiBold;
        _nrValue.ForeColor = Theme.AccentEdge;
        _nrValue.BackColor = Theme.Bar2;
        _nrValue.AutoSize = false;
        _nrValue.Size = new Size(38, 26);
        _nrValue.TextAlign = ContentAlignment.MiddleCenter;
        _nrValue.Margin = new Padding(2, 0, 4, 0);

        _nrSlider.Size = new Size(112, 26);
        _nrSlider.Margin = new Padding(4, 0, 4, 0);
        _tips.SetToolTip(_nrSlider, "Noise reduction strength (0.00 - 1.00)");

        var nrLabel = new Label
        {
            Text = "NR",
            Font = Theme.UiBold,
            ForeColor = Theme.Muted,
            BackColor = Theme.Bar2,
            AutoSize = false,
            Size = new Size(24, 26),
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0, 0, 4, 0),
        };

        _nrStrip.Controls.Add(_nrToggle);
        _nrStrip.Controls.Add(_nrValue);
        _nrStrip.Controls.Add(_nrSlider);
        _nrStrip.Controls.Add(nrLabel);

        _row2.Controls.Add(_chips, 0, 0);
        _row2.Controls.Add(_nrStrip, 1, 0);

        // ---- progress line ----
        _navLine.BackColor = Theme.Accent;
        _navLine.Visible = false;
        _top.Layout += (_, _) => PlaceTopRows();

        _top.Controls.Add(_row1);
        _top.Controls.Add(_row2);
        _top.Controls.Add(_navLine);
    }

    private void PlaceTopRows()
    {
        int w = _top.ClientSize.Width;
        int h = _top.ClientSize.Height;
        if (w <= 0 || h <= 0) return;
        _row1.SetBounds(0, 0, w, 58);
        _row2.SetBounds(0, 58, w, 36);
        PlaceNavLine();
    }

    private PillButton MakeChip(string text, Action onClick, bool primary = false)
    {
        int width = TextRenderer.MeasureText(text, Theme.Ui).Width + 26;
        var b = new PillButton
        {
            Text = text,
            Font = Theme.Ui,
            Size = new Size(Math.Max(60, width), 26),
            Margin = new Padding(0, 0, 6, 0),
            Radius = 7,
            BackColor = primary ? Theme.AccentDark : Theme.Panel,
            Active = primary,
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void BuildHost()
    {
        _host.Dock = DockStyle.Fill;
        _host.Margin = new Padding(0);
        _host.BackColor = Theme.Bg;

        _web.Dock = DockStyle.Fill;
        _web.DefaultBackgroundColor = Theme.Bg;
        _web.AllowExternalDrop = false;
        _web.Margin = new Padding(0);

        // overlay shares the host, but never overlaps a live WebView2 surface (airspace).
        _overlay.Dock = DockStyle.Fill;
        _overlay.BackColor = Theme.Bg;
        _overlay.Visible = false;
        _overlay.Resize += (_, _) => CenterOverlay();

        _ovStack.FlowDirection = FlowDirection.TopDown;
        _ovStack.WrapContents = false;
        _ovStack.AutoSize = true;
        _ovStack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _ovStack.BackColor = Theme.Bg;
        _ovStack.Margin = new Padding(0);
        _ovStack.Padding = new Padding(0);

        var accent = new Panel
        {
            Size = new Size(48, 3),
            BackColor = Theme.Accent,
            Margin = new Padding(0, 0, 0, 18),
        };

        var brandRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Bg,
            Margin = new Padding(0, 0, 0, 4),
            Padding = new Padding(0),
        };
        brandRow.Controls.Add(new Label
        {
            Text = "DLSS5",
            Font = Theme.BrandBig,
            ForeColor = Theme.Accent,
            AutoSize = true,
            Margin = new Padding(0),
            BackColor = Theme.Bg,
        });
        brandRow.Controls.Add(new Label
        {
            Text = " High NR",
            Font = Theme.BrandBig,
            ForeColor = Theme.Text,
            AutoSize = true,
            Margin = new Padding(0),
            BackColor = Theme.Bg,
        });

        _ovSub.Text = "Starting up…";
        _ovSub.Font = Theme.UiBig;
        _ovSub.ForeColor = Theme.Muted;
        _ovSub.AutoSize = true;
        _ovSub.MaximumSize = new Size(620, 0);
        _ovSub.Margin = new Padding(0, 6, 0, 0);
        _ovSub.BackColor = Theme.Bg;

        _ovPulse.Width = 260;
        _ovPulse.Margin = new Padding(0, 16, 0, 16);
        _ovPulse.BackColor = Theme.Bg;

        _ovRetry.Text = "Try again";
        _ovRetry.Size = new Size(120, 34);
        _ovRetry.Margin = new Padding(0, 16, 0, 0);
        _ovRetry.Active = true;
        _ovRetry.Visible = false;
        _ovRetry.Click += (_, _) => { HideOverlay(); Navigate(_failUrl); };

        _ovStack.Controls.Add(accent);
        _ovStack.Controls.Add(brandRow);
        _ovStack.Controls.Add(_ovSub);
        _ovStack.Controls.Add(_ovPulse);
        _ovStack.Controls.Add(_ovRetry);
        _overlay.Controls.Add(_ovStack);

        _host.Controls.Add(_web);
        _host.Controls.Add(_overlay);
        _overlay.BringToFront();
    }

    private void BuildFindBar()
    {
        _findBar.Dock = DockStyle.Fill;
        _findBar.Margin = new Padding(0);
        _findBar.BackColor = Theme.Bar2;
        _findBar.Visible = false;
        _findBar.Layout += (_, _) => PlaceFindBar();

        _findBox.FillColor = Theme.Panel;
        _findBox.BorderColor = Theme.Line;
        _findBox.Radius = 8;
        _findBox.BackColor = Theme.Panel;
        _findBox.Controls.Add(_findInput);

        _findInput.BorderStyle = BorderStyle.None;
        _findInput.BackColor = Theme.Panel;
        _findInput.ForeColor = Theme.Text;
        _findInput.Font = Theme.UiBig;
        _findInput.PlaceholderText = "Find in page";
        _findInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            if (e.Shift) FindPrev(); else FindNext();
        };

        _findBar.Controls.Add(_findBox);
        _findBar.Controls.Add(_findPrev);
        _findBar.Controls.Add(_findNext);
        _findBar.Controls.Add(_findCase);
        _findBar.Controls.Add(_findClose);
    }

    private void BuildDownloadBar()
    {
        _dlBar.Dock = DockStyle.Fill;
        _dlBar.Margin = new Padding(0);
        _dlBar.BackColor = Theme.Bar2;
        _dlBar.Visible = false;
        _dlBar.Layout += (_, _) => PlaceDownloadBar();

        _dlTitle.Text = "Downloads";
        _dlTitle.Font = Theme.UiBold;
        _dlTitle.ForeColor = Theme.Text;
        _dlTitle.AutoSize = false;
        _dlTitle.TextAlign = ContentAlignment.MiddleLeft;
        _dlTitle.BackColor = Theme.Bar2;

        _dlList.BackColor = Theme.Bar2;
        _dlList.FlowDirection = FlowDirection.TopDown;
        _dlList.WrapContents = false;
        _dlList.AutoScroll = true;
        _dlList.Padding = new Padding(0);
        _dlList.Margin = new Padding(0);
        _dlList.Resize += (_, _) => ResizeDownloadRows();

        _dlBar.Controls.Add(_dlTitle);
        _dlBar.Controls.Add(_dlOpen);
        _dlBar.Controls.Add(_dlClose);
        _dlBar.Controls.Add(_dlList);
    }

    private void PlaceSearch()
    {
        int w = _searchWrap.ClientSize.Width;
        int h = _searchWrap.ClientSize.Height;
        if (w <= 0 || h <= 0) return;
        int goW = 44;
        _go.SetBounds(w - goW, Math.Max(0, (h - 32) / 2), goW, 32);
        _omni.SetBounds(0, 0, Math.Max(40, w - goW - 8), h);
    }

    private void PlaceFindBar()
    {
        int w = _findBar.ClientSize.Width;
        int h = _findBar.ClientSize.Height;
        if (w <= 0 || h <= 0) return;
        int top = 8, bh = Math.Max(20, h - 16);
        _findClose.SetBounds(w - 10 - 30, top, 30, bh);
        _findNext.SetBounds(w - 10 - 30 - 6 - 62, top, 62, bh);
        _findPrev.SetBounds(w - 10 - 30 - 6 - 62 - 6 - 62, top, 62, bh);
        _findCase.SetBounds(w - 10 - 30 - 6 - 62 - 6 - 62 - 6 - 34, top, 34, bh);
        int right = w - 10 - 30 - 6 - 62 - 6 - 62 - 6 - 34 - 6;
        _findBox.SetBounds(10, top, Math.Max(80, right - 10), bh);
    }

    private void PlaceDownloadBar()
    {
        int w = _dlBar.ClientSize.Width;
        int h = _dlBar.ClientSize.Height;
        if (w <= 0 || h <= 0) return;
        _dlClose.SetBounds(w - 10 - 30, 8, 30, 24);
        _dlOpen.SetBounds(w - 10 - 30 - 6 - 94, 8, 94, 24);
        _dlTitle.SetBounds(10, 8, 220, 24);
        _dlList.SetBounds(10, 38, w - 20, Math.Max(0, h - 46));
    }

    private void PlaceNavLine()
    {
        if (!_navLine.Visible) return;
        int w = _top.ClientSize.Width;
        int h = _top.ClientSize.Height;
        _navLine.SetBounds(0, Math.Max(0, h - 2), Math.Max(0, (int)(w * _navFrac)), 2);
    }

    private void CenterOverlay()
    {
        int w = _overlay.ClientSize.Width;
        int h = _overlay.ClientSize.Height;
        int sw = _ovStack.Width, sh = _ovStack.Height;
        _ovStack.Left = Math.Max(0, (w - sw) / 2);
        _ovStack.Top = Math.Max(0, (h - sh) / 2);
    }

    // =====================================================================
    //  DLSS High NR controls
    // =====================================================================

    private void SyncNrUi()
    {
        bool on = _filter.Enabled;
        _nrToggle.Text = on ? "DLSS NR: ON" : "DLSS NR: OFF";
        _nrToggle.Active = on;
        _nrToggle.Invalidate();
        _nrValue.Text = _filter.Nr.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(_nrSlider.Value - _filter.Nr) > 0.005) _nrSlider.Value = _filter.Nr;
    }

    private void StartNr(DlssFilterController.FilterMode? mode = null)
    {
        if (mode.HasValue) _filter.SetMode(mode.Value);
        if (!_filter.Enabled) _filter.Start();
        SyncMenu();
    }

    private void SetNrPreset(double nr)
    {
        _nrSlider.Value = nr;
        _filter.SetNr(nr);
    }

    private void OpenFilterLog()
    {
        string? log = DlssFilterController.FindFilterLog();
        if (log == null)
        {
            ShowToast("dlss-filter.log not found");
            return;
        }
        OpenExternal(log);
    }

    // =====================================================================
    //  Quick links / auto-link place
    // =====================================================================

    private void PasteAndGo()
    {
        try
        {
            if (!Clipboard.ContainsText()) { ShowToast("Clipboard has no link"); return; }
            var text = Clipboard.GetText().Trim();
            if (text.Length == 0) { ShowToast("Clipboard is empty"); return; }
            Navigate(text);
        }
        catch (Exception ex) { ShowToast("Could not paste: " + ex.Message); }
    }

    private void AddCurrentLink()
    {
        var source = SafeGet(() => _web.CoreWebView2?.Source);
        string? seed = !string.IsNullOrWhiteSpace(source) && source.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? source : null;
        using var dlg = new LinksDialog(_set, seed);
        dlg.ShowDialog(this);
        _omni.ReloadSuggestions();
    }

    private void ManageLinks()
    {
        using var dlg = new LinksDialog(_set);
        dlg.ShowDialog(this);
        _omni.ReloadSuggestions();
    }

    // =====================================================================
    //  Menu
    // =====================================================================

    private sealed class MenuItemSet
    {
        public ContextMenuStrip Menu = null!;
        public ToolStripMenuItem Fullscreen = null!;
        public ToolStripMenuItem TopMost = null!;
        public ToolStripMenuItem Mute = null!;
        public ToolStripMenuItem Zoom = null!;
        public ToolStripMenuItem NrEnabled = null!;
        public ToolStripMenuItem NrDlss = null!;
        public ToolStripMenuItem NrNis = null!;
        public ToolStripMenuItem NrBuiltin = null!;
        public ToolStripMenuItem InlineAuto = null!;
    }

    private void BuildMenu()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            BackColor = Theme.Bar2,
            ForeColor = Theme.Text,
            Font = Theme.Ui,
            ShowImageMargin = false,
            Padding = new Padding(4, 6, 4, 6),
        };
        menu.Opening += (_, _) => SyncMenu();

        ToolStripMenuItem Add(ToolStripItemCollection target, string text, string? shortcut, Action action)
        {
            var mi = new ToolStripMenuItem(text)
            {
                ForeColor = Theme.Text,
                BackColor = Theme.Bar2,
                Padding = new Padding(6, 4, 6, 4),
            };
            if (!string.IsNullOrEmpty(shortcut)) mi.ShortcutKeyDisplayString = shortcut;
            mi.Click += (_, _) => action();
            target.Add(mi);
            return mi;
        }

        void Sep(ToolStripItemCollection target) => target.Add(new ToolStripSeparator());

        var fs = Add(menu.Items, "Fullscreen", "F11", ToggleFullscreen);
        var top = Add(menu.Items, "Keep window on top", null, ToggleTopMost);
        Sep(menu.Items);
        var zoom = Add(menu.Items, "Zoom 100%", null, () => { });
        Add(menu.Items, "Zoom in", "Ctrl +", () => SetZoom(_zoom + 0.1));
        Add(menu.Items, "Zoom out", "Ctrl -", () => SetZoom(_zoom - 0.1));
        Add(menu.Items, "Reset zoom", "Ctrl 0", () => SetZoom(1.0));
        Sep(menu.Items);
        var mute = Add(menu.Items, "Mute audio", "Ctrl M", ToggleMute);
        Add(menu.Items, "Find in page", "Ctrl F", ShowFind);
        Add(menu.Items, "Downloads", "Ctrl J", ToggleDownloads);
        Add(menu.Items, "Screenshot", "Ctrl Shift S", Screenshot);
        Sep(menu.Items);

        // ---- DLSS High NR submenu ----
        var nr = new ToolStripMenuItem("DLSS High NR")
        {
            ForeColor = Theme.Text,
            BackColor = Theme.Bar2,
            Padding = new Padding(6, 4, 6, 4),
        };
        var nrEnabled = Add(nr.DropDownItems, "Enable High NR filter", "F9", () => _filter.Toggle());
        Sep(nr.DropDownItems);
        var nrDlss = Add(nr.DropDownItems, "Mode: DLSS (RTX)", null, () => StartNr(DlssFilterController.FilterMode.Dlss));
        var nrNis = Add(nr.DropDownItems, "Mode: NIS (all NVIDIA GPUs)", null, () => StartNr(DlssFilterController.FilterMode.Nis));
        var nrBuiltin = Add(nr.DropDownItems, "Mode: Built-in scaler", null, () => StartNr(DlssFilterController.FilterMode.Builtin));
        Sep(nr.DropDownItems);
        Add(nr.DropDownItems, "High NR 1.00", null, () => SetNrPreset(1.0));
        Add(nr.DropDownItems, "Balanced NR 0.60", null, () => SetNrPreset(0.6));
        Add(nr.DropDownItems, "Light NR 0.25", null, () => SetNrPreset(0.25));
        Sep(nr.DropDownItems);
        Add(nr.DropDownItems, "Locate dlss-filter.exe…", null, () =>
        {
            if (_filter.LocateFilter()) ShowToast("Filter path set: " + _filter.ExePath);
        });
        Add(nr.DropDownItems, "Open dlss-filter.log", null, OpenFilterLog);
        menu.Items.Add(nr);

        // ---- Auto-link bar submenu ----
        var links = new ToolStripMenuItem("Auto-link bar")
        {
            ForeColor = Theme.Text,
            BackColor = Theme.Bar2,
            Padding = new Padding(6, 4, 6, 4),
        };
        var inlineAuto = Add(links.DropDownItems, "Inline autocomplete", null, () =>
        {
            _set.InlineAutocomplete = !_set.InlineAutocomplete;
            _omni.ReloadSuggestions();
        });
        Add(links.DropDownItems, "Paste & Go", null, PasteAndGo);
        Add(links.DropDownItems, "Add current page to links…", null, () => AddCurrentLink());
        Add(links.DropDownItems, "Manage quick links…", null, ManageLinks);
        Add(links.DropDownItems, "Focus link box", "Ctrl L", () => _omni.FocusInput());
        Sep(links.DropDownItems);
        Add(links.DropDownItems, "Open front page 1 (default)", null, () => Navigate(AppSettings.DefaultUrl));
        Add(links.DropDownItems, "Open front page 2 (video)", null, () => Navigate(AppSettings.DefaultUrl2));
        Add(links.DropDownItems, "Set next launch to front page 1", null, () =>
        {
            _set.LastUrl = AppSettings.DefaultUrl;
            ShowToast("Next launch opens " + AppSettings.DefaultUrl);
        });
        Add(links.DropDownItems, "Start on blank page", null, () =>
        {
            _set.LastUrl = AppSettings.BlankUrl;
            ShowToast("Next launch starts blank");
        });
        menu.Items.Add(links);

        Sep(menu.Items);
        Add(menu.Items, "Open in default browser", null, OpenInBrowser);
        Add(menu.Items, "Copy page address", null, CopyAddress);
        Sep(menu.Items);
        Add(menu.Items, "Developer tools", "F12", ToggleDevTools);
        Add(menu.Items, "Clear cache and reload", null, ClearCache);
        Sep(menu.Items);
        Add(menu.Items, "About " + AppSettings.AppTitle, null, ShowAbout);
        Add(menu.Items, "Exit", "Alt F4", Close);

        _menu = new MenuItemSet
        {
            Menu = menu,
            Fullscreen = fs,
            TopMost = top,
            Mute = mute,
            Zoom = zoom,
            NrEnabled = nrEnabled,
            NrDlss = nrDlss,
            NrNis = nrNis,
            NrBuiltin = nrBuiltin,
            InlineAuto = inlineAuto,
        };
    }

    private void ShowMenu()
    {
        SyncMenu();
        _menu.Menu.Show(_menuBtn, new Point(0, _menuBtn.Height + 4));
    }

    private void SyncMenu()
    {
        _menu.Fullscreen.Checked = _userFullscreen || _pageFullscreen;
        _menu.TopMost.Checked = TopMost && !_fsActive;
        _menu.Mute.Checked = SafeGet(() => _web.CoreWebView2?.IsMuted ?? false);
        _menu.Zoom.Text = $"Zoom {_zoom * 100:0}%";
        _menu.NrEnabled.Checked = _filter.Enabled;
        _menu.NrDlss.Checked = _filter.Mode == DlssFilterController.FilterMode.Dlss;
        _menu.NrNis.Checked = _filter.Mode == DlssFilterController.FilterMode.Nis;
        _menu.NrBuiltin.Checked = _filter.Mode == DlssFilterController.FilterMode.Builtin;
        _menu.InlineAuto.Checked = _set.InlineAutocomplete;
    }

    // =====================================================================
    //  WebView2 startup
    // =====================================================================

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _toast.Owner = this;
        TopMost = _set.KeepOnTop;
        UpdateMuteButton();

        if (_set.Maximized) WindowState = FormWindowState.Maximized;

        Log.Write("onshown");
        await InitWebAsync();
        Log.Write("initweb done");
        _omni.FocusInput();
    }

    private async Task InitWebAsync()
    {
        if (_initialized) return;
        _initialized = true;
        ShowOverlay("Starting the browser engine…", false);
        Log.Write("--- DLSS5 High NR start ---");

        try
        {
            var dataDir = Path.Combine(AppSettings.DataDir, "WebView2");
            Directory.CreateDirectory(dataDir);

            var opts = new CoreWebView2EnvironmentOptions
            {
                Language = "en-US",
                AdditionalBrowserArguments = string.Join(' ',
                    "--disable-background-timer-throttling",
                    "--disable-backgrounding-occluded-windows",
                    "--disable-renderer-backgrounding",
                    "--autoplay-policy=no-user-gesture-required",
                    "--enable-gpu-rasterization",
                    "--enable-zero-copy",
                    "--ignore-gpu-blocklist"),
            };

            Log.Write("creating webview2 env");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir, opts);
            Log.Write("env created");
            await _web.EnsureCoreWebView2Async(env);
            Log.Write("webview2 runtime " + SafeGet(() => env.BrowserVersionString, "?"));
            ConfigureCore();
            Log.Write("core configured");

            var start = AppMode.StartUrl ??
                        (string.IsNullOrWhiteSpace(_set.LastUrl) ? AppSettings.DefaultUrl : _set.LastUrl);
            _failUrl = start;
            _web.CoreWebView2.Navigate(start);
        }
        catch (Exception ex)
        {
            Log.Write("init failed: " + ex);
            ShowOverlay(
                "The Edge WebView2 engine could not start.\n\n" +
                "Install the Microsoft Edge WebView2 Runtime (Evergreen) and open " + AppSettings.AppTitle + " again.\n\n" +
                ex.Message, true);
        }
    }

    private void ConfigureCore()
    {
        var core = _web.CoreWebView2;

        var s = core.Settings;
        s.AreDevToolsEnabled = true;
        s.AreDefaultContextMenusEnabled = true;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsPinchZoomEnabled = false;
        s.IsSwipeNavigationEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsBuiltInErrorPageEnabled = true;
        s.IsWebMessageEnabled = true;
        if (!_uaTweaked)
        {
            s.UserAgent += " Dlss5HighNr/1.0";
            _uaTweaked = true;
        }

        try
        {
            core.IsMuted = _set.Muted;
            _web.ZoomFactor = _zoom;
        }
        catch { /* not fatal */ }

        core.NavigationStarting += (_, e) =>
        {
            Log.Write("nav start " + e.Uri);
            StartNavLine();
            UpdateNavButtons();
            if (!_firstLoadDone) ShowOverlay("Loading…", false);
        };

        core.NavigationCompleted += OnNavigationCompleted;
        core.SourceChanged += (_, _) =>
        {
            try
            {
                _curUrl = core.Source;
                if (!_omni.ContainsFocus)
                    _omni.TextValue = _curUrl.Equals(AppSettings.BlankUrl, StringComparison.OrdinalIgnoreCase) ? "" : _curUrl;
                _set.LastUrl = _curUrl;
                UpdateNavButtons();
            }
            catch { }
        };
        core.HistoryChanged += (_, _) => UpdateNavButtons();

        core.DocumentTitleChanged += (_, _) =>
        {
            var t = SafeGet(() => core.DocumentTitle);
            Text = string.IsNullOrWhiteSpace(t) ? AppSettings.AppTitle : AppSettings.AppTitle + "  ·  " + t;
        };

        core.NewWindowRequested += OnNewWindowRequested;
        core.DownloadStarting += OnDownloadStarting;
        core.PermissionRequested += (_, e) =>
        {
            e.State = CoreWebView2PermissionState.Allow;
            e.Handled = true;
        };
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            _pageFullscreen = SafeGet(() => core.ContainsFullScreenElement);
            ApplyFullscreen();
        };
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                try { core.Reload(); } catch { }
            }
        };

        if (!string.IsNullOrWhiteSpace(_pendingUrl))
        {
            var url = _pendingUrl;
            _pendingUrl = null;
            BeginInvoke(new Action(() => Navigate(url)));
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        StopNavLine();
        UpdateNavButtons();
        Log.Write($"nav done success={e.IsSuccess} status={e.WebErrorStatus} url={_curUrl}");

        if (e.IsSuccess)
        {
            _firstLoadDone = true;
            HideOverlay();
            if (!_curUrl.Equals(AppSettings.BlankUrl, StringComparison.OrdinalIgnoreCase))
                _omni.RememberNavigation(_curUrl);
            if (AppMode.SelfTest) _ = SelfTestStepAsync();
            return;
        }

        if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;

        _failUrl = _curUrl;
        ShowOverlay(
            "Could not load the page.\n\n" +
            e.WebErrorStatus + "\n\n" +
            "Check the link or your connection, then try again.",
            true);
    }

    // =====================================================================
    //  Navigation
    // =====================================================================

    private void Navigate(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0) return;

        string url = _omni.Resolve(text);
        var core = _web.CoreWebView2;
        if (core is null)
        {
            _pendingUrl = url;
            return;
        }

        _curUrl = url;
        _omni.RememberNavigation(url);
        _omni.TextValue = url.Equals(AppSettings.BlankUrl, StringComparison.OrdinalIgnoreCase) ? "" : url;
        Log.Write("navigate " + url);
        try { core.Navigate(url); } catch (Exception ex) { ShowToast("Navigation failed: " + ex.Message); }
        if (!_web.Visible) HideOverlay();
        _web.Focus();
    }

    private void GoBack()
    {
        try
        {
            if (_web.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack();
        }
        catch { }
    }

    private void GoForward()
    {
        try
        {
            if (_web.CoreWebView2?.CanGoForward == true) _web.CoreWebView2.GoForward();
        }
        catch { }
    }

    private void Reload()
    {
        try { _web.CoreWebView2?.Reload(); } catch { }
    }

    private void UpdateNavButtons()
    {
        try
        {
            var core = _web.CoreWebView2;
            _back.Enabled = core?.CanGoBack == true;
            _fwd.Enabled = core?.CanGoForward == true;
        }
        catch { }
    }

    private void StartNavLine()
    {
        _navFrac = 0.06f;
        _navLine.Visible = true;
        _navLine.BackColor = Theme.Accent;
        PlaceNavLine();
        _navTimer.Start();
    }

    private void AdvanceNavLine()
    {
        _navFrac += (_navFrac < 0.85f ? 0.035f : 0.006f);
        if (_navFrac > 0.92f) _navFrac = 0.92f;
        PlaceNavLine();
    }

    private async void StopNavLine()
    {
        _navTimer.Stop();
        _navFrac = 1f;
        PlaceNavLine();
        try
        {
            await Task.Delay(240);
            if (!_navTimer.Enabled)
            {
                _navLine.Visible = false;
                _navLine.Width = 0;
            }
        }
        catch { }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        var uri = e.Uri ?? string.Empty;
        Log.Write("new window requested " + uri);

        if (uri.Contains("discord.", StringComparison.OrdinalIgnoreCase) ||
            uri.Contains("youtube.", StringComparison.OrdinalIgnoreCase) ||
            uri.Contains("twitter.", StringComparison.OrdinalIgnoreCase) ||
            uri.Contains("x.com", StringComparison.OrdinalIgnoreCase))
        {
            OpenExternal(uri);
            return;
        }

        if (uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            _web.CoreWebView2.Navigate(uri);
        else
            OpenExternal(uri);
    }

    // =====================================================================
    //  Overlay
    // =====================================================================

    private void ShowOverlay(string message, bool error)
    {
        _ovSub.Text = message;
        _ovRetry.Visible = error;
        _ovPulse.Visible = !error;
        if (error) _ovPulse.StopPulse(); else _ovPulse.StartPulse();

        _web.Visible = false;
        _overlay.Visible = true;
        _overlay.BringToFront();
        _overlay.PerformLayout();
        CenterOverlay();
    }

    private void HideOverlay()
    {
        _ovPulse.StopPulse();
        _overlay.Visible = false;
        _web.Visible = true;
        _web.BringToFront();
        _web.Focus();
    }

    // =====================================================================
    //  Zoom / audio / fullscreen / tools
    // =====================================================================

    private void SetZoom(double value)
    {
        _zoom = Math.Clamp(Math.Round(value, 2), 0.25, 3.0);
        try { _web.ZoomFactor = _zoom; } catch { }
        ShowToast($"Zoom {_zoom * 100:0}%");
    }

    private void ToggleMute()
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        core.IsMuted = !core.IsMuted;
        UpdateMuteButton();
        ShowToast(core.IsMuted ? "Audio muted" : "Audio on");
    }

    private void UpdateMuteButton()
    {
        bool muted = SafeGet(() => _web.CoreWebView2?.IsMuted ?? false);
        _mute.Active = muted;
        _mute.Text = muted ? "\uE74F" : "\uE767";
        _mute.Invalidate();
    }

    private void ToggleTopMost()
    {
        TopMost = !TopMost;
        _set.KeepOnTop = TopMost;
        ShowToast(TopMost ? "Window on top" : "Window normal");
    }

    private void ToggleFullscreen()
    {
        _userFullscreen = !_userFullscreen;
        ApplyFullscreen();
    }

    private void ApplyFullscreen()
    {
        bool want = _userFullscreen || _pageFullscreen;
        if (want == _fsActive)
        {
            UpdateLayoutForMode();
            return;
        }

        _fsActive = want;
        if (want)
        {
            _preFsState = WindowState;
            _preFsBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            TopMost = true;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal;
            Bounds = _preFsBounds;
            if (_preFsState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
            TopMost = _set.KeepOnTop;
            ApplyDarkTitleBar();
        }

        _fullscreen.Text = _fsActive ? "\uE73F" : "\uE740";
        _fullscreen.Invalidate();
        UpdateLayoutForMode();
    }

    private void UpdateLayoutForMode()
    {
        bool fs = _userFullscreen || _pageFullscreen;
        _top.Visible = !fs;
        _root.RowStyles[RowTop].Height = fs ? 0 : TopHeight;
        _findBar.Visible = !fs && _findOpen;
        _root.RowStyles[RowFind].Height = !fs && _findOpen ? 46 : 0;
        int rows = Math.Min(3, _dlList.Controls.Count);
        bool dl = !fs && _dlBarOpen && rows > 0;
        _dlBar.Visible = dl;
        _root.RowStyles[RowDl].Height = dl ? 46 + rows * 56 : 0;
        PlaceNavLine();
    }

    private void ToggleDevTools()
    {
        try { _web.CoreWebView2?.OpenDevToolsWindow(); } catch (Exception ex) { ShowToast("DevTools: " + ex.Message); }
    }

    private async void Screenshot()
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DLSS5 High NR");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"dlss5-nr-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            await using (var fs = File.Create(path))
            {
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            }
            ShowToast("Screenshot saved to Pictures\\DLSS5 High NR");
            OpenExternal(dir);
        }
        catch (Exception ex)
        {
            ShowToast("Screenshot failed: " + ex.Message);
        }
    }

    private async void ClearCache()
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        try
        {
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
            ShowToast("Cache cleared");
            core.Reload();
        }
        catch (Exception ex)
        {
            ShowToast("Could not clear cache: " + ex.Message);
        }
    }

    private void OpenInBrowser()
    {
        var url = SafeGet(() => _web.CoreWebView2?.Source) ?? _curUrl;
        OpenExternal(url);
    }

    private void CopyAddress()
    {
        try
        {
            var url = _web.CoreWebView2?.Source ?? _curUrl;
            Clipboard.SetText(url);
            ShowToast("Address copied");
        }
        catch { }
    }

    private void OpenExternal(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("Could not open: " + ex.Message);
        }
    }

    private void ShowAbout()
    {
        ShowToast($"{AppSettings.AppTitle}  ·  NR {_filter.Nr:0.00}  ·  F9 filter  ·  F11 fullscreen");
    }

    // =====================================================================
    //  Find in page
    // =====================================================================

    private void ShowFind()
    {
        _findOpen = true;
        UpdateLayoutForMode();
        _findInput.Focus();
        _findInput.SelectAll();
    }

    private void HideFind()
    {
        _findOpen = false;
        UpdateLayoutForMode();
        _web.Focus();
    }

    private void ToggleFindCase()
    {
        _findCase.Active = !_findCase.Active;
        _findCase.Invalidate();
        FindNext();
    }

    private async void FindNext() => await DoFind(false);
    private async void FindPrev() => await DoFind(true);

    private async Task DoFind(bool backwards)
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        var term = _findInput.Text;
        if (string.IsNullOrEmpty(term)) return;

        var js = $"window.find({JsonSerializer.Serialize(term)}, " +
                 $"{(_findCase.Active ? "true" : "false")}, {(backwards ? "true" : "false")}, true, false, false, false)";
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    // =====================================================================
    //  Downloads
    // =====================================================================

    private static string DownloadsDir()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloads = Path.Combine(profile, "Downloads");
        if (!Directory.Exists(downloads))
        {
            try { Directory.CreateDirectory(downloads); }
            catch { downloads = AppSettings.DataDir; }
        }
        return Path.Combine(downloads, "DLSS5 High NR");
    }

    private static string UniquePath(string dir, string fileName)
    {
        var safe = string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()));
        var path = Path.Combine(dir, safe);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(safe);
        var ext = Path.GetExtension(safe);
        for (int i = 2; i < 9999; i++)
        {
            path = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(path)) return path;
        }
        return Path.Combine(dir, $"{Guid.NewGuid():N}{ext}");
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            var dir = DownloadsDir();
            Directory.CreateDirectory(dir);
            var name = Path.GetFileName(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(name)) name = "download.bin";
            var full = UniquePath(dir, name);
            e.ResultFilePath = full;
            e.Handled = true;
            AddDownloadRow(e.DownloadOperation, full);
            ShowToast("Downloading " + Path.GetFileName(full));
        }
        catch
        {
            // Let the engine use its own download flow.
        }
    }

    private void AddDownloadRow(CoreWebView2DownloadOperation op, string path)
    {
        _dlBarOpen = true;
        _dlBar.Visible = true;

        var row = new Panel
        {
            Height = 50,
            Width = Math.Max(240, _dlList.ClientSize.Width - 8),
            BackColor = Theme.Panel,
            Margin = new Padding(0, 0, 0, 6),
        };
        var name = new Label
        {
            Text = Path.GetFileName(path),
            ForeColor = Theme.Text,
            Font = Theme.Ui,
            BackColor = Theme.Panel,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
        };
        var pct = new Label
        {
            Text = "0%",
            ForeColor = Theme.Muted,
            Font = Theme.UiSmall,
            BackColor = Theme.Panel,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
        };
        var track = new Panel { BackColor = Theme.Line, Height = 3 };
        var fill = new Panel { BackColor = Theme.Accent, Width = 0, Height = 3 };
        track.Controls.Add(fill);

        var act = new PillButton
        {
            Text = "Cancel",
            Width = 66,
            Height = 24,
            Font = Theme.UiSmall,
            BackColor = Theme.Bar2,
            Radius = 6,
            Margin = new Padding(0),
        };
        act.Click += (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.InProgress)
            {
                try { op.Cancel(); } catch { }
                act.Text = "Remove";
            }
            else
            {
                _dlList.Controls.Remove(row);
                row.Dispose();
                UpdateLayoutForMode();
            }
        };

        row.Controls.Add(name);
        row.Controls.Add(pct);
        row.Controls.Add(track);
        row.Controls.Add(act);

        void Place()
        {
            int w = row.ClientSize.Width;
            act.SetBounds(w - 8 - 66, 7, 66, 24);
            pct.SetBounds(w - 8 - 66 - 6 - 52, 8, 52, 24);
            name.SetBounds(10, 6, Math.Max(40, w - (10 + 66 + 6 + 52 + 8 + 10)), 26);
            track.SetBounds(10, row.ClientSize.Height - 8, Math.Max(10, w - 20), 3);
        }

        void Refresh()
        {
            try
            {
                long total = (long)(op.TotalBytesToReceive ?? 0);
                long got = op.BytesReceived;
                double frac = total > 0 ? Math.Clamp((double)got / total, 0, 1) : 0;
                fill.Width = (int)(track.Width * frac);
                pct.Text = total > 0
                    ? $"{frac * 100:0}%"
                    : FormatBytes(got);
                switch (op.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        pct.Text = "Done";
                        act.Text = "Remove";
                        fill.Width = track.Width;
                        break;
                    case CoreWebView2DownloadState.Interrupted:
                        pct.Text = "Failed";
                        act.Text = "Remove";
                        break;
                }
            }
            catch { }
        }

        row.Layout += (_, _) => { Place(); Refresh(); };
        op.BytesReceivedChanged += (_, _) => Refresh();
        op.StateChanged += (_, _) =>
        {
            Refresh();
            if (op.State == CoreWebView2DownloadState.Completed)
                ShowToast("Downloaded " + Path.GetFileName(path));
        };

        _dlList.Controls.Add(row);
        Place();
        Refresh();
        UpdateLayoutForMode();
    }

    private void ResizeDownloadRows()
    {
        foreach (Control c in _dlList.Controls) c.Width = Math.Max(240, _dlList.ClientSize.Width - 8);
    }

    private void ToggleDownloads()
    {
        if (_dlList.Controls.Count == 0)
        {
            OpenDownloadsFolder();
            return;
        }
        _dlBarOpen = !_dlBarOpen;
        UpdateLayoutForMode();
    }

    private void OpenDownloadsFolder()
    {
        try
        {
            var dir = DownloadsDir();
            Directory.CreateDirectory(dir);
            OpenExternal(dir);
        }
        catch (Exception ex)
        {
            ShowToast("Could not open folder: " + ex.Message);
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return $"{v:0.#} {units[u]}";
    }

    // =====================================================================
    //  Self test (--selftest [url])
    // =====================================================================

    private async Task SelfTestStepAsync()
    {
        try
        {
            switch (_selfTestPhase)
            {
                case 0:
                    _selfTestPhase = 1;
                    DumpLayout();
                    Log.Write("selftest " + await ProbeAsync());
                    Log.Write("selftest filter=" + _filter.ExePath);
                    if (!string.IsNullOrWhiteSpace(AppMode.StartUrl))
                    {
                        await Task.Delay(1500);
                        Navigate(AppMode.StartUrl);
                    }
                    else
                    {
                        Log.Write("selftest done");
                        await Task.Delay(400);
                        Close();
                    }
                    break;

                case 1:
                    _selfTestPhase = 2;
                    await Task.Delay(6000);
                    Log.Write("selftest page " + await ProbeAsync());
                    Log.Write("selftest canvas " +
                              await _web.CoreWebView2.ExecuteScriptAsync("!!document.querySelector('canvas')"));
                    Log.Write("selftest done");
                    await Task.Delay(400);
                    Close();
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write("selftest error " + ex.Message);
            try { Close(); } catch { }
        }
    }

    private void DumpLayout()
    {
        Log.Write($"layout window={Bounds.Width}x{Bounds.Height} client={ClientSize.Width}x{ClientSize.Height} dpi-scale={DeviceDpi}");
        foreach (Control c in _root.Controls)
            Log.Write($"layout row {c.GetType().Name} {c.Bounds} visible={c.Visible}");
        Log.Write($"layout row1={_row1.Bounds} row2={_row2.Bounds} chips={_chips.Bounds} nr={_nrStrip.Bounds}");
        Log.Write($"layout brand={_brand.Bounds} nav={_navFlow.Bounds} addr={_omni.Bounds} go={_go.Bounds} act={_actFlow.Bounds}");
        Log.Write($"layout web={_web.Bounds} overlay-visible={_overlay.Visible}");
    }

    private async Task<string> ProbeAsync()
    {
        const string js = @"JSON.stringify({title:document.title,url:location.href,
 webgl2:!!document.createElement('canvas').getContext('webgl2'),
 webgl:!!document.createElement('canvas').getContext('webgl'),
 sab:typeof SharedArrayBuffer!=='undefined',
 isolated:self.crossOriginIsolated===true,
 webgpu:!!navigator.gpu,
 gamepads:!!navigator.getGamepads,
 text:(document.body.innerText||'').replace(/\s+/g,' ').slice(0,240)})";
        try
        {
            return await _web.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch (Exception ex)
        {
            return "probe error " + ex.Message;
        }
    }

    // =====================================================================
    //  Keyboard
    // =====================================================================

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // ShortcutFilter covers keys pressed while the web page has focus;
        // ProcessCmdKey covers keys pressed while our own controls have focus.
        if (HandleShortcut(keyData & Keys.KeyCode)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool HandleShortcut(Keys key)
    {
        var mods = ModifierKeys;
        bool ctrl = (mods & Keys.Control) != 0;
        bool alt = (mods & Keys.Alt) != 0;

        if (key == Keys.F9)
        {
            _filter.Toggle();
            return true;
        }

        if (key == Keys.F11)
        {
            ToggleFullscreen();
            return true;
        }

        if (key == Keys.F12)
        {
            ToggleDevTools();
            return true;
        }

        if (key == Keys.Escape)
        {
            if (_findOpen)
            {
                HideFind();
                return true;
            }
            if (_userFullscreen && !_pageFullscreen)
            {
                _userFullscreen = false;
                ApplyFullscreen();
                return true;
            }
            return false;
        }

        if (ctrl && key == Keys.L)
        {
            _omni.FocusInput();
            return true;
        }

        if (ctrl && key == Keys.F)
        {
            ShowFind();
            return true;
        }

        if (ctrl && key == Keys.J)
        {
            ToggleDownloads();
            return true;
        }

        if (ctrl && key == Keys.M)
        {
            ToggleMute();
            return true;
        }

        if (ctrl && key == Keys.D)
        {
            ToggleDevTools();
            return true;
        }

        if (ctrl && key == Keys.R || key == Keys.F5)
        {
            Reload();
            return true;
        }

        if (alt && key == Keys.Left)
        {
            GoBack();
            return true;
        }

        if (alt && key == Keys.Right)
        {
            GoForward();
            return true;
        }

        if (ctrl && (key is Keys.Oemplus or Keys.Add))
        {
            SetZoom(_zoom + 0.1);
            return true;
        }

        if (ctrl && (key is Keys.OemMinus or Keys.Subtract))
        {
            SetZoom(_zoom - 0.1);
            return true;
        }

        if (ctrl && key == Keys.D0)
        {
            SetZoom(1.0);
            return true;
        }

        if (ctrl && key == Keys.S)
        {
            Screenshot();
            return true;
        }

        return false;
    }

    // =====================================================================
    //  Toast, helpers, persistence
    // =====================================================================

    private void ShowToast(string message)
    {
        try
        {
            var anchor = PointToScreen(new Point(ClientSize.Width / 2, ClientSize.Height - 16));
            _toast.ShowText(message, anchor);
        }
        catch { }
    }

    private static T SafeGet<T>(Func<T> get, T fallback = default!)
    {
        try { return get(); }
        catch { return fallback; }
    }

    private void LoadWindowIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly
                .GetManifestResourceStream("Dlss5HighNr.Assets.app.ico");
            if (stream != null) Icon = new Icon(stream);
        }
        catch { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try
        {
            _set.Zoom = _zoom;
            _set.Muted = SafeGet(() => _web.CoreWebView2?.IsMuted ?? false);
            _set.KeepOnTop = TopMost && !_fsActive;
            _set.NrStrength = _filter.Nr;

            var source = SafeGet(() => _web.CoreWebView2?.Source);
            if (!string.IsNullOrWhiteSpace(source))
            {
                _set.LastUrl = source;
            }

            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _set.X = b.X;
            _set.Y = b.Y;
            _set.W = Math.Max(900, b.Width);
            _set.H = Math.Max(560, b.Height);
            _set.Maximized = WindowState == FormWindowState.Maximized;
            _set.Save();
        }
        catch { }

        try { _filter.Dispose(); } catch { }
        try { _toast.Dispose(); } catch { }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { Application.RemoveMessageFilter(_keyFilter); } catch { }
            _tips.Dispose();
            _navTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- dark native title bar ------------------------------------------

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void ApplyDarkTitleBar()
    {
        try
        {
            int on = 1;
            // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+), 19 = older builds.
            if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
        }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDarkTitleBar();
    }
}

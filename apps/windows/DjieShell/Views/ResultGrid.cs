using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;
using uniffi.djie_core;

namespace DjieShell.Views;

/// <summary>Pabrik elemen baris untuk ItemsRepeater (baris dibuat hanya saat terlihat).</summary>
internal sealed class RowFactory(Func<int, UIElement> build, Action<UIElement>? recycle = null) : IElementFactory
{
    public UIElement GetElement(ElementFactoryGetArgs args) => build((int)args.Data);
    /// <summary>Baris keluar dari layar: lepas dari daftar baris terlihat (supaya blok/cat ulang tetap ringan).</summary>
    public void RecycleElement(ElementFactoryRecycleArgs args) => recycle?.Invoke(args.Element);
}

/// <summary>Pegangan di tepi kanan judul kolom untuk mengubah lebar kolom (kursor ↔).</summary>
internal sealed class ColumnGrip : Grid
{
    public ColumnGrip() { ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast); }
}

/// <summary>Pemisah antar grid hasil yang bisa diseret ke atas/bawah (kursor ↕).</summary>
internal sealed class RowSplitter : Grid
{
    public RowSplitter()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }
}

/// <summary>Tabel hasil query: header tetap, baris tervirtualisasi.
/// Klik / seret / Shift+klik = blok sel (nomor baris = satu baris penuh, judul kolom = satu kolom penuh). Klik hanya
/// memblok, tidak menyalin: Ctrl+C atau klik kanan → Salin menyalin blok sebagai teks bertab (bisa ditempel ke
/// Excel/Sheets), Ctrl+A memilih semua. Tepi kanan judul kolom bisa diseret untuk melebarkan kolom
/// (klik dua kali = lebar pas isi).</summary>
internal sealed class ResultGrid : Grid
{
    private const double RowHeight = 28;

    /// <summary>Grid ini diklik (dipakai tampilan bertumpuk untuk menandai hasil aktif).</summary>
    public event Action? Activated;
    private const double NumWidth = 54;

    private readonly QueryResult _r;
    private readonly double[] _widths;
    private readonly StackPanel _header;
    private readonly Grid _inner;
    private readonly Border _copied;
    /// <summary>Baris yang sedang dibuat (terlihat), untuk memperbarui sorotan & lebar kolom.</summary>
    private readonly Dictionary<int, StackPanel> _realized = [];
    private readonly Brush _selBrush = Theme.Brush(Theme.Accent, 0.22);

    // Blok terpilih: sudut awal (anchor) dan sudut akhir. Kolom -1 = semua kolom (pilih baris).
    private (int Row, int Col)? _anchor;
    private (int Row, int Col) _focus;
    private bool _dragging;

    public ResultGrid(QueryResult r, ulong rowOffset = 0, string? highlightColumn = null, bool translateHeaders = false)
    {
        _r = r;
        var cols = r.Columns;
        _widths = new double[cols.Length];
        for (int c = 0; c < cols.Length; c++)
        {
            _widths[c] = Math.Clamp(ContentChars(c, 60) * 7.4 + 26, 70, 380);
            if (cols[c] == highlightColumn) _widths[c] = 112;
        }

        _header = new StackPanel { Orientation = Orientation.Horizontal, Height = 32, Background = Theme.Ink(0.05) };
        _header.Children.Add(Cell("#", NumWidth, Theme.Text3, FontWeights.SemiBold, right: true));
        for (int c = 0; c < cols.Length; c++) _header.Children.Add(HeaderCell(translateHeaders ? L.T(cols[c]) : cols[c], c));

        _copied = new Border
        {
            Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(12, 6, 12, 7), CornerRadius = new CornerRadius(14),
            Background = Theme.Dark ? Theme.Brush("#1B222C", 0.97) : Theme.Brush("#FFFFFF"), BorderBrush = Theme.Ink(0.1), BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
        };

        UIElement BuildRow(int i)
        {
            var row = r.Rows[i];
            var p = new StackPanel { Orientation = Orientation.Horizontal, Height = RowHeight, Background = i % 2 == 1 ? Theme.Ink(0.025) : new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            var num = Cell((rowOffset + (ulong)i + 1).ToString(), NumWidth, Theme.Text3, null, right: true, mono: true);
            Hook(num, i, -1);
            p.Children.Add(num);
            for (int c = 0; c < cols.Length; c++)
            {
                var v = c < row.Length ? row[c] : null;
                Border cell;
                if (cols[c] == highlightColumn && v is { Length: > 0 })
                {
                    var color = v.StartsWith("PRI") ? "#F59E0B" : v.StartsWith("UNI") ? Theme.Accent3 : Theme.Accent2;
                    var label = v.StartsWith("PRI") ? "PRIMARY" : v.StartsWith("UNI") ? "UNIQUE" : "INDEX";
                    cell = new Border { Width = _widths[c], Padding = new Thickness(8, 0, 8, 0), Child = Ui.Badge(label, color).With(b => b.HorizontalAlignment = HorizontalAlignment.Left) };
                }
                else if (v == null)
                    cell = Cell("NULL", _widths[c], Theme.Text3, null, italic: true);
                else
                    cell = Cell(v.Replace('\n', ' ').Replace('\r', ' '), _widths[c], Theme.Text, null, mono: true);
                Hook(cell, i, c);
                if (v is { Length: > 60 }) ToolTipService.SetToolTip(cell, v.Length > 2000 ? v[..2000] + "…" : v);
                p.Children.Add(cell);
            }
            _realized[i] = p;
            Paint(i, p);
            return p;
        }

        var repeater = new ItemsRepeater
        {
            ItemsSource = Enumerable.Range(0, r.Rows.Length).ToList(),
            ItemTemplate = new RowFactory(BuildRow, el =>
            {
                foreach (var (k, v) in _realized)
                    if (ReferenceEquals(v, el)) { _realized.Remove(k); break; }
            }),
            Layout = new StackLayout { Orientation = Orientation.Vertical }
        };
        var body = new ScrollViewer { Content = repeater, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _inner = Ui.Rows("Auto,*", 0, _header, body);
        _inner.Width = NumWidth + _widths.Sum();
        _inner.HorizontalAlignment = HorizontalAlignment.Left;
        var outer = new ScrollViewer
        {
            Content = _inner, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var frame = new Border
        {
            Child = outer, CornerRadius = new CornerRadius(10), BorderBrush = Theme.CardStroke, BorderThickness = new Thickness(1),
            Background = Theme.Card
        };
        // Bisa difokus supaya Ctrl+C / Ctrl+A sampai ke sini
        var host = new ContentControl
        {
            Content = frame, IsTabStop = true, UseSystemFocusVisuals = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        host.KeyDown += (_, e) =>
        {
            var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrl) return;
            if (e.Key == Windows.System.VirtualKey.C) { e.Handled = true; CopySelection(false); }
            else if (e.Key == Windows.System.VirtualKey.A) { e.Handled = true; SelectAll(); }
        };
        Children.Add(host);
        _host = host;
        AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => EndDrag()), true);
        AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) => Activated?.Invoke()), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => { if (!_resizing) EndDrag(); }), true);

        if (cols.Length > 0)
        {
            var menu = new MenuFlyout();
            void Item(string t, string? key, Action a)
            {
                var i = new MenuFlyoutItem { Text = L.T(t) };
                if (key != null) i.KeyboardAcceleratorTextOverride = key;
                i.Click += (_, _) => a();
                menu.Items.Add(i);
            }
            Item("Salin", "Ctrl+C", () => CopySelection(false));
            Item("Salin dengan judul kolom", null, () => CopySelection(true));
            menu.Items.Add(new MenuFlyoutSeparator());
            Item("Pilih semua", "Ctrl+A", SelectAll);
            Item("Salin semua (dengan judul kolom)", null, () => { SelectAll(); CopySelection(true); });
            frame.ContextFlyout = menu;
        }

        if (cols.Length == 0)
        {
            frame.Child = Ui.Secondary(r.Affected is { } a ? L.T("Berhasil — {} baris terpengaruh", a) : L.T("Perintah berhasil dijalankan")).With(t => { t.Margin = new Thickness(16); });
        }
        else if (r.Rows.Length == 0)
        {
            Children.Add(Ui.Secondary(L.T("0 baris")).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.IsHitTestVisible = false; }));
        }
        Children.Add(_copied);
    }

    private readonly ContentControl _host;

    /// <summary>Panjang isi terpanjang kolom (karakter), dari 200 baris pertama, dibatasi <paramref name="max"/>.</summary>
    private int ContentChars(int c, int max)
    {
        var len = _r.Columns[c].Length;
        foreach (var row in _r.Rows.Take(200)) len = Math.Max(len, Math.Min(max, row.Length > c ? (row[c]?.Length ?? 4) : 0));
        return len;
    }

    // MARK: Lebar kolom

    private bool _resizing;

    private UIElement HeaderCell(string text, int c)
    {
        var label = Cell(text, _widths[c], Theme.Text, FontWeights.SemiBold);
        ToolTipService.SetToolTip(label, text);
        // Klik judul kolom = blok satu kolom penuh
        label.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(label).Properties.IsLeftButtonPressed || _r.Rows.Length == 0) return;
            _host.Focus(FocusState.Pointer);
            var shift = Shift();
            if (!shift || _anchor == null) _anchor = (0, c);
            _focus = (_r.Rows.Length - 1, c);
            if (shift && _anchor is { } a) _anchor = (0, a.Col);
            RepaintAll();
        };
        var grip = new ColumnGrip { Width = 8, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -4, 0) };
        grip.Children.Add(new Border { Width = 1, Margin = new Thickness(0, 7, 0, 7), Background = Theme.Ink(0.12), HorizontalAlignment = HorizontalAlignment.Center });
        double startX = 0, startW = 0;
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            _resizing = true;
            startX = e.GetCurrentPoint(this).Position.X;
            startW = _widths[c];
            grip.CapturePointer(e.Pointer);
        };
        grip.PointerMoved += (_, e) =>
        {
            if (!_resizing) return;
            e.Handled = true;
            SetWidth(c, startW + e.GetCurrentPoint(this).Position.X - startX);
        };
        void Stop(PointerRoutedEventArgs e) { if (!_resizing) return; _resizing = false; grip.ReleasePointerCapture(e.Pointer); e.Handled = true; }
        grip.PointerReleased += (_, e) => Stop(e);
        grip.PointerCaptureLost += (_, _) => _resizing = false;
        // Klik dua kali: lebar pas dengan isi terpanjang
        grip.DoubleTapped += (_, e) => { e.Handled = true; SetWidth(c, ContentChars(c, 400) * 7.4 + 26); };
        var g = new Grid { Width = _widths[c], Children = { label, grip } };
        label.Width = double.NaN;
        return g;
    }

    private void SetWidth(int c, double w)
    {
        w = Math.Clamp(w, 40, 3000);
        _widths[c] = w;
        if (_header.Children[c + 1] is FrameworkElement h) h.Width = w;
        foreach (var p in _realized.Values)
            if (p.Children.Count > c + 1 && p.Children[c + 1] is FrameworkElement cell) cell.Width = w;
        _inner.Width = NumWidth + _widths.Sum();
    }

    // MARK: Blok & salin

    private static bool Shift() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void Hook(Border cell, int row, int col)
    {
        cell.PointerPressed += (_, e) =>
        {
            var pt = e.GetCurrentPoint(cell).Properties;
            if (pt.IsRightButtonPressed)
            {
                // Klik kanan di luar blok: pilih sel itu dulu
                if (!Contains(row, col)) { _anchor = (row, col); _focus = (row, col); RepaintAll(); }
                return;
            }
            if (!pt.IsLeftButtonPressed) return;
            _host.Focus(FocusState.Pointer);
            if (Shift() && _anchor != null) _focus = (row, col);
            else { _anchor = (row, col); _focus = (row, col); }
            _dragging = true;
            RepaintAll();
        };
        cell.PointerEntered += (_, e) =>
        {
            if (!_dragging || _anchor == null) return;
            if (!e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) { EndDrag(); return; }
            var col2 = _anchor.Value.Col == -1 ? -1 : Math.Max(0, col);
            if (_focus == (row, col2)) return;
            _focus = (row, col2);
            RepaintAll();
        };
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        // Hanya memblok; menyalin lewat Ctrl+C atau klik kanan → Salin
        _dragging = false;
    }

    /// <summary>Batas blok (baris & kolom inklusif).</summary>
    private (int R0, int R1, int C0, int C1)? Bounds()
    {
        if (_anchor is not { } a || _r.Rows.Length == 0 || _r.Columns.Length == 0) return null;
        var r0 = Math.Min(a.Row, _focus.Row);
        var r1 = Math.Max(a.Row, _focus.Row);
        int c0, c1;
        if (a.Col == -1) { c0 = 0; c1 = _r.Columns.Length - 1; }
        else { c0 = Math.Min(a.Col, Math.Max(0, _focus.Col)); c1 = Math.Max(a.Col, Math.Max(0, _focus.Col)); }
        return (Math.Clamp(r0, 0, _r.Rows.Length - 1), Math.Clamp(r1, 0, _r.Rows.Length - 1), c0, Math.Min(c1, _r.Columns.Length - 1));
    }

    private bool Contains(int row, int col) =>
        Bounds() is { } b && row >= b.R0 && row <= b.R1 && (col == -1 || (col >= b.C0 && col <= b.C1));

    private void SelectAll()
    {
        if (_r.Rows.Length == 0) return;
        _anchor = (0, -1);
        _focus = (_r.Rows.Length - 1, -1);
        RepaintAll();
    }

    private void RepaintAll()
    {
        foreach (var (i, p) in _realized) Paint(i, p);
    }

    private void Paint(int i, StackPanel p)
    {
        var b = Bounds();
        var inRows = b is { } x && i >= x.R0 && i <= x.R1;
        for (var k = 1; k < p.Children.Count; k++)
            if (p.Children[k] is Border cell)
                cell.Background = inRows && k - 1 >= b!.Value.C0 && k - 1 <= b.Value.C1 ? _selBrush : null;
        if (p.Children.Count > 0 && p.Children[0] is Border num)
            num.Background = inRows ? Theme.Brush(Theme.Accent, 0.12) : null;
    }

    /// <summary>Salin blok sebagai teks bertab (baris dipisah baris baru), format yang dipahami Excel/Sheets.</summary>
    private void CopySelection(bool withHeader)
    {
        if (Bounds() is not { } b) return;
        var sb = new StringBuilder();
        if (withHeader)
            sb.Append(string.Join('\t', Enumerable.Range(b.C0, b.C1 - b.C0 + 1).Select(c => Field(_r.Columns[c])))).Append("\r\n");
        for (var i = b.R0; i <= b.R1; i++)
        {
            var row = _r.Rows[i];
            for (var c = b.C0; c <= b.C1; c++)
            {
                if (c > b.C0) sb.Append('\t');
                if (c < row.Length && row[c] is { } v) sb.Append(Field(v));
            }
            if (i < b.R1) sb.Append("\r\n");
        }
        // Satu sel tanpa judul: salin apa adanya
        var text = !withHeader && b.R0 == b.R1 && b.C0 == b.C1 ? (_r.Rows[b.R0].Length > b.C0 ? _r.Rows[b.R0][b.C0] ?? "" : "") : sb.ToString();
        Ui.CopyText(text);
        var rows = b.R1 - b.R0 + 1;
        var cols = b.C1 - b.C0 + 1;
        Toast(rows * cols == 1 ? L.T("Disalin: {}", text.Length > 40 ? text[..40] + "…" : text) : L.T("Disalin {} baris × {} kolom", rows, cols));
    }

    private static string Field(string v) =>
        v.IndexOfAny(['\t', '\n', '\r', '"']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    private int _toastStamp;

    private void Toast(string text)
    {
        _copied.Child = Ui.Text(text, 12);
        _copied.Visibility = Visibility.Visible;
        Ui.StaggerIn(_copied, 0);
        var stamp = ++_toastStamp;
        _ = System.Threading.Tasks.Task.Delay(1400).ContinueWith(_ => _copied.DispatcherQueue.TryEnqueue(() => { if (stamp == _toastStamp) _copied.Visibility = Visibility.Collapsed; }));
    }

    private static Border Cell(string text, double width, Brush fg, FontWeight? weight, bool right = false, bool mono = false, bool italic = false) => new()
    {
        Width = width,
        Background = null,
        Child = new TextBlock
        {
            Text = text, Padding = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
            Foreground = fg, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, FontFamily = mono ? Theme.MonoFont : new FontFamily("Segoe UI Variable Text"),
            FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal
        }
    };
}

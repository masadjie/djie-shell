using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DjieShell.Views;

/// <summary>
/// Docking dengan seret & lepas. Memakai pointer biasa (bukan DragDrop OLE) karena WebView2 tidak ikut
/// event DragOver XAML: penanda zona & bayangan digambar di lapisan atas, posisi dihitung dari tata letak workspace.
/// Sumber seret: tab sesi biasa, atau header panel. Target: tepi/tengah panel, terminal tab biasa yang tampil,
/// tab Workspace (masuk ke workspace itu), atau strip tab (panel keluar menjadi tab).
/// </summary>
internal sealed partial class ShellPage
{
    private const double DragThreshold = 8;

    private sealed class DragState
    {
        public required Guid SessionId;
        public required string Title;
        public TermWorkspace? FromWs;
        public WsPane? FromPane;
        public Point Start;
        public bool Active;
        public UIElement? Captured;
    }

    private enum DropKind { None, Pane, LooseTab, WorkspaceChip, TabStrip }

    private readonly record struct DropTarget(DropKind Kind, TermWorkspace? Ws = null, WsPane? Pane = null, DockZone Zone = DockZone.Center, Rect Hint = default);

    private readonly Canvas _dragLayer = new() { IsHitTestVisible = false };
    private readonly Dictionary<FrameworkElement, TermWorkspace> _wsChips = [];
    private DragState? _drag;
    private DropTarget _drop;
    private Border? _dropHint, _dragGhost;

    /// <summary>Jadikan elemen sumber seret. <paramref name="make"/> null = tidak bisa diseret saat ini.</summary>
    private void WireDrag(UIElement el, Func<DragState?> make)
    {
        el.AddHandler(PointerPressedEvent, new PointerEventHandler((s, e) =>
        {
            if (!e.GetCurrentPoint(el).Properties.IsLeftButtonPressed || _drag != null) return;
            // Tombol di dalam header (maksimalkan / tutup) bukan pegangan seret
            if (el is not ButtonBase && InsideButton(e.OriginalSource as DependencyObject, el)) return;
            if (make() is not { } d) return;
            d.Start = e.GetCurrentPoint(this).Position;
            _drag = d;
        }), true);
        el.AddHandler(PointerMovedEvent, new PointerEventHandler((s, e) =>
        {
            if (_drag is not { } d) return;
            var pt = e.GetCurrentPoint(this).Position;
            if (!d.Active)
            {
                if (Math.Abs(pt.X - d.Start.X) < DragThreshold && Math.Abs(pt.Y - d.Start.Y) < DragThreshold) return;
                if (!e.GetCurrentPoint(el).Properties.IsLeftButtonPressed) { _drag = null; return; }
                d.Active = true;
                // Tombol sudah menangkap pointer sendiri saat ditekan; elemen lain (header) ditangkap sekarang
                if (el is not ButtonBase && el.CapturePointer(e.Pointer)) d.Captured = el;
                BeginDragVisuals(d);
            }
            MoveGhost(pt);
            _drop = FindDrop(pt, d);
            ShowHint(_drop);
            e.Handled = true;
        }), true);
        el.AddHandler(PointerReleasedEvent, new PointerEventHandler((s, e) =>
        {
            if (_drag is not { } d) return;
            var drop = _drop;
            EndDrag(e.Pointer);
            if (d.Active) { e.Handled = true; ApplyDrop(d, drop); }
        }), true);
        el.AddHandler(PointerCaptureLostEvent, new PointerEventHandler((s, e) =>
        {
            // Tombol melepas tangkapan saat pointer dilepas; event Released sudah menangani drop
            if (_drag is { Active: true } && el is not ButtonBase) EndDrag(null);
        }), true);
    }

    private static bool InsideButton(DependencyObject? o, UIElement stop)
    {
        while (o != null && o != stop)
        {
            if (o is ButtonBase) return true;
            o = VisualTreeHelper.GetParent(o);
        }
        return false;
    }

    private void BeginDragVisuals(DragState d)
    {
        _dropHint = new Border
        {
            Background = Theme.Brush(Theme.Accent, 0.18), BorderBrush = Theme.AccentBrush, BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6), Visibility = Visibility.Collapsed,
        };
        _dragGhost = new Border
        {
            Background = Theme.Dark ? Theme.Brush("#1B222C", 0.96) : Theme.Brush("#FFFFFF", 0.97),
            BorderBrush = Theme.Brush(Theme.Accent, 0.8), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 6), Opacity = 0.95,
            Child = Ui.Row(7, Ui.Icon(G.Terminal, 11, Theme.AccentBrush), Ui.Text(d.Title, 12, FontWeights.SemiBold).With(t => { t.MaxWidth = 220; t.TextTrimming = TextTrimming.CharacterEllipsis; })),
        };
        _dragLayer.Children.Clear();
        _dragLayer.Children.Add(_dropHint);
        _dragLayer.Children.Add(_dragGhost);
    }

    private void MoveGhost(Point pt)
    {
        if (_dragGhost == null) return;
        Canvas.SetLeft(_dragGhost, pt.X + 14);
        Canvas.SetTop(_dragGhost, pt.Y + 12);
    }

    private void ShowHint(DropTarget t)
    {
        if (_dropHint == null) return;
        if (t.Kind == DropKind.None) { _dropHint.Visibility = Visibility.Collapsed; return; }
        _dropHint.Visibility = Visibility.Visible;
        Canvas.SetLeft(_dropHint, t.Hint.X);
        Canvas.SetTop(_dropHint, t.Hint.Y);
        _dropHint.Width = Math.Max(0, t.Hint.Width);
        _dropHint.Height = Math.Max(0, t.Hint.Height);
    }

    private void EndDrag(Pointer? pointer)
    {
        var d = _drag;
        _drag = null;
        _drop = default;
        if (d?.Captured is { } c && pointer != null) c.ReleasePointerCapture(pointer);
        _dragLayer.Children.Clear();
        _dropHint = _dragGhost = null;
    }

    private Rect BoundsOf(FrameworkElement e) => e.TransformToVisual(this).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));

    /// <summary>Target di bawah pointer (koordinat halaman ini) beserta kotak penanda.</summary>
    private DropTarget FindDrop(Point pt, DragState d)
    {
        // Tab workspace lain: masuk ke workspace itu (di samping panel yang fokus)
        foreach (var (chip, ws) in _wsChips)
        {
            if (chip.XamlRoot == null || d.FromWs == ws) continue;
            var b = BoundsOf(chip);
            if (b.Contains(pt)) return new DropTarget(DropKind.WorkspaceChip, ws, null, DockZone.Right, b);
        }
        // Strip tab: panel keluar menjadi tab biasa
        var strip = BoundsOf(_tabStrip);
        if (strip.Contains(pt))
            return d.FromPane != null ? new DropTarget(DropKind.TabStrip, Hint: strip) : default;

        if (_terminals.Visibility != Visibility.Visible) return default;
        var area = BoundsOf(_terminals);
        if (!area.Contains(pt)) return default;
        var toArea = this.TransformToVisual(_terminals);
        var local = toArea.TransformPoint(pt);

        if (_shownWs is { } shown && _layout != null)
        {
            foreach (var (pane, r) in _layout.Panes)
            {
                if (!r.Contains(local)) continue;
                if (pane == d.FromPane) return default;
                var zone = ZoneAt(r, local);
                // Tab yang dijatuhkan di tengah panel kosong = isi panel itu
                return new DropTarget(DropKind.Pane, shown, pane, zone, ToPage(ZoneRect(r, zone)));
            }
            return default;
        }
        // Terminal tab biasa yang tampil: jadikan workspace berisi tab itu + sesi yang diseret
        if (M.ActiveSession is { } host && host.Id != d.SessionId && M.WorkspaceOf(host.Id) == null)
        {
            var r = new Rect(0, 0, _terminals.ActualWidth, _terminals.ActualHeight);
            var zone = ZoneAt(r, local);
            if (zone == DockZone.Center) zone = DockZone.Right;
            return new DropTarget(DropKind.LooseTab, null, null, zone, ToPage(ZoneRect(r, zone)));
        }
        return default;
    }

    private Rect ToPage(Rect r) => _terminals.TransformToVisual(this).TransformBounds(r);

    /// <summary>Tepi terdekat bila pointer di 28 % pinggir panel, selain itu tengah.</summary>
    private static DockZone ZoneAt(Rect r, Point p)
    {
        double fx = (p.X - r.X) / Math.Max(1, r.Width), fy = (p.Y - r.Y) / Math.Max(1, r.Height);
        var edges = new (double D, DockZone Z)[] { (fx, DockZone.Left), (1 - fx, DockZone.Right), (fy, DockZone.Top), (1 - fy, DockZone.Bottom) };
        var near = edges.MinBy(x => x.D);
        return near.D < 0.28 ? near.Z : DockZone.Center;
    }

    private static Rect ZoneRect(Rect r, DockZone z) => z switch
    {
        DockZone.Left => new Rect(r.X, r.Y, r.Width / 2, r.Height),
        DockZone.Right => new Rect(r.X + r.Width / 2, r.Y, r.Width / 2, r.Height),
        DockZone.Top => new Rect(r.X, r.Y, r.Width, r.Height / 2),
        DockZone.Bottom => new Rect(r.X, r.Y + r.Height / 2, r.Width, r.Height / 2),
        _ => new Rect(r.X + 6, r.Y + 6, Math.Max(0, r.Width - 12), Math.Max(0, r.Height - 12)),
    };

    private void ApplyDrop(DragState d, DropTarget t)
    {
        switch (t.Kind)
        {
            case DropKind.Pane: M.Dock(d.SessionId, t.Ws!, t.Pane, t.Zone); break;
            case DropKind.WorkspaceChip: M.Dock(d.SessionId, t.Ws!, null, DockZone.Right); break;
            case DropKind.LooseTab when M.ActiveSession is { } host: M.DockIntoTab(host, d.SessionId, t.Zone); break;
            case DropKind.TabStrip when d.FromWs != null && d.FromPane != null: M.DetachPane(d.FromWs, d.FromPane); break;
        }
    }
}

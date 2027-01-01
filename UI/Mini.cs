using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Hibiki.Core;

namespace Hibiki.UI;

/// <summary>Petit lecteur toujours visible, à poser dans un coin de l'écran.</summary>
public sealed class Mini : Window
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    readonly MainWindow _w; readonly Border _bg = new(), _art = new() { Width = 72, Height = 72, CornerRadius = new(13), Cursor = Cursors.Hand }; readonly TextBlock _t = Ui.Text("", 14, "Ink", FontWeights.SemiBold), _a = Ui.Text("", 12.5, "Ink2"); readonly Button _play; readonly ScaleTransform _bar = new(0, 1); string? _shown;
    public Grid Root { get; } = new();

    public Mini(MainWindow w, bool test)
    {
        _w = w; var p = w.Player; Width = 372; Height = 100; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = true; Title = "Hibiki"; Icon = w.Icon; Background = Ui.Frozen("#07040F"); Foreground = Ui.Res<Brush>("Ink"); FontFamily = Ui.Res<FontFamily>("Font"); UseLayoutRounding = true; TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        foreach (var k in new[] { "Accent", "AccentSoft", "AccentGrad" }) Resources[k] = w.Resources[k];
        var area = SystemParameters.WorkArea; Left = test ? -6000 : area.Right - Width - 18; Top = area.Bottom - Height - 18; WindowStartupLocation = WindowStartupLocation.Manual; ShowActivated = !test;
        Root.Children.Add(_bg); Root.Children.Add(new Border { Background = Ui.Frozen("#6007040F") }); Images.SetPx(_art, 300); _art.HorizontalAlignment = HorizontalAlignment.Left; _art.Margin = new(14, 0, 0, 0); RenderOptions.SetBitmapScalingMode(_art, BitmapScalingMode.HighQuality); _art.ToolTip = "Revenir à Hibiki"; _art.MouseLeftButtonUp += (_, _) => Close(); Root.Children.Add(_art);
        var s = new StackPanel { Margin = new(100, 13, 42, 0) }; s.Children.Add(_t); s.Children.Add(_a); var c = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(-8, 4, 0, 0) }; c.Children.Add(Ui.IconButton(Ico.Prev, "Précédent", p.Previous, 32, 13)); _play = new Button { Style = Ui.Res<Style>("RoundPlay"), Width = 34, Height = 34, FontSize = 13, Margin = new(5, 0, 5, 0) }; _play.Click += (_, _) => p.Toggle(); c.Children.Add(_play); c.Children.Add(Ui.IconButton(Ico.Next, "Suivant", p.Next, 32, 13)); s.Children.Add(c); Root.Children.Add(s);
        var x = Ui.IconButton(Ico.Cancel, "Revenir à Hibiki", Close, 30, 10); x.HorizontalAlignment = HorizontalAlignment.Right; x.VerticalAlignment = VerticalAlignment.Top; x.Margin = new(0, 7, 7, 0); Root.Children.Add(x);
        var bar = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, RenderTransform = _bar }; bar.SetResourceReference(Border.BackgroundProperty, "AccentGrad"); Root.Children.Add(bar); Content = Root;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource != _art) DragMove(); }; PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) { p.Toggle(); e.Handled = true; } else if (e.Key == Key.Escape) Close(); }; MouseWheel += (_, e) => w.ChangeVolume(Math.Sign(e.Delta) * .04);
        SourceInitialized += (_, _) => { int round = 2; _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4); };
        p.TrackChanged += Paint; p.StateChanged += Paint; Closed += (_, _) => { p.TrackChanged -= Paint; p.StateChanged -= Paint; }; Paint();
    }
    public void Leave() { try { Close(); } catch (InvalidOperationException) { } }
    public void Progress(double p, double d) => _bar.ScaleX = d > 0 ? Math.Clamp(p / d, 0, 1) : 0;

    async void Paint()
    {
        var p = _w.Player; _play.Content = p.WantPlay ? Ico.Pause : Ico.Play; System.Windows.Automation.AutomationProperties.SetName(_play, p.WantPlay ? "Pause" : "Lecture"); Progress(p.Position, p.Duration); if (p.Current is not { } t || t.Id == _shown) return;
        _shown = t.Id; _t.Text = t.Title; _a.Text = t.Artist; Images.SetSrc(_art, t.Thumb); Ui.Pop(_art, .86); var m = await Images.MoodOf(t.Thumb); if (_shown == t.Id) _bg.Background = new ImageBrush(m.Blur) { Stretch = Stretch.UniformToFill };
    }
}

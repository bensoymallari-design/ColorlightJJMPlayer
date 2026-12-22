using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ColorlightJJMPlayer.Core;

namespace ColorlightJJMPlayer;

public partial class MainWindow : Window
{
    private readonly PlayerEngine _engine = new();
    private readonly DispatcherTimer _timer;
    private WriteableBitmap? _preview;
    private bool _syncingLayout;

    public MainWindow()
    {
        InitializeComponent();
        LoadInterfaces();
        BrightnessSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty)
                BrightnessLabel.Text = $"Brightness {(int)BrightnessSlider.Value}";
        };
        BrightnessSlider.PointerReleased += (_, _) => Run(() =>
        {
            ApplySettings();
            _engine.Configure(brightness: (int)BrightnessSlider.Value);
        });
        FpsBox.SelectionChanged += (_, _) => Run(() =>
        {
            var fpsText = (FpsBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "20";
            _engine.Configure(fps: int.Parse(fpsText));
        });
        DuplicateBox.IsCheckedChanged += (_, _) => Run(() => _engine.Configure(duplicate: DuplicateBox.IsChecked == true));
        ColorBox.SelectionChanged += (_, _) => Run(() =>
        {
            var color = (ColorBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RGB";
            _engine.Configure(colorOrder: color);
        });
        FitBox.SelectionChanged += (_, _) => Run(() => _engine.SetFit(SelectedFit()));
        WidthBox.ValueChanged += (_, _) => Run(ApplySettings);
        HeightBox.ValueChanged += (_, _) => Run(ApplySettings);
        SnapBox.IsCheckedChanged += (_, _) => PreviewSurface.SnapEnabled = SnapBox.IsChecked == true;
        PreviewSurface.SnapEnabled = true;
        PreviewSurface.LayoutChanged += layout => Run(() =>
        {
            _engine.SetMediaLayout(layout);
            SyncLayoutBoxes();
        });
        MediaXBox.ValueChanged += (_, _) => ApplyLayoutBoxes();
        MediaYBox.ValueChanged += (_, _) => ApplyLayoutBoxes();
        MediaWidthBox.ValueChanged += (_, _) => ApplyLayoutBoxes();
        MediaHeightBox.ValueChanged += (_, _) => ApplyLayoutBoxes();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => RefreshView();
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _engine.Dispose();
        };
        RefreshView();
    }

    private void LoadInterfaces()
    {
        InterfaceBox.Items.Clear();
        foreach (var item in FrameTransport.ListInterfaces())
            InterfaceBox.Items.Add(item);
        InterfaceBox.DisplayMemberBinding = new Avalonia.Data.Binding("Label");
        if (InterfaceBox.ItemCount > 0)
            InterfaceBox.SelectedIndex = 0;
    }

    private void OnRefreshPorts(object? sender, RoutedEventArgs e) => LoadInterfaces();

    private void OnDiscover(object? sender, RoutedEventArgs e) => Run(() =>
    {
        ApplySettings();
        var iface = InterfaceBox.SelectedItem as InterfaceInfo;
        _engine.Discover(iface?.Name ?? "", simulate: false);
        ShowDiscoveredSize();
    });

    private void OnPractice(object? sender, RoutedEventArgs e) => Run(() =>
    {
        ApplySettings();
        _engine.Discover("", simulate: true);
        ShowDiscoveredSize();
    });

    private void OnPattern(object? sender, RoutedEventArgs e) => Run(() =>
    {
        ApplySettings();
        if (sender is Button { Tag: string name })
            _engine.ShowPattern(name);
    });

    private async void OnOpenImage(object? sender, RoutedEventArgs e)
    {
        var path = await PickFile("Images", ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp"]);
        if (path is null)
            return;
        Run(() =>
        {
            ApplySettings();
            _engine.ShowImage(path, SelectedFit());
        });
    }

    private async void OnOpenVideo(object? sender, RoutedEventArgs e)
    {
        var path = await PickFile("Videos", ["*.mp4", "*.mov", "*.mkv", "*.avi", "*.webm"]);
        if (path is null)
            return;
        Run(() =>
        {
            ApplySettings();
            _engine.ShowVideo(path, LoopBox.IsChecked == true, SelectedFit());
        });
    }

    private void OnBlank(object? sender, RoutedEventArgs e) => Run(() => _engine.Blank());

    private void OnStop(object? sender, RoutedEventArgs e) => Run(() => _engine.StopOutput());

    private void ShowDiscoveredSize()
    {
        if (_engine.Cards.Count == 0)
            return;
        WidthBox.Value = _engine.Width;
        HeightBox.Value = _engine.Height;
    }

    private void ApplySettings()
    {
        var color = (ColorBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RGB";
        var fpsText = (FpsBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "20";
        _engine.Configure(
            width: (int)(WidthBox.Value ?? 128),
            height: (int)(HeightBox.Value ?? 64),
            brightness: (int)BrightnessSlider.Value,
            colorOrder: color,
            fps: int.Parse(fpsText),
            duplicate: DuplicateBox.IsChecked == true);
    }

    private string SelectedFit() => (FitBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "contain";

    private async Task<string?> PickFile(string title, string[] patterns)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(title) { Patterns = patterns }
            ]
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private void Run(Action action)
    {
        try
        {
            ErrorText.Text = "";
            action();
            RefreshView();
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
        }
    }

    private void RefreshView()
    {
        StatusText.Text = _engine.Simulating
            ? "Practice mode"
            : _engine.Cards.Count > 0
                ? (_engine.Sending ? "Sending to card" : "Card found")
                : _engine.Sending ? "Sending, no card answered"
                : _engine.Connected ? "No card answered" : "Not connected";
        SourceText.Text = _engine.Source;
        var rate = _engine.MeasuredFps > 0 ? _engine.MeasuredFps : _engine.Fps;
        FrameMeta.Text = $"{_engine.Width} × {_engine.Height} · {_engine.FramesSent} frames sent · {rate} fps · {_engine.LastSendMs} ms/frame";
        CardList.Text = _engine.Cards.Count == 0
            ? (_engine.Connected ? "No receiving card answered on this port." : "")
            : string.Join(Environment.NewLine, _engine.Cards.Select(card => card.Label));
        if (!string.IsNullOrWhiteSpace(_engine.LastError))
            ErrorText.Text = _engine.LastError;
        if (!LayoutBoxFocused())
            SyncLayoutBoxes();
        else
            SyncPreviewLayout();
        UpdatePreview();
    }

    private bool LayoutBoxFocused() =>
        MediaXBox.IsFocused || MediaYBox.IsFocused || MediaWidthBox.IsFocused || MediaHeightBox.IsFocused;

    private void SyncPreviewLayout()
    {
        PreviewSurface.Interactive = _engine.CanEditLayout;
        PreviewSurface.SnapEnabled = SnapBox.IsChecked == true;
        PreviewSurface.PanelWidth = _engine.Width;
        PreviewSurface.PanelHeight = _engine.Height;
        PreviewSurface.Layout = _engine.MediaLayout;
    }

    private void ApplyLayoutBoxes()
    {
        if (_syncingLayout || !_engine.CanEditLayout)
            return;
        Run(() =>
        {
            _engine.SetMediaLayout(new PanelRect(
                (int)(MediaXBox.Value ?? 0),
                (int)(MediaYBox.Value ?? 0),
                (int)(MediaWidthBox.Value ?? 1),
                (int)(MediaHeightBox.Value ?? 1)));
            SyncLayoutBoxes();
        });
    }

    private void SyncLayoutBoxes()
    {
        var editable = _engine.CanEditLayout;
        var layout = _engine.MediaLayout;
        _syncingLayout = true;
        MediaXBox.IsEnabled = editable;
        MediaYBox.IsEnabled = editable;
        MediaWidthBox.IsEnabled = editable;
        MediaHeightBox.IsEnabled = editable;
        MediaXBox.Maximum = Math.Max(0, _engine.Width - 1);
        MediaYBox.Maximum = Math.Max(0, _engine.Height - 1);
        MediaWidthBox.Maximum = _engine.Width;
        MediaHeightBox.Maximum = _engine.Height;
        MediaXBox.Value = layout.X;
        MediaYBox.Value = layout.Y;
        MediaWidthBox.Value = layout.Width;
        MediaHeightBox.Value = layout.Height;
        _syncingLayout = false;
        PreviewSurface.Interactive = editable;
        PreviewSurface.SnapEnabled = SnapBox.IsChecked == true;
        PreviewSurface.PanelWidth = _engine.Width;
        PreviewSurface.PanelHeight = _engine.Height;
        PreviewSurface.Layout = layout;
        LayoutHint.Text = editable
            ? $"Picture {layout.Width} × {layout.Height} at {layout.X},{layout.Y}. Drag to move, drag a handle to resize, hold Shift to keep the shape. Edges and the center snap."
            : "Drag a side edge to resize this preview. Open an image or video, then drag it to move and drag a handle to resize.";
    }

    private void UpdatePreview()
    {
        var width = _engine.Width;
        var height = _engine.Height;
        var rgb = _engine.CopyFrame();
        if (_preview is null || _preview.PixelSize.Width != width || _preview.PixelSize.Height != height)
        {
            _preview?.Dispose();
            _preview = new WriteableBitmap(new Avalonia.PixelSize(width, height), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            PreviewSurface.Frame = _preview;
        }

        using var buffer = _preview.Lock();
        unsafe
        {
            var dest = (byte*)buffer.Address;
            for (var y = 0; y < height; y++)
            {
                var row = dest + y * buffer.RowBytes;
                for (var x = 0; x < width; x++)
                {
                    var src = (y * width + x) * 3;
                    var dst = x * 4;
                    row[dst] = rgb[src + 2];
                    row[dst + 1] = rgb[src + 1];
                    row[dst + 2] = rgb[src];
                    row[dst + 3] = 255;
                }
            }
        }

        PreviewSurface.Frame = _preview;
        PreviewSurface.InvalidateVisual();
    }
}

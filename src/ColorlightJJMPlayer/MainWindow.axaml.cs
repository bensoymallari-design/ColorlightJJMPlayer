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
    private bool _syncingCards;
    private bool _syncingSize;
    private bool _syncingConnection;
    private bool _syncingRepeat;
    private string _cardMapSignature = "";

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
        RepeatBox.SelectionChanged += (_, _) =>
        {
            if (_syncingRepeat)
                return;
            Run(() => _engine.Configure(repeat: SelectedRepeat()));
        };
        ColorBox.SelectionChanged += (_, _) => Run(() =>
        {
            var color = (ColorBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RGB";
            _engine.Configure(colorOrder: color);
        });
        FitBox.SelectionChanged += (_, _) => Run(() => _engine.SetFit(SelectedFit()));
        WidthBox.ValueChanged += (_, _) => { if (!_syncingSize) Run(ApplySettings); };
        HeightBox.ValueChanged += (_, _) => { if (!_syncingSize) Run(ApplySettings); };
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
        CardsAcrossBox.ValueChanged += (_, _) => ApplyConnection();
        ConnectionBox.SelectionChanged += (_, _) => ApplyConnection();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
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
        SyncRepeatBox();
        ResetConnectionControls();
        RebuildCardMap();
    });

    private void OnPractice(object? sender, RoutedEventArgs e) => Run(() =>
    {
        ApplySettings();
        _engine.Discover("", simulate: true);
        ShowDiscoveredSize();
        SyncRepeatBox();
        ResetConnectionControls();
        RebuildCardMap();
    });

    private void OnPracticeWall(object? sender, RoutedEventArgs e) => Run(() =>
    {
        ApplySettings();
        _engine.Discover("", simulate: true, practiceCards: 4);
        _syncingConnection = true;
        CardsAcrossBox.Maximum = 4;
        CardsAcrossBox.Value = 2;
        ConnectionBox.SelectedIndex = 4;
        _syncingConnection = false;
        _engine.ArrangeCards("snake", 2);
        ShowDiscoveredSize();
        SyncRepeatBox();
        RebuildCardMap();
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

    private void OnApplyMapping(object? sender, RoutedEventArgs e) => Run(() =>
    {
        _engine.ApplyCardMapping();
        ShowDiscoveredSize();
        RebuildCardMap();
    });

    private void OnBlank(object? sender, RoutedEventArgs e) => Run(() => _engine.Blank());

    private void OnStop(object? sender, RoutedEventArgs e) => Run(() => _engine.StopOutput());

    private PacketRepeat SelectedRepeat() => (RepeatBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() switch
    {
        "sync" => PacketRepeat.Sync,
        "all" => PacketRepeat.All,
        _ => PacketRepeat.Off
    };

    private void SyncRepeatBox()
    {
        _syncingRepeat = true;
        RepeatBox.SelectedIndex = _engine.Repeat switch
        {
            PacketRepeat.Sync => 1,
            PacketRepeat.All => 2,
            _ => 0
        };
        _syncingRepeat = false;
    }

    private void ShowDiscoveredSize()
    {
        if (_engine.Cards.Count == 0)
            return;
        _syncingSize = true;
        WidthBox.Value = _engine.Width;
        HeightBox.Value = _engine.Height;
        _syncingSize = false;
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
            repeat: SelectedRepeat());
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
        PreviewSurface.Cards = _engine.MappingApplied ? _engine.Placements : [];
        CardMapSurface.Cards = _engine.Placements;
        if (!CardMapFocused())
            SyncCardMapText();
        if (!string.IsNullOrWhiteSpace(_engine.LastError))
            ErrorText.Text = _engine.LastError;
        if (!LayoutBoxFocused())
            SyncLayoutBoxes();
        else
            SyncPreviewLayout();
        UpdatePreview();
    }

    private bool CardMapFocused() =>
        CardMapPanel.Children.OfType<StackPanel>().SelectMany(block => block.Children.OfType<Grid>()).SelectMany(row => row.Children.OfType<NumericUpDown>()).Any(box => box.IsFocused);

    private void RebuildCardMap()
    {
        var placements = _engine.Placements;
        var signature = string.Join("|", placements.Select(card => $"{card.Index}:{card.Width}x{card.Height}:{card.X},{card.Y}"));
        if (signature == _cardMapSignature && CardMapPanel.Children.Count == placements.Count && placements.Count > 0)
        {
            SyncCardMapText();
            return;
        }

        _cardMapSignature = signature;
        _syncingCards = true;
        CardMapPanel.Children.Clear();
        foreach (var card in placements)
        {
            var block = new StackPanel { Spacing = 4 };
            block.Children.Add(new TextBlock
            {
                Text = $"Card {card.Index} · {card.Width}×{card.Height}",
                Foreground = Avalonia.Media.Brush.Parse("#9AABBD")
            });
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"), ColumnSpacing = 6 };
            var xBox = new NumericUpDown { Minimum = 0, Maximum = 2048, Value = card.X, Tag = card.Index };
            var yBox = new NumericUpDown { Minimum = 0, Maximum = 2048, Value = card.Y, Tag = card.Index };
            xBox.ValueChanged += (_, _) => ApplyCardBoxes(card.Index, xBox, yBox);
            yBox.ValueChanged += (_, _) => ApplyCardBoxes(card.Index, xBox, yBox);
            var xLabel = new TextBlock { Text = "X", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = Avalonia.Media.Brush.Parse("#9AABBD") };
            var yLabel = new TextBlock { Text = "Y", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = Avalonia.Media.Brush.Parse("#9AABBD") };
            Grid.SetColumn(xBox, 1);
            Grid.SetColumn(yLabel, 2);
            Grid.SetColumn(yBox, 3);
            row.Children.Add(xLabel);
            row.Children.Add(xBox);
            row.Children.Add(yLabel);
            row.Children.Add(yBox);
            block.Children.Add(row);
            CardMapPanel.Children.Add(block);
        }
        _syncingCards = false;
        CardMapSurface.Cards = placements;
        SyncCardMapText();
    }

    private void ApplyCardBoxes(int index, NumericUpDown xBox, NumericUpDown yBox)
    {
        if (_syncingCards)
            return;
        Run(() =>
        {
            _engine.SetCardPosition(index, (int)(xBox.Value ?? 0), (int)(yBox.Value ?? 0));
            _cardMapSignature = "";
            CardMapSurface.Cards = _engine.Placements;
            SyncCardMapText();
        });
    }

    private void ResetConnectionControls()
    {
        var count = Math.Max(1, _engine.Placements.Count);
        _syncingConnection = true;
        CardsAcrossBox.Maximum = count;
        CardsAcrossBox.Value = count;
        ConnectionBox.SelectedIndex = 0;
        _syncingConnection = false;
    }

    private void ApplyConnection()
    {
        if (_syncingConnection || _engine.Placements.Count == 0)
            return;
        Run(() =>
        {
            var pattern = (ConnectionBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "left-right";
            var across = (int)(CardsAcrossBox.Value ?? 1);
            _engine.ArrangeCards(pattern, across);
            RebuildCardMap();
        });
    }

    private void SyncCardMapText()
    {
        var placements = _engine.Placements;
        if (placements.Count == 0)
        {
            WallSizeText.Text = "";
            CardMapSurface.Cards = [];
            return;
        }

        var (width, height) = WallMap.Size(placements);
        var state = _engine.MappingApplied ? "Positions applied." : "Positions not applied yet.";
        WallSizeText.Text = $"Wall {width} × {height}. {state}";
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
        PreviewSurface.Cards = _engine.MappingApplied ? _engine.Placements : [];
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

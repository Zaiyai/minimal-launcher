using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Path = System.IO.Path;

namespace MinimalLauncher;

public partial class MainPage
{
    private const string WallpaperKey = "wallpaper";
    private double _wallpaperDim = LauncherSettings.WallpaperDim;
    private string _wallpaperId = Preferences.Default.Get(WallpaperKey, "ink");   // "ink", another preset id, or "photo:<file>"
    private bool _dimSyncing;
    private readonly List<(string Id, Border Card, Border Check)> _wpCards = new();

    private sealed record Preset(string Id, string Name, string Group, Brush Brush, Color Base);

    private static LinearGradientBrush Gradient(Point from, Point to, params (string Color, float At)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var s in stops)
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(s.Color), s.At));
        return brush;
    }

    private static Preset Solid(string id, string name, string hex) =>
        new(id, name, "Colors", new SolidColorBrush(Color.FromArgb(hex)), Color.FromArgb(hex));

    private static readonly Preset[] Presets =
    {
        Solid("ink", "Ink", "#0A0A0B"),
        Solid("slate", "Slate", "#1E2530"),
        Solid("deepsea", "Deep Sea", "#0B2540"),
        Solid("forest", "Forest", "#12241B"),
        Solid("wine", "Wine", "#2A1220"),
        new("mist", "Mist", "Gradients",
            Gradient(new Point(0.5, 0), new Point(0.5, 1), ("#2A2A30", 0f), ("#0A0A0B", 1f)), Color.FromArgb("#0A0A0B")),
        new("aurora", "Aurora", "Gradients",
            Gradient(new Point(0, 0), new Point(1, 1), ("#0F5A4A", 0f), ("#2E2466", 0.55f), ("#0A0A0B", 1f)), Color.FromArgb("#0A0A0B")),
    };

    private static string WallpaperDir => Path.Combine(FileSystem.AppDataDirectory, "wallpapers");

    private static IEnumerable<string> UserWallpapers() =>
        Directory.Exists(WallpaperDir)
            ? Directory.GetFiles(WallpaperDir).OrderBy(File.GetLastWriteTimeUtc).Select(f => Path.GetFileName(f)!)
            : Enumerable.Empty<string>();

    // Colour used for the window behind the page (status / navigation bar strips).
    private bool _choosing;   // wallpaper sheet open: preview undimmed
    private bool _dimming;    // slider touched this visit: preview dimmed

    private double EffectiveDim => _wallpaperId == "ink" || (_choosing && !_dimming) ? 0 : _wallpaperDim;

    // Colour used for the window behind the page (status / navigation bar strips).
    private Color WindowBaseColor() =>
        _wallpaperId != "ink" && Presets.FirstOrDefault(p => p.Id == _wallpaperId) is { } p
            ? Darken(p.Base, EffectiveDim)
            : ThemeColors[Math.Clamp(LauncherSettings.Theme, 0, ThemeColors.Length - 1)];

    private static Color Darken(Color c, double amount) =>
        new((float)(c.Red * (1 - amount)), (float)(c.Green * (1 - amount)), (float)(c.Blue * (1 - amount)));

    private void ApplyDim(bool animate = false)
    {
        WallpaperDim.CancelAnimations();
        if (animate && !LauncherSettings.ReduceMotion)
            _ = WallpaperDim.FadeToAsync(EffectiveDim, 250);
        else
            WallpaperDim.Opacity = EffectiveDim;
    }

    private void EndWallpaperPreview()
    {
        _choosing = false;
        LauncherSettings.WallpaperDim = _wallpaperDim;
        ApplyDim(animate: true);
        ApplyWindowBackground();
    }

    // Ink shows the Theme colour; everything else paints the layer.
    private void ApplyWallpaper(bool animate = false)
    {
        WallpaperLayer.Background = null;
        WallpaperImage.Source = null;
        WallpaperImage.IsVisible = false;


        if (_wallpaperId.StartsWith("photo:"))
        {
            var path = Path.Combine(WallpaperDir, _wallpaperId[6..]);
            if (File.Exists(path))
            {
                WallpaperImage.Source = ImageSource.FromFile(path);
                WallpaperImage.Source = ImageSource.FromStream(() => File.OpenRead(path));
                WallpaperImage.IsVisible = true;
            }
            else
            {
                _wallpaperId = "ink";   // the photo was removed
            }
        }
        else if (_wallpaperId != "ink" && Presets.FirstOrDefault(p => p.Id == _wallpaperId) is { } preset)
        {
            WallpaperLayer.Background = preset.Brush;
        }

        ApplyDim();

        WallpaperLayer.CancelAnimations();
        if (animate && !LauncherSettings.ReduceMotion)
        {
            WallpaperLayer.Opacity = 0.3;
            _ = WallpaperLayer.FadeToAsync(1, 220);
        }
        else
        {
            WallpaperLayer.Opacity = 1;
        }

        ApplyWindowBackground();
    }

    // ------------------------------------------------------------------
    // Sheet
    // ------------------------------------------------------------------
    private void PrepareWallpaper()
    {
        _choosing = true;
        _dimming = false;
        ApplyDim();
        BuildWallpaperList();

        _dimSyncing = true;
        WallpaperDimSlider.Value = _wallpaperDim;
        WallpaperDimSlider.MinimumTrackColor = Accent;
        DimValueLabel.Text = $"{_wallpaperDim * 100:0}%";
        _dimSyncing = false;

        _ = WallpaperScroll.ScrollToAsync(0, 0, false);
    }

    private void OnWallpaperDone(object? sender, EventArgs e) => CloseOverlays();
    private void OnWallpaperScrimTapped(object? sender, TappedEventArgs e) => CloseOverlays();
    private void OnWallpaperPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(WallpaperSheet, WallpaperScrim, e, () => CloseOverlays());

    private void OnDimChanged(object? sender, ValueChangedEventArgs e)
    {
        DimValueLabel.Text = $"{e.NewValue * 100:0}%";
        if (_dimSyncing)
            return;

        _wallpaperDim = e.NewValue;
        _dimming = true;
        ApplyDim();   // live preview
    }

    private void OnDimDragCompleted(object? sender, EventArgs e)
    {
        LauncherSettings.WallpaperDim = _wallpaperDim;
        ApplyWindowBackground();
    }

    // ------------------------------------------------------------------
    // Cards
    // ------------------------------------------------------------------
    private void BuildWallpaperList()
    {
        WallpaperList.Children.Clear();
        _wpCards.Clear();

        foreach (var group in Presets.GroupBy(p => p.Group))
        {
            WallpaperList.Add(WpHeader(group.Key));
            var wrap = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
            foreach (var p in group)
                wrap.Add(WpCard(p.Id, p.Name, p.Brush, null, null));
            WallpaperList.Add(wrap);
        }

        WallpaperList.Add(WpHeader("Yours"));
        var yours = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
        yours.Add(WpAddCard());
        foreach (var file in UserWallpapers())
        {
            var name = file;
            yours.Add(WpCard("photo:" + name, string.Empty, null,
                Path.Combine(WallpaperDir, name), () => DeleteWallpaperPhoto(name)));
        }
        WallpaperList.Add(yours);

        PaintWallpaperSelection();
    }

    private static View WpHeader(string title)
    {
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 12,
            Margin = new Thickness(0, 14, 0, 10)
        };
        header.Add(Mono(title, 12, "#8A8A8A"), 0, 0);
        header.Add(new BoxView
        {
            HeightRequest = 1,
            Color = Color.FromArgb("#2C2C2E"),
            VerticalOptions = LayoutOptions.Center
        }, 1, 0);
        return header;
    }

    private View WpCard(string id, string label, Brush? background, string? photoPath, Action? onDelete)
    {
        var check = new Border
        {
            WidthRequest = 22,
            HeightRequest = 22,
            Padding = 0,
            BackgroundColor = Colors.White,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 8, 8, 0),
            IsVisible = false,
            Content = new Label
            {
                Text = "✓",
                TextColor = Colors.Black,
                FontFamily = LauncherSettings.FontFamily,
                FontSize = 12,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        };


        var inner = new Grid();
        if (photoPath is not null)
            inner.Add(new Image { Source = ImageSource.FromFile(photoPath), Aspect = Aspect.AspectFill });

        var caption = Mono(label.ToUpperInvariant(), 9, bold: true);
        caption.HorizontalOptions = LayoutOptions.Start;
        caption.VerticalOptions = LayoutOptions.End;
        caption.Margin = new Thickness(10, 0, 0, 10);
        inner.Add(caption);
        inner.Add(check);
        inner.Add(new Image { Source = ImageSource.FromStream(() => File.OpenRead(photoPath)), Aspect = Aspect.AspectFill });

        if (onDelete is not null)
        {
            var remove = new Border
            {
                WidthRequest = 22,
                HeightRequest = 22,
                Padding = 0,
                BackgroundColor = Color.FromArgb("#99000000"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 11 },
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                Margin = new Thickness(8, 8, 0, 0),
                Content = new Label
                {
                    Text = "×",
                    TextColor = Colors.White,
                    FontFamily = LauncherSettings.FontFamily,
                    FontSize = 14,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center
                }
            };
            remove.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(onDelete) });
            inner.Add(remove);
        }

        var card = new Border
        {
            WidthRequest = 92,
            HeightRequest = 150,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = 0,
            Background = background ?? new SolidColorBrush(Color.FromArgb("#1C1C1E")),
            StrokeThickness = 1,
            Stroke = new SolidColorBrush(Color.FromArgb("#2C2C2E")),
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = inner
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => SelectWallpaper(id)) });

        _wpCards.Add((id, card, check));
        return card;
    }

    private View WpAddCard()
    {
        var plus = Mono("+", 26, "#8A8A8A");
        plus.HorizontalOptions = LayoutOptions.Center;
        var caption = Mono("PHOTO", 9, "#8A8A8A");
        caption.HorizontalOptions = LayoutOptions.Center;

        var card = new Border
        {
            WidthRequest = 92,
            HeightRequest = 150,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = 0,
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeThickness = 1,
            Stroke = new SolidColorBrush(Color.FromArgb("#3A3A3C")),
            StrokeDashArray = new DoubleCollection { 3, 3 },
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children = { plus, caption }
            }
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(AddWallpaperPhoto) });
        return card;
    }

    private void PaintWallpaperSelection()
    {
        foreach (var (id, card, check) in _wpCards)
        {
            var on = id == _wallpaperId;
            card.Stroke = new SolidColorBrush(on ? Colors.White : Color.FromArgb("#2C2C2E"));
            card.StrokeThickness = on ? 2 : 1;
            check.IsVisible = on;
        }

        WallpaperName.Text = _wallpaperId.StartsWith("photo:")
            ? "Photo"
            : Presets.FirstOrDefault(p => p.Id == _wallpaperId)?.Name ?? "Ink";
    }

    private void SelectWallpaper(string id)
    {
        Tick();
        _wallpaperId = id;
        Preferences.Default.Set(WallpaperKey, id);
        ApplyWallpaper(animate: true);
        PaintWallpaperSelection();
    }

    // ------------------------------------------------------------------
    // Your photos
    // ------------------------------------------------------------------
    private async void AddWallpaperPhoto()
    {
        try
        {
            var picked = await MediaPicker.Default.PickPhotoAsync();
            if (picked is null)
                return;

            Directory.CreateDirectory(WallpaperDir);
            var ext = Path.GetExtension(picked.FileName);
            var name = $"{Guid.NewGuid():N}{(string.IsNullOrEmpty(ext) ? ".jpg" : ext)}";

            await using (var src = await picked.OpenReadAsync())
            await using (var dst = File.Create(Path.Combine(WallpaperDir, name)))
                await src.CopyToAsync(dst);

            BuildWallpaperList();
            SelectWallpaper("photo:" + name);
        }
        catch { }
    }

    private void DeleteWallpaperPhoto(string name)
    {
        try { File.Delete(Path.Combine(WallpaperDir, name)); } catch { }

        if (_wallpaperId == "photo:" + name)
        {
            _wallpaperId = "ink";
            Preferences.Default.Set(WallpaperKey, _wallpaperId);
            ApplyWallpaper();
        }
        BuildWallpaperList();
    }
}
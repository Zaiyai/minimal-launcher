using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Path = System.IO.Path;
using ABitmap = Android.Graphics.Bitmap;
using ABitmapFactory = Android.Graphics.BitmapFactory;
using ABitmapOptions = Android.Graphics.BitmapFactory.Options;
using ACanvas = Android.Graphics.Canvas;
using AColor = Android.Graphics.Color;
using APaint = Android.Graphics.Paint;
using APaintFlags = Android.Graphics.PaintFlags;
using ARect = Android.Graphics.Rect;
using AWallpaperManager = Android.App.WallpaperManager;

namespace MinimalLauncher;

public partial class MainPage
{
    private const string WallpaperKey = "wallpaper";
    private double _wallpaperDim = LauncherSettings.WallpaperDim;
    private string _wallpaperId = Preferences.Default.Get(WallpaperKey, "ink");   // "ink", another preset id, or "photo:<file>"
    private Color _wallpaperBaseColor = Color.FromArgb("#0A0A0B");
    private int[]? _wallpaperPixels;
    private int _wallpaperPixelWidth;
    private int _wallpaperPixelHeight;
    private bool _dimSyncing;

    private bool _importing;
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
    private static string OriginalsDir => Path.Combine(WallpaperDir, "originals");
    private static string OriginalPathFor(string name) =>
        Path.Combine(OriginalsDir, Path.GetFileNameWithoutExtension(name) + ".orig");

    private static IEnumerable<string> UserWallpapers() =>
        Directory.Exists(WallpaperDir)
            ? Directory.GetFiles(WallpaperDir).OrderBy(File.GetLastWriteTimeUtc).Select(f => Path.GetFileName(f)!)
            : Enumerable.Empty<string>();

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

        ApplyHomeContrast();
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
        _wallpaperPixels = null;
        _wallpaperPixelWidth = 0;
        _wallpaperPixelHeight = 0;

        if (_wallpaperId.StartsWith("photo:"))
        {
            var path = Path.Combine(WallpaperDir, _wallpaperId[6..]);
            if (File.Exists(path))
            {
                _wallpaperBaseColor = SampleWallpaperColor(path);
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
            _wallpaperBaseColor = AverageBrushColor(preset.Brush, preset.Base);
        }

        WallpaperImage.Aspect = Aspect.AspectFill;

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

    private Color SampleWallpaperColor(string path)
    {
        var bounds = new ABitmapOptions { InJustDecodeBounds = true };
        ABitmapFactory.DecodeFile(path, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
            throw new InvalidOperationException("The selected wallpaper could not be sampled.");

        var sampleSize = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sampleSize > 64)
            sampleSize *= 2;

        using var bitmap = ABitmapFactory.DecodeFile(path, new ABitmapOptions { InSampleSize = sampleSize })
            ?? throw new InvalidOperationException("The selected wallpaper could not be sampled.");
        _wallpaperPixels = new int[bitmap.Width * bitmap.Height];
        _wallpaperPixelWidth = bitmap.Width;
        _wallpaperPixelHeight = bitmap.Height;
        bitmap.GetPixels(_wallpaperPixels, 0, bitmap.Width, 0, 0, bitmap.Width, bitmap.Height);

        long red = 0, green = 0, blue = 0;
        foreach (var pixel in _wallpaperPixels)
        {
            var value = unchecked((uint)pixel);
            red += (value >> 16) & 0xFF;
            green += (value >> 8) & 0xFF;
            blue += value & 0xFF;
        }

        var count = (float)_wallpaperPixels.Length;
        return new Color(red / (255f * count), green / (255f * count), blue / (255f * count));
    }

    private static Color AverageBrushColor(Brush brush, Color fallback)
    {
        if (brush is not LinearGradientBrush gradient || gradient.GradientStops.Count == 0)
            return fallback;

        var stops = gradient.GradientStops;
        return new Color(
            stops.Average(stop => stop.Color.Red),
            stops.Average(stop => stop.Color.Green),
            stops.Average(stop => stop.Color.Blue));
    }

    private void ApplyHomeContrast()
    {
        ClockLabel.TextColor = ContrastForeground(ClockLabel);
        DateLabel.TextColor = ContrastForeground(DateLabel);
        if (GearView.Drawable is GearDrawable gear)
        {
            gear.Color = ContrastForeground(SettingsButton);
            GearView.Invalidate();
        }

        ApplyIconContrast(FavoritesEditorIcon, WallpaperColorAt(FavoritesEditorIcon),
            new[] { FavoritesEditorHorizontal, FavoritesEditorVertical });
        ApplyIconContrast(AllAppsIcon, WallpaperColorAt(AllAppsIcon),
            AllAppsGlyph.Children.OfType<BoxView>());
    }

    private void ApplyIconContrast(Border icon, Color background, IEnumerable<BoxView> glyph)
    {
        var lightBackground = RelativeLuminance(background) > 0.19;
        icon.BackgroundColor = Color.FromArgb(lightBackground ? "#252527" : "#E5E5E5");
        var glyphColor = Color.FromArgb(lightBackground ? "#F2F2F2" : "#252527");
        foreach (var part in glyph)
            part.Color = glyphColor;
    }

    private Color ContrastForeground(VisualElement element)
    {
        var background = WallpaperColorAt(element);
        return RelativeLuminance(background) > 0.19
            ? Color.FromArgb("#171719")
            : Color.FromArgb("#F2F2F2");
    }

    private Color WallpaperColorAt(VisualElement element)
    {
        if (Root.Width <= 0 || Root.Height <= 0)
            return _wallpaperId == "ink" ? BackgroundColor : Darken(_wallpaperBaseColor, EffectiveDim);

        var point = CenterInRoot(element);
        Color color;
        if (_wallpaperId == "ink")
        {
            color = BackgroundColor;
        }
        else if (_wallpaperPixels is not null &&
                 _wallpaperPixelWidth > 0 &&
                 _wallpaperPixelHeight > 0)
        {
            var scale = Math.Max(
                Root.Width / _wallpaperPixelWidth,
                Root.Height / _wallpaperPixelHeight);
            var x = (int)Math.Clamp(
                (point.X - (Root.Width - _wallpaperPixelWidth * scale) / 2) / scale,
                0, _wallpaperPixelWidth - 1);
            var y = (int)Math.Clamp(
                (point.Y - (Root.Height - _wallpaperPixelHeight * scale) / 2) / scale,
                0, _wallpaperPixelHeight - 1);
            var pixel = unchecked((uint)_wallpaperPixels[y * _wallpaperPixelWidth + x]);
            color = new Color(
                ((pixel >> 16) & 0xFF) / 255f,
                ((pixel >> 8) & 0xFF) / 255f,
                (pixel & 0xFF) / 255f);
        }
        else if (WallpaperLayer.Background is LinearGradientBrush gradient)
        {
            color = GradientColorAt(gradient, point.X / Root.Width, point.Y / Root.Height);
        }
        else
        {
            color = _wallpaperBaseColor;
        }

        return Darken(color, EffectiveDim);
    }

    private Point CenterInRoot(VisualElement element)
    {
        var x = element.Width / 2;
        var y = element.Height / 2;
        for (Element? current = element; current is not null && current != Root; current = current.Parent)
        {
            if (current is VisualElement visual)
            {
                x += visual.X;
                y += visual.Y;
            }
        }

        return new Point(x, y);
    }

    private static Color GradientColorAt(LinearGradientBrush gradient, double x, double y)
    {
        var start = gradient.StartPoint;
        var end = gradient.EndPoint;
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        var progress = lengthSquared == 0
            ? 0
            : Math.Clamp(((x - start.X) * dx + (y - start.Y) * dy) / lengthSquared, 0, 1);
        var stops = gradient.GradientStops;

        for (var i = 0; i < stops.Count - 1; i++)
        {
            var lower = stops[i];
            var upper = stops[i + 1];
            if (progress > upper.Offset && i < stops.Count - 2)
                continue;

            var range = upper.Offset - lower.Offset;
            var amount = range <= 0 ? 0 : (float)Math.Clamp((progress - lower.Offset) / range, 0, 1);
            return new Color(
                lower.Color.Red + (upper.Color.Red - lower.Color.Red) * amount,
                lower.Color.Green + (upper.Color.Green - lower.Color.Green) * amount,
                lower.Color.Blue + (upper.Color.Blue - lower.Color.Blue) * amount);
        }

        return stops.Count > 0 ? stops[^1].Color : Colors.Black;
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(float channel) =>
            channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

        return 0.2126 * Linearize(color.Red)
             + 0.7152 * Linearize(color.Green)
             + 0.0722 * Linearize(color.Blue);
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
        _ = ApplySystemWallpaperWithFeedbackAsync();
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
        ApplyFontSizeToElement(WallpaperList, FontScale);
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
        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => OnWallpaperCardTapped(id)) });

        _wpCards.Add((id, card, check));
        return card;
    }

    // First tap selects; tapping the selected photo again reopens its crop.
    private void OnWallpaperCardTapped(string id)
    {
        if (id == _wallpaperId && id.StartsWith("photo:") && File.Exists(OriginalPathFor(id[6..])))
        {
            RecropWallpaperPhoto(id[6..]);
            return;
        }
        SelectWallpaper(id);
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

    private async void SelectWallpaper(string id)
    {
        Tick();
        _wallpaperId = id;
        Preferences.Default.Set(WallpaperKey, id);
        ApplyWallpaper(animate: true);
        PaintWallpaperSelection();
        await ApplySystemWallpaperWithFeedbackAsync();
    }

    private async Task ApplySystemWallpaperWithFeedbackAsync()
    {
        try
        {
            var photoPath = _wallpaperId.StartsWith("photo:")
                ? Path.Combine(WallpaperDir, _wallpaperId[6..])
                : null;
            var preset = Presets.FirstOrDefault(p => p.Id == _wallpaperId);
            var stops = preset?.Brush is LinearGradientBrush gradient
                ? gradient.GradientStops.Select(stop => (stop.Color, (float)stop.Offset)).ToArray()
                : new[] { (preset?.Base ?? Colors.Black, 0f), (preset?.Base ?? Colors.Black, 1f) };
            var start = preset?.Brush is LinearGradientBrush linear ? linear.StartPoint : new Point(0, 0);
            var end = preset?.Brush is LinearGradientBrush diagonal ? diagonal.EndPoint : new Point(1, 1);
            var dim = _wallpaperId == "ink" ? 0 : _wallpaperDim;

            await Task.Run(() => SetAndroidSystemWallpaper(photoPath, stops, start, end, dim));
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Couldn't set wallpaper", ex.Message, "OK");
        }
    }


    private const int ReqPickPhoto = 3001;
    private TaskCompletionSource<Android.Net.Uri?>? _pickTcs;

    private Task<Android.Net.Uri?> PickPhotoUriAsync()
    {
        var activity = Platform.CurrentActivity
            ?? throw new InvalidOperationException("No active window to show the picker.");

        _pickTcs?.TrySetResult(null);   // drop any stale request
        var tcs = _pickTcs = new TaskCompletionSource<Android.Net.Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);

        Android.Content.Intent intent;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            intent = new Android.Content.Intent(Android.Provider.MediaStore.ActionPickImages);
        }
        else
        {
            intent = new Android.Content.Intent(Android.Content.Intent.ActionOpenDocument);
            intent.AddCategory(Android.Content.Intent.CategoryOpenable);
        }
        intent.SetType("image/*");

        activity.StartActivityForResult(intent, ReqPickPhoto);
        return tcs.Task;
    }

    private void OnPhotoPicked(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        if (requestCode != ReqPickPhoto)
            return;

        _pickTcs?.TrySetResult(resultCode == Android.App.Result.Ok ? data?.Data : null);
    }

    private static async Task CopyUriAsync(Android.Net.Uri uri, string destPath)
    {
        var resolver = Android.App.Application.Context.ContentResolver
            ?? throw new IOException("The photo could not be read.");

        await using var src = resolver.OpenInputStream(uri) ?? throw new IOException("The photo could not be read.");
        await using var dst = File.Create(destPath);
        await src.CopyToAsync(dst);
    }
    private static void SetAndroidSystemWallpaper(
        string? photoPath,
        (Color Color, float Offset)[] stops,
        Point start,
        Point end,
        double dim)
    {
        var context = Android.App.Application.Context;
        var manager = AWallpaperManager.GetInstance(context)
            ?? throw new InvalidOperationException("The Android wallpaper service is unavailable.");
        var metrics = context.Resources?.DisplayMetrics;
        var width = Math.Max(1, manager.DesiredMinimumWidth > 0
            ? manager.DesiredMinimumWidth
            : metrics?.WidthPixels ?? 1);
        var height = Math.Max(1, manager.DesiredMinimumHeight > 0
            ? manager.DesiredMinimumHeight
            : metrics?.HeightPixels ?? 1);

        using var bitmap = ABitmap.CreateBitmap(width, height, ABitmap.Config.Argb8888!);
        var canvas = new ACanvas(bitmap);

        if (photoPath is not null)
        {
            using var source = ABitmapFactory.DecodeFile(photoPath)
                ?? throw new InvalidOperationException("The selected photo could not be opened.");
            canvas.DrawColor(AColor.Black);
            var scale = Math.Min((float)width / source.Width, (float)height / source.Height);
            var drawWidth = (int)(source.Width * scale);
            var drawHeight = (int)(source.Height * scale);
            var destination = new ARect(
                (width - drawWidth) / 2,
                (height - drawHeight) / 2,
                (width + drawWidth) / 2,
                (height + drawHeight) / 2);
            using var photoPaint = new APaint(APaintFlags.FilterBitmap);
            canvas.DrawBitmap(source, null, destination, photoPaint);
        }
        else if (stops.Length > 1 && stops.Any(stop => stop.Color != stops[0].Color))
        {
            var startX = (float)(start.X * width);
            var startY = (float)(start.Y * height);
            var directionX = (float)(end.X * width) - startX;
            var directionY = (float)(end.Y * height) - startY;
            var directionLengthSquared = directionX * directionX + directionY * directionY;
            var pixels = new int[width * height];

            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var progress = directionLengthSquared == 0
                        ? 0
                        : Math.Clamp(((x - startX) * directionX + (y - startY) * directionY) /
                                     directionLengthSquared, 0, 1);
                    var index = 0;
                    while (index < stops.Length - 2 && progress > stops[index + 1].Offset)
                        index++;

                    var lower = stops[index];
                    var upper = stops[index + 1];
                    var range = upper.Offset - lower.Offset;
                    var amount = range <= 0 ? 0 : (float)((progress - lower.Offset) / range);
                    var color = new Color(
                        lower.Color.Red + (upper.Color.Red - lower.Color.Red) * amount,
                        lower.Color.Green + (upper.Color.Green - lower.Color.Green) * amount,
                        lower.Color.Blue + (upper.Color.Blue - lower.Color.Blue) * amount);
                    pixels[y * width + x] = ToAndroidArgb(color);
                }

            bitmap.SetPixels(pixels, 0, width, 0, 0, width, height);
        }
        else
        {
            canvas.DrawColor(ToAndroidColor(stops[0].Color));
        }

        if (dim > 0)
        {
            using var dimPaint = new APaint
            {
                Color = AColor.Argb((int)(Math.Clamp(dim, 0, 1) * 255), 0, 0, 0)
            };
            canvas.DrawRect(0, 0, width, height, dimPaint);
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(24))
            manager.SetBitmap(bitmap, null, true, Android.App.WallpaperManagerFlags.System);
        else
            manager.SetBitmap(bitmap);
    }

    private static int ToAndroidArgb(Color color) =>
        unchecked((int)(0xFF000000u |
            ((uint)(color.Red * 255) << 16) |
            ((uint)(color.Green * 255) << 8) |
            (uint)(color.Blue * 255)));

    private static AColor ToAndroidColor(Color color) =>
        AColor.Argb(
            255,
            (int)(color.Red * 255),
            (int)(color.Green * 255),
            (int)(color.Blue * 255));

    // ------------------------------------------------------------------
    // Your photos
    // ------------------------------------------------------------------
    private async void AddWallpaperPhoto()
    {
        if (_importing)
            return;
        _importing = true;

        try
        {
            var uri = await PickPhotoUriAsync();
            if (uri is null)
                return;

            var name = await ImportWallpaperPhotoAsync(uri);
            if (name is null)
                return;

            BuildWallpaperList();
            SelectWallpaper("photo:" + name);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Couldn't add wallpaper", ex.Message, "OK");
        }
        finally
        {
            _importing = false;
        }
    }

    private static (int Width, int Height) GetAndroidImageDimensions(string path)
    {
        var options = new ABitmapOptions { InJustDecodeBounds = true };
        ABitmapFactory.DecodeFile(path, options);
        if (options.OutWidth <= 0 || options.OutHeight <= 0)
            throw new InvalidOperationException("The selected photo could not be opened.");
        return (options.OutWidth, options.OutHeight);
    }

    private static (int Width, int Height) GetAndroidScreenDimensions()
    {
        var context = Android.App.Application.Context;
        var metrics = context.Resources?.DisplayMetrics
            ?? throw new InvalidOperationException("The Android display metrics are unavailable.");
        return (
            Math.Max(1, metrics.WidthPixels),
            Math.Max(1, metrics.HeightPixels));
    }

    // Pick → copy original → crop → save. Returns the stored file name, or null if cancelled.
    private async Task<string?> ImportWallpaperPhotoAsync(Android.Net.Uri uri)
    {
        Directory.CreateDirectory(OriginalsDir);
        var id = Guid.NewGuid().ToString("N");
        var original = Path.Combine(OriginalsDir, id + ".orig");

        try
        {
            await CopyUriAsync(uri, original);

            var name = await CropAndSaveAsync(original, id + ".jpg");

            if (name is null)
                File.Delete(original);   // cancelled
            return name;
        }
        catch
        {
            try { File.Delete(original); } catch { }
            throw;
        }
    }

    // Opens the crop page for sourcePath and saves the result as wallpapers/<destName>.
    // The save runs while the page is still closing; the caller continues only after both finish.
    private async Task<string?> CropAndSaveAsync(string sourcePath, string destName)
    {
        var (imageWidth, imageHeight) = GetAndroidImageDimensions(sourcePath);
        var (screenWidth, screenHeight) = GetAndroidScreenDimensions();
        var cropPage = new WallpaperCropPage(sourcePath, imageWidth, imageHeight, (double)screenWidth / screenHeight);
        await Navigation.PushModalAsync(cropPage);

        var crop = await cropPage.CropResult;
        if (crop is null)
        {
            await cropPage.Closed;
            return null;
        }

        Directory.CreateDirectory(WallpaperDir);
        var dest = Path.Combine(WallpaperDir, destName);
        var save = Task.Run(() => SaveCroppedWallpaper(sourcePath, crop.Value, dest, screenWidth, screenHeight));
        await Task.WhenAll(save, cropPage.Closed);
        return destName;
    }

    private async void RecropWallpaperPhoto(string name)
    {
        if (_importing)
            return;
        _importing = true;

        try
        {
            var original = OriginalPathFor(name);
            if (!File.Exists(original))
                return;

            var newName = $"{Guid.NewGuid():N}.jpg";
            if (await CropAndSaveAsync(original, newName) is null)
                return;   // cancelled: nothing changes

            // Swap in the new crop under a new name (so no cached thumbnail goes stale),
            // keeping the card's position and the original.
            var oldPath = Path.Combine(WallpaperDir, name);
            var newPath = Path.Combine(WallpaperDir, newName);
            try { File.SetLastWriteTimeUtc(newPath, File.GetLastWriteTimeUtc(oldPath)); } catch { }
            File.Move(original, OriginalPathFor(newName), true);
            try { File.Delete(oldPath); } catch { }

            BuildWallpaperList();
            SelectWallpaper("photo:" + newName);
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Couldn't re-crop wallpaper", ex.Message, "OK");
        }
        finally
        {
            _importing = false;
        }
    }
    // Decodes only the cropped region at about screen resolution and saves it as a JPEG:
    // far less work than decoding the whole photo and writing a full-size PNG.
    private static void SaveCroppedWallpaper(string sourcePath, Rect crop, string destPath, int screenW, int screenH)
    {
        ABitmap? decoded = null;
        try
        {
            using var decoder = Android.Graphics.BitmapRegionDecoder.NewInstance(sourcePath, false);
            if (decoder is not null)
            {
                var l = Math.Clamp((int)Math.Round(crop.X), 0, decoder.Width - 1);
                var t = Math.Clamp((int)Math.Round(crop.Y), 0, decoder.Height - 1);
                var r = Math.Clamp((int)Math.Round(crop.Right), l + 1, decoder.Width);
                var b = Math.Clamp((int)Math.Round(crop.Bottom), t + 1, decoder.Height);
                var region = new ARect(l, t, r, b);

                var sample = Math.Max(1, (int)Math.Floor(Math.Min(
                    (double)region.Width() / screenW,
                    (double)region.Height() / screenH)));

                decoded = decoder.DecodeRegion(region, new ABitmapOptions { InSampleSize = sample });
            }
        }
        catch
        {
            decoded = null;   // a format the region decoder can't read: use the slow path below
        }

        if (decoded is null)
        {
            using var full = ABitmapFactory.DecodeFile(sourcePath)
                ?? throw new InvalidOperationException("The selected photo could not be opened.");
            var left = Math.Clamp((int)Math.Round(crop.X), 0, full.Width - 1);
            var top = Math.Clamp((int)Math.Round(crop.Y), 0, full.Height - 1);
            var width = Math.Clamp((int)Math.Round(crop.Width), 1, full.Width - left);
            var height = Math.Clamp((int)Math.Round(crop.Height), 1, full.Height - top);
            decoded = ABitmap.CreateBitmap(full, left, top, width, height)
                ?? throw new InvalidOperationException("The selected photo could not be cropped.");
        }

        using var source = decoded;

        // Shrink to screen size when the crop is bigger (keeps the aspect; never smaller than the screen).
        var k = Math.Max((double)screenW / source.Width, (double)screenH / source.Height);
        using var scaled = k < 0.95
            ? ABitmap.CreateScaledBitmap(source, (int)Math.Ceiling(source.Width * k), (int)Math.Ceiling(source.Height * k), true)
            : null;
        var final = scaled ?? source;

        var temporaryPath = destPath + ".tmp";
        try
        {
            using (var output = File.Create(temporaryPath))
            {
                if (!final.Compress(ABitmap.CompressFormat.Jpeg!, 92, output))
                    throw new IOException("The cropped photo could not be saved.");
            }
            File.Move(temporaryPath, destPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private async void DeleteWallpaperPhoto(string name)
    {
        try
        {
            File.Delete(Path.Combine(WallpaperDir, name));
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Couldn't delete photo", ex.Message, "OK");
            return;
        }

        try { File.Delete(OriginalPathFor(name)); } catch { }

        if (_wallpaperId == "photo:" + name)
        {
            _wallpaperId = "ink";
            Preferences.Default.Set(WallpaperKey, _wallpaperId);
            ApplyWallpaper();
            await ApplySystemWallpaperWithFeedbackAsync();
        }
        BuildWallpaperList();
    }
}
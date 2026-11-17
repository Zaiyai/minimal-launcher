namespace MinimalLauncher;

internal sealed class WallpaperCropPage : ContentPage
{
    private readonly TaskCompletionSource<Rect?> _completion = new();
    private readonly Grid _viewport;
    private readonly GraphicsView _overlay;
    private readonly CropOverlayDrawable _drawable = new();
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly double _targetAspect;
    private double _cropX;
    private double _cropWidth;
    private double _panStartX;
    private bool _initialized;
    private bool _closing;

    public Task<Rect?> CropResult => _completion.Task;

    public WallpaperCropPage(string imagePath, int sourceWidth, int sourceHeight, double targetAspect)
    {
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _targetAspect = targetAspect;

        var image = new Image
        {
            Source = ImageSource.FromFile(imagePath),
            Aspect = Aspect.AspectFit
        };
        _overlay = new GraphicsView { Drawable = _drawable, InputTransparent = true };
        _viewport = new Grid
        {
            BackgroundColor = Color.FromArgb("#18181A"),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { image, _overlay }
        };
        _viewport.SizeChanged += (_, _) => UpdateCropOverlay();

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        _viewport.GestureRecognizers.Add(pan);

        var header = new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Label
                {
                    Text = "Choose wallpaper crop",
                    FontSize = 22,
                    TextColor = Colors.White,
                    HorizontalOptions = LayoutOptions.Center
                },
                new Label
                {
                    Text = "The full photo is shown. Drag the frame left or right.",
                    FontSize = 13,
                    TextColor = Color.FromArgb("#AAAAAA"),
                    HorizontalOptions = LayoutOptions.Center
                }
            }
        };

        var cancel = new Button
        {
            Text = "Cancel",
            BackgroundColor = Color.FromArgb("#2C2C2E"),
            TextColor = Colors.White
        };
        cancel.Clicked += async (_, _) => await FinishAsync(null);
        var apply = new Button
        {
            Text = "Use crop",
            BackgroundColor = Colors.White,
            TextColor = Color.FromArgb("#111111")
        };
        apply.Clicked += async (_, _) => await FinishAsync(GetCropRectangle());

        var actions = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 12,
            Children = { cancel, apply }
        };
        Grid.SetColumn(apply, 1);

        var layout = new Grid
        {
            Padding = new Thickness(20),
            RowSpacing = 20,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            },
            Children = { header, _viewport, actions },
            BackgroundColor = Color.FromArgb("#0A0A0B")
        };
        Grid.SetRow(_viewport, 1);
        Grid.SetRow(actions, 2);

        Content = layout;
        BackgroundColor = Color.FromArgb("#0A0A0B");
        NavigationPage.SetHasNavigationBar(this, false);
        Shell.SetNavBarIsVisible(this, false);
        SizeChanged += (_, _) => UpdateViewportSize();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = FinishAsync(null);
        return true;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (!_closing)
            _completion.TrySetResult(null);
    }

    private void UpdateViewportSize()
    {
        if (Width <= 0 || Height <= 0)
            return;

        var imageAspect = (double)_sourceWidth / _sourceHeight;
        var availableWidth = Math.Max(1, Width - 40);
        var availableHeight = Math.Max(1, Height - 180);
        var frameWidth = Math.Min(availableWidth, availableHeight * imageAspect);
        _viewport.WidthRequest = frameWidth;
        _viewport.HeightRequest = frameWidth / imageAspect;
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (e.StatusType == GestureStatus.Started)
        {
            _panStartX = _cropX;
        }
        else if (e.StatusType == GestureStatus.Running)
        {
            _cropX = Math.Clamp(_panStartX + e.TotalX, 0, _viewport.Width - _cropWidth);
            UpdateCropOverlay();
        }
    }

    private void UpdateCropOverlay()
    {
        if (_viewport.Width <= 0 || _viewport.Height <= 0)
            return;

        _cropWidth = Math.Min(_viewport.Width, _viewport.Height * _targetAspect);
        if (!_initialized)
        {
            _cropX = (_viewport.Width - _cropWidth) / 2;
            _initialized = true;
        }
        _cropX = Math.Clamp(_cropX, 0, _viewport.Width - _cropWidth);
        _drawable.CropArea = new RectF((float)_cropX, 0, (float)_cropWidth, (float)_viewport.Height);
        _overlay.Invalidate();
    }

    private Rect GetCropRectangle()
    {
        var imageScale = Math.Min(_viewport.Width / _sourceWidth, _viewport.Height / _sourceHeight);
        var imageOffsetX = (_viewport.Width - _sourceWidth * imageScale) / 2;
        var imageOffsetY = (_viewport.Height - _sourceHeight * imageScale) / 2;
        var x = (_cropX - imageOffsetX) / imageScale;
        var y = (0 - imageOffsetY) / imageScale;
        var width = _cropWidth / imageScale;
        var height = _viewport.Height / imageScale;
        return new Rect(
            Math.Clamp(x, 0, _sourceWidth - width),
            Math.Clamp(y, 0, _sourceHeight - height),
            width,
            height);
    }

    private async Task FinishAsync(Rect? crop)
    {
        if (_closing)
            return;
        _closing = true;
        try
        {
            await Navigation.PopModalAsync();
        }
        finally
        {
            _completion.TrySetResult(crop);
        }
    }

    private sealed class CropOverlayDrawable : IDrawable
    {
        public RectF CropArea { get; set; }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.FillColor = Color.FromArgb("#99000000");
            canvas.FillRectangle(0, 0, CropArea.Left, dirtyRect.Height);
            canvas.FillRectangle(CropArea.Right, 0, dirtyRect.Width - CropArea.Right, dirtyRect.Height);
            canvas.StrokeColor = Colors.White;
            canvas.StrokeSize = 2;
            canvas.DrawRectangle(CropArea);
        }
    }
}

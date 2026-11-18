using Microsoft.Maui.Controls.Shapes;

namespace MinimalLauncher;

internal sealed class WallpaperCropPage : ContentPage
{
    private const double PhoneSideInset = 18;
    private const double PhoneVerticalInset = 40;
    private const double PhoneCornerRadius = 36;
    private readonly TaskCompletionSource<Rect?> _completion = new();
    private readonly Grid _stage;
    private readonly Border _deviceFrame;
    private readonly Grid _frame;
    private readonly AbsoluteLayout _imageHost;
    private readonly Image _image;
    private readonly int _sourceWidth;
    private readonly int _sourceHeight;
    private readonly double _targetAspect;

    private double _frameW, _frameH;
    private double _scale, _minScale, _offX, _offY;
    private double _startScale, _startX, _startY;
    private bool _closing;

    public Task<Rect?> CropResult => _completion.Task;

    public WallpaperCropPage(string imagePath, int sourceWidth, int sourceHeight, double targetAspect)
    {
        _sourceWidth = sourceWidth;
        _sourceHeight = sourceHeight;
        _targetAspect = targetAspect;

        _image = new Image { Source = ImageSource.FromFile(imagePath), Aspect = Aspect.Fill };
        _imageHost = new AbsoluteLayout { IsClippedToBounds = true, Children = { _image } };

        // ---- Live preview of the home screen elements ----
        var now = DateTime.Now;
        var shadow = new Shadow { Brush = Brush.Black, Opacity = 0.5f, Radius = 8, Offset = new Point(0, 2) };
        var preview = new VerticalStackLayout
        {
            InputTransparent = true,
            Spacing = 10,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 84, 0, 0),
            Children =
    {
        new Label { Text = now.ToString("HH:mm"), FontFamily = "RobotoThin", FontSize = 72, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center },
        new Label { Text = now.ToString("dddd, MMMM d").ToUpperInvariant(), FontFamily = "JetBrainsMonoRegular", FontSize = 12, CharacterSpacing = 1.5, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center }
    }
        };

        var gear = new GraphicsView
        {
            Drawable = new MainPage.GearDrawable(),
            WidthRequest = 24,
            HeightRequest = 24,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 52, 36, 0)
        };


        var hint = new Label
        {
            Text = "Drag to move · Pinch to zoom",
            FontSize = 12,
            TextColor = Color.FromArgb("#CCFFFFFF"),
            Shadow = shadow,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 48, 0, 0)
        };

        // ---- Cancel / Apply ----
        var cancel = new Button
        {
            Text = "Cancel",
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#66333333"),
            CornerRadius = 20,
            HeightRequest = 40,
            Padding = new Thickness(22, 0),
            HorizontalOptions = LayoutOptions.Start
        };
        cancel.Clicked += async (_, _) => await FinishAsync(null);

        var apply = new Button
        {
            Text = "Apply",
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#2F7BFF"),
            CornerRadius = 20,
            HeightRequest = 40,
            Padding = new Thickness(22, 0),
            HorizontalOptions = LayoutOptions.End
        };
        apply.Clicked += async (_, _) => await FinishAsync(GetCropRectangle());

        var topBar = new Grid
        {
            Padding = new Thickness(24, 0, 24, 40),
            VerticalOptions = LayoutOptions.End,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            Children = { cancel, apply }
        };
        Grid.SetColumn(apply, 1);

        _frame = new Grid
        {
            BackgroundColor = Colors.Black,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            IsClippedToBounds = true,
            Children = { _imageHost, preview, gear, hint, topBar }
        };

        _deviceFrame = new Border
        {
            BackgroundColor = Colors.Black,
            Stroke = new SolidColorBrush(Color.FromArgb("#99FFFFFF")),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(36) },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Content = _frame
        };

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        _frame.GestureRecognizers.Add(pan);

        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinchUpdated;
        _frame.GestureRecognizers.Add(pinch);

        _stage = new Grid
        {
            BackgroundColor = Colors.Black,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(1)),
                new ColumnDefinition(GridLength.Star)
            },
            RowDefinitions =
            {
                new RowDefinition(GridLength.Star),
                new RowDefinition(new GridLength(1)),
                new RowDefinition(GridLength.Star)
            },
            Children = { _deviceFrame }
        };
        Grid.SetColumn(_deviceFrame, 1);
        Grid.SetRow(_deviceFrame, 1);
        Content = _stage;
        BackgroundColor = Colors.Black;
        NavigationPage.SetHasNavigationBar(this, false);
        Shell.SetNavBarIsVisible(this, false);
        SizeChanged += (_, _) => UpdateFrame();
        _stage.SizeChanged += (_, _) => UpdateFrame();
        var displayInfo = DeviceDisplay.Current.MainDisplayInfo;
        if (displayInfo.Density > 0)
            UpdateFrame(displayInfo.Width / displayInfo.Density, displayInfo.Height / displayInfo.Density);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Dispatcher.Dispatch(() => UpdateFrame());
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        UpdateFrame(width, height);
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

    // Frame = largest rectangle of the target aspect that fits the page.
    private void UpdateFrame(double allocatedWidth = 0, double allocatedHeight = 0)
    {
        var stageWidth = _stage.Width > 0 ? _stage.Width : allocatedWidth > 0 ? allocatedWidth : Width;
        var stageHeight = _stage.Height > 0 ? _stage.Height : allocatedHeight > 0 ? allocatedHeight : Height;
        if (stageWidth <= 0 || stageHeight <= 0)
            return;

        const double border = 1;
        var availableWidth = Math.Max(1, stageWidth - PhoneSideInset * 2 - border * 2);
        var availableHeight = Math.Max(1, stageHeight - PhoneVerticalInset * 2 - border * 2);
        var w = Math.Min(availableWidth, availableHeight * _targetAspect);
        var h = w / _targetAspect;
        if (Math.Abs(w - _frameW) < 0.5 && Math.Abs(h - _frameH) < 0.5)
            return;

        var first = _frameW <= 0;
        _frameW = w;
        _frameH = h;
        _stage.ColumnDefinitions[1].Width = new GridLength(w + border * 2);
        _stage.RowDefinitions[1].Height = new GridLength(h + border * 2);
        _frame.WidthRequest = w;
        _frame.HeightRequest = h;
        var screenClip = new RoundRectangleGeometry
        {
            Rect = new Rect(0, 0, w, h),
            CornerRadius = new CornerRadius(PhoneCornerRadius)
        };
        _frame.Clip = screenClip;
        _imageHost.Clip = screenClip;
        _deviceFrame.WidthRequest = w + border * 2;
        _deviceFrame.HeightRequest = h + border * 2;

        _minScale = Math.Max(_frameW / _sourceWidth, _frameH / _sourceHeight);
        if (first)
        {
            _scale = _minScale;
            _offX = (_frameW - _sourceWidth * _scale) / 2;
            _offY = (_frameH - _sourceHeight * _scale) / 2;
        }
        ClampAndPlace();
    }

    private void ClampAndPlace()
    {
        _scale = Math.Clamp(_scale, _minScale, _minScale * 5);
        _offX = Math.Clamp(_offX, _frameW - _sourceWidth * _scale, 0);
        _offY = Math.Clamp(_offY, _frameH - _sourceHeight * _scale, 0);
        AbsoluteLayout.SetLayoutBounds(_image,
            new Rect(_offX, _offY, _sourceWidth * _scale, _sourceHeight * _scale));
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (e.StatusType == GestureStatus.Started)
        {
            _startX = _offX;
            _startY = _offY;
        }
        else if (e.StatusType == GestureStatus.Running)
        {
            _offX = _startX + e.TotalX;
            _offY = _startY + e.TotalY;
            ClampAndPlace();
        }
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        if (e.Status == GestureStatus.Started)
        {
            _startScale = _scale;
            _startX = _offX;
            _startY = _offY;
        }
        else if (e.Status == GestureStatus.Running)
        {
            var newScale = Math.Clamp(_startScale * e.Scale, _minScale, _minScale * 5);
            var ratio = newScale / _startScale;
            var fx = e.ScaleOrigin.X * _frameW;
            var fy = e.ScaleOrigin.Y * _frameH;
            _scale = newScale;
            _offX = fx - (fx - _startX) * ratio;
            _offY = fy - (fy - _startY) * ratio;
            ClampAndPlace();
        }
    }

    // Visible region in source-image pixels.
    private Rect GetCropRectangle()
    {
        var w = _frameW / _scale;
        var h = _frameH / _scale;
        return new Rect(
            Math.Clamp(-_offX / _scale, 0, _sourceWidth - w),
            Math.Clamp(-_offY / _scale, 0, _sourceHeight - h),
            w, h);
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
}
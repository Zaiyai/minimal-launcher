#if ANDROID
using Android.App.Roles;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
#endif
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace MinimalLauncher;

public partial class MainPage : ContentPage
{

    // ---- Hold-to-launch ring ----

    private const double HoldStartDelaySeconds = 0.5;  // finger must be still this long before the ring starts
    private const double HoldMoveTolerance = 8;        // dp of finger jitter allowed while "holding"
    private static readonly bool LaunchOnRelease = false; // true = lifting the finger on target launches immediately

    // ---- Scrolling feel ----
    private const double SnapIdleSeconds = 0.12;       // finger still this long -> list snaps to the nearest app
    private const double FineZone = 140;               // finger travel (dp) that maps directly to list movement
    private const double AutoScrollGain = 2.5;         // beyond the fine zone: list speed = overshoot * gain (dp/s)
    private const double MaxOvershoot = 200;           // caps the auto-scroll speed

    // ---- Geometry / reveal ----
    private const double TileSize = 44;                // active tile size
    private const double MiniIconSize = 24;            // icon inside the progress ring
    private const double Pitch = 52;                   // distance between tile centers
    private const double RevealDistance = 80;          // finger travel (dp) to fully open
    private const double CommitThreshold = 0.6;        // how open it must be to hold / launch
    private const double HiddenOffset = 280;           // off-screen translation of the strip

    // ---- Slot pool: only 9 rows exist, they are re-bound as you scroll ----
    private const int SlotCount = 9;
    private const int HalfWindow = SlotCount / 2;

    // =====================================================================

    private sealed class AppEntry
    {
        public AppEntry(string label, string packageName, string className, byte[]? iconPng)
        {
            Label = label;
            PackageName = packageName;
            ClassName = className;
            IconPng = iconPng;
        }

        public string Label { get; }
        public string PackageName { get; }
        public string ClassName { get; }
        public byte[]? IconPng { get; }
    }

    private sealed class Slot
    {
        public Grid Row { get; init; } = null!;
        public Border Tile { get; init; } = null!;
        public Image Icon { get; init; } = null!;
        public Label Caption { get; init; } = null!;
        public Grid RingHost { get; init; } = null!;
        public GraphicsView RingView { get; init; } = null!;
        public RingDrawable Ring { get; init; } = null!;
        public Image MiniIcon { get; init; } = null!;
        public double CaptionOpacity { get; set; }
        public int Index { get; set; } = int.MinValue;
    }

    // Draws a faint track plus a white arc that fills clockwise from 12 o'clock.
    private sealed class RingDrawable : IDrawable
    {
        public float Progress { get; set; }
        public Color Accent { get; set; } = Colors.White;

        public void Draw(ICanvas canvas, RectF rect)
        {
            const float stroke = 3f;
            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            var r = Math.Min(rect.Width, rect.Height) / 2f - stroke;

            canvas.StrokeSize = stroke;
            canvas.StrokeColor = Color.FromArgb("#33FFFFFF");
            canvas.DrawCircle(cx, cy, r);

            if (Progress <= 0f)
                return;

            var sweep = 360f * Math.Min(Progress, 1f);
            var path = new PathF();

            for (var a = 0f; ; a += 3f)
            {
                var angle = Math.Min(a, sweep);
                var rad = (-90f + angle) * MathF.PI / 180f;
                var x = cx + r * MathF.Cos(rad);
                var y = cy + r * MathF.Sin(rad);

                if (a == 0f) path.MoveTo(x, y);
                else path.LineTo(x, y);

                if (a >= sweep)
                    break;
            }

            canvas.StrokeColor = Accent;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.DrawPath(path);
        }
    }

    private readonly Slot[] _slots = new Slot[SlotCount];
    private List<AppEntry> _apps = new();   // carousel source = favorites only (see MainPage.Drawer.cs)
    private string _appsSignature = string.Empty;
    private bool _loadingApps;

    private IDispatcherTimer? _clockTimer;
    private IDispatcherTimer? _frameTimer;
    private string _lastClock = string.Empty;
    private string _lastDate = string.Empty;

    private bool _gestureActive;
    private double _scroll, _scrollTarget, _scrollBase, _lastScroll;   // dp along the list
    private double _reveal;
    private double _fingerX, _fingerY;                                  // finger offset from touch-down
    private double _anchorX, _anchorY;                                  // where the finger last "settled"
    private DateTime _anchorUtc, _lastMoveUtc, _lastFrame;
    private bool _snapped;
    private double _holdProgress;
    private int _activeIndex;

    private double MaxScroll => Math.Max(0, (_apps.Count - 1) * Pitch);

    public MainPage()
    {
        InitializeComponent();
        BuildSlots();
        LoadFavorites();
        InitSettings();
        UpdateDateTime();

#if ANDROID
        MainActivity.FocusGained -= OnActivityFocus;
        MainActivity.FocusGained += OnActivityFocus;
        MainActivity.HomePressed -= OnActivityHome;
        MainActivity.HomePressed += OnActivityHome;
#endif

        Root.SizeChanged += (_, _) =>
        {
            RemeasureInsets();
            PositionEdgeZone();
            LayoutCarousel();
            ApplyGestureExclusion();
        };
    }

    // ------------------------------------------------------------------
    // Lifecycle
    // ------------------------------------------------------------------
    protected override void OnAppearing()
    {
        base.OnAppearing();
        ApplyWindowBackground();

        UpdateDateTime();
        RefreshDefaultButton();
        PositionEdgeZone();
        ApplyGestureExclusion();
        SetReveal(0);
        if (_appsSignature.Length == 0)       // first load only; later resumes come through Activated
            _ = RefreshAppsAsync();

        if (Window is not null)
        {
            Window.Activated -= OnWindowActivated;
            Window.Activated += OnWindowActivated;
        }

        if (_clockTimer is null)
        {
            _clockTimer = Dispatcher.CreateTimer();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += (_, _) => UpdateDateTime();
        }
        _clockTimer.Start();

        if (_frameTimer is null)
        {
            _frameTimer = Dispatcher.CreateTimer();
            _frameTimer.Interval = TimeSpan.FromMilliseconds(16);
            _frameTimer.Tick += OnFrame;
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _clockTimer?.Stop();
        _frameTimer?.Stop();
        _gestureActive = false;
        this.AbortAnimation("collapse");
        SetHoldProgress(0);
        SetReveal(0);

        if (Window is not null)
            Window.Activated -= OnWindowActivated;
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        // Let the home screen draw first; the checks run a moment later.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            RefreshDefaultButton();
            _ = RefreshAppsAsync();
        });
    }

    private void UpdateDateTime()
    {
        var now = DateTime.Now;

        var clock = now.ToString("HH:mm");
        if (clock != _lastClock)
        {
            _lastClock = clock;
            ClockLabel.Text = clock;
        }

        var date = now.ToString("dddd, MMMM d");
        if (date != _lastDate)
        {
            _lastDate = date;
            DateLabel.Text = date;
        }
    }

    // ------------------------------------------------------------------
    // Installed apps
    // ------------------------------------------------------------------
    private DateTime _lastAppCheckUtc;

    private async Task RefreshAppsAsync()
    {
        if (_loadingApps ||
            (_appsSignature.Length > 0 && (DateTime.UtcNow - _lastAppCheckUtc).TotalSeconds < 2))
            return;

        _lastAppCheckUtc = DateTime.UtcNow;
        _loadingApps = true;
        try
        {
            var previous = _appsSignature;
            var (signature, apps) = await Task.Run(() => QueryApps(previous));

            if (apps is null)
                return;

            _appsSignature = signature;
            OnAppsLoaded(apps);   // stores the full list, then rebuilds _apps from the favorites
        }
        catch
        {
            // Leave the previous list in place
        }
        finally
        {
            _loadingApps = false;
        }
    }

    // Looks for the installed apps
    private static (string Signature, List<AppEntry>? Apps) QueryApps(string previousSignature)
    {
#if ANDROID
        var context = Android.App.Application.Context;
        var pm = context.PackageManager!;

        var intent = new Intent(Intent.ActionMain);
        intent.AddCategory(Intent.CategoryLauncher);

        var results = pm.QueryIntentActivities(intent, (PackageInfoFlags)0);

        var signature = string.Join('|', results
            .Select(r => $"{r.ActivityInfo?.PackageName}/{r.ActivityInfo?.Name}")
            .OrderBy(s => s, StringComparer.Ordinal));

        if (signature == previousSignature)
            return (signature, null);

        // Grabs the label, name, package name, and Icon
        var list = new List<AppEntry>();
        foreach (var info in results)
        {
            var activity = info.ActivityInfo;
            if (activity?.PackageName is null || activity.Name is null)
                continue;
            if (activity.PackageName == context.PackageName)
                continue; // hide the launcher itself

            var label = info.LoadLabel(pm)?.ToString() ?? activity.PackageName;
            list.Add(new AppEntry(label, activity.PackageName, activity.Name, IconToPng(info.LoadIcon(pm))));
        }
        // Sorts the apps itself inside the carousel
        list.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase));
        return (signature, list);
#else
        return (previousSignature, null);
#endif
    }

    // Converts the Icons to a png to be used in bind()
#if ANDROID
    private static byte[]? IconToPng(Android.Graphics.Drawables.Drawable? drawable)
    {
        if (drawable is null)
            return null;

        try
        {
            const int size = 96;
            using var bmp = Android.Graphics.Bitmap.CreateBitmap(
                size, size, Android.Graphics.Bitmap.Config.Argb8888!)!;
            var canvas = new Android.Graphics.Canvas(bmp);
            drawable.SetBounds(0, 0, size, size);
            drawable.Draw(canvas);

            using var ms = new MemoryStream();
            bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }
#endif

    // ------------------------------------------------------------------
    // Carousel construction (a small pool of reusable rows)
    // ------------------------------------------------------------------
    private void BuildSlots()
    {
        for (var s = 0; s < SlotCount; s++)
        {
            //The image
            var icon = new Image
            {
                WidthRequest = TileSize,
                HeightRequest = TileSize,
                Aspect = Aspect.AspectFill
            };

            // Border
            var tile = new Border
            {
                WidthRequest = TileSize,
                HeightRequest = TileSize,
                Padding = 0,
                StrokeThickness = 0,
                BackgroundColor = Color.FromArgb("#1C1C1E"),
                StrokeShape = new RoundRectangle { CornerRadius = 13 },
                Content = icon
            };

            // App name
            var caption = new Label
            {
                FontFamily = "JetBrainsMonoBold",
                FontSize = 12,
                CharacterSpacing = 0.5,
                TextColor = Colors.White,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Center,
                HorizontalTextAlignment = TextAlignment.End,
                MaximumWidthRequest = 150,
                MaxLines = 1,
                LineBreakMode = LineBreakMode.TailTruncation,
                Opacity = 0
            };

            // Progress ring 
            var ring = new RingDrawable();
            var ringView = new GraphicsView
            {
                Drawable = ring,
                WidthRequest = TileSize,
                HeightRequest = TileSize
            };

            var miniIcon = new Image
            {
                WidthRequest = MiniIconSize,
                HeightRequest = MiniIconSize,
                Aspect = Aspect.AspectFill
            };

            var miniTile = new Border
            {
                WidthRequest = MiniIconSize,
                HeightRequest = MiniIconSize,
                Padding = 0,
                StrokeThickness = 0,
                BackgroundColor = Color.FromArgb("#1C1C1E"),
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Content = miniIcon
            };

            var ringHost = new Grid
            {
                WidthRequest = TileSize,
                HeightRequest = TileSize,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Center,
                InputTransparent = true,
                Opacity = 0
            };
            ringHost.Add(ringView);
            ringHost.Add(miniTile);

            // Caption and ring share the cell left of the tile; they cross-fade.
            var row = new Grid
            {
                ColumnSpacing = 14,
                IsVisible = false,
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto)
                }
            };
            row.Add(caption, 0, 0);
            row.Add(ringHost, 0, 0);
            row.Add(tile, 1, 0);

            // Right-aligned inside the strip
            AbsoluteLayout.SetLayoutFlags(row, AbsoluteLayoutFlags.XProportional);
            AbsoluteLayout.SetLayoutBounds(row,
                new Rect(1, 0, AbsoluteLayout.AutoSize, AbsoluteLayout.AutoSize));

            Strip.Add(row);
            _slots[s] = new Slot
            {
                Row = row,
                Tile = tile,
                Icon = icon,
                Caption = caption,
                RingHost = ringHost,
                RingView = ringView,
                Ring = ring,
                MiniIcon = miniIcon
            };
        }
    }

    // Grabs from the _apps array, and replaces all the labels
    private void Bind(Slot slot, int index)
    {
        var app = _apps[index];

        slot.Index = index;
        slot.Caption.Text = app.Label.ToUpperInvariant();

        var bytes = app.IconPng;

        slot.Icon.Source = bytes is null
            ? null
            : ImageSource.FromStream(() => new MemoryStream(bytes));

        slot.MiniIcon.Source = bytes is null
            ? null
            : ImageSource.FromStream(() => new MemoryStream(bytes));
    }

    private void OnEdgePanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                if (_apps.Count == 0)
                    return; // still loading, or nothing to show

                this.AbortAnimation("collapse");
                _gestureActive = true;
                if (LauncherSettings.FollowThumb)
                    _thumbY = Math.Clamp(TouchDownY(), 120, Math.Max(120, Strip.Height - 140));
                _fingerX = _fingerY = 0;
                _anchorX = _anchorY = 0;
                _scrollBase = _scrollTarget = _scroll = Math.Clamp(_lastScroll, 0, MaxScroll); // resume where you left off
                _activeIndex = Math.Clamp((int)Math.Round(_scroll / Pitch), 0, _apps.Count - 1);
                _snapped = true;
                _lastMoveUtc = _anchorUtc = _lastFrame = DateTime.UtcNow;
                SetHoldProgress(0);
                _frameTimer?.Start();
                LayoutCarousel();
                break;

            case GestureStatus.Running:
                if (!_gestureActive) return;

                // Left drag = open the column.
                SetReveal(Math.Clamp(-e.TotalX * Side / RevealDistance, 0, 1));

                _fingerX = e.TotalX;
                _fingerY = e.TotalY;
                UpdateScrollTarget();

                // Real movement (beyond jitter) cancels any hold in progress.
                if (Math.Abs(_fingerX - _anchorX) > HoldMoveTolerance ||
                    Math.Abs(_fingerY - _anchorY) > HoldMoveTolerance)
                {
                    _anchorX = _fingerX;
                    _anchorY = _fingerY;
                    _lastMoveUtc = DateTime.UtcNow;
                    _snapped = false;
                    RestartHold();
                }
                break;

            case GestureStatus.Completed:
                EndGesture(allowLaunch: true);
                break;

            case GestureStatus.Canceled:
                EndGesture(allowLaunch: false);
                break;
        }
    }

    // Finger offset -> where the list wants to be (inside the fine zone, dampened by sensitivity).
    private void UpdateScrollTarget()
    {
        var fine = Math.Clamp(_fingerY, -FineZone, FineZone) * ScrollSensitivity;
        _scrollTarget = Math.Clamp(_scrollBase + ScrollDirection * fine, 0, MaxScroll);
    }

    // Per-frame work: auto-scroll, snapping, smoothing and the hold ring.
    private void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var dt = Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        _lastFrame = now;

        if (!_gestureActive || _apps.Count == 0)
            return;

        var slack = FineZone * ScrollSensitivity;

        // 1) Past the fine zone the list keeps moving on its own, so a long list stays reachable.
        var excess = _fingerY - Math.Clamp(_fingerY, -FineZone, FineZone);
        if (excess != 0)
        {
            var speed = Math.Clamp(excess, -MaxOvershoot, MaxOvershoot) * AutoScrollGain; // dp/s
            var before = _scrollBase;
            _scrollBase = Math.Clamp(_scrollBase + ScrollDirection * speed * dt, -slack, MaxScroll + slack);

            if (_scrollBase != before)
            {
                _lastMoveUtc = now;
                _snapped = false;
                UpdateScrollTarget();
            }
        }
        // 2) Finger idle: snap the list so an app sits exactly on the target line.
        else if (!_snapped && (now - _lastMoveUtc).TotalSeconds > SnapIdleSeconds)
        {
            var snapped = Math.Clamp(Math.Round(_scrollTarget / Pitch) * Pitch, 0, MaxScroll);
            _scrollBase += snapped - _scrollTarget;
            UpdateScrollTarget();
            _snapped = true;
        }

        // 3) Ease the visible position toward the target (this is the "heavy" dampened feel).
        var diff = _scrollTarget - _scroll;
        if (Math.Abs(diff) > 0.01)
        {
            _scroll = Math.Abs(diff) < 0.05
                ? _scrollTarget
                : _scroll + diff * (1 - Math.Exp(-dt / ScrollSmoothingSeconds));
            LayoutCarousel();
        }

        // 4) Hold-to-launch ring: only counts while the column is open and the list is at rest.
        var settled = Math.Abs(_scrollTarget - _scroll) < 1.0;
        if (!settled || _reveal < CommitThreshold)
        {
            RestartHold();
            return;
        }

        var held = (now - _anchorUtc).TotalSeconds - HoldStartDelaySeconds;
        var progress = Math.Clamp(held / HoldToLaunchSeconds, 0, 1);
        SetHoldProgress(progress);

        if (progress >= 1)
            FinishAndLaunch();
    }

    private void RestartHold()
    {
        _anchorUtc = DateTime.UtcNow;
        SetHoldProgress(0);
    }

    private void SetHoldProgress(double progress)
    {
        if (progress == _holdProgress)
            return;

        _holdProgress = progress;
        ApplyHoldVisual();
    }

    private void ApplyHoldVisual()
    {
        var holding = _holdProgress > 0;

        foreach (var slot in _slots)
        {
            var ringOn = holding && slot.Index == _activeIndex && slot.Row.IsVisible;

            slot.RingHost.Opacity = ringOn ? 1 : 0;
            slot.Caption.Opacity = ringOn ? 0 : slot.CaptionOpacity;

            if (ringOn)
            {
                slot.Ring.Progress = (float)_holdProgress;
                slot.RingView.Invalidate();
            }
        }
    }

    private void EndGesture(bool allowLaunch)
    {
        ApplyGestureExclusion();
        _frameTimer?.Stop();

        if (!_gestureActive)
            return;

        if (allowLaunch && LaunchOnRelease && _reveal >= CommitThreshold)
        {
            FinishAndLaunch();
        }
        else
        {
            _gestureActive = false;
            _lastScroll = Math.Clamp(Math.Round(_scrollTarget / Pitch) * Pitch, 0, MaxScroll);
            SetHoldProgress(0);
            Collapse();
        }
    }

    private void FinishAndLaunch()
    {
        _gestureActive = false;
        _frameTimer?.Stop();
        _lastScroll = Math.Clamp(Math.Round(_scroll / Pitch) * Pitch, 0, MaxScroll);
        LaunchActive();
        SetHoldProgress(0);
        SetReveal(0);
    }

    private void Collapse()
    {
        if (LauncherSettings.ReduceMotion)
        {
            SetReveal(0);
            return;
        }

        new Animation(v => SetReveal(v), _reveal, 0, Easing.CubicIn)
            .Commit(this, "collapse", 16, 180);
    }

    private void SetReveal(double progress)
    {
        _reveal = progress;
        Strip.TranslationX = Side * (1 - progress) * HiddenOffset;
        Strip.Opacity = progress;
        Handle.Opacity = 1 - progress;
    }

    // What determines how the Carousel works, basically there are only 9 physical slots, if you go through the 10th app, the end will disappear
    // Basically FIFO, and the size of the app is determined by how far it is from the selected array slot
    private void LayoutCarousel()
    {
        if (Strip.Height <= 0)
            return;

        if (_apps.Count == 0)
        {
            foreach (var slot in _slots)
                slot.Row.IsVisible = false;
            return;
        }

        var centerY = CenterY;
        var center = (int)Math.Round(_scroll / Pitch);



        for (var i = center - HalfWindow; i <= center + HalfWindow; i++)
        {
            // Index i always maps to the same slot, so only one slot re-binds per step.
            var slot = _slots[((i % SlotCount) + SlotCount) % SlotCount];

            if (i < 0 || i >= _apps.Count)
            {
                slot.Row.IsVisible = false;
                slot.Index = int.MinValue;
                continue;
            }

            if (slot.Index != i)
                Bind(slot, i);

            var dist = i * Pitch - _scroll;
            var d = Math.Abs(dist) / Pitch;                  // 0 = on target, 1 = neighbor, 2 = far

            if (d >= VisibleHalf + 1)
            {
                slot.Row.IsVisible = false;
                continue;
            }

            slot.Row.IsVisible = true;
            slot.Row.TranslationY = centerY - TileSize / 2 + dist;

            var scale = Math.Max(0.6, 1 - 0.15 * d);         // 100% / 85% / 70%
            slot.Tile.Scale = scale;
            var baseOpacity = d <= 1 ? 1 - 0.35 * d : d <= 2 ? 0.65 - 0.25 * (d - 1) : 0.4;
            slot.Tile.Opacity = baseOpacity * Math.Clamp(VisibleHalf + 1 - d, 0, 1);
            slot.CaptionOpacity = Math.Clamp(1 - d * 2, 0, 1); // name only near the target
            slot.Tile.TranslationX = Side * ((1 - scale) * TileSize / 2 + 0.9 * d * d);
        }

        var active = Math.Clamp(center, 0, _apps.Count - 1);
        if (active != _activeIndex)
        {
            _activeIndex = active;
            RestartHold();
            Tick();
        }

        ApplyHoldVisual();
    }

    // Centers the touch zone on the 63% line so it lines up with the carousel target.
    private void PositionEdgeZone()
    {
        if (Root.Height <= 0)
            return;

        if (LauncherSettings.FollowThumb)
        {
            // Full-height zone, kept clear of the corner buttons.
            EdgeZone.VerticalOptions = LayoutOptions.Fill;
            EdgeZone.HeightRequest = -1;
            EdgeZone.Margin = new Thickness(0, 100, 0, 90 + NavInset);
            return;
        }

        EdgeZone.VerticalOptions = LayoutOptions.Start;
        EdgeZone.HeightRequest = 200;
        EdgeZone.Margin = new Thickness(0, Root.Height * CenterFraction - 100, 0, 0);
    }

    // Stops Android's edge-back gesture from stealing the swipe in this zone.
    private void ApplyGestureExclusion()
    {
#if ANDROID
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
            return;

        if (EdgeZone.Handler?.PlatformView is Android.Views.View view && view.Width > 0 && view.Height > 0)
        {
            var density = view.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
            var max = (int)(200 * density);
            int top = 0, bottom = view.Height;

            if (bottom > max)
            {
                var c = (int)((CenterY - EdgeZone.Y) * density);
                top = Math.Clamp(c - max / 2, 0, view.Height - max);
                bottom = top + max;
            }

            view.SystemGestureExclusionRects = new List<Android.Graphics.Rect>
        {
            new(0, top, view.Width, bottom)
        };
        }
#endif
    }

    // ------------------------------------------------------------------
    // Launching apps
    // ------------------------------------------------------------------
    private void LaunchActive()
    {
#if ANDROID
        if (_apps.Count == 0)
            return;

        var app = _apps[Math.Clamp(_activeIndex, 0, _apps.Count - 1)];
        LaunchApp(app);   // defined in MainPage.Drawer.cs
#endif
    }

    // ------------------------------------------------------------------
    // Default launcher handling
    // ------------------------------------------------------------------
#if ANDROID
    private const int RequestHomeRole = 1001;
#endif

    private void OnSetDefaultClicked(object? sender, EventArgs e) => RequestDefaultLauncher();

    private void OnDateDoubleTapped(object? sender, TappedEventArgs e) => OpenHomeSettings();

    private bool _checkingDefault;

    private async void RefreshDefaultButton()
    {
        if (_checkingDefault)
            return;

        _checkingDefault = true;
        try
        {
            var isDefault = await Task.Run(IsDefaultLauncher);
            SetDefaultButton.IsVisible = !isDefault;
        }
        catch { }
        finally { _checkingDefault = false; }
    }

    private static bool IsDefaultLauncher()
    {
#if ANDROID
        var context = Android.App.Application.Context;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var roleManager = context.GetSystemService(Context.RoleService) as RoleManager;
            return roleManager?.IsRoleHeld(RoleManager.RoleHome) ?? false;
        }

        var intent = new Intent(Intent.ActionMain);
        intent.AddCategory(Intent.CategoryHome);
        var resolved = context.PackageManager?.ResolveActivity(intent, PackageInfoFlags.MatchDefaultOnly);
        return resolved?.ActivityInfo?.PackageName == context.PackageName;
#else
        return true; // hides the button on platforms without a launcher concept
#endif
    }

    // ------------------------------------------------------------------
    // Bottom corner buttons
    // ------------------------------------------------------------------

    // Bottom-left "+": favorites editor.
    private void OnAddAppClicked(object? sender, TappedEventArgs e)
    {
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
        OpenEditor();
    }

    // Bottom-right 4-grid: full app drawer.
    private void OnAllAppsClicked(object? sender, TappedEventArgs e)
    {
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
        OpenDrawer();
    }

    private static void RequestDefaultLauncher()
    {
#if ANDROID
        var activity = Platform.CurrentActivity;
        if (activity is null)
            return;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var roleManager = activity.GetSystemService(Context.RoleService) as RoleManager;

            if (roleManager is not null &&
                roleManager.IsRoleAvailable(RoleManager.RoleHome) &&
                !roleManager.IsRoleHeld(RoleManager.RoleHome))
            {
                var request = roleManager.CreateRequestRoleIntent(RoleManager.RoleHome);
                activity.StartActivityForResult(request, RequestHomeRole);
                return;
            }
        }

        OpenHomeSettings();
#endif
    }

    private static void OpenHomeSettings()
    {
#if ANDROID
        var activity = Platform.CurrentActivity;
        if (activity is null)
            return;

        try { activity.StartActivity(new Intent(Settings.ActionHomeSettings)); }
        catch (ActivityNotFoundException)
        {
            try { activity.StartActivity(new Intent(Settings.ActionSettings)); } catch { }
        }
#endif
    }

    // A launcher has no "exit"; back just closes the drawer/editor and keeps the user on the home screen.
    protected override bool OnBackButtonPressed()
    {
        if (!CloseSettings())
            CloseOverlays();
        return true;
    }
}
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;

namespace MinimalLauncher;

[Activity(
    Theme = "@style/LauncherSplash",
    MainLauncher = true,
    ExcludeFromRecents = true,
    LaunchMode = LaunchMode.SingleTask,
    ScreenOrientation = ScreenOrientation.Portrait,
    Exported = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation |
                           ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[] { Intent.CategoryHome, Intent.CategoryDefault })]
public class MainActivity : MauiAppCompatActivity
{
    // ---- Shared with MainPage ----
    public static float LastDownRawY;
    public static event Action? FocusGained;
    public static event Action? HomePressed;
    public static event Action<int, Result, Intent?>? ActivityResultReceived;

    // Widget stack swipe
    public static Android.Views.View? SwipeArea;
    public static Func<bool>? SwipeEnabled;
    public static event Action<float>? SwipeMoved;          // dx in dp
    public static event Action<float, float>? SwipeEnded;   // dx in dp, velocity in dp/s

    // Horizontal carousels inside sheets
    public static readonly List<Android.Views.View> HScrollers = new();

    private Android.Views.View? _activeH;
    private float _hDownX, _hDownY;
    private bool _swipeCandidate, _swiping;
    private VelocityTracker? _vt;

    public static event Action? ActivityStarted;
    public static event Action? ActivityStopped;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var window = Window;
        if (window is null)
            return;

        window.SetBackgroundDrawable(
            new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#000000")));

        WindowCompat.SetDecorFitsSystemWindows(window, false);

#pragma warning disable CA1422   // deprecated on API 35, still needed below it
        window.SetStatusBarColor(Android.Graphics.Color.Transparent);
        window.SetNavigationBarColor(Android.Graphics.Color.Transparent);
#pragma warning restore CA1422
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            window.NavigationBarContrastEnforced = false;
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (intent?.HasCategory(Intent.CategoryHome) == true)
            HomePressed?.Invoke();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        ActivityResultReceived?.Invoke(requestCode, resultCode, data);
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus)
            return;

        ApplyStatusBar();
        FocusGained?.Invoke();
    }

    public void ApplyStatusBar()
{
    var window = Window;
    if (window is null)
        return;

    if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes is { } attrs)
    {
        var mode = OperatingSystem.IsAndroidVersionAtLeast(30)
            ? LayoutInDisplayCutoutMode.Always
            : LayoutInDisplayCutoutMode.ShortEdges;

        if (attrs.LayoutInDisplayCutoutMode != mode)
        {
            attrs.LayoutInDisplayCutoutMode = mode;
            window.Attributes = attrs;
        }
    }

    var controller = WindowCompat.GetInsetsController(window, window.DecorView);
    if (controller is null)
        return;

    controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
    controller.AppearanceLightStatusBars = false;
    controller.AppearanceLightNavigationBars = false;

    if (LauncherSettings.ShowStatusBar)
        controller.Show(WindowInsetsCompat.Type.StatusBars());
    else
        controller.Hide(WindowInsetsCompat.Type.StatusBars());
}

    private static bool Inside(Android.Views.View v, float x, float y)
    {
        var loc = new int[2];
        v.GetLocationOnScreen(loc);
        return x >= loc[0] && x <= loc[0] + v.Width && y >= loc[1] && y <= loc[1] + v.Height;
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e is null)
            return base.DispatchTouchEvent(e);

        var density = Resources?.DisplayMetrics?.Density ?? 1f;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                LastDownRawY = e.RawY;
                _hDownX = e.RawX;
                _hDownY = e.RawY;
                _activeH = HScrollers.FirstOrDefault(v => v.IsAttachedToWindow && v.IsShown && Inside(v, e.RawX, e.RawY));

                _swiping = false;
                _swipeCandidate = SwipeEnabled?.Invoke() == true
                                  && SwipeArea is { IsShown: true } area
                                  && Inside(area, e.RawX, e.RawY);
                _vt?.Recycle();
                _vt = null;
                if (_swipeCandidate)
                {
                    _vt = VelocityTracker.Obtain();
                    _vt?.AddMovement(e);
                }
                break;

            case MotionEventActions.Move:
                if (_activeH is not null)
                {
                    var hx = Math.Abs(e.RawX - _hDownX);
                    var hy = Math.Abs(e.RawY - _hDownY);
                    var hslop = ViewConfiguration.Get(this)?.ScaledTouchSlop ?? 16;
                    if (hx > hslop && hx > hy)
                        _activeH.Parent?.RequestDisallowInterceptTouchEvent(true);
                }

                if (_swipeCandidate)
                {
                    _vt?.AddMovement(e);
                    var dx = e.RawX - _hDownX;
                    var dy = e.RawY - _hDownY;

                    if (!_swiping)
                    {
                        var slop = ViewConfiguration.Get(this)?.ScaledTouchSlop ?? 16;
                        if (Math.Abs(dx) > slop && Math.Abs(dx) > Math.Abs(dy) * 1.2f)
                        {
                            _swiping = true;

                            // The widget under the finger gets a cancel, then we own the rest of the gesture.
                            if (MotionEvent.Obtain(e) is { } cancel)
                            {
                                cancel.Action = MotionEventActions.Cancel;
                                base.DispatchTouchEvent(cancel);
                                cancel.Recycle();
                            }
                        }
                        else if (Math.Abs(dy) > slop)
                        {
                            _swipeCandidate = false;   // vertical drag: let the widget scroll
                        }
                    }

                    if (_swiping)
                    {
                        SwipeMoved?.Invoke(dx / density);
                        return true;
                    }
                }
                break;

            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                _activeH?.Parent?.RequestDisallowInterceptTouchEvent(false);
                _activeH = null;

                if (_swiping)
                {
                    _vt?.AddMovement(e);
                    _vt?.ComputeCurrentVelocity(1000);
                    var dx = (e.RawX - _hDownX) / density;
                    var vx = (_vt?.XVelocity ?? 0) / density;
                    var released = e.ActionMasked == MotionEventActions.Up;

                    _swiping = false;
                    _swipeCandidate = false;
                    _vt?.Recycle();
                    _vt = null;

                    SwipeEnded?.Invoke(released ? dx : 0, released ? vx : 0);
                    return true;
                }

                _swipeCandidate = false;
                _vt?.Recycle();
                _vt = null;
                break;
        }

        return base.DispatchTouchEvent(e);
    }

    protected override void OnStart()
    {
        base.OnStart();
        ActivityStarted?.Invoke();
    }

    protected override void OnStop()
    {
        base.OnStop();
        ActivityStopped?.Invoke();
    }
}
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
    Exported = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation |
                           ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
                           ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(
    new[] { Intent.ActionMain },
    Categories = new[] { Intent.CategoryHome, Intent.CategoryDefault })]
public class MainActivity : MauiAppCompatActivity
{
    public static float LastDownRawY;
    public static event Action? FocusGained;   // window focus back, bars re-hidden
    public static event Action? HomePressed;   // Home pressed while the launcher is already running

    public static event Action<int, Android.App.Result, Android.Content.Intent?>? ActivityResultReceived;

    protected override void OnActivityResult(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        ActivityResultReceived?.Invoke(requestCode, resultCode, data);
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        var window = Window;
        if (window is null)
            return;

        window.SetBackgroundDrawable(
            new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#121212")));

        // Same edge-to-edge behavior on every API level; the page measures the real insets itself.
        WindowCompat.SetDecorFitsSystemWindows(window, false);
        window.SetBackgroundDrawable(
    new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#121212")));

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

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus)
            return;

        HideStatusBar();
        FocusGained?.Invoke();
    }

    private void HideStatusBar()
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
                window.Attributes = attrs;   // must be set back to take effect
            }
        }

        var controller = WindowCompat.GetInsetsController(window, window.DecorView);
        if (controller is null)
            return;

        controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        controller.AppearanceLightStatusBars = false;       // light icons on the dark background
        controller.AppearanceLightNavigationBars = false;
        controller.Hide(WindowInsetsCompat.Type.StatusBars());
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e?.ActionMasked == MotionEventActions.Down)
            LastDownRawY = e.RawY;
        return base.DispatchTouchEvent(e);
    }
}
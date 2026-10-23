#if ANDROID
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using Android.App.Roles;
#endif

namespace MinimalLauncher;

public partial class MainPage : ContentPage
{
    private const int RequestHomeRole = 1001;

    private IDispatcherTimer? _timer;
    private string _lastClock = string.Empty;
    private string _lastDate = string.Empty;

    public MainPage()
    {
        InitializeComponent();
        UpdateDateTime();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        UpdateDateTime();
        RefreshDefaultButton();

        if (Window is not null)
        {
            Window.Activated -= OnWindowActivated;
            Window.Activated += OnWindowActivated;
        }

        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += OnTimerTick;
        }

        _timer.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _timer?.Stop();

        if (Window is not null)
            Window.Activated -= OnWindowActivated;
    }

    // Fires when returning from the system dialog or settings screen.
    private void OnWindowActivated(object? sender, EventArgs e) => RefreshDefaultButton();

    private void OnTimerTick(object? sender, EventArgs e) => UpdateDateTime();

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

    private void OnSetDefaultClicked(object? sender, EventArgs e) => RequestDefaultLauncher();

    private void RefreshDefaultButton() => SetDefaultButton.IsVisible = !IsDefaultLauncher();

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
        return false;
#endif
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

        // Fallback: open the system "Home app" settings page.
        activity.StartActivity(new Intent(Settings.ActionHomeSettings));
#endif
    }

    protected override bool OnBackButtonPressed() => true;
}
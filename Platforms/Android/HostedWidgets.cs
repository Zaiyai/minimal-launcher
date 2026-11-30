using Microsoft.Maui.Controls.Shapes;

namespace MinimalLauncher;

internal sealed record ProviderChoice(
    string Package, string Class, string AppLabel, string WidgetLabel,
    int MinWidthDp, int MinHeightDp, bool Fits, byte[]? Icon);

internal sealed record AddResult(string? Entry, string? Message);

internal static class HostedWidgets
{
    private const int HostId = 0x4D4C;                                  // same host id as before: existing ids stay ours
    private const int BindRequest = 0x4D41, ConfigureRequest = 0x4D42;  // must be < 0x10000 for AppCompat activities
    private const string PendingKey = "widget_pending_id";

    private static readonly Lazy<LauncherAppWidgetHost> LazyHost =
        new(() => new LauncherAppWidgetHost(Android.App.Application.Context, HostId));

    private static LauncherAppWidgetHost Host => LazyHost.Value;
    private static Android.Appwidget.AppWidgetManager Manager =>
        Android.Appwidget.AppWidgetManager.GetInstance(Android.App.Application.Context)!;

    private static bool _adding;
    private static (int Code, TaskCompletionSource<Android.App.Result> Tcs)? _flow;

    // ---- lifecycle ---------------------------------------------------
    public static void StartListening() { try { Host.StartListening(); } catch { } }
    public static void StopListening() { try { Host.StopListening(); } catch { } }
    public static void Release(int appWidgetId) { try { Host.DeleteAppWidgetId(appWidgetId); } catch { } }

    // An id allocated for an add that never finished (process died during the consent screen).
    public static void ReleaseStalePending(IEnumerable<int> liveIds)
    {
        if (_adding)
            return;

        var pending = Preferences.Default.Get(PendingKey, 0);
        if (pending <= 0)
            return;

        if (!liveIds.Contains(pending))
            Release(pending);
        Preferences.Default.Remove(PendingKey);
    }

    public static void ClearPending() => Preferences.Default.Remove(PendingKey);

    // Forward from MauiProgram's lifecycle event (see below).
    public static bool OnActivityResult(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        if (_flow is { } f && f.Code == requestCode)
        {
            f.Tcs.TrySetResult(resultCode);
            return true;
        }
        return false;
    }

    // ---- provider list ----------------------------------------------
    public static List<ProviderChoice> LoadProviders(int slotDp)
    {
        var ctx = Android.App.Application.Context;
        var pm = ctx.PackageManager!;
        var metrics = ctx.Resources!.DisplayMetrics!;
        var result = new List<ProviderChoice>();

        foreach (var info in Manager.InstalledProviders ?? new List<Android.Appwidget.AppWidgetProviderInfo>())
        {
            try
            {
                var cn = info.Provider;
                if (cn?.PackageName is null || cn.ClassName is null)
                    continue;
                if (((int)info.WidgetCategory & 1) == 0)
                    continue;   // keyguard-only widgets can't live on a home screen

                var (_, _, minW, minH) = Layout(info, metrics.Density, slotDp);
                string? app = null;
                try { app = pm.GetApplicationLabel(pm.GetApplicationInfo(cn.PackageName, (Android.Content.PM.PackageInfoFlags)0))?.ToString(); }
                catch { }
                var label = info.LoadLabel(pm)?.Trim();

                result.Add(new ProviderChoice(
                    cn.PackageName, cn.ClassName,
                    string.IsNullOrWhiteSpace(app) ? cn.PackageName : app,
                    string.IsNullOrWhiteSpace(label) ? cn.ShortClassName ?? cn.ClassName : label,
                    minW, minH, minW <= slotDp + 2 && minH <= slotDp + 2,
                    ToPng(info.LoadIcon(ctx, (int)metrics.DensityDpi), 96)));
            }
            catch { }   // one misbehaving provider must not hide the rest
        }

        result.Sort((a, b) =>
        {
            var c = string.Compare(a.AppLabel, b.AppLabel, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : string.Compare(a.WidgetLabel, b.WidgetLabel, StringComparison.CurrentCultureIgnoreCase);
        });
        return result;
    }

    // MinWidth/MinHeight/MinResize* are reported in px. A resizable axis fills the slot;
    // a fixed axis keeps the size the provider declared (capped to the slot).
    private static (int W, int H, int MinW, int MinH) Layout(Android.Appwidget.AppWidgetProviderInfo info, float density, int slot)
    {
        var hr = ((int)info.ResizeMode & 1) != 0;   // RESIZE_HORIZONTAL
        var vr = ((int)info.ResizeMode & 2) != 0;   // RESIZE_VERTICAL

        int Dp(int px) => (int)Math.Ceiling(px / density);
        int Needed(int min, int minResize, bool resizable) =>
            Dp(resizable && minResize > 0 ? Math.Min(min, minResize) : min);
        int Fixed(int declaredPx) => declaredPx > 0 ? Math.Min(Dp(declaredPx), slot) : slot;

        return (hr ? slot : Fixed(info.MinWidth),
                vr ? slot : Fixed(info.MinHeight),
                Needed(info.MinWidth, info.MinResizeWidth, hr),
                Needed(info.MinHeight, info.MinResizeHeight, vr));
    }

    private static byte[]? ToPng(Android.Graphics.Drawables.Drawable? drawable, int px)
    {
        if (drawable is null)
            return null;
        try
        {
            using var bmp = Android.Graphics.Bitmap.CreateBitmap(px, px, Android.Graphics.Bitmap.Config.Argb8888!)!;
            using var canvas = new Android.Graphics.Canvas(bmp);
            drawable.SetBounds(0, 0, px, px);
            drawable.Draw(canvas);
            using var ms = new MemoryStream();
            bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, ms);
            return ms.ToArray();
        }
        catch { return null; }
    }

    public static async Task<ProviderChoice?> PickProviderAsync(INavigation nav, int slotDp)
    {
        var providers = await Task.Run(() => LoadProviders(slotDp));
        var page = new WidgetPickerPage(providers, slotDp);
        await nav.PushModalAsync(page, true);
        return await page.Result;
    }

    // ---- add flow: allocate -> bind (system consent if needed) -> configure -> entry ----
    public static async Task<AddResult> AddAsync(ProviderChoice choice)
    {
        if (_adding)
            return new AddResult(null, "Another widget is already being added.");
        if (Platform.CurrentActivity is not { } activity)
            return new AddResult(null, "Can't add a widget right now.");

        _adding = true;
        var id = 0;
        var added = false;
        try
        {
            var mgr = Android.Appwidget.AppWidgetManager.GetInstance(activity)!;
            var provider = new Android.Content.ComponentName(choice.Package, choice.Class);

            id = Host.AllocateAppWidgetId();
            Preferences.Default.Set(PendingKey, id);

            // Never bind silently: if Android won't allow it directly, show its consent screen.
            if (!mgr.BindAppWidgetIdIfAllowed(id, provider))
            {
                var intent = new Android.Content.Intent(Android.Appwidget.AppWidgetManager.ActionAppwidgetBind);
                intent.PutExtra(Android.Appwidget.AppWidgetManager.ExtraAppwidgetId, id);
                intent.PutExtra(Android.Appwidget.AppWidgetManager.ExtraAppwidgetProvider, provider);

                if (await RunForResultAsync(BindRequest, () => activity.StartActivityForResult(intent, BindRequest)) != Android.App.Result.Ok)
                    return new AddResult(null, null);   // user declined
            }

            var info = mgr.GetAppWidgetInfo(id);
            if (info?.Provider is null)
                return new AddResult(null, "Android didn't bind that widget.");

            if (info.Configure is not null)
            {
                var optional = OperatingSystem.IsAndroidVersionAtLeast(31) &&
                               info.WidgetFeatures.HasFlag(Android.Appwidget.WidgetFeatures.ConfigurationOptional);

                var result = await RunForResultAsync(ConfigureRequest, () =>
                    Host.StartAppWidgetConfigureActivityForResult(activity, id, 0, ConfigureRequest, null));

                if (result != Android.App.Result.Ok && !optional)
                    return new AddResult(null, null);   // configuration cancelled
            }

            added = true;
            return new AddResult(new NativeWidgetEntry(id, info.Provider.PackageName, info.Provider.ClassName).Format(), null);
        }
        catch (Exception ex)
        {
            return new AddResult(null, $"Couldn't add that widget ({ex.GetType().Name}).");
        }
        finally
        {
            if (!added && id > 0)
            {
                Release(id);
                ClearPending();
            }
            _adding = false;
        }
    }

    private static async Task<Android.App.Result> RunForResultAsync(int code, Action start)
    {
        var tcs = new TaskCompletionSource<Android.App.Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        _flow = (code, tcs);
        try
        {
            start();
            return await tcs.Task;
        }
        finally { _flow = null; }
    }

    // ---- display -----------------------------------------------------
    public static string Title(NativeWidgetEntry entry)
    {
        try
        {
            var label = Manager.GetAppWidgetInfo(entry.AppWidgetId)?.LoadLabel(Android.App.Application.Context.PackageManager!)?.Trim();
            if (!string.IsNullOrEmpty(label))
                return label;
        }
        catch { }
        return entry.Package ?? "Widget";
    }

    // Returns false (and a placeholder) when the provider is gone. The id is NOT released,
    // so a provider that was only temporarily unavailable comes back by itself.
    public static bool TryCreate(NativeWidgetEntry entry, int slotDp, out View view)
    {
        try
        {
            var ctx = Android.App.Application.Context;
            var info = Manager.GetAppWidgetInfo(entry.AppWidgetId);
            if (info?.Provider is { } provider)
            {
                var (w, h, _, _) = Layout(info, ctx.Resources!.DisplayMetrics!.Density, slotDp);
                ApplySize(entry.AppWidgetId, w, h);

                var native = Host.CreateView(ctx, entry.AppWidgetId, info);
                if (native is HostedAppWidgetView hosted)
                {
                    var package = provider.PackageName;
                    hosted.LongPress = () => OpenApp(package);
                }

                view = new NativeWidgetView
                {
                    WidthRequest = w,
                    HeightRequest = h,
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.Center,
                    Native = native
                };
                return true;
            }
        }
        catch { }

        view = Unavailable(entry);
        return false;
    }

    private static void ApplySize(int id, int wDp, int hDp)
    {
        var o = new Android.OS.Bundle();
        o.PutInt(Android.Appwidget.AppWidgetManager.OptionAppwidgetMinWidth, wDp);
        o.PutInt(Android.Appwidget.AppWidgetManager.OptionAppwidgetMaxWidth, wDp);
        o.PutInt(Android.Appwidget.AppWidgetManager.OptionAppwidgetMinHeight, hDp);
        o.PutInt(Android.Appwidget.AppWidgetManager.OptionAppwidgetMaxHeight, hDp);
        o.PutInt(Android.Appwidget.AppWidgetManager.OptionAppwidgetHostCategory, 1);   // WIDGET_CATEGORY_HOME_SCREEN
        Manager.UpdateAppWidgetOptions(id, o);
    }

    private static View Unavailable(NativeWidgetEntry e)
    {
        Label L(string text, double size, string color, bool bold = false) => new()
        {
            Text = text,
            FontFamily = LauncherSettings.FontFamily,
            FontSize = size,
            TextColor = Color.FromArgb(color),
            FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
            HorizontalTextAlignment = TextAlignment.Center
        };

        return new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                L("Widget unavailable", 13, "#FFFFFF", true),
                L(e.Package ?? "Its app may have been removed", 10, "#8A8A8A"),
                L("Remove it in Add widget, or reinstall the app.", 10, "#6C6C70")
            }
        };
    }

    private static void OpenApp(string? package)
    {
        var ctx = Platform.CurrentActivity ?? (Android.Content.Context)Android.App.Application.Context;
        try
        {
            var intent = package is null ? null : ctx.PackageManager?.GetLaunchIntentForPackage(package);
            if (intent is null)
            {
                Android.Widget.Toast.MakeText(ctx, "Can't open that app", Android.Widget.ToastLength.Short)?.Show();
                return;
            }
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            ctx.StartActivity(intent);
        }
        catch { }
    }

        private sealed class LauncherAppWidgetHost : Android.Appwidget.AppWidgetHost
    {
        public LauncherAppWidgetHost(Android.Content.Context context, int hostId) : base(context, hostId) { }

        protected override Android.Appwidget.AppWidgetHostView OnCreateView(
            Android.Content.Context? context, int appWidgetId, Android.Appwidget.AppWidgetProviderInfo? appWidget) =>
            new HostedAppWidgetView(context!);
    }
}

// AOSP-style long press: watch from OnInterceptTouchEvent and only take over the gesture once the
// press has fired. Taps and widget controls reach the children as normal, and any movement past the
// touch slop (a swipe) or a child asking to own the gesture (scrolling) disarms the long press.
internal sealed class HostedAppWidgetView : Android.Appwidget.AppWidgetHostView
{
    private readonly Runner _runner;
    private readonly int _slop;
    private float _downX, _downY;
    private bool _armed, _fired;

    public Action? LongPress { get; set; }

    public HostedAppWidgetView(Android.Content.Context context) : base(context)
    {
        _runner = new Runner(Fire);
        _slop = Android.Views.ViewConfiguration.Get(context)?.ScaledTouchSlop ?? 8;
    }

    public override bool OnInterceptTouchEvent(Android.Views.MotionEvent? ev)
    {
        if (ev is null)
            return base.OnInterceptTouchEvent(ev);

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                _fired = false;
                _downX = ev.GetX();
                _downY = ev.GetY();
                Arm();
                break;
            case Android.Views.MotionEventActions.Move:
                if (_armed && (Math.Abs(ev.GetX() - _downX) > _slop || Math.Abs(ev.GetY() - _downY) > _slop))
                    Disarm();
                break;
            case Android.Views.MotionEventActions.PointerDown:
            case Android.Views.MotionEventActions.Up:
            case Android.Views.MotionEventActions.Cancel:
                Disarm();
                break;
        }

        return _fired;   // after the press fires, children get CANCEL and we swallow the rest
    }

    public override bool OnTouchEvent(Android.Views.MotionEvent? e) => _fired || base.OnTouchEvent(e);

    public override void RequestDisallowInterceptTouchEvent(bool disallowIntercept)
    {
        if (disallowIntercept)
            Disarm();   // a scrolling child owns the gesture
        base.RequestDisallowInterceptTouchEvent(disallowIntercept);
    }

    protected override void OnDetachedFromWindow()
    {
        Disarm();
        base.OnDetachedFromWindow();
    }

    private void Arm()
    {
        Disarm();
        _armed = true;
        PostDelayed(_runner, Android.Views.ViewConfiguration.LongPressTimeout);
    }

    private void Disarm()
    {
        _armed = false;
        RemoveCallbacks(_runner);
    }

    private void Fire()
    {
        if (!_armed)
            return;

        _armed = false;
        _fired = true;
        PerformHapticFeedback(Android.Views.FeedbackConstants.LongPress);
        LongPress?.Invoke();
    }

    private sealed class Runner : Java.Lang.Object, Java.Lang.IRunnable
    {
        private readonly Action _action;
        public Runner(Action action) => _action = action;
        public void Run() => _action();
    }
}

// Full-screen modal list of every home-screen widget provider, grouped by app.
internal sealed class WidgetPickerPage : ContentPage
{
    private readonly TaskCompletionSource<ProviderChoice?> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly int _slotDp;

    public Task<ProviderChoice?> Result => _result.Task;

    public WidgetPickerPage(IReadOnlyList<ProviderChoice> providers, int slotDp)
    {
        _slotDp = slotDp;
        BackgroundColor = Color.FromArgb("#111113");

        var list = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(20, 0, 20, 32) };
        if (providers.Count == 0)
            list.Add(Text("No app widgets found.", 13, "#8A8A8A"));

        string? app = null;
        foreach (var p in providers)
        {
            if (p.AppLabel != app)
            {
                app = p.AppLabel;
                var group = Text(app.ToUpperInvariant(), 11, "#6C6C70");
                group.Margin = new Thickness(0, 14, 0, 2);
                list.Add(group);
            }
            list.Add(BuildRow(p));
        }

        var cancel = new Button
        {
            Text = "Cancel",
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 14,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#2C2C2E"),
            CornerRadius = 20,
            HeightRequest = 40,
            Padding = new Thickness(22, 0),
            VerticalOptions = LayoutOptions.Start
        };
        cancel.Clicked += async (_, _) => await CloseAsync(null);

        var header = new Grid
        {
            Margin = new Thickness(20, 56, 20, 12),
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }
        };
        header.Add(new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Text("APP WIDGETS", 16, "#FFFFFF", true),
                Text("Android may ask you to allow the widget", 12, "#8A8A8A")
            }
        }, 0, 0);
        header.Add(cancel, 1, 0);

        var root = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        root.Add(header, 0, 0);
        root.Add(new ScrollView { Content = list }, 0, 1);
        Content = root;
    }

    private Border BuildRow(ProviderChoice p)
    {
        View icon = p.Icon is { } png
            ? new Image { WidthRequest = 36, HeightRequest = 36, VerticalOptions = LayoutOptions.Center, Source = ImageSource.FromStream(() => new MemoryStream(png)) }
            : new BoxView { WidthRequest = 36, HeightRequest = 36, CornerRadius = 8, Color = Color.FromArgb("#2C2C2E") };

        var size = $"{p.MinWidthDp}×{p.MinHeightDp} dp";
        var sub = p.Fits ? size : $"Needs {size} · too large for the {_slotDp} dp slot";

        var grid = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }
        };
        grid.Add(icon, 0, 0);
        grid.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { Text(p.WidgetLabel, 13, "#FFFFFF", true), Text(sub, 10, "#6C6C70") }
        }, 1, 0);

        var row = new Border
        {
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Padding = 12,
            Opacity = p.Fits ? 1 : 0.45,
            Content = grid
        };
        row.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await PickAsync(p)) });
        return row;
    }

    private async Task PickAsync(ProviderChoice p)
    {
        if (!p.Fits)
        {
            await DisplayAlertAsync("Too large",
                $"{p.WidgetLabel} needs at least {p.MinWidthDp}×{p.MinHeightDp} dp, but the widget slot is {_slotDp}×{_slotDp} dp.", "OK");
            return;
        }
        await CloseAsync(p);
    }

    private async Task CloseAsync(ProviderChoice? choice)
    {
        _result.TrySetResult(choice);   // set first: OnDisappearing must not win with null
        await Navigation.PopModalAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _result.TrySetResult(null);     // system back
    }

    private static Label Text(string text, double size, string color, bool bold = false) => new()
    {
        Text = text,
        FontFamily = LauncherSettings.FontFamily,
        FontSize = size,
        TextColor = Color.FromArgb(color),
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None
    };
}
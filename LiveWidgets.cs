using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls.Shapes;
using Path = System.IO.Path;

namespace MinimalLauncher;

// Live versions of the Weather, Music and Fitness widgets.
public partial class MainPage
{
    // Called when the page appears. Never shows a permission prompt by itself.
    private void StartLiveData()
    {
        if (_widgetStack.Contains("builtin:weather"))
            _ = WeatherData.RefreshAsync();
        if (_widgetStack.Contains("builtin:music"))
            MusicData.Start();
        if (_widgetStack.Contains("builtin:fitness"))
            _ = StepData.StartAsync(false);
        if (_widgetStack.Contains("builtin:calendar"))
            _ = CalendarData.RefreshAsync(false);
        if (_widgetStack.Contains("builtin:screentime"))
            _ = ScreenTimeData.RefreshAsync();
    }

    private void StopLiveData()
    {
        MusicData.Stop();   // step counting stays registered so the daily count keeps accumulating
    }

    // Adding a widget is the moment we may ask for its permission.
    private static void OnBuiltInAdded(string id)
    {
        switch (id)
        {
            case "weather":
                _ = WeatherData.RefreshAsync(force: true, askPermission: true);
                break;
            case "music":
                MusicData.Start();
                break;
            case "fitness":
                _ = StepData.StartAsync(true);
                break;
            case "calendar":
                _ = CalendarData.RefreshAsync(true);
                break;
            case "screentime":
                if (ScreenTimeData.CheckAccess())
                    _ = ScreenTimeData.RefreshAsync();
                else
                    ScreenTimeData.OpenAccessSettings();
                break;
        }
    }

    private static TapGestureRecognizer TapTo(Action action) => new() { Command = new Command(action) };

    private static void OnDoubleTap(View view, Action action) =>
    view.GestureRecognizers.Add(new TapGestureRecognizer
    {
        NumberOfTapsRequired = 2,
        Command = new Command(() =>
        {
            try { action(); }
            catch { AppOpener.ShowToast("Couldn't open that app"); }
        })
    });
    // ------------------------------------------------------------------
    // Weather
    // ------------------------------------------------------------------
    private static View BuildWeather()
    {
        var temp = new Label { Text = "--°", FontFamily = LauncherSettings.FontFamily, FontSize = 56, TextColor = Colors.White };
        var cond = Mono("Loading…", 13, bold: true);
        var hl = Mono(" ", 10, "#8A8A8A");

        var row = new Grid
        {
            Margin = new Thickness(0, 14, 0, 0),
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) }
        };
        var hours = new (Label Time, Label Temp)[4];
        for (var i = 0; i < hours.Length; i++)
        {
            hours[i] = (Mono("--", 9, "#6C6C70"), Mono("--°", 12, bold: true));
            row.Add(new VerticalStackLayout { Spacing = 2, Children = { hours[i].Time, hours[i].Temp } }, i, 0);
        }

        void Render()
        {
            var s = WeatherData.Current;
            if (s is null)
            {
                temp.Text = "--°";
                cond.Text = WeatherData.Status;
                hl.Text = " ";
                return;
            }

            temp.Text = $"{Math.Round(s.Temp)}°";
            cond.Text = s.Condition;
            hl.Text = $"H {Math.Round(s.High)}° · L {Math.Round(s.Low)}°";
            for (var i = 0; i < hours.Length; i++)
            {
                var has = i < s.Hours.Length;
                hours[i].Time.Text = has ? s.Hours[i].Label : string.Empty;
                hours[i].Temp.Text = has ? $"{Math.Round(s.Hours[i].Temp)}°" : string.Empty;
            }
        }

        WeatherData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 4,
            Children = { Mono("WEATHER", 9, "#6C6C70"), temp, cond, hl, row }
        };
        root.GestureRecognizers.Add(TapTo(() => _ = WeatherData.RefreshAsync(force: true, askPermission: true)));   // tap = refresh
        OnDoubleTap(root, AppOpener.Weather);
        return root;
    }

    // ------------------------------------------------------------------
    // Music
    // ------------------------------------------------------------------
    private static View BuildMusic()
    {
        var title = Mono("Nothing playing", 15, bold: true);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var sub = Mono("Start a track in your music app", 10, "#8A8A8A");
        sub.MaxLines = 1;
        sub.LineBreakMode = LineBreakMode.TailTruncation;

        var prev = Mono("⏮", 22);
        var play = Mono("▶", 26);
        var next = Mono("⏭", 22);
        foreach (var b in new[] { prev, play, next })
            b.Padding = new Thickness(8);

        var controls = new HorizontalStackLayout
        {
            Spacing = 16,
            Margin = new Thickness(0, 20, 0, 0),
            HorizontalOptions = LayoutOptions.Center,
            IsVisible = false,
            Children = { prev, play, next }
        };

        var allowText = Mono("Allow media access", 12, "#000000", bold: true);
        allowText.VerticalOptions = LayoutOptions.Center;
        var allow = new Border
        {
            BackgroundColor = Colors.White,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            HeightRequest = 34,
            Padding = new Thickness(16, 0),
            Margin = new Thickness(0, 18, 0, 0),
            HorizontalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = allowText
        };

        prev.GestureRecognizers.Add(TapTo(MusicData.Previous));
        play.GestureRecognizers.Add(TapTo(MusicData.PlayPause));
        next.GestureRecognizers.Add(TapTo(MusicData.Next));
        allow.GestureRecognizers.Add(TapTo(MusicData.OpenAccessSettings));

        void Render()
        {
            switch (MusicData.Status)
            {
                case MusicData.Mode.NoAccess:
                    title.Text = "Media access needed";
                    sub.Text = "Show what's playing here";
                    break;
                case MusicData.Mode.Active:
                    title.Text = string.IsNullOrEmpty(MusicData.Title) ? "Playing" : MusicData.Title;
                    sub.Text = MusicData.Artist;
                    break;
                default:
                    title.Text = "Nothing playing";
                    sub.Text = "Start a track in your music app";
                    break;
            }

            allow.IsVisible = MusicData.Status == MusicData.Mode.NoAccess;
            controls.IsVisible = MusicData.Status == MusicData.Mode.Active;
            play.Text = MusicData.Playing ? "⏸" : "▶";
        }

        MusicData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 4,
            Children = { Mono("MUSIC", 9, "#6C6C70"), title, sub, allow, controls }
        };
        OnDoubleTap(root, AppOpener.Music);
        return root;
    }

    // ------------------------------------------------------------------
    // Fitness
    // ------------------------------------------------------------------
    private static View BuildFitness()
    {
        var drawable = new RingDrawable { Progress = 0, Accent = Accent };
        var ring = new GraphicsView
        {
            Drawable = drawable,
            WidthRequest = 104,
            HeightRequest = 104,
            HorizontalOptions = LayoutOptions.Center
        };
        var count = Mono("--", 16, bold: true);
        var goal = Mono("of 8,000", 9, "#8A8A8A");
        count.HorizontalOptions = goal.HorizontalOptions = LayoutOptions.Center;
        var center = new VerticalStackLayout
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { count, goal }
        };

        var dist = Mono("--", 11, bold: true);
        var active = Mono("--", 11, bold: true);
        var burn = Mono("--", 11, bold: true);
        var stats = new Grid
        {
            Margin = new Thickness(0, 12, 0, 0),
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star), new(GridLength.Star) }
        };
        stats.Add(new VerticalStackLayout { Spacing = 2, Children = { Mono("Distance", 8, "#6C6C70"), dist } }, 0, 0);
        stats.Add(new VerticalStackLayout { Spacing = 2, Children = { Mono("Active", 8, "#6C6C70"), active } }, 1, 0);
        stats.Add(new VerticalStackLayout { Spacing = 2, Children = { Mono("Burn", 8, "#6C6C70"), burn } }, 2, 0);

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 6,
            Children =
            {
                Mono("STEPS", 9, "#6C6C70"),
                new Grid { HeightRequest = 104, Children = { ring, center } },
                stats
            }
        };

        void Render()
        {
            var ok = StepData.Status.Length == 0;
            var steps = StepData.Steps;

            count.Text = ok ? steps.ToString("N0") : "–";
            goal.Text = ok ? $"of {StepData.Goal:N0}" : StepData.Status;
            drawable.Progress = ok ? (float)Math.Min(1.0, steps / (double)StepData.Goal) : 0f;
            ring.Invalidate();

            // Rough estimates from the step count (0.75 m stride, 100 steps/min, 0.04 kcal/step).
            dist.Text = ok ? $"{steps * 0.00075:0.0} km" : "--";
            active.Text = ok ? $"{steps / 100} min" : "--";
            burn.Text = ok ? $"{steps * 0.04:0} kcal" : "--";
        }

        StepData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();
        root.GestureRecognizers.Add(TapTo(() => _ = StepData.StartAsync(true)));   // tap = (re)ask for permission
        OnDoubleTap(root, AppOpener.Fitness);
        return root;
    }
}

// ----------------------------------------------------------------------
// Weather data: Open-Meteo (free, no API key). Celsius.
// ----------------------------------------------------------------------
internal static class WeatherData
{
    internal sealed record Snapshot(double Temp, string Condition, double High, double Low, (string Label, double Temp)[] Hours);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static DateTime _lastFetch = DateTime.MinValue;
    private static bool _busy;

    public static Snapshot? Current { get; private set; }
    public static string Status { get; private set; } = "Loading…";
    public static event Action? Changed;

    public static async Task RefreshAsync(bool force = false, bool askPermission = false)
    {
        if (_busy || (!force && Current is not null && (DateTime.UtcNow - _lastFetch).TotalMinutes < 20))
            return;

        _busy = true;
        try
        {
            var (lat, lon) = await GetCoordinatesAsync(askPermission);
            if (double.IsNaN(lat))
            {
                Status = "Tap to allow location";
                return;
            }

            var latText = lat.ToString("0.####", CultureInfo.InvariantCulture);
            var lonText = lon.ToString("0.####", CultureInfo.InvariantCulture);
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + latText + "&longitude=" + lonText +
                      "&current=temperature_2m,weather_code&hourly=temperature_2m" +
                      "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=2";

            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var root = doc.RootElement;

            var cur = root.GetProperty("current");
            var temp = cur.GetProperty("temperature_2m").GetDouble();
            var code = cur.GetProperty("weather_code").GetInt32();
            var now = DateTime.Parse(cur.GetProperty("time").GetString()!, CultureInfo.InvariantCulture);

            var hourly = root.GetProperty("hourly");
            var times = hourly.GetProperty("time").EnumerateArray()
                .Select(t => DateTime.Parse(t.GetString()!, CultureInfo.InvariantCulture)).ToArray();
            var temps = hourly.GetProperty("temperature_2m").EnumerateArray().Select(t => t.GetDouble()).ToArray();

            var hours = new List<(string Label, double Temp)> { ("Now", temp) };
            var next = Array.FindIndex(times, t => t > now);
            if (next >= 0)
                for (var i = next; i < times.Length && hours.Count < 4; i++)
                    hours.Add((times[i].ToString("h tt", CultureInfo.InvariantCulture), temps[i]));

            var daily = root.GetProperty("daily");
            var high = daily.GetProperty("temperature_2m_max")[0].GetDouble();
            var low = daily.GetProperty("temperature_2m_min")[0].GetDouble();

            Current = new Snapshot(temp, Describe(code), high, low, hours.ToArray());
            Status = string.Empty;
            _lastFetch = DateTime.UtcNow;
        }
        catch
        {
            if (Current is null)
                Status = "Offline";   // keep the old reading if we have one
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    private static async Task<(double Lat, double Lon)> GetCoordinatesAsync(bool ask)
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted && ask)
                status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<Permissions.LocationWhenInUse>());

            if (status == PermissionStatus.Granted)
            {
                var loc = await Geolocation.Default.GetLastKnownLocationAsync()
                          ?? await Geolocation.Default.GetLocationAsync(
                              new GeolocationRequest(GeolocationAccuracy.Low, TimeSpan.FromSeconds(8)));
                if (loc is not null)
                {
                    Preferences.Default.Set("weather_lat", loc.Latitude);
                    Preferences.Default.Set("weather_lon", loc.Longitude);
                    return (loc.Latitude, loc.Longitude);
                }
            }
        }
        catch { }

        // Fall back to the last place we knew (works offline / without permission after the first time).
        return (Preferences.Default.Get("weather_lat", double.NaN), Preferences.Default.Get("weather_lon", double.NaN));
    }

    // WMO weather codes.
    private static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 => "Rain",
        >= 71 and <= 77 => "Snow",
        >= 80 and <= 82 => "Showers",
        85 or 86 => "Snow showers",
        >= 95 => "Thunderstorm",
        _ => "—"
    };
}

// ----------------------------------------------------------------------
// Music: reads whatever app is playing via MediaSessionManager.
// Needs "Notification access" turned on for this app (the listener service below is what grants it).
// ----------------------------------------------------------------------
[Android.App.Service(
    Label = "MinimalLauncher media access",
    Permission = "android.permission.BIND_NOTIFICATION_LISTENER_SERVICE",
    Exported = true)]
[Android.App.IntentFilterAttribute(new[] { "android.service.notification.NotificationListenerService" })]
public class MediaListenerService : Android.Service.Notification.NotificationListenerService { }

internal static class MusicData
{
    public enum Mode { NoAccess, Idle, Active }

    public static Mode Status { get; private set; } = Mode.NoAccess;
    public static string Title { get; private set; } = string.Empty;
    public static string Artist { get; private set; } = string.Empty;
    public static bool Playing { get; private set; }
    public static event Action? Changed;

    private static Android.Media.Session.MediaSessionManager? _msm;
    private static Android.Content.ComponentName? _component;
    private static SessionsListener? _sessions;
    private static Android.Media.Session.MediaController? _controller;
    private static ControllerCallback? _callback;

    public static bool HasAccess()
    {
        var ctx = Android.App.Application.Context;
        var enabled = Android.Provider.Settings.Secure.GetString(ctx.ContentResolver, "enabled_notification_listeners");
        return ctx.PackageName is { } pkg && enabled?.Contains(pkg, StringComparison.Ordinal) == true;
    }

    public static void Start()
    {
        if (!HasAccess())
        {
            Detach();
            Status = Mode.NoAccess;
            Changed?.Invoke();
            return;
        }

        try
        {
            var ctx = Android.App.Application.Context;
            _msm ??= ctx.GetSystemService(Android.Content.Context.MediaSessionService) as Android.Media.Session.MediaSessionManager;
            _component ??= new Android.Content.ComponentName(ctx, Java.Lang.Class.FromType(typeof(MediaListenerService)));

            if (_sessions is null)
            {
                _sessions = new SessionsListener();
                _msm!.AddOnActiveSessionsChangedListener(_sessions, _component);
            }

            Pick(_msm!.GetActiveSessions(_component));
        }
        catch
        {
            Status = Mode.NoAccess;
            Changed?.Invoke();
        }
    }

    public static void Stop()
    {
        try
        {
            if (_sessions is not null)
                _msm?.RemoveOnActiveSessionsChangedListener(_sessions);
        }
        catch { }

        _sessions = null;
        Detach();
    }

    private static void Detach()
    {
        try
        {
            if (_callback is not null)
                _controller?.UnregisterCallback(_callback);
        }
        catch { }

        _callback = null;
        _controller = null;
    }

    private static void Pick(IList<Android.Media.Session.MediaController>? list)
    {
        var best = list?.FirstOrDefault(c => c.PlaybackState?.State == Android.Media.Session.PlaybackStateCode.Playing)
                   ?? list?.FirstOrDefault();

        if (!Equals(best?.SessionToken, _controller?.SessionToken))
        {
            Detach();
            _controller = best;
            if (best is not null)
            {
                _callback = new ControllerCallback();
                best.RegisterCallback(_callback);
            }
        }

        Update();
    }

    private static void Update()
    {
        var c = _controller;
        if (c is null)
        {
            Status = Mode.Idle;
            Title = Artist = string.Empty;
            Playing = false;
        }
        else
        {
            Status = Mode.Active;
            Title = c.Metadata?.GetString(Android.Media.MediaMetadata.MetadataKeyTitle) ?? string.Empty;
            Artist = c.Metadata?.GetString(Android.Media.MediaMetadata.MetadataKeyArtist) ?? string.Empty;
            Playing = c.PlaybackState?.State == Android.Media.Session.PlaybackStateCode.Playing;
        }

        Changed?.Invoke();
    }

    public static void PlayPause()
    {
        var t = _controller?.GetTransportControls();
        if (t is null)
            return;
        if (Playing) t.Pause(); else t.Play();
    }

    public static void Next() => _controller?.GetTransportControls()?.SkipToNext();
    public static void Previous() => _controller?.GetTransportControls()?.SkipToPrevious();

    public static void OpenAccessSettings()
    {
        try
        {
            var intent = new Android.Content.Intent("android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS");
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            (Platform.CurrentActivity ?? (Android.Content.Context)Android.App.Application.Context).StartActivity(intent);
        }
        catch { }
    }
    private sealed class ControllerCallback : Android.Media.Session.MediaController.Callback
    {
        public override void OnPlaybackStateChanged(Android.Media.Session.PlaybackState? state) => Update();
        public override void OnMetadataChanged(Android.Media.MediaMetadata? metadata) => Update();
    }

    private sealed class SessionsListener : Java.Lang.Object, Android.Media.Session.MediaSessionManager.IOnActiveSessionsChangedListener
    {
        public void OnActiveSessionsChanged(IList<Android.Media.Session.MediaController>? controllers) => Pick(controllers);
    }
}

// ----------------------------------------------------------------------
// Fitness: the phone's step counter (cumulative since boot) turned into a per-day count.
// Counting starts from the first reading of each day, so steps taken before the launcher
// first sees the sensor that day are not included.
// ----------------------------------------------------------------------
internal sealed class ActivityRecognitionPermission : Permissions.BasePlatformPermission
{
    public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
        new[] { ("android.permission.ACTIVITY_RECOGNITION", true) };
}

internal static class StepData
{
    public const int Goal = 8000;

    public static int Steps { get; private set; }
    public static string Status { get; private set; } = "Tap to allow";
    public static event Action? Changed;

    private static Android.Hardware.SensorManager? _sm;
    private static Listener? _listener;

    public static async Task StartAsync(bool askPermission)
    {
        if (_listener is not null)
            return;

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var status = await Permissions.CheckStatusAsync<ActivityRecognitionPermission>();
            if (status != PermissionStatus.Granted && askPermission)
                status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<ActivityRecognitionPermission>());

            if (status != PermissionStatus.Granted)
            {
                Status = "Tap to allow";
                Changed?.Invoke();
                return;
            }
        }

        _sm ??= Android.App.Application.Context.GetSystemService(Android.Content.Context.SensorService) as Android.Hardware.SensorManager;
        var sensor = _sm?.GetDefaultSensor(Android.Hardware.SensorType.StepCounter);
        if (sensor is null)
        {
            Status = "No step sensor";
            Changed?.Invoke();
            return;
        }

        _listener = new Listener();
        _sm!.RegisterListener(_listener, sensor, Android.Hardware.SensorDelay.Normal, 60_000_000);   // batch up to 60 s
    }

    private static void Apply(float counter)
    {
        var prefs = Preferences.Default;
        var today = DateTime.Now.ToString("yyyyMMdd");
        var day = prefs.Get("steps_day", string.Empty);
        var baseValue = prefs.Get("steps_base", 0f);
        var offset = prefs.Get("steps_offset", 0f);
        var last = prefs.Get("steps_last", 0f);

        if (day != today)
        {
            baseValue = counter;   // new day: start counting from here
            offset = 0f;
        }
        else if (counter < last)
        {
            offset += last - baseValue;   // phone rebooted: the sensor restarted from zero
            baseValue = 0f;
        }

        prefs.Set("steps_day", today);
        prefs.Set("steps_base", baseValue);
        prefs.Set("steps_offset", offset);
        prefs.Set("steps_last", counter);

        Steps = (int)Math.Max(0, offset + counter - baseValue);
        Status = string.Empty;
        Changed?.Invoke();
    }

    private sealed class Listener : Java.Lang.Object, Android.Hardware.ISensorEventListener
    {
        public void OnAccuracyChanged(Android.Hardware.Sensor? sensor, Android.Hardware.SensorStatus accuracy) { }

        public void OnSensorChanged(Android.Hardware.SensorEvent? e)
        {
            if (e?.Values is { Count: > 0 } values)
                Apply(values[0]);
        }
    }
}


public partial class MainPage
{
    private static Border ActionChip(string text, bool filled, Action tap)
    {
        var label = Mono(text, 12, filled ? "#000000" : "#FFFFFF", bold: true);
        label.VerticalOptions = LayoutOptions.Center;
        var chip = new Border
        {
            BackgroundColor = filled ? Colors.White : Color.FromArgb("#2C2C2E"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            HeightRequest = 34,
            Padding = new Thickness(12, 0),
            Content = label
        };
        chip.GestureRecognizers.Add(TapTo(tap));
        return chip;
    }

    private static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{t.Minutes}m";

    // ------------------------------------------------------------------
    // Calendar
    // ------------------------------------------------------------------
    private static View BuildCalendar()
    {
        var list = new VerticalStackLayout { Spacing = 10 };
        var status = Mono(" ", 11, "#8A8A8A");

        static string When(CalendarData.Item i)
        {
            var today = DateTime.Today;
            var day = i.Start.Date == today ? "Today"
                    : i.Start.Date == today.AddDays(1) ? "Tomorrow"
                    : i.Start.ToString("ddd", CultureInfo.CurrentCulture);
            return i.AllDay ? $"{day} · all day" : $"{day} · {i.Start:t}";
        }

        void Render()
        {
            list.Children.Clear();
            if (CalendarData.Items.Count == 0)
            {
                status.Text = CalendarData.Status;
                list.Add(status);
                return;
            }

            foreach (var item in CalendarData.Items)
            {
                var title = Mono(item.Title, 12, bold: true);
                title.MaxLines = 1;
                title.LineBreakMode = LineBreakMode.TailTruncation;
                list.Add(new VerticalStackLayout { Spacing = 1, Children = { Mono(When(item), 9, "#8A8A8A"), title } });
            }
        }

        CalendarData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 12,
            Children = { Mono("CALENDAR", 9, "#6C6C70"), list }
        };
        root.GestureRecognizers.Add(TapTo(() => _ = CalendarData.RefreshAsync(true)));   // tap = refresh / ask permission
        OnDoubleTap(root, AppOpener.Calendar);
        return root;
    }

    // ------------------------------------------------------------------
    // Screen Time
    // ------------------------------------------------------------------
    private static View BuildScreenTime()
    {
        var total = Mono("--", 30, bold: true);
        var sub = Mono("today", 10, "#8A8A8A");
        var rows = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };

        var allowText = Mono("Allow usage access", 12, "#000000", bold: true);
        allowText.VerticalOptions = LayoutOptions.Center;
        var allow = new Border
        {
            BackgroundColor = Colors.White,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            HeightRequest = 34,
            Padding = new Thickness(16, 0),
            Margin = new Thickness(0, 18, 0, 0),
            HorizontalOptions = LayoutOptions.Start,
            Content = allowText
        };
        allow.GestureRecognizers.Add(TapTo(ScreenTimeData.OpenAccessSettings));

        void Render()
        {
            var ok = ScreenTimeData.HasAccess;
            allow.IsVisible = !ok;
            total.Text = ok ? Duration(ScreenTimeData.Total) : "--";
            sub.Text = ok ? "today" : "Usage access needed";

            rows.Children.Clear();
            if (!ok)
                return;

            foreach (var app in ScreenTimeData.Top)
            {
                var name = Mono(app.Label, 11);
                name.MaxLines = 1;
                name.LineBreakMode = LineBreakMode.TailTruncation;

                var row = new Grid
                {
                    ColumnSpacing = 8,
                    ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }
                };
                row.Add(name, 0, 0);
                row.Add(Mono(Duration(app.Time), 11, "#8A8A8A"), 1, 0);
                rows.Add(row);
            }
        }

        ScreenTimeData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 4,
            Children = { Mono("SCREEN TIME", 9, "#6C6C70"), total, sub, rows, allow }
        };
        root.GestureRecognizers.Add(TapTo(() => _ = ScreenTimeData.RefreshAsync()));
        OnDoubleTap(root, AppOpener.ScreenTime);
        return root;
    }

    // ------------------------------------------------------------------
    // Focus Timer
    // ------------------------------------------------------------------
    private static View BuildFocus()
    {
        var drawable = new RingDrawable { Progress = 0, Accent = Accent };
        var ring = new GraphicsView
        {
            Drawable = drawable,
            WidthRequest = 104,
            HeightRequest = 104,
            HorizontalOptions = LayoutOptions.Center
        };
        var time = Mono("25:00", 20, bold: true);
        var info = Mono(" ", 9, "#8A8A8A");
        time.HorizontalOptions = info.HorizontalOptions = LayoutOptions.Center;
        var center = new VerticalStackLayout
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { time, info }
        };

        var header = Mono("FOCUS", 9, "#6C6C70");
        var presets = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center };
        var actions = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center };

        var timer = Application.Current!.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(500);

        void Render()
        {
            var left = FocusData.Remaining;
            time.Text = $"{left / 60:00}:{left % 60:00}";
            drawable.Progress = FocusData.State == FocusData.Mode.Idle ? 0f : 1f - left / (float)FocusData.TotalSeconds;
            ring.Invalidate();

            info.Text = FocusData.State switch
            {
                FocusData.Mode.Running => "focus",
                FocusData.Mode.Paused => "paused",
                FocusData.Mode.Done => "done",
                _ => "ready"
            };

            var n = FocusData.SessionsToday;
            header.Text = n == 0 ? "FOCUS" : $"FOCUS · {n} TODAY";

            presets.IsVisible = FocusData.State == FocusData.Mode.Idle;
            presets.Children.Clear();
            actions.Children.Clear();
            switch (FocusData.State)
            {
                case FocusData.Mode.Idle:
                    {
                        var total = FocusData.TotalSeconds;
                        var isPreset = total is 900 or 1500 or 2700;
                        foreach (var m in new[] { 15, 25, 45 })
                            presets.Add(ActionChip(m.ToString(), total == m * 60, () => FocusData.SetMinutes(m)));
                        presets.Add(ActionChip(isPreset ? "Custom" : ShortTime(total), !isPreset, AskCustomTime));
                        actions.Add(ActionChip("Start", true, FocusData.Start));
                        break;
                    }
                case FocusData.Mode.Running:
                    actions.Add(ActionChip("Pause", true, FocusData.Pause));
                    actions.Add(ActionChip("Reset", false, FocusData.Reset));
                    break;
                case FocusData.Mode.Paused:
                    actions.Add(ActionChip("Resume", true, FocusData.Resume));
                    actions.Add(ActionChip("Reset", false, FocusData.Reset));
                    break;
                default:
                    actions.Add(ActionChip("Again", true, FocusData.Start));
                    actions.Add(ActionChip("Clear", false, FocusData.Reset));
                    break;
            }
        }

        timer.Tick += (_, _) =>
        {
            FocusData.Tick();
            Render();
            if (FocusData.State != FocusData.Mode.Running)
                timer.Stop();
        };
        FocusData.Changed += () => MainThread.BeginInvokeOnMainThread(() =>
        {
            Render();
            if (FocusData.State == FocusData.Mode.Running && !timer.IsRunning)
                timer.Start();
        });

        Render();
        if (FocusData.State == FocusData.Mode.Running)
            timer.Start();

        var root = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 6,
            Children = { header, new Grid { HeightRequest = 104, Children = { ring, center } }, presets, actions }
        };
        OnDoubleTap(root, AppOpener.Timer);
        return root;
    }

    private static string ShortTime(int total) =>
    total % 60 == 0 ? $"{total / 60}m"
    : total < 60 ? $"{total}s"
    : $"{total / 60}:{total % 60:00}";

    private static bool TryParseDuration(string? input, out int seconds)
    {
        seconds = 0;
        var t = input?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t))
            return false;

        if (t.Contains(':'))
        {
            var p = t.Split(':');
            if (p.Length == 2 && int.TryParse(p[0], out var m) && int.TryParse(p[1], out var s) &&
                m >= 0 && s >= 0 && s < 60)
            {
                seconds = m * 60 + s;
                return seconds > 0;
            }
            return false;
        }

        if (t.EndsWith('s') && int.TryParse(t[..^1].Trim(), out var sec))
        {
            seconds = sec;
            return sec > 0;
        }

        if (t.EndsWith('m'))
            t = t[..^1].Trim();

        if (int.TryParse(t, out var min))
        {
            seconds = min * 60;
            return min > 0;
        }
        return false;
    }

    private static async void AskCustomTime()
    {
        if (AppOpener.HostPage is not { } page)
            return;

        var text = await page.DisplayPromptAsync("Custom timer",
            "Minutes, m:ss or seconds (25, 1:30, 45s)", "Set", "Cancel",
            placeholder: "e.g. 1:30", maxLength: 6);

        if (text is null)
            return;

        if (!TryParseDuration(text, out var seconds))
        {
            AppOpener.ShowToast("Try 25, 1:30 or 45s");
            return;
        }

        FocusData.SetSeconds(Math.Clamp(seconds, 1, 240 * 60));
    }

    // ------------------------------------------------------------------
    // Photo Frame (tap the photo for the next one)
    // ------------------------------------------------------------------
    private static View BuildPhotoFrame()
    {
        var photo = new Image { Aspect = Aspect.AspectFill, IsVisible = false };
        photo.GestureRecognizers.Add(TapTo(PhotoFrameData.Next));

        var empty = new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 10,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Mono("PHOTO FRAME", 9, "#6C6C70"),
                Mono("Choose photos to show here", 12, "#8A8A8A"),
                ActionChip("Add photos", true, PhotoFrameData.Pick)
            }
        };
        ((Border)empty.Children[2]).HorizontalOptions = LayoutOptions.Start;

        Border Round(string glyph, Action tap)
        {
            var label = Mono(glyph, 15);
            label.HorizontalOptions = label.VerticalOptions = LayoutOptions.Center;
            var b = new Border
            {
                WidthRequest = 30,
                HeightRequest = 30,
                BackgroundColor = Color.FromArgb("#80000000"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 15 },
                Content = label
            };
            b.GestureRecognizers.Add(TapTo(tap));
            return b;
        }

        var add = Round("+", PhotoFrameData.Pick);
        var remove = Round("×", PhotoFrameData.RemoveCurrent);
        var buttons = new HorizontalStackLayout
        {
            Spacing = 6,
            Margin = new Thickness(0, 10, 10, 0),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Children = { add, remove }
        };

        var counter = Mono(" ", 10);
        var pill = new Border
        {
            BackgroundColor = Color.FromArgb("#80000000"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(9, 5),
            Margin = new Thickness(10, 0, 0, 10),
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.End,
            InputTransparent = true,
            Content = counter
        };

        void Render()
        {
            var files = PhotoFrameData.Files;
            var has = files.Count > 0;
            empty.IsVisible = !has;
            photo.IsVisible = has;
            buttons.IsVisible = has;
            pill.IsVisible = has;

            if (!has)
            {
                photo.Source = null;
                return;
            }

            var i = Math.Clamp(PhotoFrameData.Index, 0, files.Count - 1);
            photo.Source = ImageSource.FromFile(Path.Combine(PhotoFrameData.Dir, files[i]));
            counter.Text = $"{i + 1} / {files.Count}";
        }

        PhotoFrameData.Changed += () => MainThread.BeginInvokeOnMainThread(Render);
        Render();

        var root = new Grid();
        root.Add(photo);
        root.Add(empty);
        root.Add(pill);
        root.Add(buttons);
        return root;
    }
}

// ----------------------------------------------------------------------
// Calendar: upcoming instances for the next 7 days (needs READ_CALENDAR).
// Android has no system "reminders" store, so this lists calendar events only.
// ----------------------------------------------------------------------
internal static class CalendarData
{
    internal sealed record Item(string Title, DateTime Start, bool AllDay);

    public static IReadOnlyList<Item> Items { get; private set; } = Array.Empty<Item>();
    public static string Status { get; private set; } = "Tap to allow calendar";
    public static event Action? Changed;

    private static bool _busy;

    public static async Task RefreshAsync(bool askPermission)
    {
        if (_busy)
            return;

        _busy = true;
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.CalendarRead>();
            if (status != PermissionStatus.Granted && askPermission)
                status = await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<Permissions.CalendarRead>());

            if (status != PermissionStatus.Granted)
            {
                Items = Array.Empty<Item>();
                Status = "Tap to allow calendar";
                return;
            }

            Items = await Task.Run(Query);
            Status = Items.Count == 0 ? "Nothing coming up" : string.Empty;
        }
        catch
        {
            Status = "Calendar unavailable";
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    private static List<Item> Query()
    {
        var resolver = Android.App.Application.Context.ContentResolver!;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var end = DateTimeOffset.UtcNow.AddDays(7).ToUnixTimeMilliseconds();

        var uri = Android.Provider.CalendarContract.Instances.ContentUri!.BuildUpon()!;
        Android.Content.ContentUris.AppendId(uri, now);
        Android.Content.ContentUris.AppendId(uri, end);

        var items = new List<Item>();
        using var c = resolver.Query(uri.Build()!, new[] { "title", "begin", "end", "allDay" }, null, null, "begin ASC");
        if (c is null)
            return items;

        while (c.MoveToNext() && items.Count < 4)
        {
            if (c.GetLong(2) < now)
                continue;   // already over

            var allDay = c.GetInt(3) == 1;
            var begin = DateTimeOffset.FromUnixTimeMilliseconds(c.GetLong(1));
            var title = c.GetString(0);

            items.Add(new Item(
                string.IsNullOrWhiteSpace(title) ? "(No title)" : title,
                allDay ? begin.UtcDateTime.Date : begin.LocalDateTime,   // all-day events are stored as UTC midnight
                allDay));
        }
        return items;
    }
}

// ----------------------------------------------------------------------
// Screen Time: today's foreground time from UsageStatsManager events.
// Needs "Usage access" (special access in Settings, granted by the user).
// ----------------------------------------------------------------------
internal static class ScreenTimeData
{
    internal sealed record AppUse(string Label, TimeSpan Time);

    public static bool HasAccess { get; private set; }
    public static TimeSpan Total { get; private set; }
    public static IReadOnlyList<AppUse> Top { get; private set; } = Array.Empty<AppUse>();
    public static event Action? Changed;

    public static bool CheckAccess()
    {
        try
        {
            var ctx = Android.App.Application.Context;
            if (ctx.GetSystemService(Android.Content.Context.AppOpsService) is not Android.App.AppOpsManager ops)
                return false;

            const string op = "android:get_usage_stats";
            var uid = Android.OS.Process.MyUid();
            var mode = OperatingSystem.IsAndroidVersionAtLeast(29)
                ? ops.UnsafeCheckOpNoThrow(op, uid, ctx.PackageName!)
                : ops.CheckOpNoThrow(op, uid, ctx.PackageName!);
            return (int)mode == 0;   // MODE_ALLOWED
        }
        catch { return false; }
    }

    public static async Task RefreshAsync()
    {
        HasAccess = CheckAccess();
        if (HasAccess)
        {
            try
            {
                var (total, top) = await Task.Run(Query);
                Total = total;
                Top = top;
            }
            catch { }
        }
        Changed?.Invoke();
    }

    public static void OpenAccessSettings()
    {
        try
        {
            var intent = new Android.Content.Intent(Android.Provider.Settings.ActionUsageAccessSettings);
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            (Platform.CurrentActivity ?? (Android.Content.Context)Android.App.Application.Context).StartActivity(intent);
        }
        catch { }
    }

    // Sums resumed -> paused spans per package since local midnight.
    private static (TimeSpan, List<AppUse>) Query()
    {
        var ctx = Android.App.Application.Context;
        var manager = ctx.GetSystemService(Android.Content.Context.UsageStatsService) as Android.App.Usage.UsageStatsManager;
        var events = manager?.QueryEvents(new DateTimeOffset(DateTime.Today).ToUnixTimeMilliseconds(),
                                          DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (events is null)
            return (TimeSpan.Zero, new List<AppUse>());

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var open = new Dictionary<string, long>();
        var totals = new Dictionary<string, long>();
        var ev = new Android.App.Usage.UsageEvents.Event();

        void Close(string pkg, long at)
        {
            if (open.Remove(pkg, out var start))
                totals[pkg] = totals.GetValueOrDefault(pkg) + Math.Max(0, at - start);
        }

        while (events.HasNextEvent)
        {
            events.GetNextEvent(ev);
            var pkg = ev.PackageName;
            if (pkg is null || pkg == ctx.PackageName)
                continue;

            switch ((int)ev.EventType)
            {
                case 1:   // ACTIVITY_RESUMED
                    open.TryAdd(pkg, ev.TimeStamp);
                    break;
                case 2:   // ACTIVITY_PAUSED
                    Close(pkg, ev.TimeStamp);
                    break;
            }
        }
        foreach (var pkg in open.Keys.ToList())
            Close(pkg, now);

        var pm = ctx.PackageManager!;
        string Label(string pkg)
        {
            try { return pm.GetApplicationLabel(pm.GetApplicationInfo(pkg, (Android.Content.PM.PackageInfoFlags)0))?.ToString() ?? pkg; }
            catch { return pkg; }
        }

        var top = totals.OrderByDescending(t => t.Value).Take(3)
            .Select(t => new AppUse(Label(t.Key), TimeSpan.FromMilliseconds(t.Value))).ToList();
        return (TimeSpan.FromMilliseconds(totals.Values.Sum()), top);
    }
}

// ----------------------------------------------------------------------
// Focus Timer: wall-clock based, so a running session survives restarts.
// ----------------------------------------------------------------------
internal static class FocusData
{
    public enum Mode { Idle, Running, Paused, Done }

    public static Mode State { get; private set; }
    public static int TotalSeconds { get; private set; } = 25 * 60;
    public static event Action? Changed;

    private static DateTime _endUtc;
    private static int _pausedLeft;

    static FocusData()
    {
        var p = Preferences.Default;
        TotalSeconds = p.Get("focus_total", 25 * 60);
        State = (Mode)p.Get("focus_state", 0);
        _endUtc = new DateTime(p.Get("focus_end", 0L), DateTimeKind.Utc);
        _pausedLeft = p.Get("focus_left", 0);
    }

    public static int Remaining => State switch
    {
        Mode.Running => Math.Max(0, (int)Math.Ceiling((_endUtc - DateTime.UtcNow).TotalSeconds)),
        Mode.Paused => _pausedLeft,
        Mode.Done => 0,
        _ => TotalSeconds
    };

    private static string Today => DateTime.Now.ToString("yyyyMMdd");

    public static int SessionsToday =>
        Preferences.Default.Get("focus_day", string.Empty) == Today ? Preferences.Default.Get("focus_count", 0) : 0;

    public static void SetSeconds(int seconds)
    {
        if (State != Mode.Idle)
            return;
        TotalSeconds = seconds;
        Commit();
    }

    public static void SetMinutes(int minutes) => SetSeconds(minutes * 60);

    public static void Start()
    {
        _endUtc = DateTime.UtcNow.AddSeconds(TotalSeconds);
        State = Mode.Running;
        Commit();
    }

    public static void Pause()
    {
        _pausedLeft = Remaining;
        State = Mode.Paused;
        Commit();
    }

    public static void Resume()
    {
        _endUtc = DateTime.UtcNow.AddSeconds(_pausedLeft);
        State = Mode.Running;
        Commit();
    }

    public static void Reset()
    {
        State = Mode.Idle;
        Commit();
    }

    // Called by the widget's timer; flips Running -> Done and counts the session.
    public static void Tick()
    {
        if (State != Mode.Running || Remaining > 0)
            return;

        State = Mode.Done;
        Preferences.Default.Set("focus_count", SessionsToday + 1);
        Preferences.Default.Set("focus_day", Today);
        Save();
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch { }
    }

    private static void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    private static void Save()
    {
        var p = Preferences.Default;
        p.Set("focus_total", TotalSeconds);
        p.Set("focus_state", (int)State);
        p.Set("focus_end", _endUtc.Ticks);
        p.Set("focus_left", _pausedLeft);
    }
}

// ----------------------------------------------------------------------
// Photo Frame: picked photos are copied (downscaled, rotated upright) into app storage.
// ----------------------------------------------------------------------
internal static class PhotoFrameData
{
    private const string FilesKey = "photo_frame";
    private const string IndexKey = "photo_index";
    private const int PickRequest = 0x4D43;   // < 0x10000 for AppCompat activities
    private const int MaxPx = 1080;

    public static List<string> Files { get; } = Preferences.Default.Get(FilesKey, string.Empty)
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    public static int Index { get; private set; } = Preferences.Default.Get(IndexKey, 0);
    public static string Dir => Path.Combine(FileSystem.AppDataDirectory, "photoframe");
    public static event Action? Changed;

    public static void Pick()
    {
        if (Platform.CurrentActivity is not { } activity)
            return;

        var intent = new Android.Content.Intent(Android.Content.Intent.ActionOpenDocument);
        intent.AddCategory(Android.Content.Intent.CategoryOpenable);
        intent.SetType("image/*");
        intent.PutExtra(Android.Content.Intent.ExtraAllowMultiple, true);
        activity.StartActivityForResult(intent, PickRequest);
    }

    public static void Next()
    {
        if (Files.Count < 2)
            return;
        Index = (Index + 1) % Files.Count;
        Save();
        Changed?.Invoke();
    }

    public static void RemoveCurrent()
    {
        if (Files.Count == 0)
            return;

        var i = Math.Clamp(Index, 0, Files.Count - 1);
        try { File.Delete(Path.Combine(Dir, Files[i])); } catch { }
        Files.RemoveAt(i);
        Index = Files.Count == 0 ? 0 : Math.Min(i, Files.Count - 1);
        Save();
        Changed?.Invoke();
    }

    public static bool OnActivityResult(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        if (requestCode != PickRequest)
            return false;
        if (resultCode != Android.App.Result.Ok || data is null)
            return true;

        var uris = new List<Android.Net.Uri>();
        if (data.ClipData is { } clip)
        {
            for (var i = 0; i < clip.ItemCount; i++)
                if (clip.GetItemAt(i)?.Uri is { } u)
                    uris.Add(u);
        }
        else if (data.Data is { } single)
        {
            uris.Add(single);
        }

        _ = Task.Run(() => Import(uris));
        return true;
    }

    private static void Import(List<Android.Net.Uri> uris)
    {
        Directory.CreateDirectory(Dir);
        var resolver = Android.App.Application.Context.ContentResolver!;
        var added = false;

        foreach (var uri in uris)
        {
            try
            {
                var bounds = new Android.Graphics.BitmapFactory.Options { InJustDecodeBounds = true };
                using (var s = resolver.OpenInputStream(uri))
                    Android.Graphics.BitmapFactory.DecodeStream(s, null, bounds);

                var sample = 1;
                while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= MaxPx)
                    sample *= 2;

                Android.Graphics.Bitmap? bmp;
                using (var s = resolver.OpenInputStream(uri))
                    bmp = Android.Graphics.BitmapFactory.DecodeStream(s, null,
                        new Android.Graphics.BitmapFactory.Options { InSampleSize = sample });
                if (bmp is null)
                    continue;

                var rotation = 0;
                using (var s = resolver.OpenInputStream(uri))
                {
                    var exif = new Android.Media.ExifInterface(s!);
                    rotation = exif.GetAttributeInt("Orientation", 1) switch { 6 => 90, 3 => 180, 8 => 270, _ => 0 };
                }

                if (rotation != 0)
                {
                    var m = new Android.Graphics.Matrix();
                    m.PostRotate(rotation);
                    bmp = Android.Graphics.Bitmap.CreateBitmap(bmp, 0, 0, bmp.Width, bmp.Height, m, true)!;
                }

                var name = $"{Guid.NewGuid():N}.jpg";
                using (var fs = File.Create(Path.Combine(Dir, name)))
                    bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 85, fs);
                bmp.Dispose();

                Files.Add(name);
                added = true;
            }
            catch { }   // skip a photo we can't read
        }

        if (!added)
            return;

        Save();
        Changed?.Invoke();   // the widget marshals to the main thread
    }

    private static void Save()
    {
        Preferences.Default.Set(FilesKey, string.Join('\n', Files));
        Preferences.Default.Set(IndexKey, Index);
    }
}

// ----------------------------------------------------------------------
// Double-tap a widget -> open the app behind it.
// ----------------------------------------------------------------------
internal static class AppOpener
{
    private const string WeatherKey = "open_weather_pkg";
    private const string FitnessKey = "open_fitness_pkg";
    private const string HealthConnect = "healthconnect";

    internal static Page? HostPage => Application.Current?.Windows.FirstOrDefault()?.Page;

    private static Android.Content.Context Ctx =>
        Platform.CurrentActivity ?? (Android.Content.Context)Android.App.Application.Context;

    public static void Music() => OpenOrToast(MainSelector(Android.Content.Intent.CategoryAppMusic), "No music app found");
    public static void Calendar() => OpenOrToast(MainSelector(Android.Content.Intent.CategoryAppCalendar), "No calendar app found");
    public static void Notes() => OpenOrToast(new Android.Content.Intent("android.intent.action.CREATE_NOTE"), "No notes app found");
    private const string ScreenTimeKey = "open_screentime_pkg";

    // Without usage access: the permission screen. With it: your saved choice, then Digital Wellbeing
    // (Google, then Samsung), otherwise ask once which app to open.
    public static async void ScreenTime()
    {
        try
        {
            if (!ScreenTimeData.CheckAccess())
            {
                if (!TryStart(new Android.Content.Intent(Android.Provider.Settings.ActionUsageAccessSettings)))
                    Toast("Usage access settings aren't available on this device");
                return;
            }

            if (LaunchSaved(ScreenTimeKey) ||
                TryStart(new Android.Content.Intent().SetClassName("com.google.android.apps.wellbeing",
                    "com.google.android.apps.wellbeing.settings.TopLevelSettingsActivity")!) ||
                LaunchPackage("com.google.android.apps.wellbeing") ||
                LaunchPackage("com.samsung.android.forest"))
                return;

            await ChooseAndLaunchAsync(ScreenTimeKey, "Open which screen time app?", offerHealthConnect: false);
        }
        catch { Toast("Couldn't open a screen time app"); }
    }

    public static void Timer()
    {
        if (!TryStart(new Android.Content.Intent("android.intent.action.SET_TIMER")) &&
            !TryStart(new Android.Content.Intent("android.intent.action.SHOW_TIMERS")))
            Toast("No clock app found");
    }

    // No default weather app exists: your saved choice, then the Android 12+ weather category
    // (only some devices register an app for it), otherwise ask once.
    public static async void Weather()
    {
        try
        {
            if (LaunchSaved(WeatherKey) || TryStart(MainSelector("android.intent.category.APP_WEATHER")))
                return;
            await ChooseAndLaunchAsync(WeatherKey, "Open which weather app?", offerHealthConnect: false);
        }
        catch { Toast("Couldn't open a weather app"); }
    }

    // No default fitness app either: your saved choice, otherwise ask once (Health Connect is offered first).
    public static async void Fitness()
    {
        try
        {
            if (LaunchSaved(FitnessKey))
                return;
            await ChooseAndLaunchAsync(FitnessKey, "Open which fitness app?", offerHealthConnect: true);
        }
        catch { Toast("Couldn't open a fitness app"); }
    }

    public static Task ChangeWeatherAsync() =>
        ChooseAndLaunchAsync(WeatherKey, "Choose weather app", offerHealthConnect: false);

    public static Task ChangeFitnessAsync() =>
        ChooseAndLaunchAsync(FitnessKey, "Choose fitness app", offerHealthConnect: true);

    private static bool LaunchSaved(string key)
    {
        var saved = Preferences.Default.Get(key, string.Empty);
        if (saved.Length == 0)
            return false;
        if (Launch(saved))
            return true;

        Preferences.Default.Remove(key);   // uninstalled or unavailable: ask again next time
        return false;
    }

    private static async Task ChooseAndLaunchAsync(string key, string title, bool offerHealthConnect)
    {
        var target = await PickAppAsync(title, offerHealthConnect);
        if (target is null)
            return;   // cancelled: stay silent

        if (Launch(target))
            Preferences.Default.Set(key, target);
        else if (target != HealthConnect)
            Toast("Couldn't open that app");   // Health Connect already showed its own message
    }

    private static async Task<string?> PickAppAsync(string title, bool offerHealthConnect)
    {
        if (HostPage is not { } page)
        {
            Toast("Couldn't show the app list");
            return null;
        }

        var apps = await Task.Run(InstalledApps);
        var labels = new List<string>();
        var map = new Dictionary<string, string>();

        if (offerHealthConnect)
        {
            labels.Add("Health Connect");
            map["Health Connect"] = HealthConnect;
        }
        foreach (var (label, package) in apps)
        {
            var shown = map.ContainsKey(label) ? $"{label} ({package})" : label;
            labels.Add(shown);
            map[shown] = package;
        }

        if (labels.Count == 0)
        {
            Toast("No apps to choose from");
            return null;
        }

        var picked = await page.DisplayActionSheetAsync(title, "Cancel", null, labels.ToArray());
        return picked is not null && map.TryGetValue(picked, out var target) ? target : null;
    }

    private static List<(string Label, string Package)> InstalledApps()
    {
        var ctx = Android.App.Application.Context;
        var pm = ctx.PackageManager!;
        var intent = new Android.Content.Intent(Android.Content.Intent.ActionMain);
        intent.AddCategory(Android.Content.Intent.CategoryLauncher);

        return pm.QueryIntentActivities(intent, (Android.Content.PM.PackageInfoFlags)0)
            .Where(r => r.ActivityInfo?.PackageName is not null && r.ActivityInfo.PackageName != ctx.PackageName)
            .Select(r => (Label: r.LoadLabel(pm)?.ToString() ?? r.ActivityInfo!.PackageName!, Package: r.ActivityInfo!.PackageName!))
            .DistinctBy(a => a.Package)
            .OrderBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool Launch(string target) => target == HealthConnect ? OpenHealthConnect() : LaunchPackage(target);

    private static bool LaunchPackage(string package)
    {
        try
        {
            var intent = Android.App.Application.Context.PackageManager?.GetLaunchIntentForPackage(package);
            return intent is not null && TryStart(intent);
        }
        catch { return false; }
    }

    private static bool OpenHealthConnect()
    {
        if (TryStart(new Android.Content.Intent("android.health.connect.action.HEALTH_HOME_SETTINGS")) ||    // Android 14+
            TryStart(new Android.Content.Intent("androidx.health.ACTION_HEALTH_CONNECT_SETTINGS")))          // Android 13 and below
            return true;

        Toast("Health Connect isn't installed on this device");
        return false;
    }  // the app on Android 13 and below

    private static Android.Content.Intent MainSelector(string category) =>
        Android.Content.Intent.MakeMainSelectorActivity(Android.Content.Intent.ActionMain, category)!;

    private static void OpenOrToast(Android.Content.Intent intent, string missing)
    {
        if (!TryStart(intent))
            Toast(missing);
    }

    private static bool TryStart(Android.Content.Intent intent)
    {
        try
        {
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            Ctx.StartActivity(intent);
            return true;
        }
        catch { return false; }   // no app handles it, or a permission is missing
    }

    private static void Toast(string text) =>
        MainThread.BeginInvokeOnMainThread(() =>
            Android.Widget.Toast.MakeText(Android.App.Application.Context, text, Android.Widget.ToastLength.Long)?.Show());


    public static void ShowToast(string text) => Toast(text);
}
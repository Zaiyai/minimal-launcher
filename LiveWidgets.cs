using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls.Shapes;

namespace MinimalLauncher;

// Live versions of the Weather, Music and Fitness widgets.
public partial class MainPage
{
    // Called when the page appears. Never shows a permission prompt by itself.
    private void StartLiveData()
    {
        if (_widgetStack.Contains("builtin:weather"))
            _ = WeatherData.RefreshAsync();
#if ANDROID
        if (_widgetStack.Contains("builtin:music"))
            MusicData.Start();
        if (_widgetStack.Contains("builtin:fitness"))
            _ = StepData.StartAsync(false);
#endif
    }

    private void StopLiveData()
    {
#if ANDROID
        MusicData.Stop();   // step counting stays registered so the daily count keeps accumulating
#endif
    }

    // Adding a widget is the moment we may ask for its permission.
    private static void OnBuiltInAdded(string id)
    {
        switch (id)
        {
            case "weather":
                _ = WeatherData.RefreshAsync(force: true, askPermission: true);
                break;
#if ANDROID
            case "music":
                MusicData.Start();
                break;
            case "fitness":
                _ = StepData.StartAsync(true);
                break;
#endif
        }
    }

    private static TapGestureRecognizer TapTo(Action action) => new() { Command = new Command(action) };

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
        return root;
    }

    // ------------------------------------------------------------------
    // Music
    // ------------------------------------------------------------------
    private static View BuildMusic()
    {
#if ANDROID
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

        return new VerticalStackLayout
        {
            Padding = 18,
            Spacing = 4,
            Children = { Mono("MUSIC", 9, "#6C6C70"), title, sub, allow, controls }
        };
#else
        return new Grid();
#endif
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

#if ANDROID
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
#endif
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

#if ANDROID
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
#endif
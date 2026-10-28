namespace MinimalLauncher;

// Preferences-backed. Defaults equal the previous hard-coded behavior.
internal static class LauncherSettings
{
    private static readonly Dictionary<string, object> Defaults = new()
    {
        ["visible_apps"] = 5,
        ["center_fraction"] = 0.63,
        ["roll_speed"] = 1.0,
        ["friction"] = 0.5,
        ["nav_mode"] = 1,            // 0 = 3-button, 1 = gestures, 2 = wide
        ["placement"] = 0,           // 0 = fixed, 1 = follow thumb
        ["left_handed"] = false,
        ["loading_seconds"] = 3.0,
        ["keep_open_seconds"] = 6.0,
        ["reverse_roll"] = false,
        ["haptic_ticks"] = true,
        ["theme"] = 0,
        ["accent"] = 0,
        ["show_date"] = true,
        ["reduce_motion"] = false,
    };

    private static T Get<T>(string key) => Preferences.Default.Get(key, (T)Defaults[key]);
    private static void Set<T>(string key, T value) => Preferences.Default.Set(key, value);

    // Removes only settings keys (the favorites list is left alone).
    public static void Reset()
    {
        foreach (var key in Defaults.Keys)
            Preferences.Default.Remove(key);
    }

    public static int VisibleApps { get => Get<int>("visible_apps"); set => Set("visible_apps", value); }
    public static double CenterFraction { get => Get<double>("center_fraction"); set => Set("center_fraction", value); }
    public static double RollSpeed { get => Get<double>("roll_speed"); set => Set("roll_speed", value); }
    public static double Friction { get => Get<double>("friction"); set => Set("friction", value); }
    public static int NavMode { get => Get<int>("nav_mode"); set => Set("nav_mode", value); }
    public static int Placement { get => Get<int>("placement"); set => Set("placement", value); }
    public static bool LeftHanded { get => Get<bool>("left_handed"); set => Set("left_handed", value); }
    public static double LoadingSeconds { get => Get<double>("loading_seconds"); set => Set("loading_seconds", value); }
    public static double KeepOpenSeconds { get => Get<double>("keep_open_seconds"); set => Set("keep_open_seconds", value); }
    public static bool ReverseRoll { get => Get<bool>("reverse_roll"); set => Set("reverse_roll", value); }
    public static bool HapticTicks { get => Get<bool>("haptic_ticks"); set => Set("haptic_ticks", value); }
    public static int Theme { get => Get<int>("theme"); set => Set("theme", value); }
    public static int Accent { get => Get<int>("accent"); set => Set("accent", value); }
    public static bool ShowDate { get => Get<bool>("show_date"); set => Set("show_date", value); }
    public static bool ReduceMotion { get => Get<bool>("reduce_motion"); set => Set("reduce_motion", value); }
}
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
        ["show_status_bar"] = true,
        ["nav_mode"] = 1,            // 0 = 3-button, 1 = gestures, 2 = wide
        ["ColumnPlacement"] = "Follow thumb",           // 0 = fixed, 1 = follow thumb
        ["LeftHandedMode"] = false,
        ["loading_seconds"] = 0.7,
        ["hold_tolerance"] = 14.0,
        ["keep_open_seconds"] = 6.0,
        ["reverse_roll"] = false,
        ["haptic_ticks"] = true,
        ["theme"] = 0,
        ["accent"] = 0,
        ["font_size"] = 0,
        ["show_date"] = true,
        ["ReduceMotion"] = false,
        ["wallpaper_dim"] = 0.5,
        ["font_family"] = "Inter",
        ["imported_font_path"] = "",
        ["imported_font_alias"] = "",
    };
    private static readonly Dictionary<string, object> Cache = new();

    static LauncherSettings()
    {
        const string fontMigrationKey = "font_family_migration";
        if (Preferences.Default.Get(fontMigrationKey, 0) < 1)
        {
            var family = Preferences.Default.Get("font_family", string.Empty);
            if (string.IsNullOrEmpty(family) || family == "JetBrainsMonoRegular")
                Preferences.Default.Set("font_family", "Inter");
            Preferences.Default.Set(fontMigrationKey, 1);
        }
    }

    private static T Get<T>(string key)
    {
        if (Cache.TryGetValue(key, out var cached))
            return (T)cached;

        var value = Preferences.Default.Get(key, (T)Defaults[key]);
        Cache[key] = value!;
        return value;
    }

    private static void Set<T>(string key, T value)
    {
        Cache[key] = value!;
        Preferences.Default.Set(key, value);
    }

    // Removes only settings keys (the favorites list is left alone).
    public static void Reset()
    {
        foreach (var key in Defaults.Keys)
            Preferences.Default.Remove(key);
        Cache.Clear();
    }

    public static void NoteLaunch()
    {
        LaunchCount = Preferences.Default.Get("launch_count", 0) + 1;
        Preferences.Default.Set("launch_count", LaunchCount);
        Console.WriteLine($"[prefs] launch #{LaunchCount}, favorites stored: {Preferences.Default.ContainsKey("favorites")}");
    }

    public static double WallpaperDim { get => Get<double>("wallpaper_dim"); set => Set("wallpaper_dim", value); }
    public static double HoldTolerance { get => Get<double>("hold_tolerance"); set => Set("hold_tolerance", value); }
    public static int VisibleApps { get => Get<int>("visible_apps"); set => Set("visible_apps", value); }
    public static double CenterFraction { get => Get<double>("center_fraction"); set => Set("center_fraction", value); }
    public static double RollSpeed { get => Get<double>("roll_speed"); set => Set("roll_speed", value); }
    public static double Friction { get => Get<double>("friction"); set => Set("friction", value); }
    public static int NavMode { get => Get<int>("nav_mode"); set => Set("nav_mode", value); }
    public static string ColumnPlacement { get => Get<string>("ColumnPlacement"); set => Set("ColumnPlacement", value); }
    public static bool FollowThumb => ColumnPlacement == "Follow thumb";

    public static bool ShowStatusBar { get => Get<bool>("show_status_bar"); set => Set("show_status_bar", value); }

    public static int LaunchCount { get; private set; }


    public static bool LeftHandedMode { get => Get<bool>("LeftHandedMode"); set => Set("LeftHandedMode", value); }

    public static double LoadingSeconds { get => Get<double>("loading_seconds"); set => Set("loading_seconds", value); }
    public static double KeepOpenSeconds { get => Get<double>("keep_open_seconds"); set => Set("keep_open_seconds", value); }
    public static bool ReverseRoll { get => Get<bool>("reverse_roll"); set => Set("reverse_roll", value); }
    public static bool HapticTicks { get => Get<bool>("haptic_ticks"); set => Set("haptic_ticks", value); }
    public static int Theme { get => Get<int>("theme"); set => Set("theme", value); }
    public static int Accent { get => Get<int>("accent"); set => Set("accent", value); }
    public static int FontSize { get => Math.Clamp(Get<int>("font_size"), 0, 3); set => Set("font_size", Math.Clamp(value, 0, 3)); }
    public static bool ShowDate { get => Get<bool>("show_date"); set => Set("show_date", value); }
    public static bool ReduceMotion { get => Get<bool>("ReduceMotion"); set => Set("ReduceMotion", value); }
    public static string FontFamily { get => Get<string>("font_family"); set => Set("font_family", value); }
    public static string ImportedFontPath { get => Get<string>("imported_font_path"); set => Set("imported_font_path", value); }
    public static string ImportedFontAlias { get => Get<string>("imported_font_alias"); set => Set("imported_font_alias", value); }
}
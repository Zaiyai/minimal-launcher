using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace MinimalLauncher;

public partial class MainPage
{
    // ---- Live values: same names as the old constants, so the gesture code is untouched ----
    private double HoldToLaunchSeconds => LauncherSettings.LoadingSeconds;
    private double ScrollDirection => LauncherSettings.ReverseRoll ? -1.0 : 1.0;
    private double ScrollSensitivity => 0.6 * LauncherSettings.RollSpeed;
    private double ScrollSmoothingSeconds => 0.25 - 0.22 * LauncherSettings.Friction;   // friction 0.5 = old 0.14
    private double CenterFraction => LauncherSettings.CenterFraction;
    private int VisibleHalf => (LauncherSettings.VisibleApps - 1) / 2;

    private static readonly Color[] ThemeColors =
    {
        Color.FromArgb("#000000"), Color.FromArgb("#0E0E10"), Color.FromArgb("#18181B")
    };

    private static readonly Color[] AccentColors =
    {
        Colors.White, Color.FromArgb("#5AB4FF"), Color.FromArgb("#5EE0A0"), Color.FromArgb("#FFB84D")
    };

    private static Color Accent => AccentColors[Math.Clamp(LauncherSettings.Accent, 0, AccentColors.Length - 1)];
    private static readonly Color Muted = Color.FromArgb("#8A8A8A");

    private readonly List<Action> _settingsSync = new();   // re-read values + accent into the controls

    private static void Tick()
    {
        if (!LauncherSettings.HapticTicks)
            return;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
    }

    // Pushes the current settings into the live UI.
    private void ApplySettings()
    {
        BackgroundColor = ThemeColors[Math.Clamp(LauncherSettings.Theme, 0, ThemeColors.Length - 1)];

        var accent = Accent;
        foreach (var slot in _slots)
        {
            slot.Ring.Accent = accent;
            slot.RingView.Invalidate();
        }

        DateLabel.IsVisible = LauncherSettings.ShowDate;

        EdgeZone.WidthRequest = LauncherSettings.NavMode switch { 0 => 48, 2 => 96, _ => 64 };
        PositionEdgeZone();
        ApplyGestureExclusion();
        LayoutCarousel();
    }

    private void SyncSettingsUi()
    {
        foreach (var sync in _settingsSync)
            sync();
    }

    // ------------------------------------------------------------------
    // Open / close
    // ------------------------------------------------------------------
    private void OnSettingsClicked(object? sender, TappedEventArgs e) => OpenSettings();

    private void OnSettingsDone(object? sender, EventArgs e) => CloseSettings();

    private void OpenSettings()
    {
        SyncSettingsUi();
        _ = SettingsScroll.ScrollToAsync(0, 0, false);
        SettingsHost.IsVisible = true;

        if (LauncherSettings.ReduceMotion)
        {
            SettingsSheet.TranslationY = 0;
            return;
        }
        SettingsSheet.TranslationY = Root.Height;
        _ = SettingsSheet.TranslateToAsync(0, 0, 200, Easing.CubicOut);
    }

    private bool CloseSettings()
    {
        if (!SettingsHost.IsVisible)
            return false;

        SettingsHost.IsVisible = false;
        return true;
    }

    // ------------------------------------------------------------------
    // Sheet content
    // ------------------------------------------------------------------
    private void InitSettings()
    {
        Section("COLUMN",
            LabeledRow("Visible apps", Segmented(new[] { "3", "5", "7" },
                () => (LauncherSettings.VisibleApps - 3) / 2,
                i => LauncherSettings.VisibleApps = 3 + 2 * i)),
            SliderRow("Vertical position", 0.35, 0.85,
                () => LauncherSettings.CenterFraction, v => LauncherSettings.CenterFraction = v,
                v => $"{v * 100:0}%", "Higher", "Lower"),
            SliderRow("Roll speed", 0.5, 2.0,
                () => LauncherSettings.RollSpeed, v => LauncherSettings.RollSpeed = v,
                v => $"{v:0.0}×", "Slower", "Faster"),
            SliderRow("Friction", 0, 1,
                () => LauncherSettings.Friction, v => LauncherSettings.Friction = v,
                v => $"{v * 100:0}%", "Glides on", "Stops quickly"));

        Section("REACH & EDGE",
            LabeledRow("System navigation", Segmented(new[] { "3-button", "Gestures", "Wide" },
                () => LauncherSettings.NavMode, i => LauncherSettings.NavMode = i)),
            LabeledRow("Column placement", Segmented(new[] { "Fixed", "Follow thumb" },
                () => LauncherSettings.Placement, i => LauncherSettings.Placement = i)),
            ToggleRow("Left-handed mode", () => LauncherSettings.LeftHanded, v => LauncherSettings.LeftHanded = v),
            ActionButton("Calibrate reach…", (_, _) => Tick()));   // TODO: calibration flow

        Section("LAUNCHING",
            SliderRow("Loading time", 0.8, 3.0,
                () => LauncherSettings.LoadingSeconds, v => LauncherSettings.LoadingSeconds = v,
                v => $"{v:0.0} s", "0.8 s", "3 s"),
            SliderRow("Keep list open after release", 3, 15,
                () => LauncherSettings.KeepOpenSeconds, v => LauncherSettings.KeepOpenSeconds = Math.Round(v),
                v => $"{v:0} s", "3 s", "15 s"),
            ToggleRow("Reverse roll direction", () => LauncherSettings.ReverseRoll, v => LauncherSettings.ReverseRoll = v),
            ToggleRow("Haptic ticks", () => LauncherSettings.HapticTicks, v => LauncherSettings.HapticTicks = v));

        Section("APPEARANCE",
            LabeledRow("Theme", Segmented(new[] { "Ink", "Charcoal", "Graphite" },
                () => LauncherSettings.Theme, i => LauncherSettings.Theme = i)),
            LabeledRow("Accent", Segmented(new[] { "White", "Sky", "Mint", "Amber" },
                () => LauncherSettings.Accent,
                i => { LauncherSettings.Accent = i; SyncSettingsUi(); },
                AccentColors)),
            ToggleRow("Show date", () => LauncherSettings.ShowDate, v => LauncherSettings.ShowDate = v),
            ToggleRow("Reduce motion", () => LauncherSettings.ReduceMotion, v => LauncherSettings.ReduceMotion = v));

        Section("HELP",
            ActionButton("Replay intro hint", (_, _) => Tick()),   // TODO: no intro hint exists yet
            ActionButton("Reset to defaults", (_, _) =>
            {
                LauncherSettings.Reset();
                ApplySettings();
                SyncSettingsUi();
            }));

        EdgeZone.SizeChanged += (_, _) => ApplyGestureExclusion();   // exclusion rect follows the edge width
        SyncSettingsUi();
        ApplySettings();
    }

    // ------------------------------------------------------------------
    // Builders
    // ------------------------------------------------------------------
    private void Section(string title, params View[] rows)
    {
        SettingsList.Add(new Label
        {
            Text = title,
            FontFamily = "JetBrainsMonoRegular",
            FontSize = 11,
            CharacterSpacing = 1.5,
            TextColor = Color.FromArgb("#6C6C70"),
            Margin = new Thickness(4, 22, 0, 8)
        });

        var stack = new VerticalStackLayout();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0)
                stack.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#2C2C2E"), Margin = new Thickness(0, 14) });
            stack.Add(rows[i]);
        }

        SettingsList.Add(new Border
        {
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Padding = 16,
            Content = stack
        });
    }

    private static Label CreateTitle(string text) => new()
    {
        Text = text,
        FontFamily = "JetBrainsMonoRegular",
        FontSize = 14,
        TextColor = Colors.White,
        VerticalOptions = LayoutOptions.Center
    };

    private static Label Hint(string text) => new()
    {
        Text = text,
        FontFamily = "JetBrainsMonoRegular",
        FontSize = 11,
        TextColor = Color.FromArgb("#6C6C70")
    };

    private static Grid TwoCol(View left, View right)
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        grid.Add(left, 0, 0);
        grid.Add(right, 1, 0);
        return grid;
    }

    private static View LabeledRow(string title, View control) =>
        new VerticalStackLayout { Spacing = 10, Children = { CreateTitle(title), control } };

    private View Segmented(string[] labels, Func<int> get, Action<int> set, Color[]? dots = null)
    {
        var wrap = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
        var chips = new List<(Border Chip, Label Text)>();

        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var text = new Label
            {
                Text = labels[i],
                FontFamily = "JetBrainsMonoRegular",
                FontSize = 13,
                VerticalOptions = LayoutOptions.Center
            };

            var content = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(14, 10) };
            if (dots is not null)
                content.Add(new BoxView
                {
                    WidthRequest = 10, HeightRequest = 10, CornerRadius = 5,
                    Color = dots[i], VerticalOptions = LayoutOptions.Center
                });
            content.Add(text);

            var chip = new Border
            {
                BackgroundColor = Color.FromArgb("#2C2C2E"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Margin = new Thickness(0, 0, 8, 8),
                Content = content
            };
            chip.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    set(index);
                    Paint();
                    ApplySettings();
                })
            });

            wrap.Add(chip);
            chips.Add((chip, text));
        }

        void Paint()
        {
            for (var i = 0; i < chips.Count; i++)
            {
                var on = i == get();
                chips[i].Chip.Stroke = new SolidColorBrush(on ? Accent : Colors.Transparent);
                chips[i].Text.TextColor = on ? Colors.White : Muted;
            }
        }

        _settingsSync.Add(Paint);
        return wrap;
    }

    private View SliderRow(string title, double min, double max, Func<double> get, Action<double> set,
                           Func<double, string> format, string low, string high)
    {
        var value = new Label
        {
            FontFamily = "JetBrainsMonoRegular",
            FontSize = 13,
            TextColor = Muted,
            VerticalOptions = LayoutOptions.Center
        };

        // Maximum first so Minimum never exceeds it while the range is being set.
        var slider = new Slider
        {
            Maximum = max,
            Minimum = min,
            ThumbColor = Colors.White,
            MaximumTrackColor = Color.FromArgb("#3A3A3C")
        };

        var syncing = false;
        slider.ValueChanged += (_, e) =>
        {
            value.Text = format(e.NewValue);
            if (syncing)
                return;
            set(e.NewValue);
            ApplySettings();
        };

        _settingsSync.Add(() =>
        {
            syncing = true;
            slider.Value = get();
            slider.MinimumTrackColor = Accent;
            value.Text = format(slider.Value);
            syncing = false;
        });

        var highLabel = Hint(high);
        highLabel.HorizontalOptions = LayoutOptions.End;

        return new VerticalStackLayout
        {
            Spacing = 2,
            Children = { TwoCol(CreateTitle(title), value), slider, TwoCol(Hint(low), highLabel) }
        };
    }

    private View ToggleRow(string title, Func<bool> get, Action<bool> set)
    {
        var toggle = new Switch
        {
            ThumbColor = Color.FromArgb("#1C1C1E"),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center
        };

        var syncing = false;
        toggle.Toggled += (_, e) =>
        {
            if (syncing)
                return;
            set(e.Value);
            ApplySettings();
        };

        _settingsSync.Add(() =>
        {
            syncing = true;
            toggle.IsToggled = get();
            toggle.OnColor = Accent;
            syncing = false;
        });

        return TwoCol(CreateTitle(title), toggle);
    }

    private static Button ActionButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            FontFamily = "JetBrainsMonoRegular",
            FontSize = 13,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#2C2C2E"),
            CornerRadius = 12,
            HeightRequest = 40,
            Padding = new Thickness(18, 0),
            HorizontalOptions = LayoutOptions.Start
        };
        button.Clicked += onClick;
        return button;
    }
}   
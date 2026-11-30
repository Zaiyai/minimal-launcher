using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using System.Runtime.CompilerServices;
using System.Net.Http;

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
    private double HoldMoveTolerance => LauncherSettings.HoldTolerance;
    private double ScrimMax(View scrim) => scrim == WallpaperScrim ? 0.01 : 1;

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
    private static readonly double[] FontScales = { 1, 1.15, 1.3, 1.5 };
    private static double FontScale => FontScales[Math.Clamp(LauncherSettings.FontSize, 0, FontScales.Length - 1)];
    private static readonly ConditionalWeakTable<VisualElement, FontSizeBaseline> FontSizeBaselines = new();

    private sealed class FontSizeBaseline
    {
        public FontSizeBaseline(double value) => Value = value;
        public double Value { get; }
    }

    private readonly List<Action> _settingsSync = new();   // re-read values + accent into the controls
    private readonly Button[] _fontQuickButtons = new Button[2];
    private bool _isFontOperationInProgress;
    private static readonly FilePickerFileType FontFileTypes = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.Android] = new[]
        {
            "font/ttf", "font/otf", "application/x-font-ttf", "application/x-font-opentype"
        }
    });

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
        ApplyFontSizeToTree();
        ApplyWindowBackground();
        ApplyStatusBar();

        var accent = Accent;
        foreach (var slot in _slots)
        {
            slot.Ring.Accent = accent;
            slot.RingView.Invalidate();
        }

        DateLabel.IsVisible = LauncherSettings.ShowDate;

        if (_verticalRow is not null)
            _verticalRow.IsVisible = !LauncherSettings.FollowThumb;   // only in Fixed

        ApplySideAndEdge();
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
        _ = OpenSheet(SettingsHost, SettingsSheet, SettingsScrim);
    }

    private bool CloseSettings()
    {
        if (!SettingsHost.IsVisible)
            return false;

        _ = CloseSheet(SettingsHost, SettingsSheet, SettingsScrim);
        return true;
    }

    // ------------------------------------------------------------------
    // Sheet content
    // ------------------------------------------------------------------
    private void InitSettings()
    {
        GearView.Drawable = new GearDrawable();
        GearView.Drawable = new GearDrawable();
        AndroidSettingsGearView.Drawable = new GearDrawable { Color = Colors.White };
        var column = Section("COLUMN",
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

        _verticalRow = column[1];

        Section("REACH & EDGE",
            LabeledRow("System navigation", Segmented(new[] { "3-button", "Gestures", "Wide" },
                () => LauncherSettings.NavMode, i => LauncherSettings.NavMode = i)),
            LabeledRow("Column placement", Segmented(new[] { "Fixed", "Follow thumb" },
                () => LauncherSettings.FollowThumb ? 1 : 0,
                i => LauncherSettings.ColumnPlacement = i == 1 ? "Follow thumb" : "Fixed")),
            ToggleRow("Left-handed mode", () => LauncherSettings.LeftHandedMode, v => LauncherSettings.LeftHandedMode = v));

        Section("LAUNCHING",
            SliderRow("Loading time", 0.5, 3.0,
                () => LauncherSettings.LoadingSeconds, v => LauncherSettings.LoadingSeconds = v,
                v => $"{v:0.0} s", "0.5 s", "3 s"),
            SliderRow("Dead zone", 8, 48,
            () => LauncherSettings.HoldTolerance, v => LauncherSettings.HoldTolerance = Math.Round(v),
            v => $"{v:0} dp", "Strict", "Forgiving"),
            SliderRow("Keep list open after release", 3, 15,
                () => LauncherSettings.KeepOpenSeconds, v => LauncherSettings.KeepOpenSeconds = Math.Round(v),
                v => $"{v:0} s", "3 s", "15 s"),
            ToggleRow("Reverse roll direction", () => LauncherSettings.ReverseRoll, v => LauncherSettings.ReverseRoll = v),
            ToggleRow("Haptic ticks", () => LauncherSettings.HapticTicks, v => LauncherSettings.HapticTicks = v));

        Section("APP SHORTCUTS",
            ActionButton("Change weather app", async (_, _) => await AppOpener.ChangeWeatherAsync()),
            ActionButton("Change fitness app", async (_, _) => await AppOpener.ChangeFitnessAsync()));

        Section("APPEARANCE",
            LabeledRow("Theme", Segmented(new[] { "Ink", "Charcoal", "Graphite" },
                () => LauncherSettings.Theme, i => LauncherSettings.Theme = i)),
            LabeledRow("Accent", Segmented(new[] { "White", "Sky", "Mint", "Amber" },
                () => LauncherSettings.Accent,
                i => { LauncherSettings.Accent = i; SyncSettingsUi(); },
                AccentColors)),
            LabeledRow("Font size", Segmented(new[] { "Small", "Medium", "Large", "XLarge" },
                () => LauncherSettings.FontSize,
                i => LauncherSettings.FontSize = i)),
            ToggleRow("Show date", () => LauncherSettings.ShowDate, v => LauncherSettings.ShowDate = v),
            ToggleRow("Show status bar", () => LauncherSettings.ShowStatusBar, v => LauncherSettings.ShowStatusBar = v),
            ToggleRow("Reduce motion", () => LauncherSettings.ReduceMotion, v => LauncherSettings.ReduceMotion = v));

        Section("TYPEFACE", FontQuickChoices());

        Section("HELP",
            ActionButton("Replay intro hint", (_, _) => ShowIntro()),
            ActionButton("Reset to defaults", (_, _) =>
            {
                LauncherSettings.Reset();
                _wallpaperDim = LauncherSettings.WallpaperDim;
                ApplyDim();
                ApplySettings();
                ApplyFontFamilyToTree();
                SyncSettingsUi();
            }));

        EdgeZone.SizeChanged += (_, _) => ApplyGestureExclusion();   // exclusion rect follows the edge width
        SyncSettingsUi();
        ApplySettings();
    }

    private Grid FontQuickChoices()
    {
        _fontQuickButtons[0] = FontQuickButton("Inter", "Inter");
        _fontQuickButtons[1] = FontQuickButton("Manrope", "Manrope");
        var importButton = new Button
        {
            Text = "Import font",
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 12,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#2C2C2E"),
            CornerRadius = 12,
            HeightRequest = 46,
            Padding = 0
        };
        importButton.Clicked += (_, _) => OpenFontShop();

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 8
        };
        row.Add(_fontQuickButtons[0], 0, 0);
        row.Add(_fontQuickButtons[1], 1, 0);
        row.Add(importButton, 2, 0);
        UpdateFontQuickButtons();
        return row;
    }

    private Button FontQuickButton(string name, string family)
    {
        var button = new Button
        {
            Text = name,
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 12,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#2C2C2E"),
            CornerRadius = 12,
            HeightRequest = 46,
            Padding = 0
        };
        button.Clicked += (_, _) => SelectFontFamily(family);
        return button;
    }

    private void SelectFontFamily(string family)
    {
        Tick();
        LauncherSettings.FontFamily = family;
        ApplyFontFamilyToTree();
        UpdateFontQuickButtons();
        if (FontShopHost.IsVisible)
            BuildFontShop();
    }

    private void UpdateFontQuickButtons()
    {
        if (_fontQuickButtons[0] is null || _fontQuickButtons[1] is null)
            return;

        var family = LauncherSettings.FontFamily;
        for (var i = 0; i < _fontQuickButtons.Length; i++)
        {
            var selected = (i == 0 && family == "Inter") || (i == 1 && family == "Manrope");
            _fontQuickButtons[i].BackgroundColor = selected ? Colors.White : Color.FromArgb("#2C2C2E");
            _fontQuickButtons[i].TextColor = selected ? Colors.Black : Colors.White;
        }
    }

    private void OpenFontShop()
    {
        Tick();
        FontShopStatus.Text = "Choose a font to apply it to the launcher.";
        FontShopStatus.TextColor = Color.FromArgb("#A0A0A0");
        BuildFontShop();
        _ = OpenSheet(FontShopHost, FontShopSheet, FontShopScrim);
    }

    private void CloseFontShop()
    {
        if (FontShopHost.IsVisible)
            _ = CloseSheet(FontShopHost, FontShopSheet, FontShopScrim);
    }

    private void BuildFontShop()
    {
        FontShopList.Children.Clear();
        FontShopList.Add(FontShopHeading("INSTALLED"));

        var installed = FontImporter.GetDownloadedFonts();
        var builtIns = new (string Name, string Family, string Description)[]
        {
            ("Inter", "Inter", "Balanced modern sans"),
            ("Manrope", "Manrope", "Soft geometric sans"),
            ("Open Sans", "OpenSansRegular", "Neutral and familiar"),
            ("JetBrains Mono", "JetBrainsMonoRegular", "Precise monospaced"),
            ("Roboto Thin", "RobotoThin", "Lightweight display style")
        };

        foreach (var font in builtIns)
            FontShopList.Add(FontShopCard(font.Name, font.Description, font.Family,
                LauncherSettings.FontFamily == font.Family ? "Selected" : "Use",
                () => SelectFontFamily(font.Family),
                LauncherSettings.FontFamily != font.Family));

        foreach (var font in installed)
            FontShopList.Add(FontShopCard(font.Name, "Saved on this device", font.Alias,
                LauncherSettings.FontFamily == font.Alias ? "Selected" : "Use",
                () => SelectFontFamily(font.Alias),
                LauncherSettings.FontFamily != font.Alias));

        FontShopList.Add(FontShopHeading("ONLINE FONTS"));
        FontShopList.Add(new Label
        {
            Text = "Google Fonts - SIL Open Font License - stored on this device",
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 12,
            TextColor = Color.FromArgb("#A0A0A0"),
            Margin = new Thickness(0, 0, 0, 12)
        });

        var downloadedIds = new HashSet<string>(installed.Select(font => font.Id), StringComparer.Ordinal);
        foreach (var font in FontImporter.Catalog.Where(font => !downloadedIds.Contains(font.Id)))
            FontShopList.Add(OnlineFontCard(font));

        if (FontImporter.Catalog.All(font => downloadedIds.Contains(font.Id)))
            FontShopList.Add(new Label
            {
                Text = "All online fonts are installed.",
                FontFamily = LauncherSettings.FontFamily,
                FontSize = 13,
                TextColor = Color.FromArgb("#A0A0A0"),
                Margin = new Thickness(0, 12)
            });

        FontShopList.Add(FontShopHeading("IMPORT FROM DEVICE"));
        FontShopList.Add(FontShopCard("Import font from phone", "Browse .ttf or .otf files on this device.",
            LauncherSettings.FontFamily, "Choose file", null, true, showSample: false,
            asyncAction: button => ImportFontFromDeviceAsync(button)));
        ApplyFontSizeToElement(FontShopList, FontScale);
    }

    private Label FontShopHeading(string text) => new()
    {
        Text = text,
        FontFamily = LauncherSettings.FontFamily,
        FontSize = 11,
        CharacterSpacing = 1.5,
        TextColor = Color.FromArgb("#8A8A8A"),
        Margin = new Thickness(2, 18, 0, 8)
    };

    private Border FontShopCard(string name, string description, string sampleFamily,
        string actionText, Action? action, bool actionEnabled, bool showSample = true,
        Func<Button, Task>? asyncAction = null)
    {
        var details = new VerticalStackLayout { Spacing = 3 };
        details.Add(new Label
        {
            Text = name,
            FontFamily = sampleFamily,
            FontSize = 15,
            TextColor = Colors.White
        });
        details.Add(new Label
        {
            Text = description,
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 11,
            TextColor = Color.FromArgb("#A0A0A0")
        });
        if (showSample)
            details.Add(new Label
            {
                Text = "Aa 0123",
                FontFamily = sampleFamily,
                FontSize = 20,
                TextColor = Colors.White,
                Margin = new Thickness(0, 4, 0, 0)
            });

        var button = new Button
        {
            Text = actionText,
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 12,
            TextColor = actionEnabled ? Colors.White : Colors.Black,
            BackgroundColor = actionEnabled ? Color.FromArgb("#2C2C2E") : Colors.White,
            CornerRadius = 12,
            HeightRequest = 40,
            Padding = new Thickness(12, 0),
            VerticalOptions = LayoutOptions.Center,
            IsEnabled = actionEnabled
        };
        if (asyncAction is not null)
            button.Clicked += async (_, _) => await asyncAction(button);
        else
            button.Clicked += (_, _) => action?.Invoke();

        var content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        content.Add(details, 0, 0);
        content.Add(button, 1, 0);

        return new Border
        {
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = 14,
            Margin = new Thickness(0, 0, 0, 8),
            Content = content
        };
    }

    private Border OnlineFontCard(OnlineFont font)
    {
        return FontShopCard(font.Name, font.Description, LauncherSettings.FontFamily,
            "Download", null, true, showSample: false,
            asyncAction: button => DownloadFontAsync(font, button));
    }

    private async Task DownloadFontAsync(OnlineFont font, Button button)
    {
        if (!OperatingSystem.IsAndroid())
        {
            SetFontShopStatus("Font downloads are currently available on Android.", false);
            return;
        }

        if (_isFontOperationInProgress)
            return;

        _isFontOperationInProgress = true;
        FontShopList.IsEnabled = false;
        button.IsEnabled = false;
        button.Text = "Downloading";
        Tick();
        FontShopStatus.Text = $"Downloading {font.Name}...";
        FontShopStatus.TextColor = Colors.White;

        try
        {
            var downloaded = await FontImporter.DownloadAsync(font);
            FontImporter.Register(downloaded.Path, downloaded.Alias);
            LauncherSettings.FontFamily = downloaded.Alias;
            ApplyFontFamilyToTree();
            UpdateFontQuickButtons();
            FontShopStatus.Text = $"{font.Name} added and applied.";
            FontShopStatus.TextColor = Color.FromArgb("#5EE0A0");
            Tick();
            BuildFontShop();
        }
        catch (FontImportException ex)
        {
            SetFontShopStatus(ex.Message, false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (HttpRequestException)
        {
            SetFontShopStatus("Download failed. Check your connection and try again.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (TaskCanceledException)
        {
            SetFontShopStatus("Download timed out. Try again.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (IOException)
        {
            SetFontShopStatus("The font could not be saved. Check available storage.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (UnauthorizedAccessException)
        {
            SetFontShopStatus("The font could not be saved to app storage.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (InvalidOperationException ex)
        {
            SetFontShopStatus(ex.Message, false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        finally
        {
            _isFontOperationInProgress = false;
            FontShopList.IsEnabled = true;
        }
    }

    private async Task ImportFontFromDeviceAsync(Button button)
    {
        if (_isFontOperationInProgress)
            return;

        _isFontOperationInProgress = true;
        FontShopList.IsEnabled = false;
        button.IsEnabled = false;
        button.Text = "Opening...";
        FontShopStatus.Text = "Choose a .ttf or .otf font file.";
        FontShopStatus.TextColor = Colors.White;
        Tick();

        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select a font file",
                FileTypes = FontFileTypes
            });

            if (file is null)
            {
                FontShopStatus.Text = "Import canceled.";
                FontShopStatus.TextColor = Color.FromArgb("#A0A0A0");
                button.IsEnabled = true;
                button.Text = "Browse";
                return;
            }

            await using var stream = await file.OpenReadAsync();
            var imported = await FontImporter.ImportAsync(file.FileName, stream);
            FontImporter.Register(imported.Path, imported.Alias);
            LauncherSettings.FontFamily = imported.Alias;
            ApplyFontFamilyToTree();
            UpdateFontQuickButtons();
            FontShopStatus.Text = $"{imported.Name} imported and applied.";
            FontShopStatus.TextColor = Color.FromArgb("#5EE0A0");
            Tick();
            BuildFontShop();
        }
        catch (FontImportException ex)
        {
            SetFontShopStatus(ex.Message, false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (FeatureNotSupportedException)
        {
            SetFontShopStatus("File selection is not supported on this device.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (PermissionException)
        {
            SetFontShopStatus("Access to the selected font file was denied.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (OperationCanceledException)
        {
            FontShopStatus.Text = "Import canceled.";
            FontShopStatus.TextColor = Color.FromArgb("#A0A0A0");
            button.IsEnabled = true;
            button.Text = "Browse";
        }
        catch (IOException)
        {
            SetFontShopStatus("The selected font file could not be read or saved.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (UnauthorizedAccessException)
        {
            SetFontShopStatus("Access to the selected font file was denied.", false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        catch (InvalidOperationException ex)
        {
            SetFontShopStatus(ex.Message, false);
            button.IsEnabled = true;
            button.Text = "Try again";
        }
        finally
        {
            _isFontOperationInProgress = false;
            FontShopList.IsEnabled = true;
        }
    }

    private void SetFontShopStatus(string message, bool success)
    {
        FontShopStatus.Text = message;
        FontShopStatus.TextColor = success ? Color.FromArgb("#5EE0A0") : Color.FromArgb("#FF8A80");
    }

    private void ApplyFontFamilyToTree()
    {
        ApplyFontFamilyToElement(this, LauncherSettings.FontFamily);
        ApplyFontSizeToTree();
    }

    private void ApplyFontSizeToTree() => ApplyFontSizeToElement(this, FontScale);

    private static void ApplyFontSizeToElement(IVisualTreeElement element, double scale)
    {
        switch (element)
        {
            case Label label:
                ApplyFontSize(label, label.FontSize, value => label.FontSize = value, scale);
                break;
            case Button button:
                ApplyFontSize(button, button.FontSize, value => button.FontSize = value, scale);
                break;
            case Entry entry:
                ApplyFontSize(entry, entry.FontSize, value => entry.FontSize = value, scale);
                break;
            case Editor editor:
                ApplyFontSize(editor, editor.FontSize, value => editor.FontSize = value, scale);
                break;
            case SearchBar searchBar:
                ApplyFontSize(searchBar, searchBar.FontSize, value => searchBar.FontSize = value, scale);
                break;
            case Picker picker:
                ApplyFontSize(picker, picker.FontSize, value => picker.FontSize = value, scale);
                break;
            case DatePicker datePicker:
                ApplyFontSize(datePicker, datePicker.FontSize, value => datePicker.FontSize = value, scale);
                break;
            case TimePicker timePicker:
                ApplyFontSize(timePicker, timePicker.FontSize, value => timePicker.FontSize = value, scale);
                break;
            case RadioButton radioButton:
                ApplyFontSize(radioButton, radioButton.FontSize, value => radioButton.FontSize = value, scale);
                break;
        }

        foreach (var child in element.GetVisualChildren())
            ApplyFontSizeToElement(child, scale);
    }

    private static void ApplyFontSize(VisualElement element, double current, Action<double> set, double scale)
    {
        var baseline = FontSizeBaselines.GetValue(element, _ => new FontSizeBaseline(current));
        set(baseline.Value * scale);
    }

    private static void ApplyFontFamilyToElement(IVisualTreeElement element, string fontFamily)
    {
        switch (element)
        {
            case Label label:
                PreserveFontWeight(label.FontFamily, label.FontAttributes, value => label.FontAttributes = value);
                label.FontFamily = fontFamily;
                break;
            case Button button:
                PreserveFontWeight(button.FontFamily, button.FontAttributes, value => button.FontAttributes = value);
                button.FontFamily = fontFamily;
                break;
            case Entry entry:
                entry.FontFamily = fontFamily;
                break;
            case Editor editor:
                editor.FontFamily = fontFamily;
                break;
            case SearchBar searchBar:
                searchBar.FontFamily = fontFamily;
                break;
            case Picker picker:
                picker.FontFamily = fontFamily;
                break;
            case DatePicker datePicker:
                datePicker.FontFamily = fontFamily;
                break;
            case TimePicker timePicker:
                timePicker.FontFamily = fontFamily;
                break;
            case RadioButton radioButton:
                radioButton.FontFamily = fontFamily;
                break;
        }

        foreach (var child in element.GetVisualChildren())
            ApplyFontFamilyToElement(child, fontFamily);
    }

    private static void PreserveFontWeight(string? currentFamily, FontAttributes currentAttributes, Action<FontAttributes> set)
    {
        if (currentFamily is "JetBrainsMonoBold" or "OpenSansSemibold")
            set(currentAttributes | FontAttributes.Bold);
    }

    // ------------------------------------------------------------------
    // Builders
    // ------------------------------------------------------------------
    private View[] Section(string title, params View[] rows)
    {
        SettingsList.Add(new Label
        {
            Text = title,
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 11,
            CharacterSpacing = 1.5,
            TextColor = Color.FromArgb("#6C6C70"),
            Margin = new Thickness(4, 22, 0, 8)
        });

        var stack = new VerticalStackLayout();
        var wrappers = new View[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var wrapper = new VerticalStackLayout();
            if (i > 0)
                wrapper.Add(new BoxView { HeightRequest = 1, Color = Color.FromArgb("#2C2C2E"), Margin = new Thickness(0, 14) });
            wrapper.Add(rows[i]);
            stack.Add(wrapper);
            wrappers[i] = wrapper;
        }

        SettingsList.Add(new Border
        {
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Padding = 16,
            Content = stack
        });
        return wrappers;
    }
    private static Label CreateTitle(string text) => new()
    {
        Text = text,
        FontFamily = LauncherSettings.FontFamily,
        FontSize = 14,
        TextColor = Colors.White,
        VerticalOptions = LayoutOptions.Center
    };
    private void ApplyStatusBar()
    {
        (Platform.CurrentActivity as MainActivity)?.ApplyStatusBar();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), RemeasureInsets);   // recompute clock/gear padding
    }
    private static Label Hint(string text) => new()
    {
        Text = text,
        FontFamily = LauncherSettings.FontFamily,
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
                FontFamily = LauncherSettings.FontFamily,
                FontSize = 13,
                VerticalOptions = LayoutOptions.Center
            };

            var content = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(14, 10) };
            if (dots is not null)
                content.Add(new BoxView
                {
                    WidthRequest = 10,
                    HeightRequest = 10,
                    CornerRadius = 5,
                    Color = dots[i],
                    VerticalOptions = LayoutOptions.Center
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
            FontFamily = LauncherSettings.FontFamily,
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
            FontFamily = LauncherSettings.FontFamily,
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

    internal sealed class GearDrawable : IDrawable
    {
        public Color Color { get; set; } = Color.FromArgb("#8A8A8A");

        public void Draw(ICanvas canvas, RectF rect)
        {
            var cx = rect.Center.X;
            var cy = rect.Center.Y;
            var r = Math.Min(rect.Width, rect.Height) / 2f;

            canvas.StrokeColor = Color;
            canvas.StrokeLineCap = LineCap.Round;

            canvas.StrokeSize = r * 0.28f;
            for (var i = 0; i < 8; i++)
            {
                var a = i * MathF.PI / 4f;
                canvas.DrawLine(
                    cx + r * 0.6f * MathF.Cos(a), cy + r * 0.6f * MathF.Sin(a),
                    cx + r * 0.82f * MathF.Cos(a), cy + r * 0.82f * MathF.Sin(a));
            }

            canvas.StrokeSize = r * 0.24f;
            canvas.DrawCircle(cx, cy, r * 0.5f);
        }
    }
    private double _panVel, _panLastY;
    private long _panLastMs;

    private void PanSheet(View sheet, View scrim, PanUpdatedEventArgs e, Action close)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _panVel = 0;
                _panLastY = 0;
                _panLastMs = Environment.TickCount64;
                break;

            case GestureStatus.Running:
                var y = Math.Max(0, e.TotalY);
                sheet.TranslationY = y;
                scrim.Opacity = (1 - Math.Clamp(y / (Root.Height * 0.5), 0, 1)) * ScrimMax(scrim);

                var now = Environment.TickCount64;
                if (now > _panLastMs)
                    _panVel = (y - _panLastY) / (now - _panLastMs);   // dp per ms
                _panLastY = y;
                _panLastMs = now;
                break;

            case GestureStatus.Completed:
                if (sheet.TranslationY > 120 || (_panVel > 0.8 && sheet.TranslationY > 10))
                    close();
                else
                    SnapSheet(sheet, scrim);
                break;

            case GestureStatus.Canceled:
                SnapSheet(sheet, scrim);
                break;
        }
    }

    private void OnEditorPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(EditorSheet, EditorScrim, e, () => CommitEditor());

    private void OnSettingsPan(object? sender, PanUpdatedEventArgs e) =>
    PanSheet(SettingsSheet, SettingsScrim, e, () => CloseSettings());

    private void OnDrawerPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(DrawerSheet, DrawerScrim, e, () => CloseOverlays());

    private View? _verticalRow;
    private double _thumbY = double.NaN;
    private int _introStep = -1;

    private double Side => LauncherSettings.LeftHandedMode ? -1 : 1;   // +1 = right edge
    private (double Top, double Bottom) _sysInset;
    private bool _insetsKnown;
    private double NavInset => _insetsKnown ? _sysInset.Bottom : (LauncherSettings.NavMode == 0 ? 32 : 0);

    // How far the system bars / cutout actually cover the page. Zero when the window already sits clear of them.
    private bool MeasureInsets()
    {
        if (Root.Handler?.PlatformView is not Android.Views.View root ||
            Platform.CurrentActivity?.Window?.DecorView is not { } decor)
            return false;

        var all = AndroidX.Core.View.ViewCompat.GetRootWindowInsets(decor);
        var bars = all?.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars() |
                                  AndroidX.Core.View.WindowInsetsCompat.Type.DisplayCutout());
        if (bars is null || root.Height <= 0)
            return false;

        var loc = new int[2];
        root.GetLocationInWindow(loc);
        var density = root.Context?.Resources?.DisplayMetrics?.Density ?? 1f;

        var top = Math.Max(0, bars.Top - loc[1]) / density;
        var bottom = Math.Max(0, loc[1] + root.Height - (decor.Height - bars.Bottom)) / density;

        if (_insetsKnown && Math.Abs(top - _sysInset.Top) < 0.5 && Math.Abs(bottom - _sysInset.Bottom) < 0.5)
            return false;

        _sysInset = (top, bottom);
        _insetsKnown = true;
        return true;
    }

    private void RemeasureInsets()
    {
        if (!MeasureInsets())
            return;

        ApplySideAndEdge();
        ApplyGestureExclusion();
    }

    private void OnActivityFocus() =>
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), RemeasureInsets);   // after the bars finish hiding

    private void OnActivityHome() => Dispatcher.Dispatch(() =>
    {
        CloseFontShop();
        CloseSettings();
        CloseOverlays();
    });
    private double CenterY => LauncherSettings.FollowThumb && !double.IsNaN(_thumbY)
        ? _thumbY
        : Strip.Height * CenterFraction;

    // Slides a sheet up, or snaps it when Reduce motion is on.
    private const uint SheetMs = 240;
    private readonly Dictionary<View, int> _sheetGen = new();

    private async Task OpenSheet(View host, View sheet, View scrim)
    {
        _sheetGen[host] = _sheetGen.GetValueOrDefault(host) + 1;
        sheet.CancelAnimations();
        scrim.CancelAnimations();
        host.IsVisible = true;
        ApplyWindowBackground();

        if (LauncherSettings.ReduceMotion)
        {
            sheet.TranslationY = 0;
            scrim.Opacity = ScrimMax(scrim);
            return;
        }

        sheet.TranslationY = Root.Height;
        scrim.Opacity = 0;
        await Task.WhenAll(
            sheet.TranslateToAsync(0, 0, SheetMs, Easing.CubicOut),
            scrim.FadeToAsync(ScrimMax(scrim), SheetMs));
    }

    private async Task CloseSheet(View host, View sheet, View scrim)
    {
        var gen = _sheetGen[host] = _sheetGen.GetValueOrDefault(host) + 1;
        sheet.CancelAnimations();
        scrim.CancelAnimations();

        if (!LauncherSettings.ReduceMotion)
            await Task.WhenAll(
                sheet.TranslateToAsync(0, Root.Height, SheetMs, Easing.CubicIn),
                scrim.FadeToAsync(0, SheetMs));

        if (_sheetGen[host] == gen)      // not reopened meanwhile
            host.IsVisible = false;
        ApplyWindowBackground();
    }

    private void OnSettingsScrimTapped(object? sender, TappedEventArgs e) => CloseSettings();
    private void OnFontShopDone(object? sender, EventArgs e) => CloseFontShop();
    private void OnFontShopScrimTapped(object? sender, TappedEventArgs e) => CloseFontShop();
    private void OnFontShopPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(FontShopSheet, FontShopScrim, e, CloseFontShop);
    private void OnEditorScrimTapped(object? sender, TappedEventArgs e) => CommitEditor();
    private void OnDrawerScrimTapped(object? sender, TappedEventArgs e) => CloseOverlays();

    private void SnapSheet(View sheet, View scrim)
    {
        if (LauncherSettings.ReduceMotion)
        {
            sheet.TranslationY = 0;
            scrim.Opacity = ScrimMax(scrim);
            return;
        }
        _ = sheet.TranslateToAsync(0, 0, 150, Easing.CubicOut);
        _ = scrim.FadeToAsync(ScrimMax(scrim), 150);
    }

    // Left-handed mirroring, navigation insets, edge width, handle visibility.
    private void ApplySideAndEdge()
    {
        var left = LauncherSettings.LeftHandedMode;
        var inset = NavInset;

        Strip.HorizontalOptions = left ? LayoutOptions.Start : LayoutOptions.End;
        Strip.Margin = left ? new Thickness(32, 0, 0, 0) : new Thickness(0, 0, 32, 0);

        var follow = LauncherSettings.FollowThumb;
        EdgeZone.HorizontalOptions = follow ? LayoutOptions.Fill : (left ? LayoutOptions.Start : LayoutOptions.End);
        EdgeZone.WidthRequest = follow ? -1 : (LauncherSettings.NavMode == 2 ? 120 : 64);

        Handle.HorizontalOptions = left ? LayoutOptions.Start : LayoutOptions.End;
        Handle.Margin = left ? new Thickness(30, 0, 0, 0) : new Thickness(0, 0, 30, 0);
        Handle.IsVisible = !LauncherSettings.FollowThumb;

        AddButton.HorizontalOptions = left ? LayoutOptions.End : LayoutOptions.Start;
        AddButton.Margin = left ? new Thickness(0, 0, 40, 24 + inset) : new Thickness(40, 0, 0, 24 + inset);
        AllAppsButton.HorizontalOptions = left ? LayoutOptions.Start : LayoutOptions.End;
        AllAppsButton.Margin = left ? new Thickness(40, 0, 0, 24 + inset) : new Thickness(0, 0, 40, 24 + inset);

        ClockPanel.Padding = new Thickness(0, Math.Max(84, _sysInset.Top + 44), 0, 96 + inset);
        SettingsButton.Margin = new Thickness(0, Math.Max(40, _sysInset.Top + 8), 24, 0);

        foreach (var slot in _slots)
        {
            Grid.SetColumn(slot.Tile, left ? 0 : 1);
            Grid.SetColumn(slot.Caption, left ? 1 : 0);
            Grid.SetColumn(slot.RingHost, left ? 1 : 0);
            slot.Caption.HorizontalOptions = left ? LayoutOptions.Start : LayoutOptions.End;
            slot.Caption.HorizontalTextAlignment = left ? TextAlignment.Start : TextAlignment.End;
            slot.RingHost.HorizontalOptions = left ? LayoutOptions.Start : LayoutOptions.End;
            AbsoluteLayout.SetLayoutBounds(slot.Row,
                new Rect(left ? 0 : 1, 0, AbsoluteLayout.AutoSize, AbsoluteLayout.AutoSize));
        }

        PositionEdgeZone();
    }

    // Touch-down Y in Root dp (Follow thumb).
    private double TouchDownY()
    {
        if (Root.Handler?.PlatformView is Android.Views.View v)
        {
            var loc = new int[2];
            v.GetLocationOnScreen(loc);
            var density = v.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
            return (MainActivity.LastDownRawY - loc[1]) / density;
        }
        return Root.Height * CenterFraction;
    }

 // ---- Intro hint ----
private (Func<Rect> Area, string Title, string Body)[] IntroSteps => new (Func<Rect>, string, string)[]
{
    (CarouselIntroArea, "SIDE CAROUSEL", "Drag in from the side handle, then move up or down to browse apps. Hold on an app to launch it."),
    (() => BoundsOnScreen(ClockLabel), "CLOCK", "Double-tap the clock to open the clock app."),
    (WidgetIntroArea, "4×4 WIDGET", "The 4×4 area starts empty. Add a widget in Settings → Widgets, then double-tap it to open it."),
    (() => BoundsOnScreen(AllAppsButton), "ALL APPS", "Everything installed, A to Z, with search."),
    (() => BoundsOnScreen(AddButton), "ADD APPS", "Tap an app under MORE APPS to add it to your launcher list."),
    (() => BoundsOnScreen(SettingsButton), "SETTINGS", "Tune the launcher, add a wallpaper, or open Widgets with the buttons below.")
};

// Bounds of a view in screen dp, as Android reports them.
private static Rect BoundsOnScreen(VisualElement view)
{
    if (view.Handler?.PlatformView is Android.Views.View v && v.Width > 0)
    {
        var p = new int[2];
        v.GetLocationOnScreen(p);
        var d = v.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
        return new Rect(p[0] / d, p[1] / d, v.Width / d, v.Height / d);
    }
    return new Rect(0, 0, view.Width, view.Height);
}

// Bottom-right (bottom-left when left-handed), just above the All Apps / Add buttons.
private Rect CarouselIntroArea()
{
    const double height = 200;
    var width = LauncherSettings.NavMode == 2 ? 120 : 64;
    var root = BoundsOnScreen(Root);
    var x = LauncherSettings.LeftHandedMode ? root.Left : root.Right - width;
    var buttons = BoundsOnScreen(AllAppsButton);
    return new Rect(x, buttons.Top - 16 - height, width, height);
}

// The widget stack if it's showing, otherwise the 250x250 slot under the clock and date.
private Rect WidgetIntroArea()
{
    if (WidgetStack.IsVisible && WidgetStack.Width > 0)
        return BoundsOnScreen(WidgetStack);

    var root = BoundsOnScreen(Root);
    var clock = BoundsOnScreen(ClockLabel);
    var top = DateLabel.IsVisible ? BoundsOnScreen(DateLabel).Bottom : clock.Bottom;
    return new Rect(root.X + 24, top + 28, 250, 250);
}

private void ShowIntro()
{
    CloseSettings();
    _introStep = 0;

    IntroHost.Opacity = LauncherSettings.ReduceMotion ? 1 : 0;
    IntroHost.IsVisible = true;
    if (!LauncherSettings.ReduceMotion)
        _ = IntroHost.FadeToAsync(1, 180);

    // Wait one layout pass so IntroHost has a real size and position before placing the ring.
    Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), ShowIntroStep);
}

private void ShowIntroStep()
{
    var steps = IntroSteps;
    if (_introStep >= steps.Length)
    {
        EndIntro();
        return;
    }

    var (areaFn, title, body) = steps[_introStep];
    var host = BoundsOnScreen(IntroHost);          // the ring and bubble are positioned inside this
    var screen = areaFn();
    var area = new Rect(screen.X - host.X, screen.Y - host.Y, screen.Width, screen.Height);
    const double pad = 6;

    IntroRing.Scale = 1;
    IntroRing.HorizontalOptions = LayoutOptions.Start;
    IntroRing.VerticalOptions = LayoutOptions.Start;
    IntroRing.WidthRequest = area.Width + pad * 2;
    IntroRing.HeightRequest = area.Height + pad * 2;
    IntroRing.Margin = new Thickness(area.X - pad, area.Y - pad, 0, 0);

    var above = area.Center.Y > host.Height / 2;
    var alignRight = area.Center.X > host.Width / 2;

    IntroBubble.HorizontalOptions = alignRight ? LayoutOptions.End : LayoutOptions.Start;
    IntroBubble.VerticalOptions = above ? LayoutOptions.End : LayoutOptions.Start;
    IntroBubble.Margin = new Thickness(
        alignRight ? 0 : Math.Max(16, area.X),
        above ? 0 : area.Bottom + pad + 12,
        alignRight ? Math.Max(16, host.Width - area.Right) : 0,
        above ? host.Height - area.Top + pad + 12 : 0);

    IntroTitle.Text = title;
    IntroBody.Text = body;
    IntroHint.Text = _introStep == steps.Length - 1 ? "TAP TO FINISH" : "TAP TO CONTINUE";
}
    private void OnIntroTapped(object? sender, TappedEventArgs e)
    {
        _introStep++;
        ShowIntroStep();
    }

    private void EndIntro()
    {
        _introStep = -1;
        IntroHost.IsVisible = false;
        Preferences.Default.Set("IntroSeen", true);
    }

    private void ApplyWindowBackground()
    {
        var window = Platform.CurrentActivity?.Window;
        if (window is null)
            return;

        var theme = Microsoft.Maui.Platform.ColorExtensions.ToPlatform(WindowBaseColor());

        Android.Graphics.Drawables.Drawable bg = new Android.Graphics.Drawables.ColorDrawable(theme);

        var sheetOpen = DrawerPanel.IsVisible || EditorHost.IsVisible || SettingsHost.IsVisible || FontShopHost.IsVisible
             || WidgetHost.IsVisible || WallpaperHost.IsVisible;
        var navPx = AndroidX.Core.View.ViewCompat.GetRootWindowInsets(window.DecorView)
            ?.GetInsets(AndroidX.Core.View.WindowInsetsCompat.Type.NavigationBars())?.Bottom ?? 0;

        if (sheetOpen && navPx > 0)
        {
            var layers = new Android.Graphics.Drawables.LayerDrawable(new Android.Graphics.Drawables.Drawable[]
            {
            new Android.Graphics.Drawables.ColorDrawable(theme),
            new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#111113"))
            });
            if (OperatingSystem.IsAndroidVersionAtLeast(23))
            {
                layers.SetLayerGravity(1, Android.Views.GravityFlags.Bottom);
                layers.SetLayerHeight(1, navPx);
            }
            bg = layers;
        }

        window.SetBackgroundDrawable(bg);
    }
}
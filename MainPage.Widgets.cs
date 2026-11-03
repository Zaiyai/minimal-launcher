using Microsoft.Maui.Controls.Shapes;

namespace MinimalLauncher;

// Home-screen widget stack + the "Add widget" bottom sheet.
public partial class MainPage
{
    private const string WidgetStackKey = "widget_stack";
    private const string NotesKey = "quick_notes";
    private const double WidgetSize = 250;   // dp: the 4×4 slot

    // A stack entry is "builtin:<id>" or "native:<appWidgetId>|<package>|<label>".
    private readonly List<string> _widgetStack = new();
    private readonly Dictionary<string, View> _widgetViews = new();   // cache so swiping doesn't rebuild widgets
    private readonly List<(Func<bool> On, Label Text, Border Chip)> _defaultStates = new();
    private readonly List<(Func<bool> On, Label Text, Border Chip)> _appStates = new();
    private int _widgetPage;

    private sealed record BuiltIn(string Id, string Title, string Blurb, Func<View> Build);

    private static readonly BuiltIn[] BuiltIns =
    {
        new("weather", "Weather", "Now and next hours", BuildWeather),
        new("music", "Music", "Playback controls", BuildMusic),
        new("notes", "Notes", "Quick checklist", BuildNotes),
        new("fitness", "Fitness", "Daily steps", BuildFitness),
    };

    // ------------------------------------------------------------------
    // Storage + lifecycle
    // ------------------------------------------------------------------
    private void LoadWidgetStack()
    {
        _widgetStack.Clear();
        _widgetStack.AddRange(Preferences.Default.Get(WidgetStackKey, string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private void SaveWidgetStack() =>
        Preferences.Default.Set(WidgetStackKey, string.Join('\n', _widgetStack));

    private void StartWidgets()
    {
#if ANDROID
        EnsureWidgetHost();
        try { _widgetHost!.StartListening(); } catch { }
#endif
        ShowWidgetPage(_widgetPage);
    }

    private void StopWidgets()
    {
#if ANDROID
        try { _widgetHost?.StopListening(); } catch { }
#endif
    }

    private static (int Id, string Pkg, string Label) ParseNative(string entry)
    {
        var p = entry[7..].Split('|');
        return (p.Length > 0 && int.TryParse(p[0], out var id) ? id : -1,
                p.Length > 1 ? p[1] : string.Empty,
                p.Length > 2 ? p[2] : "Widget");
    }

    private static string WidgetTitle(string entry) =>
        entry.StartsWith("builtin:")
            ? BuiltIns.FirstOrDefault(b => b.Id == entry[8..])?.Title ?? "Widget"
            : ParseNative(entry).Label;

    // ------------------------------------------------------------------
    // Home screen stack
    // ------------------------------------------------------------------
    private void ShowWidgetPage(int page)
    {
        var n = _widgetStack.Count;
        WidgetStack.IsVisible = n > 0;
        if (n == 0)
        {
            WidgetContent.Content = null;
            WidgetDots.Children.Clear();
            return;
        }

        _widgetPage = ((page % n) + n) % n;
        WidgetContent.Content = CreateWidgetView(_widgetStack[_widgetPage]);

        WidgetDots.Children.Clear();
        if (n < 2)
            return;

        for (var i = 0; i < n; i++)
        {
            var target = i;
            var dot = new BoxView
            {
                WidthRequest = i == _widgetPage ? 14 : 5,
                HeightRequest = 5,
                CornerRadius = 2.5,
                Color = Color.FromArgb(i == _widgetPage ? "#FFFFFF" : "#55FFFFFF"),
                Margin = new Thickness(0, 6)
            };
            dot.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => ShowWidgetPage(target)) });
            WidgetDots.Add(dot);
        }
    }

    // Swipe any direction: left/up = next, right/down = previous.
    private void OnWidgetSwiped(object? sender, SwipedEventArgs e)
    {
        if (_widgetStack.Count < 2)
            return;

        Tick();
        ShowWidgetPage(_widgetPage + (e.Direction is SwipeDirection.Left or SwipeDirection.Up ? 1 : -1));
    }

    private View CreateWidgetView(string entry)
    {
        if (_widgetViews.TryGetValue(entry, out var cached))
            return cached;

        View view = entry.StartsWith("builtin:")
            ? BuiltIns.FirstOrDefault(b => b.Id == entry[8..])?.Build() ?? new Grid()
            : BuildNativeWidget(entry);

        return _widgetViews[entry] = view;
    }

    private View BuildNativeWidget(string entry)
    {
        var host = new NativeWidgetView { WidthRequest = WidgetSize, HeightRequest = WidgetSize };
#if ANDROID
        var (id, _, _) = ParseNative(entry);
        if (id >= 0)
        {
            EnsureWidgetHost();
            var info = _widgetMgr!.GetAppWidgetInfo(id);
            if (info is not null)
            {
                var hv = _widgetHost!.CreateView(Android.App.Application.Context, id, info);
                var size = (int)WidgetSize;
                hv.UpdateAppWidgetSize(null, size, size, size, size);   // tell the widget it has a 4×4 slot
                host.Native = hv;
            }
        }
#endif
        return host;
    }

    // ------------------------------------------------------------------
    // Add / remove
    // ------------------------------------------------------------------
    private void ToggleBuiltIn(string id)
    {
        var entry = $"builtin:{id}";
        if (_widgetStack.Contains(entry))
        {
            RemoveWidget(entry);
            return;
        }

        _widgetStack.Add(entry);
        CommitWidgets(_widgetStack.Count - 1);
    }

    private void RemoveWidget(string entry)
    {
        var index = _widgetStack.IndexOf(entry);
        if (index < 0)
            return;

        _widgetStack.RemoveAt(index);
        _widgetViews.Remove(entry);
#if ANDROID
        if (entry.StartsWith("native:"))
        {
            var (id, _, _) = ParseNative(entry);
            if (id >= 0)
                _widgetHost?.DeleteAppWidgetId(id);
        }
#endif
        CommitWidgets(Math.Min(_widgetPage, _widgetStack.Count - 1));
    }

    private void CommitWidgets(int page)
    {
        SaveWidgetStack();
        ShowWidgetPage(page);
        RebuildStackChips();
        UpdateWidgetStates();
    }

    // ------------------------------------------------------------------
    // The sheet
    // ------------------------------------------------------------------
    private void PrepareWidgets()
    {
        BuildDefaultCards();
        BuildAppCards();
        RebuildStackChips();
        UpdateWidgetStates();
        _ = WidgetScroll.ScrollToAsync(0, 0, false);
    }

    private void OnWidgetDone(object? sender, EventArgs e) => CloseOverlays();
    private void OnWidgetScrimTapped(object? sender, TappedEventArgs e) => CloseOverlays();
    private void OnWidgetPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(WidgetSheet, WidgetScrim, e, () => CloseOverlays());

    // "1 · Weather  −" chips: tap one to remove it from the stack.
    private void RebuildStackChips()
    {
        StackChips.Children.Clear();
        StackChips.IsVisible = _widgetStack.Count > 0;

        for (var i = 0; i < _widgetStack.Count; i++)
        {
            var entry = _widgetStack[i];
            var chip = new Border
            {
                BackgroundColor = Color.FromArgb("#1C1C1E"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(14, 10),
                Content = Mono($"{i + 1} · {WidgetTitle(entry)}  −", 13)
            };
            chip.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => RemoveWidget(entry)) });
            StackChips.Add(chip);
        }
    }

    private void BuildDefaultCards()
    {
        if (DefaultCards.Children.Count > 0)
            return;

        foreach (var b in BuiltIns)
        {
            var id = b.Id;
            var entry = $"builtin:{id}";
            DefaultCards.Add(MakeWidgetCard(b.Title, b.Blurb, null, false,
                () => _widgetStack.Contains(entry), () => ToggleBuiltIn(id), _defaultStates));
        }
    }

    private void BuildAppCards()
    {
        AppCards.Children.Clear();
        _appStates.Clear();
#if ANDROID
        EnsureWidgetHost();
        var self = Android.App.Application.Context.PackageName;
        var pm = Android.App.Application.Context.PackageManager;

        // One card per app (its largest widget), home-screen widgets only.
        var apps = _widgetMgr!.InstalledProviders!
            .Where(p => p.Provider?.PackageName is { } name && name != self && ((int)p.WidgetCategory & 1) != 0)
            .GroupBy(p => p.Provider!.PackageName!)
            .Select(g =>
            {
                var info = g.OrderByDescending(p => p.MinWidth * p.MinHeight).First();
                var app = _allApps.FirstOrDefault(a => a.PackageName == g.Key)
                          ?? new AppEntry(info.LoadLabel(pm) ?? g.Key, g.Key, string.Empty, null);
                return (Pkg: g.Key, Info: info, App: app);
            })
            .OrderBy(x => x.App.Label, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (var x in apps)
        {
            var pkgName = x.Pkg;
            var info = x.Info;
            var icon = MakeIconTile(x.App, 40);
            icon.HorizontalOptions = LayoutOptions.Start;

            AppCards.Add(MakeWidgetCard(x.App.Label, "4×4 · widget space", icon, true,
                () => _widgetStack.Any(e => e.StartsWith("native:") && ParseNative(e).Pkg == pkgName),
                () => ToggleNative(pkgName, info),
                _appStates));
        }

        if (apps.Count == 0)
            AppCards.Add(Mono("No app widgets found", 12, "#6C6C70"));
#endif
    }

    private void UpdateWidgetStates()
    {
        foreach (var (on, text, chip) in _defaultStates.Concat(_appStates).ToList())
        {
            var added = on();
            text.Text = added ? "Added" : "Add";
            text.TextColor = added ? Colors.White : Colors.Black;
            chip.BackgroundColor = added ? Color.FromArgb("#2C2C2E") : Colors.White;
        }
    }

    // Whole card is tappable; the chip only shows the state.
    private static Border MakeWidgetCard(string title, string sub, View? top, bool dashed,
        Func<bool> isAdded, Action toggle, List<(Func<bool> On, Label Text, Border Chip)> states)
    {
        var chipText = new Label
        {
            FontFamily = "JetBrainsMonoRegular",
            FontSize = 12,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        var chip = new Border
        {
            HeightRequest = 34,
            Margin = new Thickness(0, 8, 0, 0),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 17 },
            Content = chipText
        };

        var stack = new VerticalStackLayout { Spacing = 6 };
        if (top is not null)
            stack.Add(top);
        stack.Add(Mono(title, 13, bold: true));
        stack.Add(Mono(sub, 10, "#6C6C70"));
        stack.Add(chip);

        var card = new Border
        {
            WidthRequest = 156,
            Padding = 14,
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeShape = new RoundRectangle { CornerRadius = 18 },
            Stroke = new SolidColorBrush(dashed ? Color.FromArgb("#3A3A3C") : Colors.Transparent),
            StrokeThickness = dashed ? 1 : 0,
            Content = stack
        };
        if (dashed)
            card.StrokeDashArray = new DoubleCollection { 3, 3 };

        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => toggle()) });
        states.Add((isAdded, chipText, chip));
        return card;
    }

    private static Label Mono(string text, double size, string color = "#FFFFFF", bool bold = false) => new()
    {
        Text = text,
        FontFamily = bold ? "JetBrainsMonoBold" : "JetBrainsMonoRegular",
        FontSize = size,
        TextColor = Color.FromArgb(color)
    };

    // ------------------------------------------------------------------
    // Built-in widgets
    // Weather, Music and Fitness are placeholder UIs with sample data.
    // Notes is real (saved to Preferences).
    // ------------------------------------------------------------------

    private static View BuildNotes()
    {
        var items = Preferences.Default.Get(NotesKey, "0|Pick up groceries\n0|Call the landlord")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.Length > 2)
            .Select(l => (Done: l[0] == '1', Text: l[2..]))
            .ToList();

        var list = new VerticalStackLayout { Spacing = 8 };
        var entry = new Entry
        {
            Placeholder = "Add item",
            PlaceholderColor = Color.FromArgb("#6C6C70"),
            TextColor = Colors.White,
            FontFamily = "JetBrainsMonoRegular",
            FontSize = 12,
            BackgroundColor = Colors.Transparent,
            ReturnType = ReturnType.Done
        };

        void Save() => Preferences.Default.Set(NotesKey,
            string.Join('\n', items.Select(i => $"{(i.Done ? 1 : 0)}|{i.Text}")));

        void Render()
        {
            list.Children.Clear();
            for (var i = 0; i < items.Count; i++)
            {
                var index = i;
                var (done, text) = items[i];
                var dim = done ? "#6C6C70" : "#FFFFFF";

                var box = Mono(done ? "☑" : "☐", 14, dim);
                var label = new Label
                {
                    Text = text,
                    FontFamily = "JetBrainsMonoRegular",
                    FontSize = 12,
                    TextColor = Color.FromArgb(dim),
                    TextDecorations = done ? TextDecorations.Strikethrough : TextDecorations.None,
                    MaxLines = 1,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    VerticalOptions = LayoutOptions.Center
                };
                var del = Mono("×", 15, "#6C6C70");

                var toggle = new Command(() =>
                {
                    items[index] = (!items[index].Done, items[index].Text);
                    Save();
                    Render();
                });
                box.GestureRecognizers.Add(new TapGestureRecognizer { Command = toggle });
                label.GestureRecognizers.Add(new TapGestureRecognizer { Command = toggle });
                del.GestureRecognizers.Add(new TapGestureRecognizer
                {
                    Command = new Command(() =>
                    {
                        items.RemoveAt(index);
                        Save();
                        Render();
                    })
                });

                var row = new Grid
                {
                    ColumnSpacing = 10,
                    ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
                };
                row.Add(box, 0, 0);
                row.Add(label, 1, 0);
                row.Add(del, 2, 0);
                list.Add(row);
            }
        }

        entry.Completed += (_, _) =>
        {
            var t = entry.Text?.Trim();
            if (string.IsNullOrEmpty(t))
                return;
            items.Add((false, t));
            entry.Text = string.Empty;
            Save();
            Render();
        };

        Render();

        var root = new Grid
        {
            Padding = 18,
            RowSpacing = 8,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        root.Add(Mono("QUICK NOTES", 9, "#6C6C70"), 0, 0);
        root.Add(new ScrollView { Content = list }, 0, 1);
        root.Add(entry, 0, 2);
        return root;
    }

    // ------------------------------------------------------------------
    // Android: AppWidgetHost plumbing for other apps' widgets
    // ------------------------------------------------------------------
#if ANDROID
    private const int WidgetHostId = 0x4D4C;
    private const int ReqBind = 2001, ReqConfigure = 2002;

    private Android.Appwidget.AppWidgetHost? _widgetHost;
    private Android.Appwidget.AppWidgetManager? _widgetMgr;
    private int _pendingWidgetId = -1;

    private void EnsureWidgetHost()
    {
        var ctx = Android.App.Application.Context;
        _widgetMgr ??= Android.Appwidget.AppWidgetManager.GetInstance(ctx);
        _widgetHost ??= new Android.Appwidget.AppWidgetHost(ctx, WidgetHostId);
    }

    private void ToggleNative(string pkg, Android.Appwidget.AppWidgetProviderInfo info)
    {
        var existing = _widgetStack.FirstOrDefault(e => e.StartsWith("native:") && ParseNative(e).Pkg == pkg);
        if (existing is not null)
            RemoveWidget(existing);
        else
            AddNativeWidget(info);
    }

    // 1) allocate an id  2) bind it (system may ask the user)  3) run the widget's config screen, if any  4) add to the stack
    private void AddNativeWidget(Android.Appwidget.AppWidgetProviderInfo info)
    {
        EnsureWidgetHost();
        _pendingWidgetId = _widgetHost!.AllocateAppWidgetId();

        if (_widgetMgr!.BindAppWidgetIdIfAllowed(_pendingWidgetId, info.Provider))
        {
            ConfigureOrFinish(_pendingWidgetId);
            return;
        }

        var intent = new Android.Content.Intent(Android.Appwidget.AppWidgetManager.ActionAppwidgetBind);
        intent.PutExtra(Android.Appwidget.AppWidgetManager.ExtraAppwidgetId, _pendingWidgetId);
        intent.PutExtra(Android.Appwidget.AppWidgetManager.ExtraAppwidgetProvider, info.Provider);
        Platform.CurrentActivity?.StartActivityForResult(intent, ReqBind);
    }

    private void ConfigureOrFinish(int id)
    {
        var info = _widgetMgr!.GetAppWidgetInfo(id);
        if (info?.Configure is not null && Platform.CurrentActivity is { } activity)
            _widgetHost!.StartAppWidgetConfigureActivityForResult(activity, id, 0, ReqConfigure, null);
        else
            FinishAddWidget(id);
    }

    // Wired to MainActivity.ActivityResultReceived in the constructor.
    private void OnWidgetActivityResult(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        if (requestCode != ReqBind && requestCode != ReqConfigure)
            return;

        var id = _pendingWidgetId;
        if (id < 0)
            return;

        if (resultCode != Android.App.Result.Ok)
        {
            _widgetHost?.DeleteAppWidgetId(id);   // user cancelled
            _pendingWidgetId = -1;
            return;
        }

        Dispatcher.Dispatch(() =>
        {
            if (requestCode == ReqBind)
                ConfigureOrFinish(id);
            else
                FinishAddWidget(id);
        });
    }

    private void FinishAddWidget(int id)
    {
        _pendingWidgetId = -1;
        var info = _widgetMgr?.GetAppWidgetInfo(id);
        var pkg = info?.Provider?.PackageName ?? string.Empty;

        var label = _allApps.FirstOrDefault(a => a.PackageName == pkg)?.Label
                    ?? info?.LoadLabel(Android.App.Application.Context.PackageManager)
                    ?? "Widget";
        label = label.Replace('|', ' ');

        _widgetStack.Add($"native:{id}|{pkg}|{label}");
        CommitWidgets(_widgetStack.Count - 1);
    }
#endif
}
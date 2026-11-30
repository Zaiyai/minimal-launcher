using Android.Content;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;

namespace MinimalLauncher;

public partial class MainPage
{
    private const string FavoritesKey = "favorites";

    private List<AppEntry> _allApps = new();           // every installed app (A-Z)
    private List<string> _favoriteKeys = new();        // ordered "package/class" keys; _apps is built from this
    private Catalog? _drawerCatalog, _editorCatalog;
    private bool _firstRunChecked;

    private readonly Dictionary<string, View> _favTiles = new();   // tiles currently in "YOUR LIST"

    // Built once per app list; filtering only toggles IsVisible.
    private sealed class Catalog
    {
        public readonly List<(Grid Section, List<(AppEntry App, View Tile)> Items)> Sections = new();
        public Func<AppEntry, bool> Show = _ => true;
        public bool Cancelled;

        public void Add(Grid section, List<(AppEntry App, View Tile)> items)
        {
            Sections.Add((section, items));
            Apply(section, items);
        }

        public void Filter(Func<AppEntry, bool> show)
        {
            Show = show;
            foreach (var (section, items) in Sections)
                Apply(section, items);
        }

        private void Apply(Grid section, List<(AppEntry App, View Tile)> items)
        {
            var any = false;
            foreach (var (app, tile) in items)
            {
                var visible = Show(app);
                tile.IsVisible = visible;
                any |= visible;
            }
            section.IsVisible = any;
        }
    }

    private static string Key(AppEntry a) => $"{a.PackageName}/{a.ClassName}";

    // ------------------------------------------------------------------
    // Favorites storage -> carousel data source
    // ------------------------------------------------------------------
    private void LoadFavorites() =>
        _favoriteKeys = Preferences.Default.Get(FavoritesKey, string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private void SaveFavorites() =>
        Preferences.Default.Set(FavoritesKey, string.Join('\n', _favoriteKeys));

    // Called by RefreshAppsAsync when the installed list changes.
    private void OnAppsLoaded(List<AppEntry> apps)
    {
        _allApps = apps;
        if (_drawerCatalog is { } oldDrawer) oldDrawer.Cancelled = true;
        if (_editorCatalog is { } oldEditor) oldEditor.Cancelled = true;
        _drawerCatalog = null;
        _editorCatalog = null;
        _favTiles.Clear();
        ApplyFavorites();


        if (!_firstRunChecked)
        {
            _firstRunChecked = true;
            if (!Preferences.Default.ContainsKey(FavoritesKey))
                OpenEditor();
        }

        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), () =>
{
    if (!_gestureActive)
        EnsureDrawerCatalog();
});
    }

    // _apps (carousel source) = favorites only; empty when none selected.
    private void ApplyFavorites()
    {
        var byKey = new Dictionary<string, AppEntry>();
        foreach (var a in _allApps)
            byKey.TryAdd(Key(a), a);

        _apps = _favoriteKeys
            .Where(byKey.ContainsKey)
            .Select(k => byKey[k])
            .ToList();

        foreach (var slot in _slots)
            slot.Index = int.MinValue;

        _scroll = Math.Clamp(_scroll, 0, MaxScroll);
        _scrollTarget = Math.Clamp(_scrollTarget, 0, MaxScroll);
        _lastScroll = Math.Clamp(_lastScroll, 0, MaxScroll);
        LayoutCarousel();
    }

    // ------------------------------------------------------------------
    // Shared catalog builder
    // ------------------------------------------------------------------
    private static string LetterOf(string label)
    {
        var c = label.TrimStart().FirstOrDefault();
        return char.IsLetter(c) ? char.ToUpperInvariant(c).ToString() : "#";
    }

    private static Border MakeIconTile(AppEntry app, double size)
    {
        var bytes = app.IconPng;
        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            Padding = 0,
            StrokeThickness = 0,
            BackgroundColor = Color.FromArgb("#1C1C1E"),
            StrokeShape = new RoundRectangle { CornerRadius = size * 0.3 },
            HorizontalOptions = LayoutOptions.Center,
            Content = new Image
            {
                Aspect = Aspect.AspectFill,
                Source = bytes is null ? null : ImageSource.FromStream(() => new MemoryStream(bytes))
            }
        };
    }

    private static View MakeTile(AppEntry app, Action<AppEntry> onTap, double iconSize, double cellWidth)
    {
        var label = new Label
        {
            Text = app.Label.ToUpperInvariant(),
            FontFamily = LauncherSettings.FontFamily,
            FontSize = 10,
            TextColor = Color.FromArgb("#8A8A8A"),
            HorizontalTextAlignment = TextAlignment.Center,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        };

        var cell = new VerticalStackLayout
        {
            WidthRequest = cellWidth,
            Spacing = 6,
            Margin = new Thickness(0, 0, 0, 14),
            Children = { MakeIconTile(app, iconSize), label }
        };
        cell.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => onTap(app)) });
        return cell;
    }

    private Catalog BuildCatalog(VerticalStackLayout host, Action<AppEntry> onTap, bool inlineLetter)
    {
        host.Children.Clear();
        var catalog = new Catalog();
        _ = FillCatalogAsync(catalog, _allApps, host, onTap, inlineLetter);
        return catalog;
    }

    private async Task FillCatalogAsync(Catalog catalog, List<AppEntry> apps, VerticalStackLayout host,
                                        Action<AppEntry> onTap, bool inlineLetter)
    {
        var (iconSize, cellWidth) = inlineLetter ? (52.0, 68.0) : (56.0, 76.0);

        foreach (var group in apps.GroupBy(a => LetterOf(a.Label)))
        {
            if (catalog.Cancelled)
                return;

            var wrap = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
            var items = new List<(AppEntry App, View Tile)>();
            foreach (var app in group)
            {
                var tile = MakeTile(app, onTap, iconSize, cellWidth);
                wrap.Add(tile);
                items.Add((app, tile));
            }

            var letter = new Label
            {
                Text = group.Key,
                FontFamily = LauncherSettings.FontFamily,
                FontAttributes = FontAttributes.Bold,
                FontSize = inlineLetter ? 16 : 14,
                TextColor = Color.FromArgb("#8A8A8A"),
                VerticalOptions = LayoutOptions.Start
            };

            Grid section;
            if (inlineLetter)
            {
                letter.Margin = new Thickness(0, 18, 0, 0);
                section = new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(40), new ColumnDefinition(GridLength.Star) }
                };
                section.Add(letter, 0, 0);
                section.Add(wrap, 1, 0);
            }
            else
            {
                var header = new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                    ColumnSpacing = 12,
                    Margin = new Thickness(0, 12, 0, 12)
                };
                header.Add(letter, 0, 0);
                header.Add(new BoxView
                {
                    HeightRequest = 1,
                    Color = Color.FromArgb("#2C2C2E"),
                    VerticalOptions = LayoutOptions.Center
                }, 1, 0);

                section = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
                section.Add(header, 0, 0);
                section.Add(wrap, 0, 1);
            }

            catalog.Add(section, items);   // applies the current filter before it is shown
            host.Add(section);
            ApplyFontSizeToElement(section, FontScale);
            await Task.Yield();            // let the UI draw a frame between sections
        }
    }

    // ------------------------------------------------------------------
    // "All apps" drawer
    // ------------------------------------------------------------------
    private void OpenDrawer()
    {
        EnsureDrawerCatalog().Filter(_ => true);
        ApplyFontSizeToTree();
        SearchEntry.Text = string.Empty;
        _ = DrawerScroll.ScrollToAsync(0, 0, false);
        _ = OpenSheet(DrawerPanel, DrawerSheet, DrawerScrim);
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var q = e.NewTextValue?.Trim() ?? string.Empty;
        _drawerCatalog?.Filter(a => q.Length == 0 ||
            a.Label.Contains(q, StringComparison.CurrentCultureIgnoreCase));
    }

    // X clears the query first; with an empty query it closes the drawer.
    private void OnSearchClear(object? sender, TappedEventArgs e)
    {
        if (!string.IsNullOrEmpty(SearchEntry.Text))
            SearchEntry.Text = string.Empty;
        else
            CloseOverlays();
    }

    // ------------------------------------------------------------------
    // Favorites editor
    // ------------------------------------------------------------------
    private void OpenEditor()
    {
        HookFavReorder();
        EnsureEditorCatalog();
        RebuildFavRow();
        ApplyFontSizeToTree();
        _ = OpenSheet(EditorHost, EditorSheet, EditorScrim);
    }

    private void AddFavorite(AppEntry app)
    {
        var key = Key(app);
        if (_favoriteKeys.Contains(key))
            return;

        _favoriteKeys.Add(key);
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }

        var tile = MakeFavTile(app);
        _favTiles[key] = tile;
        FavRow.Add(tile);

        if (!LauncherSettings.ReduceMotion)
        {
            tile.Opacity = 0;
            tile.Scale = 0.7;
            _ = Task.WhenAll(tile.FadeToAsync(1, 160), tile.ScaleToAsync(1, 160, Easing.CubicOut));
        }

        ScrollFavToEnd(tile);
        UpdateEditorState();
    }

    private void RemoveFavorite(AppEntry app)
    {
        var key = Key(app);
        _favoriteKeys.Remove(key);
        if (_favTiles.Remove(key, out var tile))
            FavRow.Children.Remove(tile);

        UpdateEditorState();
    }

    // Full build, only when the editor opens.
    private void RebuildFavRow()
    {
        FavRow.Children.Clear();
        _favTiles.Clear();

        foreach (var key in _favoriteKeys)
        {
            var app = _allApps.FirstOrDefault(a => Key(a) == key);
            if (app is null)
                continue;

            var tile = MakeFavTile(app);
            _favTiles[key] = tile;
            FavRow.Add(tile);
        }
        UpdateEditorState();
    }

    private void UpdateEditorState()
    {
        CountLabel.Text = $"{FavRow.Children.Count} in your list";

        var set = _favoriteKeys.ToHashSet();
        _editorCatalog?.Filter(a => !set.Contains(Key(a)));
    }

    private async void ScrollFavToEnd(View tile)
    {
        try
        {
            await Task.Delay(40);   // let the new tile get measured
            await FavScroll.ScrollToAsync(tile, ScrollToPosition.End, !LauncherSettings.ReduceMotion);
        }
        catch { }
    }

    // Drop `from` onto `to`: it takes that tile's position.

    private View MakeFavTile(AppEntry app)
    {
        var key = Key(app);

        var tile = MakeIconTile(app, 56);
        tile.HorizontalOptions = LayoutOptions.Start;
        tile.VerticalOptions = LayoutOptions.End;

        var minus = new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            Padding = 0,
            StrokeThickness = 0,
            BackgroundColor = Colors.White,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Content = new Label
            {
                Text = "-",
                TextColor = Colors.Black,
                FontFamily = LauncherSettings.FontFamily,
                FontAttributes = FontAttributes.Bold,
                FontSize = 14,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        };
        minus.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => RemoveFavorite(app)) });

        var cell = new Grid { WidthRequest = 68, HeightRequest = 72, StyleId = key };
        cell.Add(tile);
        cell.Add(minus);
        ApplyFontSizeToElement(cell, FontScale);

        return cell;
    }
    private void OnEditorDone(object? sender, EventArgs e) => CommitEditor();

    private void CommitEditor()
    {
        SaveFavorites();
        ApplyFavorites();
        _ = CloseSheet(EditorHost, EditorSheet, EditorScrim);

        if (!Preferences.Default.Get("IntroSeen", false))
            ShowIntro();
    }
    private bool CloseOverlays()
    {
        if (IntroHost.IsVisible)
        {
            EndIntro();
            return true;
        }

        if (WidgetHost.IsVisible)
        {
            _ = CloseSheet(WidgetHost, WidgetSheet, WidgetScrim);
            return true;
        }

        if (WallpaperHost.IsVisible)
        {
            EndWallpaperPreview();
            _ = CloseSheet(WallpaperHost, WallpaperSheet, WallpaperScrim);
            return true;
        }
        if (EditorHost.IsVisible)
        {
            CommitEditor();
            return true;
        }

        if (DrawerPanel.IsVisible)
        {
            SearchEntry.Unfocus();
            _ = CloseSheet(DrawerPanel, DrawerSheet, DrawerScrim);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Launch any app (used by the drawer; LaunchActive calls this too)
    // ------------------------------------------------------------------
    private static void LaunchApp(AppEntry app)
    {
        try
        {
            var intent = new Intent(Intent.ActionMain);
            intent.AddCategory(Intent.CategoryLauncher);
            intent.SetComponent(new ComponentName(app.PackageName, app.ClassName));
            intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);

            (Platform.CurrentActivity ?? (Context)Android.App.Application.Context).StartActivity(intent);
        }
        catch
        {
            // App was uninstalled or can't be started
        }
    }
    private IDispatcherTimer? _kbTimer;

    private void OnSearchFocused(object? sender, FocusEventArgs e)
    {
        if (_kbTimer is null)
        {
            _kbTimer = Dispatcher.CreateTimer();
            _kbTimer.Interval = TimeSpan.FromMilliseconds(80);
            _kbTimer.Tick += (_, _) =>
            {
                var overlap = KeyboardOverlap();
                SearchPill.TranslationY = overlap > 0 ? -(overlap + 12) : 0;
            };
        }
        _kbTimer.Start();
    }

    private void OnSearchUnfocused(object? sender, FocusEventArgs e)
    {
        _kbTimer?.Stop();
        SearchPill.TranslationY = 0;
    }

    // Calculates how much the software keyboard overlaps the bottom search bar
    private double KeyboardOverlap()
    {
        if (SearchPill.Handler?.PlatformView is not Android.Views.View bar)
            return 0;
        var decor = Platform.CurrentActivity?.Window?.DecorView;
        if (decor is null)
            return 0;
        var frame = new Android.Graphics.Rect();
        decor.GetWindowVisibleDisplayFrame(frame);
        var loc = new int[2];
        bar.GetLocationOnScreen(loc);
        var restingBottom = loc[1] + bar.Height - bar.TranslationY;   // position without our own shift
        var density = bar.Context?.Resources?.DisplayMetrics?.Density ?? 1f;
        return Math.Max(0, restingBottom - frame.Bottom) / density;
    }
    private Catalog EnsureDrawerCatalog() => _drawerCatalog ??=
    BuildCatalog(DrawerList, app => { LaunchApp(app); CloseOverlays(); }, inlineLetter: true);

    private Catalog EnsureEditorCatalog() => _editorCatalog ??=
        BuildCatalog(MoreList, AddFavorite, inlineLetter: false);

    private const double FavPitch = 76;   // 68 cell + 8 spacing

    private void CommitReorder(int from, int to)
    {
        var cell = FavRow.Children[from];
        FavRow.Children.RemoveAt(from);
        FavRow.Children.Insert(to, cell);

        var stale = _favoriteKeys.Where(k => !_favTiles.ContainsKey(k)).ToList();   // uninstalled apps stay at the end
        _favoriteKeys = FavRow.Children.OfType<View>().Select(v => v.StyleId).Concat(stale).ToList();
        SaveFavorites();
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
    }

    private Android.Views.View? _favHost;
    private Android.Views.GestureDetector? _favDetector;
    private Android.Widget.HorizontalScrollView? _favScrollView;
    private IDispatcherTimer? _favTimer;
    private int _pickIdx = -1, _favTarget, _favScrollStart;
    private bool _favDragging;
    private float _favDownRawX, _favRawX;

    private sealed class FavLongPress : Android.Views.GestureDetector.SimpleOnGestureListener
    {
        private readonly Action _onLongPress;
        public FavLongPress(Action onLongPress) => _onLongPress = onLongPress;
        public override void OnLongPress(Android.Views.MotionEvent? e) => _onLongPress();
    }

    private void HookFavReorder()
    {
        if (FavRow.Handler?.PlatformView is not Android.Views.View host || host == _favHost)
            return;

        if (_favHost is not null)
            _favHost.Touch -= OnFavTouch;

        _favHost = host;
        _favScrollView = FindHScroll(FavScroll.Handler?.PlatformView as Android.Views.View);
        _favDetector = new Android.Views.GestureDetector(host.Context!, new FavLongPress(BeginFavDrag));
        host.Touch += OnFavTouch;
    }

    private float Density => _favHost?.Resources?.DisplayMetrics?.Density ?? 1f;

    private int TileIndexAt(float x)
    {
        for (var i = 0; i < FavRow.Children.Count; i++)
            if (FavRow.Children[i].Handler?.PlatformView is Android.Views.View v && x >= v.Left && x <= v.Right)
                return i;
        return -1;
    }

    private void OnFavTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev is null)
        {
            e.Handled = false;
            return;
        }

        _favDetector?.OnTouchEvent(ev);

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                _pickIdx = TileIndexAt(ev.GetX());
                _favDownRawX = _favRawX = ev.RawX;
                e.Handled = _pickIdx >= 0;
                break;

            case Android.Views.MotionEventActions.Move:
                _favRawX = ev.RawX;
                UpdateFavDrag();
                e.Handled = _favDragging || _pickIdx >= 0;
                break;

            case Android.Views.MotionEventActions.Up:
            case Android.Views.MotionEventActions.Cancel:
                if (_favDragging)
                    EndFavDrag();
                _pickIdx = -1;
                e.Handled = true;
                break;

            default:
                e.Handled = _favDragging;
                break;
        }
    }

    // Long-press fired: pick the tile up.
    private void BeginFavDrag()
    {
        if (_pickIdx < 0 || _pickIdx >= FavRow.Children.Count || _favHost is null)
            return;

        _favScrollView ??= FindHScroll(FavScroll.Handler?.PlatformView as Android.Views.View);
        _favDragging = true;
        _favTarget = _pickIdx;
        _favScrollStart = _favScrollView?.ScrollX ?? 0;
        _favHost.Parent?.RequestDisallowInterceptTouchEvent(true);   // stop the row from scrolling under the finger

        var cell = (View)FavRow.Children[_pickIdx];
        if (cell.Handler?.PlatformView is Android.Views.View pv)
            pv.TranslationZ = 20f * Density;                         // draw above neighbors
        cell.Scale = 1.12;
        cell.Opacity = 0.9;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch { }

        if (_favTimer is null)
        {
            _favTimer = Dispatcher.CreateTimer();
            _favTimer.Interval = TimeSpan.FromMilliseconds(16);
            _favTimer.Tick += (_, _) => UpdateFavDrag();   // keeps auto-scroll going while the finger is still
        }
        _favTimer.Start();
    }

    private void UpdateFavDrag()
    {
        if (!_favDragging || _pickIdx < 0 || _pickIdx >= FavRow.Children.Count)
            return;

        var density = Density;

        // Auto-scroll near the visible edges.
        if (_favScrollView is { } sv)
        {
            var loc = new int[2];
            sv.GetLocationOnScreen(loc);
            var edge = 72 * density;
            var rel = _favRawX - loc[0];

            if (rel < edge)
                sv.ScrollBy(-(int)((2 + 12 * Math.Clamp((edge - rel) / edge, 0, 1)) * density), 0);
            else if (rel > sv.Width - edge)
                sv.ScrollBy((int)((2 + 12 * Math.Clamp((rel - (sv.Width - edge)) / edge, 0, 1)) * density), 0);
        }

        // Tile follows the finger (screen movement + how far the row has scrolled).
        var scrolled = (_favScrollView?.ScrollX ?? 0) - _favScrollStart;
        var tx = ((_favRawX - _favDownRawX) + scrolled) / density;
        var cell = (View)FavRow.Children[_pickIdx];
        cell.TranslationX = tx;

        var target = Math.Clamp(_pickIdx + (int)Math.Round(tx / FavPitch), 0, FavRow.Children.Count - 1);
        if (target == _favTarget)
            return;

        _favTarget = target;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }

        // Slide the others aside.
        for (var j = 0; j < FavRow.Children.Count; j++)
        {
            if (j == _pickIdx)
                continue;

            var offset = _pickIdx < target && j > _pickIdx && j <= target ? -FavPitch
                       : target < _pickIdx && j >= target && j < _pickIdx ? FavPitch
                       : 0;

            var other = (View)FavRow.Children[j];
            other.CancelAnimations();
            if (LauncherSettings.ReduceMotion)
                other.TranslationX = offset;
            else
                _ = other.TranslateToAsync(offset, 0, 120, Easing.CubicOut);
        }
    }

    private async void EndFavDrag()
    {
        _favDragging = false;
        _favTimer?.Stop();
        _favHost?.Parent?.RequestDisallowInterceptTouchEvent(false);

        var from = _pickIdx;
        var to = _favTarget;
        _pickIdx = -1;

        try
        {
            var cell = (View)FavRow.Children[from];
            cell.CancelAnimations();

            if (!LauncherSettings.ReduceMotion)
                await Task.WhenAll(
                    cell.TranslateToAsync((to - from) * FavPitch, 0, 120, Easing.CubicOut),
                    cell.ScaleToAsync(1, 120),
                    cell.FadeToAsync(1, 120));

            // Commit in one pass: reset visuals and reorder together, so nothing flashes.
            foreach (var c in FavRow.Children.OfType<View>())
            {
                c.CancelAnimations();
                c.TranslationX = 0;
            }
            cell.Scale = 1;
            cell.Opacity = 1;
            if (cell.Handler?.PlatformView is Android.Views.View pv)
                pv.TranslationZ = 0;

            if (to != from)
                CommitReorder(from, to);
        }
        catch { }
    }
    private static Android.Widget.HorizontalScrollView? FindHScroll(Android.Views.View? view)
    {
        if (view is Android.Widget.HorizontalScrollView h)
            return h;

        if (view is Android.Views.ViewGroup group)
            for (var i = 0; i < group.ChildCount; i++)
                if (FindHScroll(group.GetChildAt(i)) is { } found)
                    return found;

        return null;
    }
}
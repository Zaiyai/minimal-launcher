#if ANDROID
using Android.Content;
#endif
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

    // Built once per app list; filtering only toggles IsVisible.
    private sealed class Catalog
    {
        public readonly List<(Grid Section, List<(AppEntry App, View Tile)> Items)> Sections = new();

        public void Filter(Func<AppEntry, bool> show)
        {
            foreach (var (section, items) in Sections)
            {
                var any = false;
                foreach (var (app, tile) in items)
                {
                    var visible = show(app);
                    tile.IsVisible = visible;
                    any |= visible;
                }
                section.IsVisible = any;
            }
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
        _drawerCatalog = null;
        _editorCatalog = null;
        ApplyFavorites();

        if (!_firstRunChecked)
        {
            _firstRunChecked = true;
            if (!Preferences.Default.ContainsKey(FavoritesKey))
                OpenEditor();
        }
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
            FontFamily = "JetBrainsMonoRegular",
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
        var (iconSize, cellWidth) = inlineLetter ? (52.0, 68.0) : (56.0, 76.0);

        foreach (var group in _allApps.GroupBy(a => LetterOf(a.Label)))
        {
            var wrap = new FlexLayout { Wrap = FlexWrap.Wrap, JustifyContent = FlexJustify.Start };
            var items = new List<(AppEntry, View)>();
            foreach (var app in group)
            {
                var tile = MakeTile(app, onTap, iconSize, cellWidth);
                wrap.Add(tile);
                items.Add((app, tile));
            }

            var letter = new Label
            {
                Text = group.Key,
                FontFamily = "JetBrainsMonoBold",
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

            host.Add(section);
            catalog.Sections.Add((section, items));
        }
        return catalog;
    }

    // ------------------------------------------------------------------
    // "All apps" drawer
    // ------------------------------------------------------------------
    private void OpenDrawer()
    {
        _drawerCatalog ??= BuildCatalog(DrawerList, app => { LaunchApp(app); CloseOverlays(); }, inlineLetter: true);
        SearchEntry.Text = string.Empty;
        _drawerCatalog.Filter(_ => true);
        _ = DrawerScroll.ScrollToAsync(0, 0, false);
        DrawerPanel.IsVisible = true;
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
        _editorCatalog ??= BuildCatalog(MoreList, AddFavorite, inlineLetter: false);
        RefreshEditor();
        EditorHost.IsVisible = true;
        EditorSheet.TranslationY = Root.Height;
        _ = EditorSheet.TranslateToAsync(0, 0, 200, Easing.CubicOut);
    }

    private void AddFavorite(AppEntry app)
    {
        var key = Key(app);
        if (_favoriteKeys.Contains(key))
            return;

        _favoriteKeys.Add(key);
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
        RefreshEditor();
    }

    private void RemoveFavorite(AppEntry app)
    {
        _favoriteKeys.Remove(Key(app));
        RefreshEditor();
    }

    private void RefreshEditor()
    {
        FavRow.Children.Clear();
        foreach (var key in _favoriteKeys)
        {
            var app = _allApps.FirstOrDefault(a => Key(a) == key);
            if (app is not null)
                FavRow.Add(MakeFavTile(app));
        }

        CountLabel.Text = $"{FavRow.Children.Count} in your list";

        var set = _favoriteKeys.ToHashSet();
        _editorCatalog?.Filter(a => !set.Contains(Key(a)));
    }

    private View MakeFavTile(AppEntry app)
    {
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
                FontFamily = "JetBrainsMonoBold",
                FontSize = 14,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        };
        minus.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => RemoveFavorite(app)) });

        var cell = new Grid { WidthRequest = 68, HeightRequest = 72 };
        cell.Add(tile);
        cell.Add(minus);
        return cell;
    }

    private void OnEditorDone(object? sender, EventArgs e) => CommitEditor();

    private void CommitEditor()
    {
        SaveFavorites();
        ApplyFavorites();
        EditorHost.IsVisible = false;
    }

    private bool CloseOverlays()
    {
        if (EditorHost.IsVisible)
        {
            CommitEditor();
            return true;
        }
        if (DrawerPanel.IsVisible)
        {
            SearchEntry.Unfocus();
            DrawerPanel.IsVisible = false;
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Launch any app (used by the drawer; LaunchActive calls this too)
    // ------------------------------------------------------------------
    private static void LaunchApp(AppEntry app)
    {
#if ANDROID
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
#endif
    }
}
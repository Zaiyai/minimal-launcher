namespace MinimalLauncher;

public partial class MainPage
{
    private async void OnSettingsToWidgets(object? sender, EventArgs e)
    {
        Tick();
        _ = WidgetScroll.ScrollToAsync(0, 0, false);
        await SwitchSheet(SettingsHost, SettingsSheet, SettingsScrim, WidgetHost, WidgetSheet, WidgetScrim);
        await LoadWidgetCatalogAsync();   // heavy work starts only once the sheet has landed
    }

    private void OnWidgetsToSettings(object? sender, EventArgs e)
    {
        Tick();
        SyncSettingsUi();
        _ = SettingsScroll.ScrollToAsync(0, 0, false);
        _ = SwitchSheet(WidgetHost, WidgetSheet, WidgetScrim, SettingsHost, SettingsSheet, SettingsScrim);
    }

    // The wallpaper sheet isn't built yet.
    // The wallpaper sheet isn't built yet.
    private void OnSettingsToWallpaper(object? sender, EventArgs e)
    {
        Tick();
        PrepareWallpaper();
        _ = SwitchSheet(SettingsHost, SettingsSheet, SettingsScrim, WallpaperHost, WallpaperSheet, WallpaperScrim, fadeScrims: true);
    }

    private void OnWidgetsToWallpaper(object? sender, EventArgs e)
    {
        Tick();
        PrepareWallpaper();
        _ = SwitchSheet(WidgetHost, WidgetSheet, WidgetScrim, WallpaperHost, WallpaperSheet, WallpaperScrim, fadeScrims: true);
    }

    // One sheet slides away while the next slides up. The old scrim keeps dimming until the swap, so nothing flashes.
    private async Task SwitchSheet(View fromHost, View fromSheet, View fromScrim,
                               View toHost, View toSheet, View toScrim, bool fadeScrims = false)
    {
        var fromGen = _sheetGen[fromHost] = _sheetGen.GetValueOrDefault(fromHost) + 1;
        var toGen = _sheetGen[toHost] = _sheetGen.GetValueOrDefault(toHost) + 1;
        foreach (var v in new[] { fromSheet, fromScrim, toSheet, toScrim })
            v.CancelAnimations();

        toHost.IsVisible = true;
        toSheet.InputTransparent = true;

        if (!LauncherSettings.ReduceMotion)
        {
            toSheet.TranslationY = Root.Height;
            toScrim.Opacity = 0;

            var moves = new List<Task>
    {
        toSheet.TranslateToAsync(0, 0, SheetMs, Easing.CubicOut),
        fromSheet.TranslateToAsync(0, Root.Height, SheetMs, Easing.CubicIn)
    };
            if (fadeScrims)
            {
                moves.Add(fromScrim.FadeToAsync(0, SheetMs));
                moves.Add(toScrim.FadeToAsync(1, SheetMs));
            }
            await Task.WhenAll(moves);
        }

        if (_sheetGen[fromHost] == fromGen)      // not reopened meanwhile
        {
            fromScrim.Opacity = 0;
            fromHost.IsVisible = false;
        }

        if (_sheetGen[toHost] == toGen)          // not closed meanwhile
        {
            toSheet.TranslationY = 0;
            toScrim.Opacity = 1;
            toSheet.InputTransparent = false;
        }

        ApplyWindowBackground();
    }
}
# Minimal Launcher

A minimal, custom Android launcher built with .NET MAUI. The app focuses on speed and clarity: a slim edge-based app rail, a small favorites list, and a home screen that stays mostly free of clutter while still giving quick access to apps, widgets, and personalization controls.

## What it does

Minimal Launcher behaves like a modern home screen launcher, but with a deliberately stripped-down UI:

- A right-side carousel of favorite apps that scrolls smoothly and can be held to launch
- A default-launcher flow for Android devices and emulators
- A full app drawer for browsing installed apps and searching by name
- Favorites management for curating your home screen list
- Built-in home widgets for weather, music, notes, and fitness
- Native Android app-widget support for other installed widgets
- Wallpaper presets and custom user photos
- Per-user settings for layout, motion, theme, accent color, fonts, edge behavior, and more

## Project goals

The project is designed around a lightweight launcher experience rather than a general-purpose app. It prioritizes:

- fast launch access with a single-column, edge-triggered app tray
- minimal visual noise and strong contrast
- Android-first behavior and system integration
- personalization without turning the launcher into a full desktop replacement

## Architecture

The codebase is organized as a .NET MAUI single-project app with Android-focused launcher behavior layered on top of the shared MAUI app shell.

- `MainPage.xaml.cs` - core launcher behavior, app discovery, carousel layout, hold-to-launch logic, and default-launcher handling
- `MainPage.Drawer.cs` - favorites persistence, app catalog, drawer/search flow, and app launching
- `MainPage.Edge.cs` - edge-gesture open/close behavior and touch handling
- `MainPage.Settings.cs` - settings sheet, sliders, toggles, theme/accent/font selection, and sheet navigation helpers
- `MainPage.Wallpaper.cs` - wallpaper presets, photo support, dimming, and selection UI
- `MainPage.Widgets.cs` - widget stack, built-in widgets, and Android app-widget plumbing
- `MainPage.SheetNav.cs` - sheet transitions and overlay navigation
- `LauncherSettings.cs` - persistent preferences-backed settings store
- `LiveWidgets.cs` - live weather/music/fitness widget data and Android notification/media integration
- `NativeWidgetView.cs` - MAUI wrapper for embedding native Android widget views
- `Platforms/Android/MainActivity.cs` - Android launcher activity setup, home intents, swipe tracking, and system-bar behavior

## Features in practice

### App carousel and launcher interactions

The launcher uses a compact vertical app rail that can be opened from an edge zone. The selected app remains centered, the list can be scrolled with gesture movement, and a hold timer completes the launch once the target is settled.

### Favorites and add-ons

Users can define a custom favorites list, reorder it, remove stale entries, and quickly add or remove apps. The drawer supports search and alphabetical grouping, making it usable even when the favorite list is short.

### Widgets

The home screen supports a stack of widgets, including:

- Weather forecast with current conditions and upcoming hours
- Music controls driven by Android media-session data
- Notes list saved in app preferences
- Fitness step-card with simple daily metrics

Android support also includes a widget host that can ingest other 4x4 app widgets when available.

### Wallpaper and theming

Wallpaper choices include solid colors and a few gradient presets plus user-uploaded photos. The system background and dimming can be tuned live from the settings sheet. Font settings provide quick Inter and Manrope choices, other installed families, an Android font shop for downloading additional fonts from Google Fonts, and an option to import `.ttf` or `.otf` files from the device. Imported and downloaded fonts are saved locally and applied immediately.

## Platform and build notes

This project is a .NET MAUI app targeting modern MAUI workloads. At the time of writing, the project targets Android first and also includes iOS, Mac Catalyst, and Windows platform entry points.

Requirements:

- .NET 10 SDK
- MAUI workloads for the target platform
- Android SDK / emulator for launcher testing on Android

Build sample:

```bash
dotnet build -f net10.0-android
```

For a real launcher experience, run the app on an Android device or emulator and set it as the default home app.

## Notes

This is not a generic business app or a sample template; it is a functional home-screen launcher focused on minimalism and Android launcher behavior. The launcher state, favorites, widget stack, and layout preferences are all stored in MAUI preferences so they persist between launches.

## License and contribution

The repository includes a contribution guide and is intended as a lightweight, iterative launcher project. Contributions are welcome, especially if they improve launcher behavior, accessibility, widget support, or Android compatibility.

using Microsoft.Maui.Controls.Shapes;

namespace MinimalLauncher;

// A stack entry is "builtin:<id>" or "native:<appWidgetId>|<package>/<class>" (a hosted app widget).
public partial class MainPage
{
    private const string WidgetStackKey = "widget_stack";
    private const string NotesKey = "quick_notes";
    private const double WidgetSize = 250;   // dp: the 4×4 slot

    // A stack entry is "builtin:<id>".
    private readonly List<string> _widgetStack = new();
    private readonly Dictionary<string, View> _widgetViews = new();   // cache so swiping doesn't rebuild widgets
    private readonly List<(Func<bool> On, Label Text, Border Chip)> _defaultStates = new();
    private int _widgetPage;

    private sealed record BuiltIn(string Id, string Title, string Blurb, Func<View> Build);

    private static readonly BuiltIn[] BuiltIns =
    {
        new("weather", "Weather", "Now and next hours", BuildWeather),
        new("music", "Music", "Playback controls", BuildMusic),
        new("notes", "Quick Notes", "Save a checklist in the launcher", BuildNotes),
        new("fitness", "Fitness", "Daily steps", BuildFitness),
        new("calendar", "Calendar", "Upcoming events and reminders", BuildCalendar),
        new("screentime", "Screen Time", "See today's device and app usage", BuildScreenTime),
        new("focus", "Focus Timer", "Start and track a focus session", BuildFocus),
        new("photos", "Photo Frame", "Display photos you choose", BuildPhotoFrame),
    };

    // ------------------------------------------------------------------
    // Storage + lifecycle
    // ------------------------------------------------------------------
    private void LoadWidgetStack()
    {
        var saved = Preferences.Default.Get(WidgetStackKey, string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        var (kept, dropped) = NativeWidgetEntry.Restore(saved);
        _widgetStack.Clear();
        _widgetStack.AddRange(kept);

        // Unparseable/duplicate entries have no id of their own to release (a duplicate's id belongs to the kept entry).
        if (dropped.Count > 0)
            SaveWidgetStack();

        HostedWidgets.ReleaseStalePending(
            kept.Select(e => NativeWidgetEntry.TryParse(e, out var n) ? n.AppWidgetId : 0));

        ShowWidgetPage(0);   // draw the saved stack on the home screen right away
    }

    private void SaveWidgetStack() =>
        Preferences.Default.Set(WidgetStackKey, string.Join('\n', _widgetStack));

    // One-time cleanup of the widget slots this launcher used to hold for other apps.
    private static void ReleaseOldAppWidgets(IEnumerable<string> removed)
    {
        try
        {
            var host = new Android.Appwidget.AppWidgetHost(Android.App.Application.Context, 0x4D4C);
            foreach (var entry in removed.Where(e => e.StartsWith("native:")))
                if (int.TryParse(entry[7..].Split('|')[0], out var id))
                    host.DeleteAppWidgetId(id);
        }
        catch { }
    }

    private void StartWidgets()
    {
        HostedWidgets.StartListening();
        ShowWidgetPage(_widgetPage);
        StartLiveData();
    }

    private void StopWidgets()
    {
        StopLiveData();
        HostedWidgets.StopListening();
    }

    private static string WidgetTitle(string entry) =>
        NativeWidgetEntry.TryParse(entry, out var native)
            ? HostedWidgets.Title(native)
            : BuiltIns.FirstOrDefault(b => $"builtin:{b.Id}" == entry)?.Title ?? "Widget";

    // ------------------------------------------------------------------
    // Home screen stack
    // ------------------------------------------------------------------
    private void ShowWidgetPage(int page)
    {
        var n = _widgetStack.Count;
        WidgetStack.IsVisible = n > 0;
        WidgetDotsPill.IsVisible = n > 1;
        if (n == 0)
        {
            WidgetContent.Content = null;
            WidgetDots.Children.Clear();
            return;
        }

        _widgetPage = ((page % n) + n) % n;
        WidgetContent.Content = CreateWidgetView(_widgetStack[_widgetPage]);
        ApplyFontSizeToElement(WidgetContent, FontScale);

        WidgetDots.Children.Clear();
        if (n < 2)
            return;

        for (var i = 0; i < n; i++)
        {
            var target = i;
            var dot = new BoxView
            {
                WidthRequest = i == _widgetPage ? 14 : 6,
                HeightRequest = 6,
                CornerRadius = 3,
                Color = Color.FromArgb(i == _widgetPage ? "#FFFFFF" : "#99FFFFFF")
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
        if (NativeWidgetEntry.TryParse(entry, out var native))
        {
            var ok = HostedWidgets.TryCreate(native, (int)WidgetSize, out var hosted);
            if (ok)
                _widgetViews[entry] = hosted;   // placeholders aren't cached, so a returning provider is picked up
            return hosted;
        }
        View view = BuiltIns.FirstOrDefault(b => $"builtin:{b.Id}" == entry)?.Build() ?? new Grid();
        return _widgetViews[entry] = view;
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
        OnBuiltInAdded(id);
        CommitWidgets(_widgetStack.Count - 1);
    }

    private void RemoveWidget(string entry)
    {
        var index = _widgetStack.IndexOf(entry);
        if (index < 0)
            return;

        _widgetStack.RemoveAt(index);
        _widgetViews.Remove(entry);
        CommitWidgets(Math.Min(_widgetPage, _widgetStack.Count - 1));

        if (NativeWidgetEntry.TryParse(entry, out var native))
            HostedWidgets.Release(native.AppWidgetId);
    }

    private void CommitWidgets(int page)
    {
        SaveWidgetStack();
        ShowWidgetPage(page);
        RebuildStackChips();
        UpdateWidgetStates();
    }

    private void ReorderWidget(int from, int to)
    {
        if (from < 0 || from >= _widgetStack.Count || to < 0 || to >= _widgetStack.Count || from == to)
            return;

        var visibleEntry = _widgetStack[_widgetPage];
        var entry = _widgetStack[from];
        _widgetStack.RemoveAt(from);
        _widgetStack.Insert(to, entry);
        CommitWidgets(_widgetStack.IndexOf(visibleEntry));
    }

    // ------------------------------------------------------------------
    // The sheet
    // ------------------------------------------------------------------
    private void OnWidgetDone(object? sender, EventArgs e) => CloseOverlays();
    private void OnWidgetScrimTapped(object? sender, TappedEventArgs e) => CloseOverlays();
    private void OnWidgetPan(object? sender, PanUpdatedEventArgs e) =>
        PanSheet(WidgetSheet, WidgetScrim, e, () => CloseOverlays());

    // "1 · Weather  −" chips: tap one to remove it from the stack.
    private void RebuildStackChips()
    {
        StackChips.Children.Clear();
        StackChips.IsVisible = _widgetStack.Count > 0;
        StackHint.IsVisible = _widgetStack.Count > 0;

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
            StackChips.Add(chip);
        }
    }

    private Android.Views.View? _stackChipHost;
    private Android.Views.GestureDetector? _stackChipDetector;
    private int _stackPick = -1, _stackTarget = -1;
    private bool _stackDragging;
    private float _stackDownRawX, _stackDownRawY, _stackRawX, _stackRawY;

    private sealed class StackChipLongPress(Action onLongPress) : Android.Views.GestureDetector.SimpleOnGestureListener
    {
        public override void OnLongPress(Android.Views.MotionEvent? e) => onLongPress();
    }

    private float WidgetChipDensity => _stackChipHost?.Resources?.DisplayMetrics?.Density ?? 1f;

    private void HookStackChipReorder()
    {
        if (StackChips.Handler?.PlatformView is not Android.Views.View host || host == _stackChipHost)
            return;

        if (_stackChipHost is not null)
            _stackChipHost.Touch -= OnStackChipTouch;

        _stackChipHost = host;
        _stackChipDetector = new Android.Views.GestureDetector(host.Context!, new StackChipLongPress(BeginStackChipDrag));
        host.Touch += OnStackChipTouch;
    }

    private int StackChipAt(float rawX, float rawY)
    {
        for (var i = 0; i < StackChips.Children.Count; i++)
        {
            if (_stackDragging && i == _stackPick)
                continue;

            if (StackChips.Children[i].Handler?.PlatformView is not Android.Views.View view)
                continue;

            var loc = new int[2];
            view.GetLocationOnScreen(loc);
            if (rawX >= loc[0] && rawX <= loc[0] + view.Width &&
                rawY >= loc[1] && rawY <= loc[1] + view.Height)
                return i;
        }

        return -1;
    }

    private void OnStackChipTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev is null)
        {
            e.Handled = false;
            return;
        }

        _stackChipDetector?.OnTouchEvent(ev);

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                _stackPick = StackChipAt(ev.RawX, ev.RawY);
                _stackTarget = _stackPick;
                _stackDownRawX = _stackRawX = ev.RawX;
                _stackDownRawY = _stackRawY = ev.RawY;
                e.Handled = _stackPick >= 0;
                break;

            case Android.Views.MotionEventActions.Move:
                _stackRawX = ev.RawX;
                _stackRawY = ev.RawY;
                if (_stackDragging)
                    UpdateStackChipDrag();
                e.Handled = _stackPick >= 0;
                break;

            case Android.Views.MotionEventActions.Up:
                if (_stackDragging)
                    EndStackChipDrag(commit: true);
                else if (_stackPick >= 0 &&
                         _stackPick < _widgetStack.Count &&
                         Math.Abs(ev.RawX - _stackDownRawX) < 16 * WidgetChipDensity &&
                         Math.Abs(ev.RawY - _stackDownRawY) < 16 * WidgetChipDensity)
                    RemoveWidget(_widgetStack[_stackPick]);
                _stackPick = -1;
                e.Handled = true;
                break;

            case Android.Views.MotionEventActions.Cancel:
                if (_stackDragging)
                    EndStackChipDrag(commit: false);
                _stackPick = -1;
                e.Handled = true;
                break;
        }
    }

    private void BeginStackChipDrag()
    {
        if (_stackPick < 0 || _stackPick >= _widgetStack.Count || _widgetStack.Count < 2)
            return;

        _stackDragging = true;
        _stackTarget = _stackPick;
        _stackChipHost?.Parent?.RequestDisallowInterceptTouchEvent(true);

        var chip = (Border)StackChips.Children[_stackPick];
        if (chip.Handler?.PlatformView is Android.Views.View native)
            native.TranslationZ = 20 * WidgetChipDensity;
        chip.Scale = 1.08;
        chip.Opacity = 0.85;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch { }
    }

    private void UpdateStackChipDrag()
    {
        if (!_stackDragging || _stackPick < 0 || _stackPick >= StackChips.Children.Count)
            return;

        var chip = (Border)StackChips.Children[_stackPick];
        chip.TranslationX = (_stackRawX - _stackDownRawX) / WidgetChipDensity;
        chip.TranslationY = (_stackRawY - _stackDownRawY) / WidgetChipDensity;

        var target = StackChipAt(_stackRawX, _stackRawY);
        if (target < 0 || target == _stackPick || target == _stackTarget)
            return;

        if (_stackTarget >= 0 && _stackTarget < StackChips.Children.Count)
            ((Border)StackChips.Children[_stackTarget]).StrokeThickness = 0;

        _stackTarget = target;
        var targetChip = (Border)StackChips.Children[target];
        targetChip.Stroke = new SolidColorBrush(Colors.White);
        targetChip.StrokeThickness = 1;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch { }
    }

    private void EndStackChipDrag(bool commit)
    {
        _stackDragging = false;
        _stackChipHost?.Parent?.RequestDisallowInterceptTouchEvent(false);

        var from = _stackPick;
        var to = _stackTarget;
        foreach (var child in StackChips.Children.OfType<Border>())
        {
            child.TranslationX = 0;
            child.TranslationY = 0;
            child.Scale = 1;
            child.Opacity = 1;
            child.StrokeThickness = 0;
            if (child.Handler?.PlatformView is Android.Views.View native)
                native.TranslationZ = 0;
        }

        if (commit)
            ReorderWidget(from, to);
    }

    // Builds the sheet's cards; called after the slide-up finishes.
    private Task LoadWidgetCatalogAsync()
    {
        BuildDefaultCards();
        RebuildStackChips();
        UpdateWidgetStates();
        return Task.CompletedTask;
    }

    private void BuildDefaultCards()
    {
        if (DefaultCards.Children.Count > 0)
            return;

        var index = 0;
        foreach (var b in BuiltIns)
        {
            var id = b.Id;
            var entry = $"builtin:{id}";
            var card = MakeWidgetCard(b.Title, b.Blurb, null, false,
                () => _widgetStack.Contains(entry), () => ToggleBuiltIn(id), _defaultStates);

            // Two cards per row; add rows only as the catalog grows.
            var row = index / 2;
            while (DefaultCards.RowDefinitions.Count <= row)
                DefaultCards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            DefaultCards.Add(card, index % 2, row);
            index++;
        }
    }

    private void UpdateWidgetStates()
    {
        foreach (var (on, text, chip) in _defaultStates)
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
            FontFamily = LauncherSettings.FontFamily,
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
        FontFamily = LauncherSettings.FontFamily,
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
        FontSize = size,
        TextColor = Color.FromArgb(color)
    };

    private bool AnySheetOpen =>
        DrawerPanel.IsVisible || EditorHost.IsVisible || SettingsHost.IsVisible ||
        WidgetHost.IsVisible || WallpaperHost.IsVisible || IntroHost.IsVisible;

    private void OnWidgetSwipeMoved(float dx)
    {
        WidgetContent.CancelAnimations();
        WidgetContent.TranslationX = dx * 0.7;   // the card follows the finger, slightly damped
    }

    private async void OnWidgetSwipeEnded(float dx, float vx)
    {
        var go = _widgetStack.Count > 1 && (Math.Abs(dx) > 60 || Math.Abs(vx) > 600);
        WidgetContent.CancelAnimations();

        if (!go)
        {
            if (LauncherSettings.ReduceMotion)
                WidgetContent.TranslationX = 0;
            else
                await WidgetContent.TranslateToAsync(0, 0, 140, Easing.CubicOut);
            return;
        }

        Tick();
        var next = dx < 0;                         // swipe left = next card
        var off = next ? -WidgetSize * 0.4 : WidgetSize * 0.4;

        if (!LauncherSettings.ReduceMotion)
            await Task.WhenAll(WidgetContent.TranslateToAsync(off, 0, 110, Easing.CubicIn),
                               WidgetContent.FadeToAsync(0, 110));

        ShowWidgetPage(_widgetPage + (next ? 1 : -1));
        WidgetContent.TranslationX = -off;

        if (LauncherSettings.ReduceMotion)
        {
            WidgetContent.TranslationX = 0;
            WidgetContent.Opacity = 1;
        }
        else
        {
            await Task.WhenAll(WidgetContent.TranslateToAsync(0, 0, 140, Easing.CubicOut),
                               WidgetContent.FadeToAsync(1, 140));
        }
    }

    private void HookWidgetSwipe()
    {
        if (WidgetStack.Handler?.PlatformView is Android.Views.View v)
            MainActivity.SwipeArea = v;
        MainActivity.SwipeEnabled = () => _widgetStack.Count > 1 && !AnySheetOpen;
    }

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
            FontFamily = LauncherSettings.FontFamily,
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
                    FontFamily = LauncherSettings.FontFamily,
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
        var header = Mono("QUICK NOTES", 9, "#6C6C70");
        header.Padding = new Thickness(0, 2, 0, 8);   // bigger target for the double-tap
        OnDoubleTap(header, AppOpener.Notes);
        OnDoubleTap(root, AppOpener.Notes);
        root.Add(header, 0, 0);
        root.Add(new ScrollView { Content = list }, 0, 1);
        root.Add(entry, 0, 2);
        return root;
    }

    private void OnHostedWidgetResult(int requestCode, Android.App.Result resultCode, Android.Content.Intent? data)
    {
        if (!HostedWidgets.OnActivityResult(requestCode, resultCode, data))
            PhotoFrameData.OnActivityResult(requestCode, resultCode, data);
    }
}
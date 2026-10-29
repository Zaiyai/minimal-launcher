namespace MinimalLauncher;

public partial class MainPage
{
    private const double DismissDistance = 100; // dp of deliberate swipe away from the carousel that closes it
    private double DeadZone => HoldMoveTolerance;          // dp around touch-down where nothing moves
    private const bool JumpOnExit = false;     // true = list jumps the moment you leave the dead zone
                                               // false = list starts moving smoothly from 0 after the dead zone
    private const double TravelGain = 1.0;    // >1 = less finger travel needed (try 1.5 to 3)
    private bool _dismissed;

    // Finger down on the edge zone: open the carousel.
    private bool EdgeBegin()
    {
        if (_apps.Count == 0)
            return false; // still loading, or nothing to show

        this.AbortAnimation("collapse");
        _gestureActive = true;
        _dismissed = false;
        if (LauncherSettings.FollowThumb)
            _thumbY = Math.Clamp(TouchDownY(), 120, Math.Max(120, Strip.Height - 140));
        _fingerX = _fingerY = 0;
        _scrollBase = _scrollTarget = _scroll = Math.Clamp(_lastScroll, 0, MaxScroll); // resume where you left off
        _activeIndex = Math.Clamp((int)Math.Round(_scroll / Pitch), 0, _apps.Count - 1);
        _snapped = true;
        _lastMoveUtc = _anchorUtc = _lastFrame = DateTime.UtcNow;
        SetHoldProgress(0);
        _frameTimer?.Start();
        LayoutCarousel();
        OpenCarousel();
        return true;
    }

    private void OpenCarousel()
    {
        if (LauncherSettings.ReduceMotion)
        {
            SetReveal(1);
            return;
        }

        // Same animation key as Collapse, so each one cancels the other.
        new Animation(v => SetReveal(v), _reveal, 1, Easing.CubicOut)
            .Commit(this, "collapse", 16, 140);
    }

    // dx, dy: finger offset from touch-down, in dp.
    // dx, dy: finger offset from touch-down, in dp.
    private void EdgeMove(double dx, double dy)
    {
        if (!_gestureActive)
            return;

        // A big sideways swipe in either direction cancels without launching.
        if (Math.Abs(dx) > DismissDistance)
        {
            _dismissed = true;
            EndGesture(allowLaunch: false);
            return;
        }

        _fingerX = dx;

        // Fixed dead zone centered on the touch-down point.
        double eff;
        if (Math.Abs(dy) <= DeadZone)
            eff = 0;
        else
            eff = JumpOnExit ? dy : dy - Math.Sign(dy) * DeadZone;

        if (Math.Abs(eff - _fingerY) > 0.01)
        {
            _fingerY = eff;
            UpdateScrollTarget();
            _lastMoveUtc = DateTime.UtcNow;
            _snapped = false;
            RestartHold();
        }
    }

#if ANDROID
    private Android.Views.View? _edgeHost;
    private float _edgeDownRawX, _edgeDownRawY;
    private bool _edgeTouching;

    private void HookEdgeTouch()
    {
        if (EdgeZone.Handler?.PlatformView is not Android.Views.View host || host == _edgeHost)
            return;

        if (_edgeHost is not null)
            _edgeHost.Touch -= OnEdgeTouch;

        _edgeHost = host;
        host.Touch += OnEdgeTouch;
    }

    private void OnEdgeTouch(object? sender, Android.Views.View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev is null || _edgeHost is null)
        {
            e.Handled = false;
            return;
        }

        var density = _edgeHost.Resources?.DisplayMetrics?.Density ?? 1f;

        switch (ev.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                _edgeDownRawX = ev.RawX;
                _edgeDownRawY = ev.RawY;
                _edgeTouching = EdgeBegin();
                e.Handled = _edgeTouching;
                break;

            case Android.Views.MotionEventActions.Move:
                if (_edgeTouching)
                    EdgeMove((ev.RawX - _edgeDownRawX) / density, (ev.RawY - _edgeDownRawY) / density);
                e.Handled = _edgeTouching;
                break;

            case Android.Views.MotionEventActions.Up:
            case Android.Views.MotionEventActions.Cancel:
                var was = _edgeTouching;
                _edgeTouching = false;
                if (was)
                    EndGesture(allowLaunch: ev.ActionMasked == Android.Views.MotionEventActions.Up);
                e.Handled = was;
                break;

            default:
                e.Handled = _edgeTouching;
                break;
        }
    }
#else
    private void HookEdgeTouch() { }
#endif
}
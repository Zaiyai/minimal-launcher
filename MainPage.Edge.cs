namespace MinimalLauncher;

public partial class MainPage
{
    private const double DismissDistance = 100; // dp of deliberate swipe away from the carousel that closes it
    private double DeadZone => HoldMoveTolerance;          // dp around touch-down where nothing moves
    private const bool JumpOnExit = false;     // true = list jumps the moment you leave the dead zone
                                               // false = list starts moving smoothly from 0 after the dead zone
    private const double TravelGain = 1.0;    // >1 = less finger travel needed (try 1.5 to 3)
    private bool _dismissed;

    // ---- Direction reversal / settle tuning ----
    private const double ReversalArm = 3;           // dp of retreat that counts as "turning around"
    private const double ReversalBacklash = 14;     // dp the finger must travel back before the wheel follows (the pause)
    private const double CatchUpSeconds = 0.07;     // how fast the wheel glides to the finger after a pause
    private const double SettleMargin = 28;         // dp beyond the dead zone that counts as "near the start"
    private const double SettleSpeed = 45;          // dp/s: slower than this = finger is landing
    private const double SettleHoldSeconds = 0.10;  // must stay slow this long before settling
    private const double ResumeDeadband = 14;       // dp the finger must leave after a settle to scroll again
    private const double HoldMaxSpeed = 60;         // dp/s: faster than this never counts toward launching
    private const double SnapHysteresis = 0.10;     // fraction of an item: resists flipping at the halfway point

    private enum WheelPhase { Following, Reversing, Settled }

    private WheelPhase _phase = WheelPhase.Following;
    private double _rawDy, _rawEff;       // finger offset from touch-down: raw, and after the dead zone
    private double _velY, _velRefDy;      // smoothed finger velocity (dp/s)
    private DateTime _lastRawUtc;
    private DateTime? _slowSince;
    private double _fingerOffset;         // re-zero applied by a settle
    private double _extreme, _hold;       // turning point, and the value frozen during a pause
    private int _travelDir;               // -1 / 0 / +1
    private bool _catchingUp;
    private int _settledIndex;            // last snapped item (for hysteresis)

    private double SettleRadius => DeadZone + SettleMargin;

    // Finger down on the edge zone: open the carousel.
    private bool EdgeBegin()
    {
        if (_apps.Count == 0)
            return false;

        this.AbortAnimation("collapse");
        _gestureActive = true;
        _dismissed = false;
        if (LauncherSettings.FollowThumb)
            _thumbY = Math.Clamp(TouchDownY(), 120, Math.Max(120, Strip.Height - 140));
        _fingerX = _fingerY = 0;
        _scrollBase = _scrollTarget = _scroll = Math.Clamp(_lastScroll, 0, MaxScroll);
        _activeIndex = Math.Clamp((int)Math.Round(_scroll / Pitch), 0, _apps.Count - 1);
        _settledIndex = _activeIndex;
        ResetFingerFilter();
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

        // Only mark; the actual close happens when the finger lifts.
        // Re-evaluated every move, so dragging back inside the zone cancels the dismissal.
        _dismissed = Math.Abs(dx) > DismissDistance;

        _fingerX = dx;


        // Smoothed vertical velocity (dp/s).
        var now = DateTime.UtcNow;
        var span = (now - _lastRawUtc).TotalSeconds;
        if (span > 0.002)
        {
            var inst = (dy - _velRefDy) / span;
            _velY = _velY * 0.6 + inst * 0.4;
            _velRefDy = dy;
            _lastRawUtc = now;
        }

        _rawDy = dy;
        _rawEff = Math.Abs(dy) <= DeadZone
            ? 0
            : JumpOnExit ? dy : dy - Math.Sign(dy) * DeadZone;
    }
    private void ResetFingerFilter()
    {
        _phase = WheelPhase.Following;
        _rawDy = _rawEff = _velY = _velRefDy = 0;
        _fingerOffset = _extreme = _hold = 0;
        _travelDir = 0;
        _catchingUp = false;
        _slowSince = null;
        _lastRawUtc = DateTime.UtcNow;
    }

    // Velocity goes stale when the finger is perfectly still (no Move events), so treat that as 0.
    private double SignedVelocity(DateTime now) => (now - _lastRawUtc).TotalSeconds > 0.08 ? 0 : _velY;
    private double FingerSpeed(DateTime now) => Math.Abs(SignedVelocity(now));

    // Nearest item, but stick to the last one until the target is clearly past the halfway point.
    private double SnapToItem(double position)
    {
        var raw = position / Pitch;
        var idx = (int)Math.Round(raw);
        if (Math.Abs(raw - _settledIndex) < 0.5 + SnapHysteresis)
            idx = _settledIndex;

        idx = Math.Clamp(idx, 0, Math.Max(0, _apps.Count - 1));
        _settledIndex = idx;
        return idx * Pitch;
    }

    // Turns the raw finger position into the value the wheel uses (_fingerY).
    private void StepFingerFilter(DateTime now, double dt)
    {
        var want = _rawEff - _fingerOffset;   // what the wheel would use with no filtering
        var next = _fingerY;

        switch (_phase)
        {
            case WheelPhase.Following:
                if (_catchingUp)
                {
                    next = _fingerY + (want - _fingerY) * (1 - Math.Exp(-dt / CatchUpSeconds));
                    if (Math.Abs(want - next) < 0.5)
                    {
                        next = want;
                        _catchingUp = false;
                    }
                }
                else
                {
                    next = want;
                }

                if (_travelDir == 0)
                {
                    if (Math.Abs(want - _extreme) > ReversalArm)
                    {
                        _travelDir = Math.Sign(want - _extreme);
                        _extreme = want;
                    }
                }
                else if (_travelDir * (want - _extreme) >= 0)
                {
                    _extreme = want;   // still advancing
                }
                else if (_travelDir * (_extreme - want) > ReversalArm && Math.Abs(want) < FineZone)
                {
                    // Turned around inside the fine zone: freeze at the turning point.
                    // (Slowing down in the far zone is NOT a reversal; auto-scroll just eases.)
                    _hold = Math.Clamp(_catchingUp ? _fingerY : _extreme, -FineZone, FineZone);
                    next = _hold;
                    _catchingUp = false;
                    _phase = WheelPhase.Reversing;
                }
                break;

            case WheelPhase.Reversing:
                {
                    next = _hold;
                    var retreat = _travelDir * (_hold - want);   // > 0: finger heading back the other way
                    if (retreat > ReversalBacklash)
                    {
                        // Committed to the new direction: glide after the finger instead of jumping.
                        _travelDir = -_travelDir;
                        _extreme = want;
                        _catchingUp = true;
                        _phase = WheelPhase.Following;
                    }
                    else if (retreat < 0)
                    {
                        _phase = WheelPhase.Following;           // finger went on in the old direction
                    }
                    break;
                }

            case WheelPhase.Settled:
                next = 0;
                if (Math.Abs(want) > ResumeDeadband)
                {
                    // Leave the deadband without a jump: the wheel starts again from 0.
                    _fingerOffset += Math.Sign(want) * ResumeDeadband;
                    want = _rawEff - _fingerOffset;
                    next = want;
                    _travelDir = Math.Sign(want);
                    _extreme = want;
                    _phase = WheelPhase.Following;
                }
                break;
        }

        // Settle: finger is back near where it landed, slow, and not heading outward.
        var outward = Math.Sign(_rawEff) * SignedVelocity(now);
        var landing = Math.Abs(_rawDy) <= SettleRadius && FingerSpeed(now) < SettleSpeed && outward < 12;
        if (_phase != WheelPhase.Settled && landing && Math.Abs(next) > 0.5)
        {
            _slowSince ??= now;
            if ((now - _slowSince.Value).TotalSeconds >= SettleHoldSeconds)
            {
                SettleWheel(now);
                return;
            }
        }
        else
        {
            _slowSince = null;
        }

        if (Math.Abs(next - _fingerY) > 0.01)
        {
            _fingerY = next;
            UpdateScrollTarget();
            _lastMoveUtc = now;
            _snapped = false;
            RestartHold();
        }
    }

    // Stop cleanly on the nearest item and make the current finger position the new "zero".
    private void SettleWheel(DateTime now)
    {
        var pos = SnapToItem(_scrollTarget);
        _scrollBase = pos;
        _scrollTarget = pos;
        _fingerOffset = _rawEff;
        _fingerY = 0;
        _hold = _extreme = 0;
        _travelDir = 0;
        _catchingUp = false;
        _slowSince = null;
        _phase = WheelPhase.Settled;
        _snapped = true;
        _lastMoveUtc = now;
        RestartHold();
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
                    EndGesture(allowLaunch: ev.ActionMasked == Android.Views.MotionEventActions.Up && !_dismissed);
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
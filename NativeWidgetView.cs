#if ANDROID
using Microsoft.Maui.Handlers;
#endif

namespace MinimalLauncher;

// A MAUI placeholder that holds a native Android view (an AppWidgetHostView).
// Register the handler in MauiProgram:  handlers.AddHandler<NativeWidgetView, NativeWidgetHandler>();
public sealed class NativeWidgetView : View
{
#if ANDROID
    private Android.Views.View? _native;

    public Android.Views.View? Native
    {
        get => _native;
        set
        {
            _native = value;
            Attach();
        }
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        Attach();
    }

    private void Attach()
    {
        if (Handler?.PlatformView is not Android.Widget.FrameLayout frame)
            return;

        frame.RemoveAllViews();
        if (_native is null)
            return;

        (_native.Parent as Android.Views.ViewGroup)?.RemoveView(_native);
        frame.AddView(_native, new Android.Widget.FrameLayout.LayoutParams(
            Android.Views.ViewGroup.LayoutParams.MatchParent,
            Android.Views.ViewGroup.LayoutParams.MatchParent));
    }
#endif
}

#if ANDROID
internal sealed class NativeWidgetHandler : ViewHandler<NativeWidgetView, Android.Widget.FrameLayout>
{
    public NativeWidgetHandler() : base(ViewMapper) { }

    protected override Android.Widget.FrameLayout CreatePlatformView() => new(Context);
}
#endif
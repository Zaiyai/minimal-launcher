using Microsoft.Extensions.Logging;

namespace MinimalLauncher;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("Roboto-Thin.ttf", "RobotoThin");
				fonts.AddFont("JetBrainsMono-Regular.ttf", "JetBrainsMonoRegular");
				fonts.AddFont("JetBrainsMono-Bold.ttf", "JetBrainsMonoBold");
			});
		builder.ConfigureMauiHandlers(handlers =>
	{
#if ANDROID
    handlers.AddHandler<NativeWidgetView, NativeWidgetHandler>();
#endif
	});

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}

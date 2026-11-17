using Microsoft.Extensions.Logging;
#if MAUI_DEVFLOW
using Microsoft.Maui.DevFlow.Agent;
#endif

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
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
				fonts.AddFont("Inter-Variable.ttf", "Inter");
				fonts.AddFont("Manrope-Variable.ttf", "Manrope");
			});

#if MAUI_DEVFLOW
		builder.AddMauiDevFlowAgent();
#endif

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

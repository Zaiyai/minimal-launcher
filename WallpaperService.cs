namespace MinimalLauncher;

internal static class WallpaperService
{
    /// Decodes only the cropped region of the file and pushes it to the system wallpaper.
    public static Task<bool> ApplyAsync(string imagePath, Rect crop, bool includeLockScreen = true)
    {
#if ANDROID
        return Task.Run(() =>
        {
            try
            {
                var ctx = Android.App.Application.Context;
                var metrics = ctx.Resources?.DisplayMetrics;

                using var decoder = Android.Graphics.BitmapRegionDecoder.NewInstance(imagePath, false);
                if (decoder is null)
                    return false;

                var l = Math.Clamp((int)Math.Round(crop.X), 0, decoder.Width - 1);
                var t = Math.Clamp((int)Math.Round(crop.Y), 0, decoder.Height - 1);
                var r = Math.Clamp((int)Math.Round(crop.Right), l + 1, decoder.Width);
                var b = Math.Clamp((int)Math.Round(crop.Bottom), t + 1, decoder.Height);
                var region = new Android.Graphics.Rect(l, t, r, b);

                var sample = 1;
                if (metrics is not null)
                    sample = Math.Max(1, (int)Math.Floor(Math.Min(
                        (double)region.Width() / metrics.WidthPixels,
                        (double)region.Height() / metrics.HeightPixels)));

                var opts = new Android.Graphics.BitmapFactory.Options { InSampleSize = sample };
                using var bitmap = decoder.DecodeRegion(region, opts);
                if (bitmap is null)
                    return false;

                var wm = Android.App.WallpaperManager.GetInstance(ctx);
                if (wm is null)
                    return false;

                if (OperatingSystem.IsAndroidVersionAtLeast(24))
                {
                    var which = includeLockScreen
                        ? Android.App.WallpaperManagerFlags.System | Android.App.WallpaperManagerFlags.Lock
                        : Android.App.WallpaperManagerFlags.System;
                    wm.SetBitmap(bitmap, null, true, which);
                }
                else
                {
                    wm.SetBitmap(bitmap);
                }
                return true;
            }
            catch
            {
                return false;
            }
        });
#else
        return Task.FromResult(false);
#endif
    }
}
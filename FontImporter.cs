using System.Net.Http;
using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace MinimalLauncher;

internal static class FontImporter
{
    private const int MaxFontBytes = 10 * 1024 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<(string Path, string Alias)> DownloadAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new FontImportException("Enter a valid HTTPS font URL.");

        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (extension is not ".ttf" and not ".otf")
            throw new FontImportException("The URL must point to a .ttf or .otf font file.");

        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new FontImportException("Font downloads must stay on HTTPS.");
        if (response.Content.Headers.ContentLength > MaxFontBytes)
            throw new FontImportException("Font files must be 10 MB or smaller.");

        await using var source = await response.Content.ReadAsStreamAsync();
        using var content = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory())) > 0)
        {
            if (content.Length + read > MaxFontBytes)
                throw new FontImportException("Font files must be 10 MB or smaller.");
            await content.WriteAsync(buffer.AsMemory(0, read));
        }

        var bytes = content.ToArray();
        if (!HasFontSignature(bytes))
            throw new FontImportException("The URL did not return a valid TrueType or OpenType font.");

        var directory = Path.Combine(FileSystem.AppDataDirectory, "Fonts");
        Directory.CreateDirectory(directory);

        var id = Guid.NewGuid().ToString("N");
        var path = Path.Combine(directory, $"imported-{id}{extension}");
        var alias = $"ImportedFont{id}";
        await File.WriteAllBytesAsync(path, bytes);
        return (path, alias);
    }

    public static void Register(string path, string alias)
    {
        var services = Application.Current?.Handler?.MauiContext?.Services
            ?? throw new InvalidOperationException("Font services are not available yet.");
        services.GetRequiredService<IFontRegistrar>().Register(path, alias);
    }

    public static bool RegisterSavedFont()
    {
        var path = LauncherSettings.ImportedFontPath;
        var alias = LauncherSettings.ImportedFontAlias;
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(alias) || !File.Exists(path))
            return false;

        Register(path, alias);
        return true;
    }

    private static bool HasFontSignature(byte[] bytes)
    {
        if (bytes.Length < 4)
            return false;

        var signature = Encoding.ASCII.GetString(bytes, 0, 4);
        return signature == "OTTO"
            || signature == "true"
            || signature == "typ1"
            || (bytes[0] == 0 && bytes[1] == 1 && bytes[2] == 0 && bytes[3] == 0);
    }
}

internal sealed class FontImportException(string message) : Exception(message)
{
}

using System.Net.Http;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace MinimalLauncher;

internal sealed record OnlineFont(string Id, string Name, string Description, string Url);

internal sealed record DownloadedFont(string Id, string Name, string Path, string Alias);

internal static class FontImporter
{
    private const int MaxFontBytes = 10 * 1024 * 1024;
    private const string DownloadedFontsKey = "downloaded_fonts";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string FontDirectory = Path.Combine(FileSystem.AppDataDirectory, "Fonts");

    public static IReadOnlyList<OnlineFont> Catalog { get; } =
    [
        new("dm-sans", "DM Sans", "Quiet, modern sans", "https://raw.githubusercontent.com/google/fonts/main/ofl/dmsans/DMSans%5Bopsz%2Cwght%5D.ttf"),
        new("work-sans", "Work Sans", "Clean and compact", "https://raw.githubusercontent.com/google/fonts/main/ofl/worksans/WorkSans%5Bwght%5D.ttf"),
        new("outfit", "Outfit", "Geometric and minimal", "https://raw.githubusercontent.com/google/fonts/main/ofl/outfit/Outfit%5Bwght%5D.ttf"),
        new("plus-jakarta-sans", "Plus Jakarta Sans", "Soft, contemporary sans", "https://raw.githubusercontent.com/google/fonts/main/ofl/plusjakartasans/PlusJakartaSans%5Bwght%5D.ttf"),
        new("ibm-plex-sans", "IBM Plex Sans", "Neutral with a technical edge", "https://raw.githubusercontent.com/google/fonts/main/ofl/ibmplexsans/IBMPlexSans%5Bwdth%2Cwght%5D.ttf")
    ];

    public static IReadOnlyList<DownloadedFont> GetDownloadedFonts()
    {
        var json = Preferences.Default.Get(DownloadedFontsKey, "[]");
        var fonts = JsonSerializer.Deserialize<List<DownloadedFont>>(json) ?? new();
        var legacyPath = LauncherSettings.ImportedFontPath;
        var legacyAlias = LauncherSettings.ImportedFontAlias;
        if (!string.IsNullOrWhiteSpace(legacyPath)
            && !string.IsNullOrWhiteSpace(legacyAlias)
            && File.Exists(legacyPath)
            && fonts.All(font => font.Alias != legacyAlias))
        {
            fonts.Add(new("legacy-import", Path.GetFileNameWithoutExtension(legacyPath), legacyPath, legacyAlias));
        }

        return fonts.Where(font => File.Exists(font.Path)).ToArray();
    }

    public static async Task<DownloadedFont> DownloadAsync(OnlineFont font)
    {
        if (!Uri.TryCreate(font.Url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(uri.UserInfo))
            throw new FontImportException("This font does not have a valid HTTPS download link.");

        var extension = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (extension is not ".ttf" and not ".otf")
            throw new FontImportException("The font catalog contains an unsupported file type.");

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
            throw new FontImportException("The download did not contain a valid TrueType or OpenType font.");

        Directory.CreateDirectory(FontDirectory);
        var alias = $"DownloadedFont{Guid.NewGuid():N}";
        var path = Path.Combine(FontDirectory, $"{font.Id}-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes);

        var downloaded = new DownloadedFont(font.Id, font.Name, path, alias);
        SaveDownloadedFont(downloaded);
        return downloaded;
    }

    public static async Task<DownloadedFont> ImportAsync(string fileName, Stream source)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension is not ".ttf" and not ".otf")
            throw new FontImportException("Choose a TrueType (.ttf) or OpenType (.otf) font file.");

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
            throw new FontImportException("The selected file is not a valid TrueType or OpenType font.");

        Directory.CreateDirectory(FontDirectory);
        var id = $"imported-{Guid.NewGuid():N}";
        var alias = $"ImportedFont{Guid.NewGuid():N}";
        var name = Path.GetFileNameWithoutExtension(fileName).Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = "Imported font";
        else if (name.Length > 80)
            name = name[..80];

        var path = Path.Combine(FontDirectory, $"{id}{extension}");
        await File.WriteAllBytesAsync(path, bytes);

        var imported = new DownloadedFont(id, name, path, alias);
        SaveDownloadedFont(imported);
        return imported;
    }

    public static void SaveDownloadedFont(DownloadedFont font)
    {
        var fonts = GetDownloadedFonts()
            .Where(existing => existing.Id != font.Id)
            .Append(font)
            .ToArray();
        Preferences.Default.Set(DownloadedFontsKey, JsonSerializer.Serialize(fonts));
    }

    public static void RegisterDownloadedFonts()
    {
        foreach (var font in GetDownloadedFonts())
            Register(font.Path, font.Alias);
    }

    public static void Register(string path, string alias)
    {
        var services = Application.Current?.Handler?.MauiContext?.Services
            ?? throw new InvalidOperationException("Font services are not available yet.");
        services.GetRequiredService<IFontRegistrar>().Register(path, alias);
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

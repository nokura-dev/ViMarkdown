using Avalonia.Controls;

namespace ViMarkdown;

internal static class MarkdownLinkLauncher
{
    public static Task OpenAsync(TopLevel topLevel, Uri uri)
        => uri.IsFile ? OpenFileAsync(topLevel, uri) : topLevel.Launcher.LaunchUriAsync(uri);

    public static bool TryResolve(string url, out Uri uri)
    {
        string? fileUrl = null;
        if (url.Length >= 3 && char.IsAsciiLetter(url[0]) && url[1] == ':' && url[2] is '/' or '\\')
        {
            if (OperatingSystem.IsWindows()) fileUrl = "file:///" + url.Replace('\\', '/');
        }
        else if (url.StartsWith("//", StringComparison.Ordinal) || url.StartsWith(@"\\", StringComparison.Ordinal))
        {
            if (OperatingSystem.IsWindows()) fileUrl = "file:" + url.Replace('\\', '/');
        }
        else if (url.StartsWith('/') && !OperatingSystem.IsWindows())
            fileUrl = "file://" + url;

        if (fileUrl is not null)
        {
            fileUrl = fileUrl.Replace("#", "%23").Replace("?", "%3F");
            if (Uri.TryCreate(fileUrl, UriKind.Absolute, out var fileUri) && fileUri.IsFile)
            {
                uri = fileUri;
                return true;
            }
        }
        else if (Uri.TryCreate(url, UriKind.Absolute, out var webUri) && webUri.Scheme is "https" or "http" or "mailto")
        {
            uri = webUri;
            return true;
        }

        uri = null!;
        return false;
    }

    private static async Task OpenFileAsync(TopLevel topLevel, Uri uri)
    {
        try
        {
            using var file = await topLevel.StorageProvider.TryGetFileFromPathAsync(uri);
            if (file is not null)
                await topLevel.Launcher.LaunchFileAsync(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file may disappear or become inaccessible before the launch.
        }
    }
}

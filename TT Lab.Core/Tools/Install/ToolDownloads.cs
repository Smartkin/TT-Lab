using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TT_Lab.Tools.Install;

// A file a tool is installed from: its name (what it's saved as), where it's downloaded from, its size and its SHA-256 (lowercase hex)
internal sealed record PinnedAsset(string Name, string Url, long Size, string Sha256);

// Downloads a pinned asset into a folder, checked as it comes: streamed into <name>.partial and hashed on the way, more bytes than its size
// stopped, its size and SHA-256 compared once it's all there, and only then named <name>. A wrong size or hash deletes the file and fails at
// once; a network failure or a server's error is tried again, 3 tries in all. Cancelled or failed, no .partial is left
internal static class ToolDownloads
{
    private const int Tries = 3;

    public static async Task<string> DownloadAsync(PinnedAsset asset, string folder, HttpClient http, TimeSpan retryDelay, Action<double>? progress,
        CancellationToken cancellationToken)
    {
        if (asset.Name.IndexOfAny(['/', '\\']) >= 0 || asset.Name is "" or "." or "..")
        {
            throw new ArgumentException($"{asset.Name} isn't a file's name", nameof(asset));
        }

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, asset.Name);
        var partial = path + ".partial";
        // One an earlier install downloaded and didn't get to use
        if (File.Exists(path))
        {
            if (Matches(path, asset))
            {
                return path;
            }

            File.Delete(path);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadOnceAsync(asset, partial, http, progress, cancellationToken);
                File.Move(partial, path, true);
                return path;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException && attempt < Tries &&
                                              !cancellationToken.IsCancellationRequested && IsWorthAnotherTry(exception))
            {
                Log.WriteLine($"Downloading {asset.Name} failed ({exception.Message}), trying again", Log.LogType.Warning);
                Delete(partial);
                await Task.Delay(retryDelay, cancellationToken);
            }
            catch
            {
                Delete(partial);
                throw;
            }
        }
    }

    private static async Task DownloadOnceAsync(PinnedAsset asset, string partial, HttpClient http, Action<double>? progress, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is { } length && length != asset.Size)
        {
            throw new ToolInstallException($"{asset.Url} is {length} bytes, {asset.Name} is {asset.Size}: it isn't the file TT Lab installs");
        }

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 16];
        long received = 0;
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            received += read;
            if (received > asset.Size)
            {
                throw new ToolInstallException($"{asset.Url} has more than the {asset.Size} bytes of {asset.Name}: it isn't the file TT Lab installs");
            }

            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            progress?.Invoke(asset.Size == 0 ? 1 : (double)received / asset.Size);
        }

        if (received != asset.Size)
        {
            throw new IOException($"{asset.Url} ended after {received} of {asset.Size} bytes");
        }

        var sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        if (!string.Equals(sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new ToolInstallException($"{asset.Name}'s SHA-256 is {sha256}, not the {asset.Sha256} TT Lab installs: the download is refused");
        }
    }

    // A client's error (a file that isn't there) stays one
    private static bool IsWorthAnotherTry(Exception exception)
    {
        return exception is not HttpRequestException { StatusCode: { } status } || (int)status >= 500 || status == HttpStatusCode.RequestTimeout ||
               status == HttpStatusCode.TooManyRequests;
    }

    private static bool Matches(string path, PinnedAsset asset)
    {
        using var file = File.OpenRead(path);
        return file.Length == asset.Size && string.Equals(Convert.ToHexString(SHA256.HashData(file)), asset.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    // A file let go of, a warning when something holds it
    internal static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{path} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }
}

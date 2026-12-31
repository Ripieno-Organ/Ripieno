using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Ripieno.Player.Services;

/// <summary>
/// A file taken from the internet onto the disk, the one owner (30 Dec 2026: FFmpeg, the speech model and the newer Ripieno):
/// written as it arrives, with its share done and its SHA-256. What the file must be, and where it goes, is of who asks.
/// </summary>
internal static class WebFile
{
    /// <summary>The download as a first part of a longer work: its share told as a share of the whole.</summary>
    public sealed class Part(IProgress<double> whole, double part) : IProgress<double> { public void Report(double value) => whole.Report(value * part); }

    /// <param name="sized">Told the length (null = not said by the site) before the first byte is written: throws when there is no room.</param>
    /// <returns>The SHA-256 of what arrived, in small letters, and the address it came from in the end.</returns>
    public static async Task<(string Sha256, Uri From)> FetchAsync(string url, string file, IProgress<double> progress, CancellationToken cancel, Action<long?>? sized = null)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        sized?.Invoke(total);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(cancel))
        await using (var written = File.Create(file))
        {
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancel)) > 0)
            {
                await written.WriteAsync(buffer.AsMemory(0, read), cancel);
                hash.AppendData(buffer, 0, read);
                done += read;
                progress.Report(Math.Min(1, (double)done / (total ?? 150_000_000)));
            }
        }
        return (Convert.ToHexStringLower(hash.GetHashAndReset()), response.RequestMessage?.RequestUri ?? new Uri(url));
    }
}

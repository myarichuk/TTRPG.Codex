using System.Security.Cryptography;

namespace Codex.ContentImport.Bfrd;

/// <summary>
/// Where the Black Flag Reference Document comes from: the publisher's PDF, pinned by its SHA-256, since a file can be replaced at the same
/// address. A new edition is a deliberate change of <see cref="Url"/> and <see cref="Sha256"/>.
/// </summary>
public static class BfrdSource
{
    public const string Url = "https://koboldpress.com/wp-content/uploads/2026/09/Black-Flag-Roleplaying-v1-2.pdf";

    public const string Sha256 = "6f7a7f8a087c6e0a81092e05ba0bb008a96a1f0c0fc1b60d79418fe0418c31b8";

    public const string FileName = "Black-Flag-Roleplaying-v1-2.pdf";

    /// <summary>The PDF <c>--source</c> names: the file itself, or <see cref="FileName"/> in that directory.</summary>
    public static string Target(string source) =>
        source.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? source : Path.Combine(source, FileName);

    /// <summary>The bytes of the pinned edition, refusing any other file.</summary>
    public static byte[] Read(string source)
    {
        var file = Target(source);
        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"No BFRD PDF at '{file}'. Pass --download to fetch it, or point --source at the file.");
        }

        var bytes = File.ReadAllBytes(file);
        Verify(bytes, file);
        return bytes;
    }

    public static void Verify(byte[] bytes, string from)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (hash != Sha256)
        {
            throw new InvalidDataException($"{from} is not the pinned edition of the BFRD (SHA-256 {hash}, expected {Sha256}).");
        }
    }

    /// <summary>Fetches the PDF unless the pinned one is already there. Another file at the address is refused, and never written.</summary>
    public static async Task DownloadAsync(string source, TextWriter log)
    {
        var target = Target(source);
        if (File.Exists(target))
        {
            Read(source);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        using var http = new HttpClient(new RetryHandler(new HttpClientHandler()));
        http.DefaultRequestHeaders.UserAgent.ParseAdd("TTRPG.Codex-ContentImport/1.0");
        log.WriteLine($"Downloading {Url} ...");
        var bytes = await http.GetByteArrayAsync(Url);
        Verify(bytes, Url);
        await File.WriteAllBytesAsync(target, bytes);
    }
}

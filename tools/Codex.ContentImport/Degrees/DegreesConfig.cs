using System.Reflection;
using Codex.ContentImport.Pdf;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Codex.ContentImport.Degrees;

/// <summary>One supported printing of a book, by structure only (<c>Data/degrees-books.yaml</c>).</summary>
public sealed class BookFingerprint
{
    public int Printing { get; set; }
    public int Pages { get; set; }
    public List<int> Bookmarks { get; set; } = new();
    public List<string> Notice { get; set; } = new();
    public List<string> Credit { get; set; } = new();
}

public sealed class BooksConfig
{
    public int Normalization { get; set; }
    public Dictionary<string, BookFingerprint> Books { get; set; } = new();

    public static BooksConfig Parse(string yaml) => Deserializer.Deserialize<BooksConfig>(yaml) ?? new BooksConfig();

    public static BooksConfig Embedded() => Parse(EmbeddedYaml("degrees-books.yaml"));

    /// <summary>The font roles of both books (<c>Data/degrees-fonts.yaml</c>).</summary>
    public static FontRoles Fonts() => FontRoles.Parse(EmbeddedYaml("degrees-fonts.yaml"));

    internal static IDeserializer Deserializer { get; } = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    internal static string EmbeddedYaml(string name) => EmbeddedTextOrNull(name) ?? throw new InvalidOperationException($"Embedded resource {name} is missing.");

    /// <summary>The text of an embedded data file, or null when the build embeds none of that name (a book with no hash files yet).</summary>
    internal static string? EmbeddedTextOrNull(string name)
    {
        using var stream = typeof(BooksConfig).Assembly.GetManifestResourceStream(name);
        if (stream == null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

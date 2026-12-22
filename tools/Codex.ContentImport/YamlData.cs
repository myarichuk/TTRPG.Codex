using System.Globalization;
using YamlDotNet.Serialization;

namespace Codex.ContentImport;

/// <summary>YAML as the plain values an entry's properties hold: keys are strings, whole numbers are <c>long</c>, true and false are flags.</summary>
public static class YamlData
{
    public static Dictionary<string, object> Parse(string yaml) => Read(yaml) as Dictionary<string, object> ?? new Dictionary<string, object>();

    public static List<object> ParseList(string yaml) => (List<object>)Read(yaml)!;

    private static object? Read(string yaml) => Normalize(new DeserializerBuilder().Build().Deserialize<object>(yaml));

    // The deserializer gives every scalar as a string.
    private static object? Normalize(object? raw) => raw switch
    {
        null => null,
        IDictionary<object, object> map => map.ToDictionary(p => Convert.ToString(p.Key, CultureInfo.InvariantCulture)!, p => Normalize(p.Value)!),
        IEnumerable<object> list when raw is not string => list.Select(Normalize).ToList()!,
        string text when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
        string text when text is "true" or "false" => text == "true",
        _ => raw
    };
}

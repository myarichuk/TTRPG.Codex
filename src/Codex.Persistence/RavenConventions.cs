using System.Collections.Concurrent;
using System.Reflection;
using Codex.Runtime;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Raven.Client.Documents.Conventions;
using Raven.Client.Json.Serialization.NewtonsoftJson;

namespace Codex.Persistence;

/// <summary>
/// The RavenDB conventions every store of ours uses: Raven's defaults, plus reading the CLR type names that older builds wrote.
/// <see cref="RavenDbService"/> creates its store with <see cref="Create"/>, and <c>LegacyTypeNameTests</c> deserializes through it, so the
/// tests exercise this configuration, not a copy of it.
/// </summary>
/// <remarks>
/// RavenDB names our types in two places: <c>"$type": "FullName, Assembly"</c> inside a document, for a value whose declared type is
/// <c>object</c> (<c>LiveHazard</c> and <c>HazardLedger.Seat</c> in <c>EncounterDocument.ActiveEffects</c>), and the
/// <c>Raven-Clr-Type</c> metadata of every document, which <c>LoadAsync&lt;object&gt;</c> uses to pick the type. Both are written with
/// the current names; reading falls back to <see cref="LegacyTypeNames"/> when Raven cannot resolve a name.
/// </remarks>
public static class RavenConventions
{
    /// <summary>New conventions for a store: Raven's defaults, with the legacy type names resolved on read.</summary>
    public static DocumentConventions Create()
    {
        var conventions = new DocumentConventions
        {
            Serialization = new NewtonsoftJsonSerializationConventions
            {
                CustomizeJsonSerializer = UseLegacyTypeNames,
                CustomizeJsonDeserializer = UseLegacyTypeNames
            }
        };

        var resolve = conventions.ResolveTypeFromClrTypeName;
        // Raven's own resolver answers null for a name it cannot load, and so may this one.
        conventions.ResolveTypeFromClrTypeName = name => (Resolved(resolve, name) ?? LegacyTypeNames.ResolveClrTypeName(name))!;
        return conventions;
    }

    private static void UseLegacyTypeNames(JsonSerializer serializer)
    {
        if (serializer.SerializationBinder is not LegacyTypeNameBinder)
        {
            serializer.SerializationBinder = new LegacyTypeNameBinder(serializer.SerializationBinder);
        }
    }

    private static Type? Resolved(Func<string, Type> resolve, string name)
    {
        try
        {
            return resolve(name);
        }
        catch (Exception ex) when (ex is TypeLoadException or FileNotFoundException or FileLoadException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// Wraps RavenDB's serialization binder: names are written exactly as Raven writes them, and a name Raven cannot resolve on read is
/// tried once more under its current name (<see cref="LegacyTypeNames.Rewrite"/>), through Raven's binder again so that its type checks
/// still apply.
/// </summary>
internal sealed class LegacyTypeNameBinder(ISerializationBinder inner) : ISerializationBinder
{
    private static readonly ConcurrentDictionary<(string? Assembly, string TypeName), Type> Rewritten = new();

    public Type BindToType(string? assemblyName, string typeName)
    {
        if (Rewritten.TryGetValue((assemblyName, typeName), out var known))
        {
            return known;
        }

        try
        {
            return inner.BindToType(assemblyName, typeName);
        }
        catch (JsonSerializationException)
        {
            var (assembly, name) = LegacyTypeNames.Rewrite(assemblyName, typeName);
            if (assembly == assemblyName && name == typeName)
            {
                throw;
            }

            var type = inner.BindToType(assembly, name);
            Rewritten[(assemblyName, typeName)] = type;
            return type;
        }
    }

    public void BindToName(Type serializedType, out string? assemblyName, out string? typeName) =>
        inner.BindToName(serializedType, out assemblyName, out typeName);
}

/// <summary>
/// The names older builds gave the types that now live in Codex.Rules and Codex.Runtime. Before the assembly split (PR #402) those
/// types were in the Codex.Core and Codex.Persistence assemblies, and until the namespace rename they kept the <c>Codex.Core.*</c> and
/// <c>Codex.Persistence.*</c> namespaces, so stored documents can name, for example,
/// <c>Codex.Persistence.Runtime.LiveHazard, Codex.Persistence</c> or <c>Codex.Persistence.Runtime.LiveHazard, Codex.Runtime</c>.
/// A type forwarder keeps the full name, so it cannot answer those once the namespace changes.
/// </summary>
public static class LegacyTypeNames
{
    // Old namespace, its namespace now. A name is looked up under both, so that this works whichever of the two a build has.
    private static readonly Dictionary<string, string> Namespaces = new(StringComparer.Ordinal)
    {
        ["Codex.Persistence.Runtime"] = "Codex.Runtime",
        ["Codex.Persistence"] = "Codex.Runtime",
        ["Codex.Core.Rules"] = "Codex.Rules",
        ["Codex.Core.Systems"] = "Codex.Rules.Systems",
        ["Codex.Core.Models"] = "Codex.Rules.Models",
        ["Codex.Core.Components"] = "Codex.Rules.Components",
        ["Codex.Core"] = "Codex.Rules",
    };

    private static readonly HashSet<string> OurAssemblies = new(StringComparer.Ordinal)
    {
        "Codex.Core", "Codex.Persistence", "Codex.Rules", "Codex.Runtime"
    };

    // Where the moved types are now: Codex.Rules and Codex.Runtime.
    private static readonly Assembly[] Homes = [typeof(Codex.Rules.ContentRegistry).Assembly, typeof(EncounterDocument).Assembly];

    /// <summary>
    /// The current (assembly, type name) for a name Newtonsoft.Json read from a <c>"$type"</c>, generic arguments included; the input
    /// unchanged when it names nothing that moved.
    /// </summary>
    public static (string? Assembly, string TypeName) Rewrite(string? assemblyName, string typeName)
    {
        var bracket = typeName.IndexOf('[');
        var head = bracket < 0 ? typeName : typeName[..bracket];
        var tail = bracket < 0 ? string.Empty : RewriteArguments(typeName[bracket..]);
        if (assemblyName == null || OurAssemblies.Contains(SimpleName(assemblyName)))
        {
            foreach (var candidate in Candidates(head))
            {
                foreach (var home in Homes)
                {
                    if (home.GetType(candidate) != null)
                    {
                        return (home.GetName().Name, candidate + tail);
                    }
                }
            }
        }

        return (assemblyName, head + tail);
    }

    /// <summary>The type for a <c>Raven-Clr-Type</c> value ("FullName, Assembly") that names a type under its old name; null otherwise.</summary>
    public static Type? ResolveClrTypeName(string clrTypeName)
    {
        var (typeName, assemblyName) = Split(clrTypeName);
        var (assembly, name) = Rewrite(assemblyName, typeName);
        if (assembly == assemblyName && name == typeName)
        {
            return null;
        }

        return Type.GetType(assembly == null ? name : $"{name}, {assembly}", throwOnError: false);
    }

    private static IEnumerable<string> Candidates(string fullName)
    {
        // The namespace ends at the last dot before a nested type's '+' or a generic's '`'.
        var end = fullName.IndexOfAny(['+', '`']);
        var dot = fullName.LastIndexOf('.', end < 0 ? fullName.Length - 1 : end);
        if (dot < 0)
        {
            yield break;
        }

        if (Namespaces.TryGetValue(fullName[..dot], out var now))
        {
            yield return now + fullName[dot..];
        }

        yield return fullName;
    }

    // "[[A, Asm],[B, Asm]]" (generic arguments), or "[]" / "[,]" (an array); generic arguments may nest.
    private static string RewriteArguments(string tail)
    {
        if (!tail.StartsWith("[[", StringComparison.Ordinal))
        {
            return tail;
        }

        var result = new System.Text.StringBuilder("[");
        var depth = 0;
        var start = -1;
        for (var i = 1; i < tail.Length; i++)
        {
            var c = tail[i];
            if (c == '[')
            {
                if (depth++ == 0)
                {
                    start = i + 1;
                    result.Append('[');
                }
            }
            else if (c == ']')
            {
                if (depth == 0)
                {
                    // The generic arguments' closing bracket; anything after it (an array suffix) is kept.
                    result.Append(tail[i..]);
                    return result.ToString();
                }

                if (--depth == 0)
                {
                    var (typeName, assemblyName) = Split(tail[start..i]);
                    var (assembly, name) = Rewrite(assemblyName, typeName);
                    result.Append(assembly == null ? name : $"{name}, {assembly}").Append(']');
                }
            }
            else if (depth == 0)
            {
                result.Append(c);
            }
        }

        return tail;
    }

    // "Name`1[[A, Asm]], Assembly" splits at the first comma outside brackets.
    private static (string TypeName, string? Assembly) Split(string qualified)
    {
        var depth = 0;
        for (var i = 0; i < qualified.Length; i++)
        {
            switch (qualified[i])
            {
                case '[': depth++; break;
                case ']': depth--; break;
                case ',' when depth == 0: return (qualified[..i].Trim(), qualified[(i + 1)..].Trim());
            }
        }

        return (qualified.Trim(), null);
    }

    private static string SimpleName(string assemblyName)
    {
        var comma = assemblyName.IndexOf(',');
        return (comma < 0 ? assemblyName : assemblyName[..comma]).Trim();
    }
}

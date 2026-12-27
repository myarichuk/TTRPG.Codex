using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Codex.Plugin.Abstractions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Codex.Rules.Systems;

/// <summary>Reads and validates a <c>system.yaml</c> into a <see cref="SystemDefinition"/>.</summary>
public static class SystemDefinitionLoader
{
    public const string FileName = "system.yaml";

    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-_]*$", RegexOptions.Compiled);

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new RowChooseConverter())
        .WithTypeConverter(new ConditionImplicationConverter())
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>The key under which a thrown <see cref="InvalidDataException"/> carries its problems, one sentence each
    /// (a <c>string[]</c> in <see cref="Exception.Data"/>), so a caller can list them without parsing the message.</summary>
    public const string ErrorsKey = "errors";

    public static SystemDefinition Load(string path) => Load(path, null);

    /// <param name="unknownKeys">Receives the keys the file has and this version does not read (see <see cref="UnknownYamlKeys"/>).</param>
    public static SystemDefinition Load(string path, ICollection<string>? unknownKeys)
    {
        var yaml = File.ReadAllText(path);
        // Messages name the system's folder, not the full path: they are shown to people who don't run the server.
        var folder = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path)));
        var definition = Parse(yaml, string.IsNullOrEmpty(folder) ? FileName : $"{folder}/{FileName}", unknownKeys);
        LoadTranslations(definition, path);
        DefaultCreatureType.Translate(definition);
        LoadScripts(definition, path);
        // Compiled code is found only here, beside a system.yaml on the server's disk: Parse alone never loads a DLL.
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } directory) Rules.CompiledSuppliers.Resolve(definition, directory);
        definition.SetFingerprint(FingerprintOf(definition, path));
        return definition;
    }

    /// <summary>
    /// The version and the hash of each file the system's rules come from (overhaul section 4, rule 8): system.yaml, each
    /// translation that loaded, each script that loaded and every DLL beside system.yaml, whether or not system.yaml names it
    /// (a dependency changes what a named type does).
    /// </summary>
    public static SystemFingerprint FingerprintOf(SystemDefinition definition, string systemYamlPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(systemYamlPath))!;
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal) { [FileName] = SystemFingerprint.Hash(systemYamlPath) };
        foreach (var locale in definition.Translations.Keys)
        {
            var file = Path.Combine(directory, $"system.{locale}.yaml");
            if (File.Exists(file)) files[$"system.{locale}.yaml"] = SystemFingerprint.Hash(file);
        }

        foreach (var (name, source) in definition.Scripts) files[name.Replace('\\', '/')] = SystemFingerprint.HashText(source);
        foreach (var dll in Directory.GetFiles(directory, "*.dll")) files[Path.GetFileName(dll)] = SystemFingerprint.Hash(dll);
        return new SystemFingerprint(definition.Version, files);
    }

    /// <summary>The largest script file a system may have.</summary>
    public const int MaxScriptBytes = 256 * 1024;

    /// <summary>
    /// Reads each script file the system names (<c>{ script: rules.js#export }</c>, in <c>functions</c> and <c>events</c>) from
    /// the folder of <paramref name="systemYamlPath"/> into <see cref="SystemDefinition.Scripts"/>. Only a <c>.js</c> file in that
    /// folder or below it, at most <see cref="MaxScriptBytes"/>; one that is not is left out, and
    /// <see cref="Rules.SystemScripts.Problems"/> says so, as for a file that is not there.
    /// </summary>
    private static void LoadScripts(SystemDefinition definition, string systemYamlPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(systemYamlPath));
        if (directory == null) return;
        var root = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var file in Rules.SystemScripts.FilesNamed(definition))
        {
            if (!file.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(file)) continue;
            var full = Path.GetFullPath(Path.Combine(directory, file));
            if (!full.StartsWith(root, StringComparison.Ordinal) || !File.Exists(full)) continue;
            if (new FileInfo(full).Length > MaxScriptBytes) continue;
            definition.AddScript(file, File.ReadAllText(full));
        }
    }

    /// <summary>
    /// Reads <c>system.&lt;locale&gt;.yaml</c> files next to <paramref name="systemYamlPath"/> (system.ru.yaml, system.he.yaml)
    /// into <see cref="SystemDefinition.Translations"/>. A broken translation is skipped rather than failing the system:
    /// the language falls back to the original text.
    /// </summary>
    private static void LoadTranslations(SystemDefinition definition, string systemYamlPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(systemYamlPath));
        if (directory == null) return;

        foreach (var file in Directory.GetFiles(directory, "system.*.yaml"))
        {
            var locale = Path.GetFileNameWithoutExtension(file)["system.".Length..].ToLowerInvariant();
            if (locale.Length is < 2 or > 3 || !locale.All(char.IsLetter)) continue;

            try
            {
                definition.Translations[locale] = Deserializer.Deserialize<SystemTranslation>(YamlLimits.Read(File.ReadAllText(file))) ?? new SystemTranslation();
            }
            catch (Exception ex) when (ex is YamlDotNet.Core.YamlException or IOException)
            {
                System.Diagnostics.Trace.TraceWarning($"Skipped translation {file}: {Describe(ex)}");
            }
        }
    }

    public static SystemDefinition Parse(string yaml, string? sourceName = null) => Parse(yaml, sourceName, null);

    /// <param name="unknownKeys">Receives the keys the file has and this version does not read, as dotted paths. They are
    /// ignored either way (a file written for a newer version still loads); this lets the caller say so.</param>
    public static SystemDefinition Parse(string yaml, string? sourceName, ICollection<string>? unknownKeys)
    {
        SystemDefinition? definition;
        try
        {
            definition = Deserializer.Deserialize<SystemDefinition>(YamlLimits.Read(yaml));
        }
        catch (Exception ex)
        {
            throw WithErrors(new InvalidDataException($"{sourceName ?? "system.yaml"} is not a valid system definition: {Describe(ex)}", ex),
                $"not a valid system definition: {Describe(ex)}");
        }

        EmptySections.Fill(definition);

        if (definition == null)
        {
            throw WithErrors(new InvalidDataException($"{sourceName ?? "system.yaml"} is empty."), "the file is empty.");
        }

        var errors = Validate(definition).ToList();
        // The issueChecks section does not forgive a key it does not read: a misspelt one would make a check quietly do nothing.
        if (yaml.Contains("issueChecks", StringComparison.Ordinal))
        {
            errors.AddRange(IssueCheckProblems.UnknownKeys(UnknownYamlKeys.Find(yaml, typeof(SystemDefinition), CamelCaseNamingConvention.Instance)));
        }

        if (errors.Count > 0)
        {
            throw WithErrors(new InvalidDataException($"{sourceName ?? "system.yaml"} is invalid:\n - " + string.Join("\n - ", errors)), errors.ToArray());
        }

        FoldExhaustionValue(definition);
        DefaultCreatureType.AddTo(definition);
        definition.LabelSkillKeys();

        if (unknownKeys != null)
        {
            foreach (var key in UnknownYamlKeys.Find(yaml, typeof(SystemDefinition), CamelCaseNamingConvention.Instance)) unknownKeys.Add(key);
        }

        return definition;
    }

    private static InvalidDataException WithErrors(InvalidDataException ex, params string[] errors)
    {
        ex.Data[ErrorsKey] = errors;
        return ex;
    }

    /// <summary>The problems a failed <see cref="Parse"/> or <see cref="Load"/> found, one sentence each.</summary>
    public static IReadOnlyList<string> ErrorsOf(Exception ex) =>
        ex.Data[ErrorsKey] as string[] ?? new[] { ex.Message };

    /// <summary>Every problem that would make the definition unusable, as plain sentences.</summary>
    public static IEnumerable<string> Validate(SystemDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.Id))
        {
            yield return "id is required.";
        }
        else if (!IdPattern.IsMatch(definition.Id))
        {
            yield return $"id '{definition.Id}' must be lower-case letters, digits, '-' or '_', and start with a letter or digit.";
        }

        if (string.IsNullOrWhiteSpace(definition.Name))
        {
            yield return "name is required.";
        }

        foreach (var duplicate in Duplicates(definition.Attributes.Select(a => a.Key)))
        {
            yield return $"attribute key '{duplicate}' is declared more than once.";
        }

        foreach (var attribute in definition.Attributes)
        {
            if (string.IsNullOrWhiteSpace(attribute.Key)) yield return "every attribute needs a key.";
            if (attribute.Modifier is not ("none" or AttributeDefinition.HalfMinusFiveRule or AttributeDefinition.ValueRule))
            {
                yield return $"attribute '{attribute.Key}' has unknown modifier rule '{attribute.Modifier}' (use 'none', 'half-minus-five' or 'value').";
            }
        }

        foreach (var type in definition.EntityTypes.Where(t => t.AttributesAreModifiers))
        {
            if (!type.ActorBlueprint || type.AttributeProperties.Count == 0) yield return $"entity type '{type.Type}': attributesAreModifiers needs actorBlueprint and attributeProperties.";
            if (definition.Attributes.Any(a => a.Modifier != AttributeDefinition.HalfMinusFiveRule)) yield return $"entity type '{type.Type}': attributesAreModifiers is for a system whose attributes all use the '{AttributeDefinition.HalfMinusFiveRule}' modifier.";
        }

        if (definition.Attributes.Any(a => a.IsModifier) && definition.Attributes.Any(a => !a.IsModifier))
        {
            yield return "attributes: 'modifier: value' must be used by every attribute or by none (mod() has one rule for the whole system).";
        }

        foreach (var duplicate in Duplicates(definition.Resources.Select(r => r.Key)))
        {
            yield return $"resource key '{duplicate}' is declared more than once.";
        }

        foreach (var resource in definition.Resources)
        {
            if (string.IsNullOrWhiteSpace(resource.Key)) yield return "every resource needs a key.";
        }

        if (definition.Resources.Count(r => r.IsPrimary) > 1)
        {
            yield return "only one resource may be marked isPrimary.";
        }

        foreach (var duplicate in Duplicates(definition.EntityTypes.Select(t => t.Type)))
        {
            yield return $"entity type '{duplicate}' is declared more than once.";
        }

        foreach (var duplicate in Duplicates(definition.EntityTypes.Select(t => t.FolderOrType)))
        {
            yield return $"two entity types share the folder '{duplicate}'.";
        }

        foreach (var type in definition.EntityTypes)
        {
            if (string.IsNullOrWhiteSpace(type.Type))
            {
                yield return "every entity type needs a type key.";
                continue;
            }

            if (!IdPattern.IsMatch(type.Type))
            {
                yield return $"entity type '{type.Type}' must be lower-case letters, digits, '-' or '_'.";
            }

            if (type.FolderOrType is "abilities" or "actors" or "locations")
            {
                yield return $"entity type '{type.Type}' uses the reserved folder '{type.FolderOrType}'.";
            }

            foreach (var duplicate in Duplicates(type.Fields.Select(f => f.Key)))
            {
                yield return $"entity type '{type.Type}' declares field '{duplicate}' more than once.";
            }

            foreach (var field in type.Fields.Where(f => f.Type == FieldType.EntityReference && string.IsNullOrWhiteSpace(f.TargetEntityType)))
            {
                yield return $"field '{field.Key}' on '{type.Type}' is an EntityReference without a targetEntityType.";
            }

            foreach (var field in type.Fields)
            {
                foreach (var error in ValidateValueLabels(field, $"'{type.Type}'").Concat(ValidateColumns(field, $"'{type.Type}'"))) yield return error;
            }
        }

        foreach (var field in definition.ActorFields)
        {
            foreach (var error in ValidateValueLabels(field, "the actor").Concat(ValidateColumns(field, "the actor"))) yield return error;
        }

        var actorFieldKeys = definition.ActorFields.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var role in definition.FieldRoles.Named.Where(r => !actorFieldKeys.Contains(r)).Distinct())
        {
            yield return $"fieldRoles: '{role}' is not an actor field.";
        }

        // Reserved whatever the system's rules are: any sheet may carry the key the rules derive conditions under.
        if (actorFieldKeys.Contains(Codex.Rules.SheetModel.DerivedConditionsKey))
        {
            yield return $"actor field key '{Codex.Rules.SheetModel.DerivedConditionsKey}' is reserved for the conditions the sheet derives from what it carries.";
        }

        foreach (var reserved in new[] { Codex.Rules.SheetModel.WaivedConditionsKey, Codex.Rules.SheetModel.ConditionReasonsKey }.Where(k => actorFieldKeys.Contains(k)))
        {
            yield return $"actor field key '{reserved}' is reserved for the conditions the GM set aside, and the reasons conditions were set for.";
        }

        foreach (var error in ValidateSheetRules(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateSheetRuleListNames(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateMoments(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateDamageLocations(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateRollSpends(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateHazards(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateCampaignConditionType(definition))
        {
            yield return error;
        }

        foreach (var error in EncounterChecks.Problems(definition))
        {
            yield return error;
        }

        foreach (var error in IssueCheckProblems.Problems(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateKindFeatures(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateKindLinks(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateListMoments(definition))
        {
            yield return error;
        }

        foreach (var error in ValidateModifiers(definition))
        {
            yield return error;
        }

        foreach (var error in ConditionEffectChecks.Modifiers(definition))
        {
            yield return error;
        }

        foreach (var error in ConditionEffectChecks.Values(definition))
        {
            yield return error;
        }

        foreach (var error in KindActionChecks.Problems(definition))
        {
            yield return error;
        }

        foreach (var error in ImplicationChecks.Problems(definition))
        {
            yield return error;
        }

        foreach (var error in PrintedChecks.Problems(definition))
        {
            yield return error;
        }

        foreach (var error in ConditionEffectChecks.Routing(definition))
        {
            yield return error;
        }

        if (definition.Vitals?.Concentration is { } concentration
            && RequiredAttributeError(definition, "vitals.concentration.saveAttribute", concentration.SaveAttribute) is { } concentrationError)
        {
            yield return concentrationError;
        }

        if (definition.Vitals?.Damage is { Groups.Count: > 0 } damage)
        {
            if (!damage.Flat) yield return "vitals.damage.groups is only read with flat: true.";
            foreach (var (group, type) in damage.Groups.SelectMany(g => g.Value.Where(t => !damage.Types.Contains(t, StringComparer.OrdinalIgnoreCase)).Select(t => (g.Key, t))))
            {
                yield return $"vitals.damage.groups.{group} '{type}' is not one of vitals.damage.types.";
            }
        }

        if (definition.Setting is { } setting)
        {
            foreach (var error in ValidateSetting(setting))
            {
                yield return error;
            }
        }

        if (definition.Vitals?.HitDice is { } hitDice
            && RequiredAttributeError(definition, "vitals.hitDice.attribute", hitDice.Attribute) is { } hitDiceError)
        {
            yield return hitDiceError;
        }

        var attributeKeys = definition.Attributes.Select(a => a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resourceKeys = definition.Resources.SelectMany(r => new[] { r.Key, r.MaxKey }).Where(k => k != null).ToHashSet(StringComparer.OrdinalIgnoreCase)!;
        foreach (var field in definition.ActorFields)
        {
            if (attributeKeys.Contains(field.Key) || resourceKeys.Contains(field.Key))
            {
                yield return $"actor field '{field.Key}' collides with an attribute or resource key.";
            }

            if (field.CountFrom is { } count && (!field.Multiple || definition.SheetRules?.Derived.Any(d => d.Key == count) != true))
            {
                yield return $"actor field '{field.Key}': countFrom '{count}' must be a value of sheetRules.derived, on a field with multiple.";
            }

            if (field.Type == FieldType.EntityReference)
            {
                if (string.IsNullOrWhiteSpace(field.TargetEntityType))
                {
                    yield return $"actor field '{field.Key}' is an EntityReference without a targetEntityType.";
                }
                else if (definition.FindType(field.TargetEntityType) == null)
                {
                    yield return $"actor field '{field.Key}' references entity type '{field.TargetEntityType}', which this system does not declare.";
                }
            }
        }
    }

    /// <summary>YamlDotNet wraps the useful message two or three exceptions deep.</summary>
    private static string Describe(Exception ex)
    {
        var messages = new List<string>();
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (!messages.Contains(current.Message)) messages.Add(current.Message);
        }

        return string.Join(" -> ", messages);
    }

    /// <summary>The targets a sheet kind value's <c>modifiers</c> read: one name, or a list of names.</summary>
    private static IEnumerable<string> ModifierTargetsOf(object? modifiers) => modifiers switch
    {
        null => Array.Empty<string>(),
        string one => new[] { one },
        System.Collections.IEnumerable many => many.Cast<object?>().Select(m => m?.ToString() ?? string.Empty),
        _ => new[] { modifiers.ToString() ?? string.Empty }
    };

    private static IEnumerable<string> ValidateSheetRules(SystemDefinition definition)
    {
        var rules = definition.SheetRules;
        if (rules == null) yield break;

        // Keys that name an attribute or a derived value have no default: a system states them, so it never
        // binds silently to a 5e name ("con", "proficiencyBonus") it happens to share or lack.
        string? AttributeError(string path, string key) => RequiredAttributeError(definition, path, key);
        string? DerivedKeyError(string path, string key) =>
            string.IsNullOrWhiteSpace(key) ? $"{path} is required (the sheetRules.derived key it adds)."
            : rules.Derived.Any(d => d.Key == key) ? null
            : $"{path} '{key}' is not a sheetRules.derived key.";

        if (rules.Enforcement.ToLowerInvariant() is not ("strict" or "warn" or "off"))
        {
            yield return $"sheetRules.enforcement '{rules.Enforcement}' must be strict, warn or off.";
        }

        foreach (var kind in rules.Kinds.Where(k => !definition.SheetKinds.Any(s => string.Equals(s.Kind, k, StringComparison.OrdinalIgnoreCase))))
        {
            yield return $"sheetRules.kinds: '{kind}' is not one of the system's sheet kinds.";
        }

        var fieldKeys = definition.ActorFields.Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var referenceFields = definition.ActorFields.Where(f => f.Type == FieldType.EntityReference).Select(f => f.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (rules.Attributes is { } attributes)
        {
            foreach (var method in attributes.Methods.Where(m => m is not ("point-buy" or "standard-array" or "manual" or "boosts")))
            {
                yield return $"sheetRules.attributes.methods: unknown method '{method}'.";
            }

            if (attributes.Methods.Contains("point-buy") && attributes.PointBuy == null)
            {
                yield return "sheetRules.attributes: point-buy is offered but pointBuy is not defined.";
            }

            if (attributes.Methods.Contains("standard-array") && attributes.StandardArray.Count != definition.Attributes.Count)
            {
                yield return $"sheetRules.attributes.standardArray must list one score per attribute ({definition.Attributes.Count}).";
            }

            if (attributes.Range is { } range)
            {
                if (range.Min == null) yield return "sheetRules.attributes.range.min is required.";
                if (range.Max == null) yield return "sheetRules.attributes.range.max is required.";
                if (range.Min > range.Max) yield return $"sheetRules.attributes.range: min ({range.Min}) is above max ({range.Max}).";
                if (range.Level < 1) yield return "sheetRules.attributes.range.level must be at least 1.";
            }

            var offersBoosts = attributes.Methods.Contains("boosts") || attributes.Default.Equals("boosts", StringComparison.OrdinalIgnoreCase);
            if (offersBoosts && attributes.Boosts is not { } boostRules)
            {
                yield return "sheetRules.attributes: boosts is offered but boosts is not defined.";
            }
            else if (offersBoosts && attributes.Boosts is { } boosts)
            {
                foreach (var attribute in definition.Attributes.Where(a => !(a.Modifier == AttributeDefinition.HalfMinusFiveRule && a.Default == 10) && !(a.IsModifier && a.Default == 0)))
                {
                    yield return $"sheetRules.attributes.boosts: attribute '{attribute.Key}' must use the half-minus-five modifier and default 10 (a boost is two score points), or the value modifier and default 0 (a boost is one).";
                }

                if (boosts.Sources.Count == 0) yield return "sheetRules.attributes.boosts.sources: list at least one source.";
                if (boosts.PartialFrom < 1) yield return "sheetRules.attributes.boosts.partialFrom must be at least 1.";
                foreach (var duplicate in Duplicates(boosts.Sources.Select(b => b.Key)))
                {
                    yield return $"sheetRules.attributes.boosts.sources: duplicate key '{duplicate}'.";
                }

                foreach (var source in boosts.Sources)
                {
                    if (string.IsNullOrWhiteSpace(source.Key) || source.Key.Contains("__") || source.Key.Contains('#'))
                    {
                        yield return $"sheetRules.attributes.boosts.sources: '{source.Key}' needs a key without '__' or '#'.";
                    }

                    if ((source.Field == null) == (source.Level == null))
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}']: give a field or a level, not both or neither.";
                    }

                    if (source.Field != null && !referenceFields.Contains(source.Field))
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].field '{source.Field}' is not an EntityReference actor field.";
                    }

                    if (source.KeyAlso is { } keyAlso)
                    {
                        if (source.Field == null) yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].keyAlso: needs a field source (it widens the boost of the entry the field names).";
                        if (!referenceFields.Contains(keyAlso.Field)) yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].keyAlso.field '{keyAlso.Field}' is not an EntityReference actor field.";
                        if (string.IsNullOrWhiteSpace(keyAlso.Property)) yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].keyAlso.property is required.";
                    }

                    if (source.Free < 0 || source.Free > definition.Attributes.Count)
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].free must be from 0 to {definition.Attributes.Count}: a source's boosts go to different attributes.";
                    }

                    if (source.Free > 0 && source.Level == null)
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}']: free applies to a level milestone; an entry lists its own free boosts.";
                    }

                    if (source.Trade is { } trade && (source.Field == null || trade.Fixed < 1 || trade.Free < 1))
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].trade: needs a field source and fixed and free of at least 1.";
                    }

                    if (source.Trade is { } flawTrade
                        && !string.Equals(flawTrade.Flaws, BoostTrade.KeepFlaws, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(flawTrade.Flaws, BoostTrade.DropFlaws, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].trade.flaws must be '{BoostTrade.KeepFlaws}' or '{BoostTrade.DropFlaws}'.";
                    }

                    if (source.VoluntaryFlaws && source.Field == null)
                    {
                        yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].voluntaryFlaws needs a field source: the flaws are stored for the entry the field refers to.";
                    }
                }

                if (attributes.Increases != null) yield return "sheetRules.attributes: increases and boosts do not mix; a boost reads the score it lands on.";
                if (attributes.Bonuses != null) yield return "sheetRules.attributes: bonuses and boosts do not mix; the boosts method replaces bonuses.";
            }

            if (attributes.Bonuses is { } bonuses && !referenceFields.Contains(bonuses.FromField))
            {
                yield return $"sheetRules.attributes.bonuses.fromField '{bonuses.FromField}' is not an EntityReference actor field.";
            }
        }

        foreach (var derived in rules.Derived)
        {
            if (string.IsNullOrWhiteSpace(derived.Key) || string.IsNullOrWhiteSpace(derived.Formula))
            {
                yield return "every sheetRules.derived entry needs a key and a formula.";
            }
            else if (fieldKeys.Contains(derived.Key))
            {
                yield return $"sheetRules.derived '{derived.Key}' collides with an actor field; derived fields are computed, not entered.";
            }
        }

        foreach (var constraint in rules.Constraints.Where(c => !referenceFields.Contains(c.Field)))
        {
            yield return $"sheetRules.constraints: '{constraint.Field}' is not an EntityReference actor field.";
        }

        foreach (var duplicate in Duplicates(rules.Lists.Select(l => l.Key)))
        {
            yield return $"sheetRules.lists key '{duplicate}' is declared more than once.";
        }

        foreach (var list in rules.Lists)
        {
            if (string.IsNullOrWhiteSpace(list.Key) || string.IsNullOrWhiteSpace(list.TargetEntityType))
            {
                yield return "every sheetRules.lists entry needs a key and a targetEntityType.";
            }
            else if (definition.FindType(list.TargetEntityType) == null)
            {
                yield return $"sheetRules.lists '{list.Key}' targets entity type '{list.TargetEntityType}', which this system does not declare.";
            }

            if (fieldKeys.Contains(list.Key))
            {
                yield return $"sheetRules.lists '{list.Key}' collides with an actor field.";
            }
        }

        if (rules.Attributes?.Increases is { } increases && !rules.Lists.Any(l => l.Key.Equals(increases.FromList, StringComparison.OrdinalIgnoreCase)))
        {
            yield return $"sheetRules.attributes.increases.fromList '{increases.FromList}' is not a sheetRules.lists key.";
        }

        if (rules.Multiclass is { } multiclass)
        {
            if (!referenceFields.Contains(multiclass.ClassField))
            {
                yield return $"sheetRules.multiclass.classField '{multiclass.ClassField}' is not an EntityReference actor field.";
            }

            if (!fieldKeys.Contains(multiclass.LevelField))
            {
                yield return $"sheetRules.multiclass.levelField '{multiclass.LevelField}' is not an actor field.";
            }

            if (fieldKeys.Contains(multiclass.Key) || fieldKeys.Contains(multiclass.ClassLevelKey))
            {
                yield return "sheetRules.multiclass key and classLevelKey must not collide with actor fields.";
            }

            if (multiclass.SubclassField != null && !referenceFields.Contains(multiclass.SubclassField))
            {
                yield return $"sheetRules.multiclass.subclassField '{multiclass.SubclassField}' is not an EntityReference actor field.";
            }
        }

        foreach (var inherit in rules.Inherits)
        {
            if (!referenceFields.Contains(inherit.Field))
            {
                yield return $"sheetRules.inherits field '{inherit.Field}' is not an EntityReference actor field.";
            }

            if (string.IsNullOrWhiteSpace(inherit.AppliedKey) || fieldKeys.Contains(inherit.AppliedKey))
            {
                yield return $"sheetRules.inherits '{inherit.Field}' needs an appliedKey that is not an actor field.";
            }
        }

        foreach (var error in ValidateFeatureSources(definition, rules))
        {
            yield return error;
        }

        if (rules.Skills is { } skills)
        {
            foreach (var skill in skills.List.Where(s => !definition.Attributes.Any(a => a.Key.Equals(s.Attribute, StringComparison.OrdinalIgnoreCase))))
            {
                yield return $"sheetRules.skills '{skill.Key}' uses attribute '{skill.Attribute}', which is not one of the system's attributes.";
            }

            foreach (var duplicate in Duplicates(skills.List.Select(s => s.Key)))
            {
                yield return $"sheetRules.skills key '{duplicate}' is declared more than once.";
            }

            foreach (var passive in skills.Passives.Where(p => !skills.List.Any(s => s.Key.Equals(p.Skill, StringComparison.OrdinalIgnoreCase))))
            {
                yield return $"sheetRules.skills passive '{passive.Key}' reads skill '{passive.Skill}', which is not declared.";
            }

            // The bonus is what a rank without its own value is worth, so a system that names every rank's value needs none.
            var defaultsUsed = skills.Ranks.Count == 0 || skills.Saves is not { Ranks.Count: > 0 };
            if ((defaultsUsed || !string.IsNullOrWhiteSpace(skills.BonusKey)) && DerivedKeyError("sheetRules.skills.bonusKey", skills.BonusKey) is { } error) yield return error;

            // Ranks: the skills' and the saving throws' lists are checked together, since a sheet key names one rank of one list.
            var listKeys = rules.Lists.Select(l => l.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rankKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, ranks, named) in new[]
            {
                ("sheetRules.skills.ranks", skills.SkillRanks(), skills.Ranks.Count > 0),
                ("sheetRules.skills.saves.ranks", skills.SaveRanks(), skills.Saves is { Ranks.Count: > 0 })
            })
            {
                foreach (var duplicate in Duplicates(ranks.Select(r => r.Key)))
                {
                    yield return $"{path} key '{duplicate}' is declared more than once.";
                }

                foreach (var rank in ranks)
                {
                    if (string.IsNullOrWhiteSpace(rank.Key) || string.IsNullOrWhiteSpace(rank.SheetKey))
                    {
                        yield return $"every {path} entry needs a key and a sheetKey.";
                        continue;
                    }

                    if (int.TryParse(rank.Key, out _))
                    {
                        yield return $"{path} key '{rank.Key}' cannot be a number: a grant names a rank by key or by its number.";
                    }

                    if (!rankKeys.Add(rank.SheetKey))
                    {
                        yield return $"{path} sheetKey '{rank.SheetKey}' is used by more than one rank.";
                    }
                    else if (fieldKeys.Contains(rank.SheetKey) || listKeys.Contains(rank.SheetKey))
                    {
                        yield return $"{path} sheetKey '{rank.SheetKey}' collides with an actor field or a sheetRules.lists key.";
                    }

                    // A default rank reads the bonus; a missing bonusKey is said above, not once more per rank.
                    if (!string.IsNullOrWhiteSpace(rank.Value) && (named || !string.IsNullOrWhiteSpace(skills.BonusKey))
                        && Codex.Rules.SheetFormulas.For(definition).Check(rank.Value) is { } formulaError)
                    {
                        yield return $"{path} '{rank.Key}' value '{rank.Value}' cannot be read: {formulaError}";
                    }
                }
            }
        }

        foreach (var error in OpenSkillAndProgressionProblems(definition, rules)) yield return error;

        foreach (var error in RankedListChecks.Problems(definition, fieldKeys, rules.Lists.Select(l => l.Key).ToHashSet(StringComparer.OrdinalIgnoreCase))) yield return error;

        foreach (var error in FeatureChoiceChecks.Problems(definition)) yield return error;

        foreach (var error in FeatureChoiceChecks.VariantProblems(definition)) yield return error;

        foreach (var error in ActionDiceChecks.Problems(definition)) yield return error;

        foreach (var error in CriticalEffectChecks.Problems(definition)) yield return error;
        foreach (var error in TechniqueChecks.Problems(definition)) yield return error;

        foreach (var error in GrantChecks.Problems(definition)) yield return error;

        if (rules.Spellcasting is { } spellcasting && DerivedKeyError("sheetRules.spellcasting.bonusKey", spellcasting.BonusKey) is { } spellError)
        {
            yield return spellError;
        }

        if (rules.Proficiencies?.StrengthAttribute is { } strengthAttribute
            && AttributeError("sheetRules.proficiencies.strengthAttribute", strengthAttribute) is { } strengthError)
        {
            yield return strengthError;
        }

        if (rules.Proficiencies?.ExtraField is { } extraTraining && definition.ActorFields.All(f => f.Key != extraTraining || f.Type != FieldType.TagList))
        {
            yield return $"sheetRules.proficiencies.extraField '{extraTraining}' is not a TagList actor field.";
        }

        if (rules.HitPoints?.PerLevelBonus is { } perLevel && !referenceFields.Contains(perLevel.Field))
        {
            yield return $"sheetRules.hitPoints.perLevelBonus field '{perLevel.Field}' is not an EntityReference actor field.";
        }

        if (rules.HitPoints?.Once is { } once && !referenceFields.Contains(once.Field))
        {
            yield return $"sheetRules.hitPoints.once.field '{once.Field}' is not an EntityReference actor field.";
        }

        if (rules.HitPoints is { Once: not null, FlatProperty: null or "" })
        {
            yield return "sheetRules.hitPoints.once needs flatProperty.";
        }

        // Written out (not just the defaults): a flat number per level has no first level of its own and no average.
        if (rules.HitPoints is { FlatProperty: { Length: > 0 } } flat && (flat.FirstLevel != HitPointRules.FullDie || flat.Average != HitPointRules.HalfPlusOne))
        {
            yield return "sheetRules.hitPoints: flatProperty and firstLevel/average cannot both be given.";
        }

        foreach (var duplicate in Duplicates(rules.SlotPools.Select(p => p.Key)))
        {
            yield return $"sheetRules.slotPools key '{duplicate}' is declared more than once.";
        }

        foreach (var pool in rules.SlotPools)
        {
            if (string.IsNullOrWhiteSpace(pool.Key) || string.IsNullOrWhiteSpace(pool.Table) || string.IsNullOrWhiteSpace(pool.Column))
            {
                yield return "every sheetRules.slotPools entry needs a key, a table and a column.";
            }

            if (pool.Sources.Count > 0 || pool.Lists.Count > 0)
            {
                if (pool.Lists.Count == 0 || pool.Sources.Count == 0) yield return $"sheetRules.slotPools '{pool.Key}' needs both sources and lists: the entries that give slots, and the lists they are picked in.";
                foreach (var list in pool.Lists.Where(l => rules.Lists.All(r => r.Key != l))) yield return $"sheetRules.slotPools '{pool.Key}' reads list '{list}', which is not one of sheetRules.lists.";
                if (pool.Sources.Any(s => s.Entries.Count == 0 || s.Entries.Values.Any(e => e.Count == 0 || e.Any(l => l.Key < 1 || l.Value < 1)) || s.ExceptTop < 0))
                {
                    yield return $"sheetRules.slotPools '{pool.Key}' sources need entries, each with the levels it gives a slot at and that slot's level, from 1 up.";
                }

                if (pool.Prepared is { Always: false }) yield return $"sheetRules.slotPools '{pool.Key}' has sources and no class, so its prepared can only be 'always: true'.";
            }
            else if (pool.Prepared?.Always == true)
            {
                yield return $"sheetRules.slotPools '{pool.Key}' prepared.always is for a pool with sources; name the class's property instead.";
            }

            if (pool.Sources.Count == 0 && !referenceFields.Contains(pool.Field))
            {
                yield return $"sheetRules.slotPools '{pool.Key}' reads field '{pool.Field}', which is not an EntityReference actor field.";
            }

            if (pool.Trade is { } trade)
            {
                var where = $"sheetRules.slotPools '{pool.Key}' trade";
                if (string.IsNullOrWhiteSpace(trade.Feature)) yield return $"{where}: feature is required (the name of the feature that allows it).";
                if (string.IsNullOrWhiteSpace(trade.Label)) yield return $"{where}: label is required (the heading over the trades).";
                if (pool.Sources.Count > 0) yield return $"{where}: only a pool that reads a class's table can trade its slots.";
                if (trade.Give < 1 || trade.UpTo < 1 || trade.ListGive < 1 || trade.ListMore < 1) yield return $"{where}: give, upTo, listGive and listMore must be 1 or more.";
                if (trade.List != null && !rules.Lists.Any(l => l.Key == trade.List && l.MaxCount != null)) yield return $"{where}: list '{trade.List}' is not a sheetRules.lists key with a maxCount.";
            }

            if (pool.Combine is { } combine && combine.Rounding.ToLowerInvariant() is not ("up" or "down" or "nearest"))
            {
                yield return $"sheetRules.slotPools '{pool.Key}' combine.rounding must be up, down or nearest.";
            }

            if (pool.Prepared is { Always: false } prepared && pool.Sources.Count == 0 && (string.IsNullOrWhiteSpace(prepared.Property) || string.IsNullOrWhiteSpace(prepared.Equals)))
            {
                yield return $"sheetRules.slotPools '{pool.Key}' prepared needs a property and an equals.";
            }

            if (definition.Resources.Any(r => pool.Owns(r.Key) || (r.MaxKey != null && pool.Owns(r.MaxKey))))
            {
                yield return $"sheetRules.slotPools '{pool.Key}' would overwrite a declared resource.";
            }
        }

        if (rules.HitPoints is { } hitPoints)
        {
            if (hitPoints.FirstLevel is not (HitPointRules.FullDie or "average"))
            {
                yield return $"sheetRules.hitPoints.firstLevel '{hitPoints.FirstLevel}' must be {HitPointRules.FullDie} or average.";
            }

            if (hitPoints.Average is not (HitPointRules.HalfPlusOne or HitPointRules.Half))
            {
                yield return $"sheetRules.hitPoints.average '{hitPoints.Average}' must be {HitPointRules.HalfPlusOne} or {HitPointRules.Half}.";
            }

            if (!referenceFields.Contains(hitPoints.ClassField))
            {
                yield return $"sheetRules.hitPoints.classField '{hitPoints.ClassField}' is not an EntityReference actor field.";
            }

            if (!fieldKeys.Contains(hitPoints.LevelField))
            {
                yield return $"sheetRules.hitPoints.levelField '{hitPoints.LevelField}' is not an actor field.";
            }

            if (AttributeError("sheetRules.hitPoints.attribute", hitPoints.Attribute) is { } error) yield return error;

            foreach (var mode in hitPoints.Modes.Where(m => m is not ("average" or "rolled" or "manual")))
            {
                yield return $"sheetRules.hitPoints.modes: unknown mode '{mode}' (average, rolled or manual).";
            }

            if (!hitPoints.Modes.Contains(hitPoints.Default))
            {
                yield return $"sheetRules.hitPoints.default '{hitPoints.Default}' is not one of its modes.";
            }

            if (fieldKeys.Contains(hitPoints.ModeKey) || fieldKeys.Contains(hitPoints.RollsKey))
            {
                yield return "sheetRules.hitPoints modeKey and rollsKey must not collide with actor fields.";
            }
        }

        if (rules.ArmorClass is { } armorClass)
        {
            foreach (var list in armorClass.BonusLists.Where(l => !rules.Lists.Any(r => r.Key.Equals(l, StringComparison.OrdinalIgnoreCase))))
            {
                yield return $"sheetRules.armorClass.bonusLists '{list}' is not a sheetRules.lists key.";
            }

            if (AttributeError("sheetRules.armorClass.dexAttribute", armorClass.DexAttribute) is { } error) yield return error;

            if (string.IsNullOrWhiteSpace(armorClass.Unarmored))
            {
                yield return "sheetRules.armorClass.unarmored is required (a formula such as \"10 + mod(dex)\").";
            }

            if (fieldKeys.Contains(armorClass.ModeKey))
            {
                yield return "sheetRules.armorClass.modeKey must not collide with an actor field.";
            }

            if (armorClass.ShieldRaisedEffect is { } raisedEffect
                && !definition.Effects.Concat(definition.Conditions).Any(e => e.Equals(raisedEffect, StringComparison.OrdinalIgnoreCase)))
            {
                yield return $"sheetRules.armorClass.shieldRaisedEffect '{raisedEffect}' is not one of the system's effects or conditions.";
            }

            if (armorClass.ShieldBonusType is { } bonusType && !bonusType.Equals("untyped", StringComparison.OrdinalIgnoreCase)
                && !definition.ModifierTypes.Types.Keys.Concat(definition.ModifierTypes.PenaltyTypes.Keys).Any(t => t.Equals(bonusType, StringComparison.OrdinalIgnoreCase)))
            {
                yield return $"sheetRules.armorClass.shieldBonusType '{bonusType}' is not a type in modifierTypes.";
            }

            if (armorClass.Raise is { } raise)
            {
                if (armorClass.ShieldRaisedEffect == null) yield return "sheetRules.armorClass.raise needs sheetRules.armorClass.shieldRaisedEffect, the effect it applies.";
                if (string.IsNullOrWhiteSpace(raise.Label)) yield return "sheetRules.armorClass.raise.label is required.";
                if (raise.Rounds < 1) yield return "sheetRules.armorClass.raise.rounds must be 1 or more.";
                if (!raise.Expiry.Equals("startOfTurn", StringComparison.OrdinalIgnoreCase) && !raise.Expiry.Equals("endOfTurn", StringComparison.OrdinalIgnoreCase))
                {
                    yield return $"sheetRules.armorClass.raise.expiry '{raise.Expiry}' is not startOfTurn or endOfTurn.";
                }
            }

            if (armorClass.Block is { } block)
            {
                if (armorClass.ShieldRaisedEffect == null) yield return "sheetRules.armorClass.block needs sheetRules.armorClass.shieldRaisedEffect, the effect a shield blocks under.";
                if (rules.Inventory == null) yield return "sheetRules.armorClass.block needs sheetRules.inventory, where the shield's hit points are kept.";
                if (string.IsNullOrWhiteSpace(block.Label)) yield return "sheetRules.armorClass.block.label is required.";
                if (block.From.Any(f => string.IsNullOrWhiteSpace(f.Feature))) yield return "sheetRules.armorClass.block.from needs a feature in every item.";
                foreach (var type in block.DamageTypes.Where(t => definition.Vitals?.Damage?.Types.Contains(t, StringComparer.OrdinalIgnoreCase) != true))
                {
                    yield return $"sheetRules.armorClass.block.damageTypes '{type}' is not one of vitals.damage.types.";
                }
            }

            if (armorClass.Penalties is { } penalties)
            {
                if (AttributeError("sheetRules.armorClass.penalties.strengthAttribute", penalties.StrengthAttribute) is { } penaltyAttributeError) yield return penaltyAttributeError;
                if (rules.Inventory == null) yield return "sheetRules.armorClass.penalties needs sheetRules.inventory, the items it reads.";
                if (penalties.SpeedEase < 0) yield return "sheetRules.armorClass.penalties.speedEase must not be negative.";
                if (!string.IsNullOrWhiteSpace(penalties.SpeedTarget)
                    && !definition.SheetKinds.SelectMany(k => k.Values).Any(v => ModifierTargetsOf(v.Modifiers).Contains(penalties.SpeedTarget, StringComparer.Ordinal)))
                {
                    yield return $"sheetRules.armorClass.penalties.speedTarget '{penalties.SpeedTarget}' is not a modifier target that any value of a sheet kind reads.";
                }
                foreach (var target in penalties.CheckTargets.Where(t => !Codex.Rules.RollSiteTargets.IsRollTarget(definition, t)))
                {
                    yield return $"sheetRules.armorClass.penalties.checkTargets '{target}' is not a roll target of this system (check.{{attribute}} or check.skill.{{key}}).";
                }

                foreach (var target in penalties.SkipTraits.Concat(penalties.KeepTraits).SelectMany(t => t.Value).Where(t => !Codex.Rules.RollSiteTargets.IsRollTarget(definition, t)))
                {
                    yield return $"sheetRules.armorClass.penalties skipTraits and keepTraits name '{target}', which is not a roll target of this system.";
                }
            }
        }

        if (rules.Inventory is { } inventory)
        {
            if (fieldKeys.Contains(inventory.Key))
            {
                yield return $"sheetRules.inventory key '{inventory.Key}' collides with an actor field.";
            }

            foreach (var type in inventory.Types.Where(t => definition.FindType(t) == null))
            {
                yield return $"sheetRules.inventory.types '{type}' is not an entity type this system declares.";
            }

            if (inventory.Weight is { } weight)
            {
                if (string.IsNullOrWhiteSpace(weight.Property)) yield return "sheetRules.inventory.weight.property is required (the item property that holds the weight as text).";
                if (weight.Light is { } light)
                {
                    if (string.IsNullOrWhiteSpace(light.Value)) yield return "sheetRules.inventory.weight.light.value is required (the word an item prints for light).";
                    if (light.Per < 1) yield return "sheetRules.inventory.weight.light.per must be 1 or more.";
                    if (weight.Negligible.Any(n => string.Equals(n?.Trim(), light.Value?.Trim(), StringComparison.OrdinalIgnoreCase)))
                    {
                        yield return $"sheetRules.inventory.weight.negligible lists '{light.Value}', which is also the light word.";
                    }
                }
            }

            if (inventory.Coins is { } coins)
            {
                if (coins.Fields.Count == 0) yield return "sheetRules.inventory.coins.fields is required (the Number fields that hold the coins).";
                if (coins.Per < 1) yield return "sheetRules.inventory.coins.per must be 1 or more.";
                foreach (var key in coins.Fields)
                {
                    var field = definition.ActorFields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
                    if (field == null) yield return $"sheetRules.inventory.coins.fields '{key}' is not an actor field.";
                    else if (field.Type != FieldType.Number) yield return $"sheetRules.inventory.coins.fields '{key}' is not a Number field.";
                }

                if (inventory.Weight == null) yield return "sheetRules.inventory.coins needs sheetRules.inventory.weight (the text weights it adds to).";
            }

            if (inventory.Sizes is { } sizes)
            {
                if (inventory.Weight == null) yield return "sheetRules.inventory.sizes needs sheetRules.inventory.weight (the text weights it converts).";
                if (string.IsNullOrWhiteSpace(sizes.Field)) yield return "sheetRules.inventory.sizes.field is required (the actor field that holds the size).";
                else if (definition.ActorFields.FirstOrDefault(f => string.Equals(f.Key, sizes.Field, StringComparison.OrdinalIgnoreCase)) is not { } sizeField)
                {
                    yield return $"sheetRules.inventory.sizes.field '{sizes.Field}' is not an actor field.";
                }
                else if (sizeField.Type == FieldType.Dropdown && sizeField.Options is { Count: > 0 } sizeOptions)
                {
                    foreach (var name in sizes.By.Keys.Where(k => !sizeOptions.Contains(k?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)))
                    {
                        yield return $"sheetRules.inventory.sizes.by '{name}' is not one of the options of the field '{sizes.Field}'.";
                    }
                }

                foreach (var clash in sizes.By.Keys.GroupBy(k => k?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                {
                    yield return $"sheetRules.inventory.sizes.by names '{clash.Key}' more than once (names are compared without regard to case).";
                }

                if (sizes.By.Count == 0) yield return "sheetRules.inventory.sizes.by is required (the conversions, by size name).";
                if (inventory.Weight is { Light: null } && sizes.By.Values.Any(s => s != null && (s.NegligibleAsLight || !string.IsNullOrWhiteSpace(s.Light))))
                {
                    yield return "sheetRules.inventory.sizes: light and negligibleAsLight need sheetRules.inventory.weight.light (the light items they turn items into).";
                }

                var lightWord = inventory.Weight?.Light?.Value?.Trim();
                double? Threshold(string? text) =>
                    lightWord != null && string.Equals(text?.Trim(), lightWord, StringComparison.OrdinalIgnoreCase) ? (double?)-1 // the light word is below every number, 0 included
                    : double.TryParse(text?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n >= 0 ? (double?)n : null;
                foreach (var (name, size) in sizes.By)
                {
                    if (size == null) { yield return $"sheetRules.inventory.sizes.by.{name} is empty."; continue; }
                    if (!(size.Limit > 0) || !double.IsFinite(size.Limit)) yield return $"sheetRules.inventory.sizes.by.{name}.limit must be more than 0.";
                    var light = Threshold(size.Light);
                    var negligible = Threshold(size.Negligible);
                    if (!string.IsNullOrWhiteSpace(size.Light) && light == null) yield return $"sheetRules.inventory.sizes.by.{name}.light '{size.Light}' is neither a number nor the light word.";
                    if (!string.IsNullOrWhiteSpace(size.Negligible) && negligible == null) yield return $"sheetRules.inventory.sizes.by.{name}.negligible '{size.Negligible}' is neither a number nor the light word.";
                    if (light is { } l && negligible is { } g && g >= l) yield return $"sheetRules.inventory.sizes.by.{name}.negligible must be below light.";
                }
            }

            if (inventory.Encumbered is { } encumbered)
            {
                if (string.IsNullOrWhiteSpace(encumbered.Above)) yield return "sheetRules.inventory.encumbered.above is required (a formula such as \"5 + mod(str)\").";
                if (string.IsNullOrWhiteSpace(encumbered.Condition)) yield return "sheetRules.inventory.encumbered.condition is required (the condition that holds while the load is over the limit).";
                else if (!definition.Conditions.Concat(definition.ConditionEffects.Keys).Any(c => c.Equals(encumbered.Condition, StringComparison.OrdinalIgnoreCase)))
                {
                    yield return $"sheetRules.inventory.encumbered.condition '{encumbered.Condition}' is not one of the system's conditions.";
                }
            }
        }

        // A condition's alternative (`or`, which may have one of its own) is checked as a condition of its own; it has no message (the first condition's own is the one shown).
        var written = rules.Constraints.SelectMany(c => c.Where).Concat(rules.Lists.SelectMany(l => l.Where)).ToList();
        static IEnumerable<RuleCondition> Chain(RuleCondition c)
        {
            for (var next = c; next != null; next = next.Or) yield return next;
        }

        foreach (var condition in written.SelectMany(Chain).Where(c => c.Or?.Message != null))
        {
            yield return $"a sheet rule on '{condition.Property}': the 'or' has a message of its own that nothing reads (the first condition's message is shown when none holds).";
        }

        var conditions = written.SelectMany(Chain).ToList();
        foreach (var condition in conditions.Where(c => c.LteSlotsOf is { } pools && (pools.Count == 0 || pools.Any(k => !rules.SlotPools.Any(p => p.Key == k && p.Sources.Count > 0)))))
        {
            yield return $"a sheet rule on '{condition.Property}': lteSlotsOf names slot pools that have sources.";
        }

        foreach (var condition in conditions.Where(c => c.ContainsPickOf is { } pick && (string.IsNullOrWhiteSpace(pick.Entry) || string.IsNullOrWhiteSpace(pick.Choice))))
        {
            yield return $"a sheet rule on '{condition.Property}': containsPickOf needs an entry and a choice.";
        }

        foreach (var condition in conditions.Where(c => !(c.FieldDividedBy > 0)))
        {
            yield return $"a sheet rule on '{condition.Property}': fieldDividedBy must be more than 0.";
        }

        foreach (var condition in conditions)
        {
            var referencedFields = new[] { condition.EqualsField, condition.ContainsNameOfField, condition.LteField, condition.GteField, condition.EqualsPropertyOfField?.Field, condition.ContainsPropertyOfField?.Field, condition.ContainsPropertyOfField?.Or?.Field, condition.ContainsPropertyOfField?.Also?.Field, condition.LteLookup?.Field }
                .Where(f => f != null);
            foreach (var field in referencedFields.Where(f => !fieldKeys.Contains(f!)))
            {
                yield return $"a sheet rule on '{condition.Property}' refers to actor field '{field}', which does not exist.";
            }

            if (condition.EqualsPropertyOfField?.Or != null || condition.ContainsPropertyOfField?.Or?.Or != null)
            {
                yield return $"a sheet rule on '{condition.Property}' has an 'or' that nothing reads (only containsPropertyOfField reads one, one level deep).";
            }

            if (condition.EqualsPropertyOfField?.Also != null || condition.ContainsPropertyOfField?.Also?.Also != null || condition.ContainsPropertyOfField?.Or?.Also != null)
            {
                yield return $"a sheet rule on '{condition.Property}' has an 'also' that nothing reads (only containsPropertyOfField reads one, one level deep, beside the property itself).";
            }
        }

        foreach (var condition in conditions)
        {
            // An 'also' joins one more property to the first; the one it names has no 'or' or 'also' of its own, and no list of excepted words (they are read from the first only).
            if (condition.ContainsPropertyOfField?.Also is { } joined && (joined.Or != null || joined.Also != null || joined.Except.Count > 0))
            {
                yield return $"a sheet rule on '{condition.Property}': the 'also' of a containsPropertyOfField is a field and a property only; its own 'or', 'also' and 'except' are ignored.";
            }

            if (condition.EqualsPropertyOfField?.Except.Count > 0 || condition.ContainsPropertyOfField?.Or?.Except.Count > 0)
            {
                yield return $"a sheet rule on '{condition.Property}' has an 'except' that nothing reads (only the first property of a containsPropertyOfField reads one).";
            }
        }

        foreach (var list in rules.Lists.Where(l => l.Within != null))
        {
            var wider = rules.Lists.FirstOrDefault(l => l.Key == list.Within);
            if (wider == null || wider.Key == list.Key || wider.TargetEntityType != list.TargetEntityType)
                yield return $"sheetRules.lists['{list.Key}'].within must name another list of the same entry type.";
        }

        foreach (var list in rules.Lists.Where(l => l.RepeatableWhen != null))
        {
            var rule = list.RepeatableWhen!;
            if (string.IsNullOrWhiteSpace(rule.Property) || string.IsNullOrWhiteSpace(rule.Matches))
            {
                yield return $"sheetRules.lists['{list.Key}'].repeatableWhen needs a property and a pattern (matches); it makes no entry repeatable.";
                continue;
            }

            var broken = false;
            try
            {
                _ = new System.Text.RegularExpressions.Regex(rule.Matches);
            }
            catch (ArgumentException)
            {
                broken = true;
            }

            if (broken) yield return $"sheetRules.lists['{list.Key}'].repeatableWhen.matches is not a valid regular expression; it makes no entry repeatable.";

            // The caps: each limit is a pattern with a `count` group, or an `ordinal` and a `level` group; a word it captures is a number or one of `numbers`.
            for (var i = 0; i < rule.Limits.Count; i++)
            {
                var limit = rule.Limits[i];
                var where = $"sheetRules.lists['{list.Key}'].repeatableWhen.limits[{i}]";
                if (string.IsNullOrWhiteSpace(limit.Matches))
                {
                    yield return $"{where} needs a pattern (matches); it limits nothing.";
                    continue;
                }

                System.Text.RegularExpressions.Regex? pattern = null;
                try
                {
                    pattern = new System.Text.RegularExpressions.Regex(limit.Matches);
                }
                catch (ArgumentException)
                {
                }

                if (pattern == null)
                {
                    yield return $"{where}.matches is not a valid regular expression; it limits nothing.";
                    continue;
                }

                var groups = pattern.GetGroupNames();
                var count = groups.Contains("count");
                var gate = groups.Contains("ordinal") && groups.Contains("level");
                if (!count && !gate) yield return $"{where}.matches has neither a (?<count>...) group nor an (?<ordinal>...) and a (?<level>...) group; it limits nothing.";
                else if (count && gate) yield return $"{where}.matches has both a count group and an ordinal and level group; only the count is read.";
            }

            foreach (var number in rule.Numbers.Where(n => n.Value < 1))
            {
                yield return $"sheetRules.lists['{list.Key}'].repeatableWhen.numbers['{number.Key}'] is {number.Value}; a number word stands for 1 or more.";
            }
        }

        if (rules.Archetypes is { } archetypes)
        {
            foreach (var problem in ArchetypeProblems(definition, rules, archetypes, fieldKeys)) yield return problem;
        }

        foreach (var list in rules.Ranked.Where(r => r.AttributeFrom?.Also is { } a && (a.Or != null || a.Also != null || a.Except.Count > 0)))
        {
            yield return $"sheetRules.ranked['{list.Key}'].attributeFrom.also is a field and a property only; its own 'or', 'also' and 'except' are ignored.";
        }

        foreach (var source in rules.Attributes?.Boosts?.Sources.Where(s => s.KeyAlso != null && (s.KeyAlso.Or != null || s.KeyAlso.Also != null || s.KeyAlso.Except.Count > 0)) ?? Enumerable.Empty<BoostSource>())
        {
            yield return $"sheetRules.attributes.boosts.sources['{source.Key}'].keyAlso is a field and a property only; its own 'or', 'also' and 'except' are ignored.";
        }

        var ignoredOr = rules.Ranked.Select(r => r.AttributeFrom).Concat(rules.HitPoints == null ? Array.Empty<FieldProperty?>() : new[] { rules.HitPoints.PerLevelBonus, rules.HitPoints.Once }).Count(p => p?.Or != null);
        if (ignoredOr > 0)
        {
            yield return $"{ignoredOr} sheet field reference(s) have an 'or' that nothing reads (only containsPropertyOfField reads one).";
        }

        var ignoredAlso = (rules.HitPoints == null ? Array.Empty<FieldProperty?>() : new[] { rules.HitPoints.PerLevelBonus, rules.HitPoints.Once }).Count(p => p?.Also != null);
        if (ignoredAlso > 0)
        {
            yield return $"{ignoredAlso} sheet field reference(s) have an 'also' that nothing reads (only containsPropertyOfField and a ranked list's attributeFrom read one).";
        }
    }

    /// <summary>The problems with <c>sheetRules.archetypes</c>: the list it reads must be a root feat list, its entry type must carry the archetype reference (an EntityReference to a type the system declares), that
    /// type the class reference, the traits property and the dedication trait must be named, the character's class field must be an actor field, and <c>completeAfter</c> may not be negative. A block that
    /// names none of these does nothing, so each is said.</summary>
    private static IEnumerable<string> ArchetypeProblems(SystemDefinition definition, SheetRules rules, ArchetypeRules archetypes, ISet<string> fieldKeys)
    {
        var list = rules.Lists.FirstOrDefault(l => l.Key.Equals(archetypes.List, StringComparison.OrdinalIgnoreCase));
        if (list == null)
        {
            yield return $"sheetRules.archetypes.list '{archetypes.List}' is not one of the sheet's lists; the archetype rules do nothing.";
        }
        else
        {
            if (list.Within != null) yield return $"sheetRules.archetypes.list '{archetypes.List}' narrows '{list.Within}' (within); name the widest list, so the picks of the lists that narrow it are read too.";
            var entryType = definition.FindType(list.TargetEntityType);
            var reference = entryType?.Fields.FirstOrDefault(f => f.Key == archetypes.Field);
            if (reference == null || reference.Type != FieldType.EntityReference || string.IsNullOrWhiteSpace(reference.TargetEntityType) || definition.FindType(reference.TargetEntityType) == null)
            {
                yield return $"sheetRules.archetypes.field '{archetypes.Field}' is not an EntityReference field of '{list.TargetEntityType}' that points to an entity type the system declares; no feat belongs to an archetype.";
            }
            else
            {
                var archetypeType = definition.FindType(reference.TargetEntityType)!;
                if (archetypeType.Fields.FirstOrDefault(f => f.Key == archetypes.ClassProperty) is not { Type: FieldType.EntityReference })
                {
                    yield return $"sheetRules.archetypes.classProperty '{archetypes.ClassProperty}' is not an EntityReference field of '{archetypeType.Type}'; no archetype names a class, so none is refused to its class.";
                }
            }

            if (entryType != null && entryType.Fields.All(f => f.Key != archetypes.TraitsProperty))
            {
                yield return $"sheetRules.archetypes.traitsProperty '{archetypes.TraitsProperty}' is not a field of '{list.TargetEntityType}'; no feat is a dedication.";
            }
        }

        if (string.IsNullOrWhiteSpace(archetypes.DedicationTrait)) yield return "sheetRules.archetypes.dedicationTrait is required (the trait that marks an archetype's dedication feat).";
        if (!fieldKeys.Contains(archetypes.CharacterClassField)) yield return $"sheetRules.archetypes.characterClassField '{archetypes.CharacterClassField}' is not an actor field; no class is refused.";
        if (archetypes.CompleteAfter < 0) yield return $"sheetRules.archetypes.completeAfter is {archetypes.CompleteAfter}; it must be 0 or more.";
    }

    /// <summary>Whether <paramref name="choose"/> is sound on its own: an id, a count of 1 or more, a known <c>onChange</c>, and
    /// <c>changesOn</c> naming only the system's rests or a moment the table triggers. One sentence per problem, led by <paramref name="where"/>.</summary>
    public static IEnumerable<string> CheckRowChoose(SystemDefinition definition, RowChoose choose, string where)
    {
        if (string.IsNullOrWhiteSpace(choose.Id)) yield return $"{where}: choose needs an id (it names the choice; the sheet stores the pick under it).";
        if (choose.Count < 1) yield return $"{where}: choose count must be 1 or more.";
        if (choose.OnChange.ToLowerInvariant() is not (RowChoose.Keep or RowChoose.Refill or RowChoose.Empty))
        {
            yield return $"{where}: onChange '{choose.OnChange}' must be keep, refill or empty.";
        }

        foreach (var moment in choose.ChangesOn.Where(m => !Codex.Rules.SystemMoments.ChangeMoments(definition).Contains(m, StringComparer.OrdinalIgnoreCase)))
        {
            yield return $"{where}: changesOn '{moment}' is not one of the system's moments (a rest, one it declares, initiative or dawn).";
        }
    }

    private static readonly Regex MomentKeyPattern = new("^[A-Za-z][A-Za-z0-9_-]*$", RegexOptions.Compiled);

    /// <summary>The problems with the system's declared <c>moments</c>: a key (letters, digits, '-', '_') that is unique and is not a rest's
    /// name, initiative, dawn or manual; an <c>onSet</c> that names an input value of a sheet kind.</summary>
    private static IEnumerable<string> ValidateMoments(SystemDefinition definition)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Codex.Rules.FeatureRecovery.Initiative, Codex.Rules.FeatureRecovery.Dawn, Codex.Rules.FeatureRecovery.Manual
        };
        foreach (var rest in definition.Vitals?.Rests ?? new List<RestRule>()) taken.Add(rest.Name);
        var inputs = definition.SheetKinds.SelectMany(k => k.Values).Where(v => v.Input).Select(v => v.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var moment in definition.Moments)
        {
            if (string.IsNullOrWhiteSpace(moment.Key))
            {
                yield return "every moment needs a key.";
                continue;
            }

            if (!MomentKeyPattern.IsMatch(moment.Key)) yield return $"moment '{moment.Key}' must be letters, digits, '-' or '_', and start with a letter.";
            if (!taken.Add(moment.Key)) yield return $"moment '{moment.Key}' repeats a rest, initiative, dawn, manual or another moment.";
            if (!moment.Scope.Equals("party", StringComparison.OrdinalIgnoreCase) && !moment.IsActorScoped && !moment.IsOffer) yield return $"moment '{moment.Key}': scope '{moment.Scope}' must be party, actor or offer.";
            if (moment.IsOffer && (!string.IsNullOrWhiteSpace(moment.OnSet) || !string.IsNullOrWhiteSpace(moment.While)))
            {
                yield return $"moment '{moment.Key}': an offer is a choice a script puts, so it cannot also fire on setting a value (onSet) or wait for a condition (while).";
            }
            if (!string.IsNullOrWhiteSpace(moment.While) && !definition.Conditions.Contains(moment.While, StringComparer.OrdinalIgnoreCase))
            {
                yield return $"moment '{moment.Key}': while '{moment.While}' is not a condition of the system.";
            }

            if (!moment.IsActorScoped && !string.IsNullOrWhiteSpace(moment.While)) yield return $"moment '{moment.Key}': while only applies to a moment with scope: actor.";
            if (moment.IsActorScoped && !string.IsNullOrWhiteSpace(moment.OnSet)) yield return $"moment '{moment.Key}': an actor moment is a button, so it cannot also fire on setting a value (onSet).";
            if (!string.IsNullOrWhiteSpace(moment.OnSet) && !inputs.Contains(moment.OnSet))
            {
                yield return $"moment '{moment.Key}': onSet '{moment.OnSet}' is not an input value of any sheet kind.";
            }
        }
    }

    /// <summary>The problems with the system's <c>damageLocations</c>: a location with no key, or two with one key.</summary>
    private static IEnumerable<string> ValidateDamageLocations(SystemDefinition definition)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in definition.DamageLocations)
        {
            if (string.IsNullOrWhiteSpace(location.Key)) yield return "every damage location needs a key.";
            else if (!keys.Add(location.Key)) yield return $"damage location '{location.Key}' is defined twice.";
        }
    }

    /// <summary>The problems with the system's <c>rollSpends</c>: a key that is unique, a <c>spend</c> naming a numeric track of a sheet kind (a slot track cannot be
    /// spent from) and a whole amount of at least 1 (or <c>ask</c>, when it adds), and a <c>keep</c> of <c>new</c> or <c>higher</c>.</summary>
    private static IEnumerable<string> ValidateRollSpends(SystemDefinition definition)
    {
        var numeric = definition.SheetKinds.SelectMany(k => k.Tracks)
            .Where(t => !string.Equals(t.Display, "slots", StringComparison.OrdinalIgnoreCase) && t.Holds == null).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var all = definition.SheetKinds.SelectMany(k => k.Tracks).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spend in definition.RollSpends)
        {
            if (string.IsNullOrWhiteSpace(spend.Key))
            {
                yield return "every roll spend needs a key.";
                continue;
            }

            var where = $"rollSpends ({spend.Key})";
            if (!keys.Add(spend.Key)) yield return $"{where}: the key is used twice.";
            if (spend.Spend == null || string.IsNullOrWhiteSpace(spend.Spend.Track))
            {
                yield return $"{where}: a roll spend needs a spend with the track it takes from.";
            }
            else if (!all.Contains(spend.Spend.Track))
            {
                yield return $"{where}: spend.track '{spend.Spend.Track}' is not a track of any sheet kind of the system.";
            }
            else if (!numeric.Contains(spend.Spend.Track))
            {
                yield return $"{where}: spend.track '{spend.Spend.Track}' is a slot track; a roll spend takes from a numeric track.";
            }

            if (spend.Spend is { Amount: < 1 }) yield return $"{where}: spend.by must be a whole number of at least 1, or ask.";
            if (spend.Spend is { Asks: true } && !spend.Adds) yield return $"{where}: spend.by is ask only with add: spent.";
            if (spend.Adds && !string.Equals(spend.Add, "spent", StringComparison.OrdinalIgnoreCase)) yield return $"{where}: add '{spend.Add}' must be spent.";
            if (!string.Equals(spend.Keep, "new", StringComparison.OrdinalIgnoreCase) && !spend.KeepsHigher) yield return $"{where}: keep '{spend.Keep}' must be new or higher.";
        }
    }

    /// <summary>The problems with <c>campaignConditions</c> on a content type (docs/CAMPAIGN_CONDITIONS_DESIGN.md, 3.1): at most one type has it, it is neither an actor
    /// blueprint nor a hazard, and none of its fields is named for a key the entry reserves (<c>modifiers</c>, <c>value</c>, <c>implies</c>, <c>ends</c>).</summary>
    private static IEnumerable<string> ValidateCampaignConditionType(SystemDefinition definition)
    {
        var types = definition.EntityTypes.Where(t => t.CampaignConditions).ToList();
        if (types.Count > 1)
        {
            yield return $"entity types {string.Join(", ", types.Select(t => $"'{t.Type}'"))} all have campaignConditions; only one type can be the campaign's conditions.";
        }

        foreach (var type in types)
        {
            if (type.ActorBlueprint) yield return $"entity type '{type.Type}' is both an actorBlueprint and has campaignConditions; a creature is not a condition.";
            if (type.Hazard != null) yield return $"entity type '{type.Type}' is both a hazard and has campaignConditions; a hazard is not a condition.";
            foreach (var field in type.Fields.Where(f => CampaignConditions.ReservedKeys.Contains(f.Key, StringComparer.Ordinal)))
            {
                yield return $"entity type '{type.Type}' has campaignConditions, so its entries keep '{field.Key}' for the condition itself; call the field something else.";
            }
        }
    }

    /// <summary>The problems with the hazard types and <c>hazards.scaling</c>: every part names a field of the type (a number part a Number
    /// field, <c>complex</c> a Boolean, the row lists Collections), <c>rank</c> only where skills have ranks, a type is not a hazard and an
    /// actor blueprint at once, and each scaling row has a whole-number level and names fields of a hazard type.</summary>
    private static readonly string[] KnownOnSave = ["half", "none"];

    private static IEnumerable<string> ValidateHazards(SystemDefinition definition)
    {
        var hazardTypes = definition.EntityTypes.Where(t => t.Hazard != null && !string.IsNullOrWhiteSpace(t.Type)).ToList();

        foreach (var type in hazardTypes)
        {
            var hazard = type.Hazard!;
            var where = $"entity type '{type.Type}' hazard";
            if (type.ActorBlueprint)
            {
                yield return $"entity type '{type.Type}' is both an actorBlueprint and a hazard; a complex hazard is registered by its 'complex' field instead.";
            }

            IEnumerable<string> Part(string part, string? field, params FieldType[] allowed)
            {
                if (string.IsNullOrWhiteSpace(field)) yield break;
                // Ordinal: an entry's property is read by this exact key, so a field that differs in case would never be found.
                var declared = type.Fields.FirstOrDefault(f => string.Equals(f.Key, field, StringComparison.Ordinal));
                if (declared == null)
                {
                    var near = type.Fields.FirstOrDefault(f => string.Equals(f.Key, field, StringComparison.OrdinalIgnoreCase));
                    yield return near != null
                        ? $"{where}.{part} names field '{field}', which '{type.Type}' does not declare; did you mean '{near.Key}'?"
                        : $"{where}.{part} names field '{field}', which '{type.Type}' does not declare.";
                }
                else if (allowed.Length > 0 && !allowed.Contains(declared.Type))
                {
                    yield return $"{where}.{part} names field '{field}', which is {declared.Type}; it must be {string.Join(" or ", allowed)}.";
                }
            }

            FieldType[] text = [FieldType.Text, FieldType.LongText, FieldType.Dropdown];
            FieldType[] number = [FieldType.Number];

            var parts = new List<IEnumerable<string>>
            {
                Part("trigger", hazard.Trigger, text),
                Part("duration", hazard.Duration, text),
                Part("initiative", hazard.Initiative, number),
                Part("reset", hazard.Reset, text),
                Part("severity", hazard.Severity, text),
                Part("level", hazard.Level, FieldType.Number, FieldType.Text),
                Part("complex", hazard.Complex, FieldType.Boolean),
                Part("routine", hazard.Routine, FieldType.Collection),
                Part("higherLevels", hazard.HigherLevels, FieldType.Collection),
                Part("methods", hazard.Methods, FieldType.Collection)
            };
            if (hazard.Notice is { } notice)
            {
                parts.Add(Part("notice.routes", notice.Routes, FieldType.Collection));
            }

            if (hazard.Disable is { } disable)
            {
                parts.Add(Part("disable.routes", disable.Routes, FieldType.Collection));
            }

            if (hazard.Effect is { } effect)
            {
                parts.Add(Part("effect.attack", effect.Attack, number));
                parts.Add(Part("effect.save", effect.Save, text));
                parts.Add(Part("effect.saveDc", effect.SaveDc, number));
                parts.Add(Part("effect.onSave", effect.OnSave, text));
                parts.Add(Part("effect.damage", effect.Damage, FieldType.Collection));
                parts.Add(Part("effect.conditions", effect.Conditions, FieldType.Collection));
                parts.Add(Part("effect.area", effect.Area, text));
                parts.Add(Part("effect.text", effect.Text, text));
            }

            if (hazard.Durability is { } durability)
            {
                parts.Add(Part("durability.armorClass", durability.ArmorClass, number));
                parts.Add(Part("durability.hardness", durability.Hardness, number));
                parts.Add(Part("durability.hitPoints", durability.HitPoints, number));
                parts.Add(Part("durability.brokenThreshold", durability.BrokenThreshold, number));
                parts.Add(Part("durability.damageThreshold", durability.DamageThreshold, number));
                parts.Add(Part("durability.immunities", durability.Immunities, FieldType.TagList));
            }

            foreach (var error in parts.SelectMany(p => p)) yield return error;

            if (hazard.Notice is { Passive: true } && string.IsNullOrWhiteSpace(hazard.Notice.Routes))
            {
                yield return $"{where}.notice.passive needs notice.routes: a passive score is the passive of a route's check.";
            }

            // A dropdown's options must be values the engine knows how to apply to damage.
            if (!string.IsNullOrWhiteSpace(hazard.Effect?.OnSave)
                && type.Fields.FirstOrDefault(f => string.Equals(f.Key, hazard.Effect.OnSave, StringComparison.Ordinal)) is { Type: FieldType.Dropdown } onSave)
            {
                foreach (var option in onSave.Options ?? new List<string>())
                {
                    if (!KnownOnSave.Contains(option, StringComparer.Ordinal))
                    {
                        yield return $"{where}.effect.onSave names field '{onSave.Key}' with option '{option}'; the engine knows {string.Join(" and ", KnownOnSave)}.";
                    }
                }
            }
        }

        if (hazardTypes.Count > 1)
        {
            yield return $"entity types {string.Join(", ", hazardTypes.Select(t => $"'{t.Type}'"))} all have a hazard block; a system has one hazard type for now.";
        }

        if (definition.Hazards is not { } rules) yield break;
        if (hazardTypes.Count == 0 && rules.Scaling.Count > 0)
        {
            yield return "hazards.scaling needs an entity type with a hazard block; this system declares none.";
            yield break;
        }

        var seen = new HashSet<(int Level, string Severity)>();
        var severityField = hazardTypes.Select(t => t.Hazard?.Severity is { Length: > 0 } key ? t.Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal)) : null).FirstOrDefault(f => f != null);
        var wholeRange = new System.Text.RegularExpressions.Regex(@"^(\d+)\s*-\s*(\d+)$");
        var averageRange = new System.Text.RegularExpressions.Regex(@"^(\d+(?:\.\d+)?)\s*-\s*(\d+(?:\.\d+)?)$");
        bool Reversed(System.Text.RegularExpressions.Match range) =>
            double.Parse(range.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) > double.Parse(range.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        for (var i = 0; i < rules.Scaling.Count; i++)
        {
            var row = rules.Scaling[i];
            var at = $"hazards.scaling[{i}]";
            var level = row.FirstOrDefault(p => string.Equals(p.Key, "level", StringComparison.OrdinalIgnoreCase)).Value;
            var hasSeverity = row.Keys.Any(k => string.Equals(k, HazardNumbers.ScalingSeverityKey, StringComparison.OrdinalIgnoreCase));
            var severity = row.FirstOrDefault(p => string.Equals(p.Key, HazardNumbers.ScalingSeverityKey, StringComparison.OrdinalIgnoreCase)).Value?.Trim() ?? string.Empty;
            if (!int.TryParse(level, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number))
            {
                yield return $"{at} needs a whole-number level.";
            }
            else if (!seen.Add((number, severity.ToLowerInvariant())))
            {
                yield return severity.Length == 0 ? $"{at} repeats level {number} with no severity." : $"{at} repeats level {number} for severity {severity}";
            }

            if (hasSeverity)
            {
                if (severity.Length == 0) yield return $"{at}.severity is empty; leave it out for a row of any severity.";
                else if (severityField == null) yield return $"{at} has a severity, but no hazard type names a severity field.";
                else if (severityField.Type == FieldType.Dropdown && severityField.Options is { Count: > 0 } options && !options.Contains(severity, StringComparer.OrdinalIgnoreCase))
                {
                    yield return $"{at}.severity is '{severity}'; the field '{severityField.Key}' offers {string.Join(", ", options)}.";
                }
            }

            foreach (var (key, value) in row.Where(p => !string.Equals(p.Key, "level", StringComparison.OrdinalIgnoreCase) && !string.Equals(p.Key, HazardNumbers.ScalingSeverityKey, StringComparison.OrdinalIgnoreCase)))
            {
                var field = hazardTypes.SelectMany(t => t.Fields).FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
                var isDamage = hazardTypes.Any(t => string.Equals(t.Hazard?.Effect?.Damage, key, StringComparison.Ordinal));
                var text = value?.Trim() ?? string.Empty;
                if (field == null)
                {
                    yield return $"{at} names '{key}', which no hazard type declares as a field.";
                }
                else if (field.Type == FieldType.Collection && !isDamage)
                {
                    yield return $"{at}.{key} is a Collection; a scaling row can only give a damage field (dice of its first part), not a list of rows.";
                }
                else if (field.Type == FieldType.Number)
                {
                    if (wholeRange.Match(text) is { Success: true } range)
                    {
                        if (Reversed(range)) yield return $"{at}.{key} is '{value}'; a range runs low to high.";
                    }
                    else if (!long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
                    {
                        yield return $"{at}.{key} is '{value}'; the field is a Number, so it needs a whole number or a range of whole numbers such as 13-15.";
                    }
                }
                else if (isDamage)
                {
                    if (averageRange.Match(text) is { Success: true } range)
                    {
                        if (Reversed(range)) yield return $"{at}.{key} is '{value}'; a range runs low to high.";
                    }
                    else if (!HazardNumbers.IsDice(text))
                    {
                        yield return $"{at}.{key} is '{value}'; damage is dice such as 4d10, or a range of averages such as 14-24.";
                    }
                }
            }
        }
    }

    /// <summary>The problems with the modifiers a sheet kind writes itself: opt-ins (a whole number to spend) and a dice amount on a target a pool roll reads.
    /// A condition's effects are read by <see cref="ConditionEffectChecks.Modifiers"/>.</summary>
    private static IEnumerable<string> ValidateModifiers(SystemDefinition definition)
    {
        foreach (var kind in definition.SheetKinds)
        {
            for (var i = 0; i < kind.Modifiers.Count; i++)
            {
                var m = kind.Modifiers[i];
                foreach (var error in Rules.OptInChecks.Problems(definition, $"sheetKinds.{kind.Kind}.modifiers[{i}]", m.Target, m.Amount, m.OptIn, inCondition: false)) yield return error;
            }
        }
    }

    /// <summary>With <c>vitals.exhaustion</c>, the effect of the exhaustion condition gets its <c>value</c> from it (its key, <c>maxLevel</c> as
    /// the maximum), so the level is declared once; a <c>decrease</c> the file wrote there is kept. An entry that is not there gets nothing.</summary>
    private static void FoldExhaustionValue(SystemDefinition definition)
    {
        if (ConditionEffectChecks.ExhaustionEffect(definition) is not { } found || definition.Vitals?.Exhaustion is not { } exhaustion) return;
        found.Effect.Value = new ConditionValueDefinition
        {
            Key = exhaustion.Key,
            Max = exhaustion.MaxLevel.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Decrease = found.Effect.Value?.Decrease,
            FromVitals = true
        };
    }

    /// <summary>A <c>sheetRules.lists</c> list is also a list in a sheet kind's formulas (<c>count(focusSpells, s => true)</c>), so its key may not be a value, a list
    /// or a keyed list of a kind: a formula could not tell which one it meant.</summary>
    private static IEnumerable<string> ValidateSheetRuleListNames(SystemDefinition definition)
    {
        var listKeys = (definition.SheetRules?.Lists ?? new List<ListRule>()).Select(l => l.Key).ToList();
        if (listKeys.Count == 0) yield break;
        foreach (var kind in definition.SheetKinds)
        {
            foreach (var key in listKeys)
            {
                if (kind.Values.Any(v => string.Equals(v.Key, key, StringComparison.Ordinal)))
                {
                    yield return $"sheetRules.lists '{key}' has the same name as a value of sheetKinds.{kind.Kind}; a formula could not tell which it means, so call one of them something else.";
                }

                if (kind.Tracks.Any(t => string.Equals(t.Key, key, StringComparison.Ordinal)))
                {
                    yield return $"sheetRules.lists '{key}' has the same name as a track of sheetKinds.{kind.Kind}; a formula could not tell which it means, so call one of them something else.";
                }

                if (kind.Lists.Any(l => string.Equals(l.Key, key, StringComparison.Ordinal)) || kind.KeyedLists.Any(l => string.Equals(l.Key, key, StringComparison.Ordinal)))
                {
                    yield return $"sheetRules.lists '{key}' has the same name as a list of sheetKinds.{kind.Kind}; a formula could not tell which it means, so call one of them something else.";
                }
            }
        }
    }

    /// <summary>The problems with the feature sources of the system's sheet kinds: only <c>list</c> sources, of a list the kind has and
    /// that holds entries; no <c>field</c> or <c>byField</c>; a <c>choose</c> needs a <c>property</c> of rows; and a list that is a source
    /// may not also have <c>modifiersFrom</c> (its modifiers would count twice).</summary>
    private static IEnumerable<string> ValidateKindFeatures(SystemDefinition definition)
    {
        foreach (var kind in definition.SheetKinds.Where(k => k.Features.Count > 0))
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in kind.Features)
            {
                var where = $"sheetKinds.{kind.Kind}.features ({(source.Link != null ? $"link {source.Link}/" : string.Empty)}{source.List ?? source.Field})";
                if (source.Field != null) yield return $"{where}: a sheet kind has no reference fields, so a source names a list, not a field.";
                if (source.ByField != null) yield return $"{where}: byField is not read on a sheet kind (a source may read only what the sheet stores, not a worked-out value).";
                if (source.Link != null)
                {
                    foreach (var error in ValidateLinkSource(definition, kind, source, where)) yield return error;
                    continue;
                }

                var list = source.List == null ? null : kind.Lists.FirstOrDefault(l => l.Key == source.List);
                if (source.List == null)
                {
                    if (source.Field == null) yield return $"{where}: a source needs a list.";
                    continue;
                }

                if (list == null)
                {
                    yield return $"{where}: '{source.List}' is not one of the kind's lists.";
                    continue;
                }

                if (list.Type == null) yield return $"{where}: the list '{list.Key}' holds plain records, not entries, so it carries no features.";
                if (list.ModifiersFrom != null) yield return $"{where}: the list '{list.Key}' also has modifiersFrom, so its modifiers would count twice. Use one or the other.";
                if (source.Choose == null) continue;
                if (source.Property == null) yield return $"{where}: choose picks one of an entry's rows, so the source needs a property that holds rows.";
                foreach (var error in CheckRowChoose(definition, source.Choose, where)) yield return error;
                var scope = source.Entries.Count == 0 ? new[] { "*" } : source.Entries.ToArray();
                if (scope.Any(entry => !seen.Add($"{source.List}/{entry}/{source.Choose.Id}")))
                {
                    yield return $"{where}: the choice id '{source.Choose.Id}' is used twice for the same entry.";
                }
            }
        }
    }

    /// <summary>The problems with a feature source that reads a link (<c>link: crew</c>): the link must be one of the kind's, the source needs a
    /// <c>property</c> (the entry property holding the one grant map the linking sheet gets), and its <c>list</c> must be a list of entries on the
    /// <b>linked</b> kind. A <c>choose</c> is not read here: a grant map's own <c>options</c> and <c>choose</c> do that.</summary>
    private static IEnumerable<string> ValidateLinkSource(SystemDefinition definition, SheetKindDefinition kind, FeatureSource source, string where)
    {
        var link = kind.Links.FirstOrDefault(l => l.Key == source.Link);
        if (link == null)
        {
            yield return $"{where}: '{source.Link}' is not one of the kind's links.";
            yield break;
        }

        if (string.IsNullOrWhiteSpace(source.Property)) yield return $"{where}: a link source needs a property, the entry property that holds the grants the linked entry gives.";
        if (source.Choose != null) yield return $"{where}: choose is not read on a link source; give the grant map its own options and choose.";
        if (source.List == null)
        {
            yield return $"{where}: a link source needs the list of the linked kind it reads.";
            yield break;
        }

        // An unknown linked kind is reported with the link itself.
        if (definition.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, link.Kind, StringComparison.OrdinalIgnoreCase)) is not { } linkedKind) yield break;
        var list = linkedKind.Lists.FirstOrDefault(l => l.Key == source.List);
        if (list == null) yield return $"{where}: '{source.List}' is not one of the lists of '{linkedKind.Kind}', the kind the link '{link.Key}' points to.";
        else if (list.Type == null) yield return $"{where}: the list '{list.Key}' of '{linkedKind.Kind}' holds plain records, not entries, so it carries no features.";
    }

    private static readonly System.Text.RegularExpressions.Regex LinkCall =
        new(@"\blink\s*\(\s*(?:'(?<key>[^']*)'|""(?<key>[^""]*)"")(?:\s*,\s*(?:'(?<name>[^']*)'|""(?<name>[^""]*)""))?", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Whether <c>link(..., 'name')</c> can read <paramref name="name"/> off a sheet of <paramref name="linked"/>: a name the kind declares (a value, a track and its
    /// <c>_Max</c>, a list, a keyed list), a name the system declares for any sheet (an attribute, an actor field, a resource, a valued condition), or, when the
    /// system's <c>sheetRules</c> apply to the kind, one the rule engine works out or stores (a derived or published value, <c>skills.*</c>, <c>saves.*</c>, the
    /// hit point and armor class keys, a slot pool, a list). Only the part before the first dot is checked. A sheet can hold any other stored key, so a
    /// name from none of these is a typo or a stale name, which would read as 0 for ever.</summary>
    private static bool LinkNameKnown(SystemDefinition definition, SheetKindDefinition linked, string name)
    {
        var root = name.Split('.')[0];
        if (root.Length == 0) return false;
        bool Is(string key) => string.Equals(key, root, StringComparison.Ordinal);
        bool Templated(string key) => key.IndexOf('{') is var brace and > 0 ? root.StartsWith(key[..brace], StringComparison.Ordinal) : Is(key);
        if (linked.Values.Any(v => Is(v.Key)) || linked.Lists.Any(l => Is(l.Key)) || linked.KeyedLists.Any(l => Is(l.Key))) return true;
        if (linked.Tracks.Any(t => Templated(t.Key) || Templated(t.Key + "_Max"))) return true;
        if (definition.Attributes.Any(a => Is(a.Key)) || definition.ActorFields.Any(f => Is(f.Key)) || definition.Resources.Any(r => Is(r.Key) || Is(r.MaxKey ?? string.Empty))) return true;
        if (Codex.Rules.SheetConditions.Valued(definition).Any(c => Is(c.Key))) return true;
        if (definition.FieldRoles.Level is { } level && Is(level)) return true;
        if (!Codex.Rules.SheetRuleEngine.AppliesTo(definition, linked) || definition.SheetRules is not { } rules) return false;
        if (Is("skills") || Is("saves")) return rules.Skills != null;
        return Codex.Rules.SheetRuleEngine.WorksOut(definition, name)
            || (rules.HitPoints is { } hp && (Is(hp.Key) || Is(hp.CurrentKey))) || (rules.ArmorClass is { } ac && Is(ac.Key))
            || rules.SlotPools.Any(p => p.Owns(root)) || rules.Lists.Any(l => Is(l.Key)) || (rules.Inventory is { } inventory && Is(inventory.Key));
    }

    /// <summary>The problems with a pick list's <c>changesOn</c>: each names a moment of the table, as a row choice's does.</summary>
    private static IEnumerable<string> ValidateListMoments(SystemDefinition definition)
    {
        var moments = Codex.Rules.SystemMoments.ChangeMoments(definition);
        foreach (var kind in definition.SheetKinds)
        {
            foreach (var list in kind.Lists)
            {
                // The sheet keeps `changes_on__{listKey}` for a list beside those of row choices, whose keys start with `choice__`: no list may take that form.
                if (list.Key.StartsWith(Codex.Rules.SheetRuleEngine.ChoicePrefix, StringComparison.Ordinal))
                {
                    yield return $"sheetKinds.{kind.Kind}.lists.{list.Key}: a list key cannot start with '{Codex.Rules.SheetRuleEngine.ChoicePrefix}' (row choices are stored under that).";
                }

                foreach (var moment in list.ChangesOn.Where(m => !moments.Contains(m, StringComparer.OrdinalIgnoreCase)))
                {
                    yield return $"sheetKinds.{kind.Kind}.lists.{list.Key}: changesOn '{moment}' is not one of the system's moments (a rest, one it declares, initiative or dawn).";
                }
            }
        }
    }

    /// <summary>The problems with the links a system's sheet kinds declare: each needs a key (unique in its kind) and the kind of a sheet the system
    /// has; and a <c>link('key', ...)</c> in a formula of the kind must name one of the kind's links (a roll's, one of any kind's).</summary>
    private static IEnumerable<string> ValidateKindLinks(SystemDefinition definition)
    {
        var all = definition.SheetKinds.SelectMany(k => k.Links.Select(l => l.Key)).ToHashSet(StringComparer.Ordinal);
        foreach (var kind in definition.SheetKinds)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var link in kind.Links)
            {
                var where = $"sheetKinds.{kind.Kind}.links ({link.Key})";
                if (string.IsNullOrWhiteSpace(link.Key)) yield return $"sheetKinds.{kind.Kind}.links: a link needs a key.";
                else if (!keys.Add(link.Key)) yield return $"{where}: the key is used twice.";
                if (string.IsNullOrWhiteSpace(link.Kind)) yield return $"{where}: a link needs the kind of sheet it points to.";
                else if (!definition.SheetKinds.Any(k => string.Equals(k.Kind, link.Kind, StringComparison.OrdinalIgnoreCase))) yield return $"{where}: '{link.Kind}' is not one of the system's sheet kinds.";
            }

            var borrowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var borrow in kind.Borrows)
            {
                var where = $"sheetKinds.{kind.Kind}.borrows ({borrow.Pool})";
                if (string.IsNullOrWhiteSpace(borrow.Pool) || string.IsNullOrWhiteSpace(borrow.Link))
                {
                    yield return $"sheetKinds.{kind.Kind}.borrows: a borrow needs a pool and a link.";
                    continue;
                }

                if (!borrowed.Add(borrow.Pool)) yield return $"{where}: the pool is borrowed twice.";
                if (kind.Tracks.Any(t => t.Key == borrow.Pool)) yield return $"{where}: the kind has a track of its own by that name, so it borrows nothing.";
                if (kind.Links.FirstOrDefault(l => l.Key == borrow.Link) is not { } through) yield return $"{where}: '{borrow.Link}' is not a link of {kind.Kind}.";
                else if (definition.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, through.Kind, StringComparison.OrdinalIgnoreCase)) is { } lender && lender.Tracks.All(t => t.Key != borrow.Pool))
                {
                    yield return $"{where}: '{lender.Kind}', which the link points to, has no track called '{borrow.Pool}'.";
                }
            }

            foreach (var (at, formula) in KindFormulas(kind))
            {
                foreach (System.Text.RegularExpressions.Match call in LinkCall.Matches(formula))
                {
                    var key = call.Groups["key"].Value;
                    if (!keys.Contains(key)) yield return $"sheetKinds.{kind.Kind}.{at}: link('{key}', ...) names a link the kind does not have.";
                    else if (call.Groups["name"].Success && kind.Links.First(l => l.Key == key) is { } link
                             && definition.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, link.Kind, StringComparison.OrdinalIgnoreCase)) is { } linkedKind
                             && !LinkNameKnown(definition, linkedKind, call.Groups["name"].Value))
                    {
                        yield return $"sheetKinds.{kind.Kind}.{at}: link('{key}', '{call.Groups["name"].Value}') names nothing that '{linkedKind.Kind}' or the rules have, so it would always read 0.";
                    }
                }
            }
        }

        foreach (var roll in definition.Rolls)
        {
            foreach (var formula in (roll.Pool == null ? Enumerable.Empty<string>() : new[] { roll.Pool }).Concat(roll.Add))
            {
                foreach (System.Text.RegularExpressions.Match call in LinkCall.Matches(formula))
                {
                    if (!all.Contains(call.Groups["key"].Value)) yield return $"The roll \"{roll.Key}\": link('{call.Groups["key"].Value}', ...) names a link no sheet kind has.";
                }
            }
        }
    }

    /// <summary>Every formula a sheet kind writes, with where it is.</summary>
    private static IEnumerable<(string At, string Formula)> KindFormulas(SheetKindDefinition kind)
    {
        foreach (var value in kind.Values.Where(v => v.Formula != null)) yield return ($"values.{value.Key}", value.Formula!);
        foreach (var modifier in kind.Modifiers)
        {
            yield return ($"modifiers ({modifier.Target})", modifier.Amount);
            if (modifier.When != null) yield return ($"modifiers ({modifier.Target})", modifier.When);
        }

        foreach (var track in kind.Tracks)
        {
            foreach (var (name, formula) in new[] { ("max", track.Max), ("min", track.Min), ("start", track.Start), ("each", track.Each), ("overflow.by", track.Overflow?.By) })
            {
                if (formula != null) yield return ($"tracks.{track.Key}.{name}", formula);
            }

            foreach (var line in track.Thresholds.Concat(track.Bands))
            {
                foreach (var formula in new[] { line.AtOrBelow, line.Below, line.AtOrAbove, line.Above, line.Equals })
                {
                    if (formula != null) yield return ($"tracks.{track.Key}.thresholds", formula);
                }
            }
        }

        foreach (var list in kind.KeyedLists)
        {
            foreach (var (name, formula) in list.Derive) yield return ($"keyedLists.{list.Key}.derive.{name}", formula);
            foreach (var rule in list.Rules) yield return ($"keyedLists.{list.Key}.rules", rule.Check);
        }

        foreach (var list in kind.Lists)
        {
            foreach (var rule in list.Rules) yield return ($"lists.{list.Key}.rules", rule.Check);
            if (list.ModifiersFrom?.When != null) yield return ($"lists.{list.Key}.modifiersFrom", list.ModifiersFrom.When);
        }

        foreach (var step in kind.Creation)
        {
            foreach (var ask in step.Asks) yield return ($"creation.{step.Section}.asks", ask.Left);
        }
    }

    /// <summary>The open skills (<c>sheetRules.skills.open</c>), the background's feat and <c>sheetRules.progression</c>.</summary>
    private static IEnumerable<string> OpenSkillAndProgressionProblems(SystemDefinition definition, SheetRules rules)
    {
        var listKeys = rules.Lists.Select(l => l.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (rules.Skills is { } skills)
        {
            var backgroundType = definition.ActorFields.FirstOrDefault(f => f.Key == skills.BackgroundField)?.TargetEntityType;
            foreach (var open in skills.Open)
            {
                if (string.IsNullOrWhiteSpace(open.Key) || open.Key.Contains(SkillRules.OpenSeparator) || open.Key.Any(char.IsWhiteSpace))
                {
                    yield return "every sheetRules.skills.open entry needs a key with no colon or space.";
                    continue;
                }

                if (skills.List.Any(s => s.Key.Equals(open.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    yield return $"sheetRules.skills.open '{open.Key}' is also a skill of the fixed list.";
                }

                if (string.IsNullOrWhiteSpace(open.Label))
                {
                    yield return $"sheetRules.skills.open '{open.Key}' needs a label.";
                }

                if (RequiredAttributeError(definition, $"sheetRules.skills.open '{open.Key}' attribute", open.Attribute) is { } attributeError) yield return attributeError;

                if (open.Format != null && !open.Format.Contains("{0}", StringComparison.Ordinal))
                {
                    yield return $"sheetRules.skills.open '{open.Key}' format must hold {{0}}, where the subject goes.";
                }
            }

            foreach (var duplicate in Duplicates(skills.Open.Select(o => o.Key)))
            {
                yield return $"sheetRules.skills.open key '{duplicate}' is declared more than once.";
            }

            if (skills.BackgroundFeat is { } feat)
            {
                if (string.IsNullOrWhiteSpace(feat.Property)) yield return "sheetRules.skills.backgroundFeat needs a property.";
                if (!listKeys.Contains(feat.List ?? string.Empty)) yield return $"sheetRules.skills.backgroundFeat list '{feat.List}' is not one of sheetRules.lists.";
                // A value `a|b` is decided by the background's skill pick: without sheetRules.skills.backgroundChoices it stays undecided (and is warned about); single ids need nothing.
                if (PropertyError(definition, backgroundType, feat.Property, "sheetRules.skills.backgroundFeat property") is { } featProperty) yield return featProperty;
            }

            foreach (var open in skills.Open.Where(o => !string.IsNullOrWhiteSpace(o.BackgroundProperty)))
            {
                if (PropertyError(definition, backgroundType, open.BackgroundProperty!,$"sheetRules.skills.open '{open.Key}' backgroundProperty") is { } openProperty) yield return openProperty;
            }
        }

        if (rules.Progression is not { } progression) yield break;
        var skillRules = rules.Skills;
        if (skillRules == null && (progression.RankGates.Count > 0 || progression.Slots.Any(s => s.SkillIncreases)))
        {
            yield return "sheetRules.progression's skill increases and rank gates read the skills, so sheetRules.skills is required.";
        }

        foreach (var slotList in progression.Slots.Where(s => s.List != null).Select(s => rules.Lists.FirstOrDefault(l => l.Key == s.List)).OfType<ListRule>().Select(l => l.TargetEntityType).Distinct())
        {
            if (PropertyError(definition, slotList, progression.EntryLevelProperty, "sheetRules.progression.entryLevelProperty") is { } levelProperty) yield return levelProperty;
            if (progression.PrerequisitesProperty != null && PropertyError(definition, slotList, progression.PrerequisitesProperty, "sheetRules.progression.prerequisitesProperty") is { } prerequisiteProperty) yield return prerequisiteProperty;
        }

        var referenceFields = definition.ActorFields.Where(f => f.Type == FieldType.EntityReference).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        if (!referenceFields.Contains(progression.ClassField)) yield return $"sheetRules.progression.classField '{progression.ClassField}' is not an EntityReference actor field.";
        if (!definition.ActorFields.Any(f => f.Key == progression.LevelField && f.Type == FieldType.Number))
        {
            yield return $"sheetRules.progression.levelField '{progression.LevelField}' is not a Number actor field.";
        }

        foreach (var duplicate in Duplicates(progression.Slots.Select(s => s.Key)))
        {
            yield return $"sheetRules.progression.slots key '{duplicate}' is declared more than once.";
        }

        foreach (var slot in progression.Slots)
        {
            var where = $"sheetRules.progression.slots '{slot.Key}'";
            if (string.IsNullOrWhiteSpace(slot.Key) || string.IsNullOrWhiteSpace(slot.Label)) yield return "every sheetRules.progression.slots entry needs a key and a label.";
            if ((slot.List == null) == !slot.SkillIncreases) yield return $"{where} counts either a list or skill increases, not both and not neither.";
            if (slot.List != null && !listKeys.Contains(slot.List)) yield return $"{where} list '{slot.List}' is not one of sheetRules.lists.";
            foreach (var also in slot.AlsoLists.Where(a => !listKeys.Contains(a))) yield return $"{where} alsoLists '{also}' is not one of sheetRules.lists.";
            if (slot.SkillIncreases && slot.AlsoLists.Count > 0) yield return $"{where}: alsoLists is for a list slot.";
            if (slot.FirstLevel != null && !slot.SkillIncreases) yield return $"{where}: firstLevel is for skill increases.";
            if (slot.FirstLevel is { } first)
            {
                if (string.IsNullOrWhiteSpace(first.Property)) yield return $"{where}: firstLevel needs a property.";
                if (RequiredAttributeError(definition, $"{where} firstLevel.attribute", first.Attribute) is { } firstError) yield return firstError;
            }

            if (slot.ExtraFrom.Count > 0 && slot.List == null) yield return $"{where}: extraFrom is for a list slot.";
            foreach (var source in slot.ExtraFrom)
            {
                if ((source.Field == null) == (source.List == null)) yield return $"{where} extraFrom names either a field or a list, not both and not neither.";
                if (source.Field != null && !definition.ActorFields.Any(f => f.Key == source.Field && f.Type == FieldType.EntityReference)) yield return $"{where} extraFrom field '{source.Field}' is not an EntityReference actor field.";
                if (source.List != null && !listKeys.Contains(source.List)) yield return $"{where} extraFrom list '{source.List}' is not one of sheetRules.lists.";
                if (source.Entries.Count == 0) yield return $"{where} extraFrom needs the ids of the entries that give a slot.";
            }

            if (slot.FirstLevel is { PlusBySubclass.Count: > 0 } && (progression.SubclassField == null || !referenceFields.Contains(progression.SubclassField)))
            {
                yield return $"{where}: firstLevel.plusBySubclass needs sheetRules.progression.subclassField, an EntityReference actor field.";
            }

            foreach (var (name, levels) in new[] { ("levels", (SlotLevels)slot) }.Concat(slot.Overrides.Select(o => ($"overrides.{o.Key}", o.Value))))
            {
                if (levels.Every is <= 0 || (levels.Every != null && levels.From == null) || (levels.From != null && levels.Every == null))
                {
                    yield return $"{where} {name}: from and every go together, and every must be above 0.";
                }

                if (levels.At.Count == 0 && levels.From == null) yield return $"{where} {name} names no level (at, or from with every).";
                if (levels.At.Any(l => l < 1)) yield return $"{where} {name}: levels start at 1.";
            }
        }

        foreach (var gate in progression.RankGates)
        {
            if (skillRules != null && !skillRules.SkillRanks().Any(r => r.Key.Equals(gate.Rank, StringComparison.OrdinalIgnoreCase))) yield return $"sheetRules.progression.rankGates rank '{gate.Rank}' is not a rank of the skills.";
            if (gate.Level < 1) yield return $"sheetRules.progression.rankGates '{gate.Rank}' level must be 1 or more.";
        }
    }

    /// <summary>An error when the entity type <paramref name="entityType"/> exists and declares no field named <paramref name="property"/>; null when it does, or when the type is not known (another check says so).</summary>
    private static string? PropertyError(SystemDefinition definition, string? entityType, string property, string what) =>
        entityType != null && definition.EntityTypes.FirstOrDefault(t => t.Type == entityType) is { } type && !type.Fields.Any(f => f.Key == property)
            ? $"{what} '{property}' is not a field of the '{entityType}' entity type."
            : null;

    private static IEnumerable<string> ValidateFeatureSources(SystemDefinition definition, SheetRules rules)
    {
        foreach (var source in rules.Features.Where(s => s.Link != null))
        {
            yield return $"sheetRules.features ({source.Link}/{source.List}): link is read on a sheet kind's features only.";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in rules.Features.Where(s => s.Choose != null))
        {
            var where = $"sheetRules.features ({source.Field ?? source.List})";
            if (source.Property == null || source.Field == null)
            {
                yield return $"{where}: choose picks one of an entry's rows, so the source needs a field and a property that holds rows.";
            }

            else if (definition.ActorFields.FirstOrDefault(f => f.Key == source.Field)?.TargetEntityType is { } targetType
                && definition.FindType(targetType) is { } entityType
                && entityType.Fields.FirstOrDefault(f => f.Key == source.Property)?.Type != FieldType.Collection)
            {
                yield return $"{where}: choose needs a property that is a Collection of rows, and '{source.Property}' of '{targetType}' is not.";
            }

            foreach (var error in CheckRowChoose(definition, source.Choose!, where)) yield return error;

            // Two picks of one entry that share an id would share their picks. A source with no entries list reaches every entry of the field.
            var scope = source.Entries.Count == 0 ? new[] { "*" } : source.Entries.ToArray();
            foreach (var entry in scope)
            {
                if (!seen.Add($"{source.Field}/{entry}/{source.Choose!.Id}"))
                {
                    yield return $"{where}: the choice id '{source.Choose.Id}' is used twice for the same entry.";
                    break;
                }
            }
        }
    }

    /// <summary>The setting goes into every prompt that writes content, so it is kept short: a brief, not a setting book.</summary>
    public const int SettingTextMax = 1200, SettingItemMax = 160, SettingItemsMax = 20;

    /// <summary>What the system leaves unsaid about its world, as one load problem; null when it says enough. Not an error: a system written before this
    /// was asked for still loads, and the AI features then go by the campaign's own words.</summary>
    public static string? SettingProblem(SystemDefinition definition)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(definition.Setting?.Summary)) missing.Add("summary");
        if (definition.Setting?.Enemies.Any(e => !string.IsNullOrWhiteSpace(e)) != true) missing.Add("enemies");
        return missing.Count == 0 ? null
            : $"does not describe its world (missing: {string.Join(" and ", missing.Select(m => "setting." + m))}), so the AI features can only guess its genre and its enemies from the campaign's own description.";
    }

    private static IEnumerable<string> ValidateSetting(SystemSetting setting)
    {
        foreach (var (name, text) in new[] { ("summary", setting.Summary), ("technology", setting.Technology), ("supernatural", setting.Supernatural), ("notes", setting.Notes) })
        {
            if (text is { Length: > SettingTextMax }) yield return $"setting.{name} is {text.Length} characters; keep it to {SettingTextMax}.";
        }

        foreach (var (name, items) in new[] { ("genres", setting.Genres), ("tone", setting.Tone), ("themes", setting.Themes), ("factions", setting.Factions), ("places", setting.Places), ("enemies", setting.Enemies), ("play", setting.Play), ("avoid", setting.Avoid) })
        {
            if (items.Count > SettingItemsMax) yield return $"setting.{name} has {items.Count} items; keep it to {SettingItemsMax}.";
            foreach (var item in items.Where(i => i is { Length: > SettingItemMax }))
            {
                yield return $"setting.{name}: an item is {item.Length} characters; keep each to {SettingItemMax}.";
            }
        }
    }

    private static string? RequiredAttributeError(SystemDefinition definition, string path, string key) =>
        string.IsNullOrWhiteSpace(key) ? $"{path} is required (one of the system's attribute keys)."
        : definition.Attributes.Any(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ? null
        : $"{path} '{key}' is not one of the system's attributes.";

    internal static IEnumerable<string> Duplicates(IEnumerable<string> keys) =>
        keys.Where(k => !string.IsNullOrWhiteSpace(k))
            .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

    /// <summary>The problems with a field's <c>columns</c>: only a Collection has rows, and each column is a field with a key of its own.</summary>
    private static IEnumerable<string> ValidateColumns(FieldDefinition field, string owner)
    {
        if (field.Columns is not { Count: > 0 } columns) yield break;
        if (field.Type != FieldType.Collection) yield return $"field '{field.Key}' on {owner} has columns, which only a Collection field can have.";
        if (columns.Any(c => string.IsNullOrWhiteSpace(c.Key))) yield return $"field '{field.Key}' on {owner} has a column without a key.";
        foreach (var duplicate in Duplicates(columns.Select(c => c.Key))) yield return $"field '{field.Key}' on {owner} declares column '{duplicate}' more than once.";
        foreach (var error in columns.SelectMany(c => ValidateValueLabels(c, $"{owner}, column of '{field.Key}'").Concat(ValidateColumns(c, $"{owner}, column of '{field.Key}'")))) yield return error;
    }

    /// <summary>The problems with a field's <c>valueLabels</c>: only a Number or Dropdown names values, each key must read as the field's own kind of
    /// value, and each needs a label.</summary>
    private static IEnumerable<string> ValidateValueLabels(FieldDefinition field, string owner)
    {
        if (field.ValueLabels is not { Count: > 0 } labels) yield break;
        if (field.Type is not (FieldType.Number or FieldType.Dropdown))
        {
            yield return $"field '{field.Key}' on {owner} has valueLabels, which only a Number or Dropdown field can have.";
            yield break;
        }

        foreach (var (key, label) in labels)
        {
            if (field.Type == FieldType.Number
                && !double.TryParse(key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                yield return $"field '{field.Key}' on {owner} names the value '{key}' in valueLabels, which is not a number.";
            }

            if (field.Type == FieldType.Dropdown && field.Options is { Count: > 0 } options
                && !options.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                yield return $"field '{field.Key}' on {owner} names the value '{key}' in valueLabels, which is not one of its options.";
            }

            if (label == null || string.IsNullOrWhiteSpace(label.Label))
            {
                yield return $"field '{field.Key}' on {owner} names the value '{key}' in valueLabels without a label.";
            }
        }
    }
}

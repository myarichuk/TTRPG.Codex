using Codex.Plugin.Abstractions;

namespace Codex.Rules;

/// <summary>
/// The sections a sheet is laid out in (overhaul section 3, "Layout"). A sheet kind's declared layout; for a kind with none, the
/// generic one, which shows every value, track, list and keyed list in turn; for a system without sheet kinds, its own
/// <see cref="SystemDefinition.Layout"/> or else the built-in widgets in the order the sheet has always had them.
/// </summary>
public static class SheetLayout
{
    /// <summary>Widgets any system may use, bound to its own keys.</summary>
    public static readonly IReadOnlySet<string> GenericWidgets =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "values", "track", "list", "table", "roll", "text", "modifiers", "moments", "link", "members" };

    /// <summary>The widgets the host builds in, and what each reads: 5e's panels, which read <see cref="SheetRules"/>.</summary>
    public static readonly IReadOnlyDictionary<string, string> BuiltinWidgets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["attributes"] = "attributes",
        ["skills"] = "sheetRules.skills",
        ["fields"] = "actorFields",
        ["classes"] = "sheetRules.multiclass",
        ["library"] = "actorFields",
        ["picks"] = "sheetRules.lists",
        ["inventory"] = "sheetRules.inventory",
        ["hit-points"] = "primaryResource",
        ["armor-class"] = "sheetRules.armorClass",
        ["slots"] = "sheetRules.slotPools",
        ["actions"] = "sheetRules.actions",
        ["features"] = "features",
        ["level-up"] = "fieldRoles.level",
        ["entry"] = "actorFields",
        ["entry-text"] = "actorFields",
        ["choices"] = "sheetRules.features",
        ["history"] = "the character's history"
    };

    /// <summary>The <c>key</c> of the members widget the generic layout adds. It marks that widget as the host's: the sheet gives it its own heading and shows
    /// nothing at all while nothing links to the sheet. A members widget a system declares has no key and is drawn as it always was.</summary>
    public const string GeneratedMembers = "linked";

    /// <summary>The section a generic layout is in.</summary>
    public const string GenericSection = "sheet";

    /// <summary>The sheet kind a sheet is: the one its <c>kind</c> names, else the system's first (the same rule as <see cref="SheetModel"/>).</summary>
    public static SheetKindDefinition? KindOf(SystemDefinition system, IReadOnlyDictionary<string, object> sheet)
    {
        var kind = YamlValues.GetString(sheet, SheetModel.KindKey);
        return system.SheetKinds.FirstOrDefault(k => string.Equals(k.Kind, kind, StringComparison.OrdinalIgnoreCase)) ?? system.SheetKinds.FirstOrDefault();
    }

    /// <summary>Whether an actor with this sheet is one of the party: its kind is not <c>partyMember: false</c> (a companion or familiar a player owns). Every
    /// place that counts the party, or gives every player character something (a session's hero points), asks this; who may edit or see the actor does not.</summary>
    public static bool IsPartyMember(SystemDefinition? system, IReadOnlyDictionary<string, object> sheet) =>
        system == null || system.SheetKinds.Count == 0 || KindOf(system, sheet)?.PartyMember != false;

    /// <summary>The kinds a new actor of a host role may be: those whose <c>role</c> is it, then those with none.</summary>
    public static IReadOnlyList<SheetKindDefinition> KindsFor(SystemDefinition system, string role) =>
        system.SheetKinds.Where(k => string.Equals(k.Role, role, StringComparison.OrdinalIgnoreCase))
            .Concat(system.SheetKinds.Where(k => string.IsNullOrEmpty(k.Role)))
            .ToList();

    /// <summary>The layout the system declares for this sheet; empty when it declares none.</summary>
    public static IReadOnlyList<LayoutSection> Declared(SystemDefinition system, IReadOnlyDictionary<string, object> sheet) =>
        system.SheetKinds.Count > 0 ? KindOf(system, sheet)?.Layout ?? new List<LayoutSection>() : system.Layout;

    /// <summary>The layout the sheet is shown in: declared, or the generic or built-in one. A sheet kind the system's <c>sheetRules</c> apply to is a character
    /// built by those rules with a kind's own keys beside them (a Luck track), so it gets both: the built-in panels, and the generic section after the first.</summary>
    public static IReadOnlyList<LayoutSection> For(SystemDefinition system, IReadOnlyDictionary<string, object> sheet)
    {
        var declared = Declared(system, sheet);
        if (declared.Count > 0) return declared;
        if (system.SheetKinds.Count == 0) return Builtin;
        var kind = KindOf(system, sheet)!;
        var own = Generic(kind, system);
        return SheetRuleEngine.AppliesTo(system, kind) ? Builtin.Take(1).Concat(own).Concat(Builtin.Skip(1)).ToList() : own;
    }

    /// <summary>Today's sheet as a layout of built-in widgets: what srd5e's <c>layout:</c> says, and what a system without one gets.</summary>
    public static readonly IReadOnlyList<LayoutSection> Builtin = new List<LayoutSection>
    {
        Section("attributes", "zap", false, "attributes", "skills", "fields", "classes", "library"),
        Section("picks", "sparkles", false, "picks"),
        Section("inventory", "package", false, "inventory"),
        Section("vitals", "heart", true, "hit-points", "armor-class", "slots", "actions", "features", "level-up")
    };

    private static LayoutSection Section(string name, string icon, bool aside, params string[] widgets) => new()
    {
        Section = name,
        Icon = icon,
        Aside = aside,
        Widgets = widgets.Select(w => new LayoutWidget { Widget = w }).ToList()
    };

    /// <summary>A kind's every value, then its tracks, lists and keyed lists, in one section. With the system given, the moments it declares come next, and a kind that other sheet
    /// kinds link to (a character with companions) ends with a <c>members</c> widget, so its sheet lists the actors that link to it.</summary>
    public static IReadOnlyList<LayoutSection> Generic(SheetKindDefinition kind, SystemDefinition? system = null)
    {
        var widgets = new List<LayoutWidget>();
        if (kind.Values.Count > 0) widgets.Add(new LayoutWidget { Widget = "values", Keys = kind.Values.Select(v => v.Key).ToList() });
        foreach (var track in kind.Tracks)
        {
            widgets.Add(new LayoutWidget { Widget = "track", Key = track.Each != null ? Wildcard(track.Key) : track.Key });
        }

        foreach (var list in kind.Lists)
        {
            widgets.Add(new LayoutWidget { Widget = "list", Key = list.Key, Columns = list.ItemFields.Select(f => f.Key).ToList() });
        }

        foreach (var list in kind.KeyedLists)
        {
            widgets.Add(new LayoutWidget
            {
                Widget = "table",
                Key = list.Key,
                Columns = list.ItemFields.Select(f => f.Key).Concat(list.Derive.Keys.Where(k => k == "value")).ToList()
            });
        }

        // The page leaves it out where no moment does anything to this sheet.
        if (system is { Moments.Count: > 0 } && widgets.Count > 0) widgets.Add(new LayoutWidget { Widget = "moments" });

        if (system != null && system.SheetKinds.Any(k => k.Links.Any(l => string.Equals(l.Kind, kind.Kind, StringComparison.OrdinalIgnoreCase))))
        {
            widgets.Add(new LayoutWidget { Widget = "members", Key = GeneratedMembers });
        }

        return widgets.Count == 0 ? new List<LayoutSection>() : new List<LayoutSection> { new() { Section = GenericSection, Icon = "file-text", Widgets = widgets } };
    }

    // "slots_{item.id}_{level}" → "slots_*": the part before the first template brace.
    private static string Wildcard(string template) => (template.IndexOf('{') is var brace and >= 0 ? template[..brace] : template) + "*";

    /// <summary>Whether a track widget's key (<c>stress</c>, or <c>slots_*</c>) names this track.</summary>
    public static bool Matches(string widgetKey, string trackKey) =>
        widgetKey.EndsWith('*') ? trackKey.StartsWith(widgetKey[..^1], StringComparison.Ordinal) : string.Equals(widgetKey, trackKey, StringComparison.Ordinal);

    /// <summary>What is wrong with the layouts a system declares, each naming where it is.</summary>
    public static IEnumerable<string> Problems(SystemDefinition system)
    {
        foreach (var problem in Problems(system, null, system.Layout, "layout")) yield return problem;
        foreach (var problem in Problems(system, null, system.Creation, "creation")) yield return problem;
        foreach (var kind in system.SheetKinds)
        {
            foreach (var problem in Problems(system, kind, kind.Layout, $"sheetKinds.{kind.Kind}.layout")) yield return problem;
            foreach (var problem in Problems(system, kind, kind.Creation, $"sheetKinds.{kind.Kind}.creation")) yield return problem;
        }
    }

    private static IEnumerable<string> Problems(SystemDefinition system, SheetKindDefinition? kind, List<LayoutSection> layout, string at)
    {
        if (layout.Count > 0 && kind == null && system.SheetKinds.Count > 0)
        {
            yield return $"{at}: the system has sheet kinds, so each kind's own layout is read and this one is not.";
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in layout)
        {
            var where = $"{at}.{(string.IsNullOrWhiteSpace(section.Section) ? "?" : section.Section)}";
            if (string.IsNullOrWhiteSpace(section.Section)) yield return $"{where}: a section needs a name.";
            else if (!seen.Add(section.Section)) yield return $"{where}: there are two sections of that name.";
            if (section.Widgets.Count == 0) yield return $"{where}: the section has no widgets.";
            if (section.Asks.Count > 0 && kind == null) yield return $"{where}: asks reads a sheet kind's keys, and the system has no sheet kinds; it asks for nothing.";
            if (section.Asks.Count > 0 && !at.EndsWith("creation", StringComparison.Ordinal)) yield return $"{where}: asks is for creation; a layout's section asks for nothing.";
            foreach (var ask in section.Asks)
            {
                if (string.IsNullOrWhiteSpace(ask.Label) || string.IsNullOrWhiteSpace(ask.Left)) yield return $"{where}: an ask needs a label and left, the formula of how many are still to choose.";
                else if (SheetFormulas.For(system).Check(ask.Left) is { } error) yield return $"{where}: asks ({ask.Label}): {error}";
            }

            foreach (var widget in section.Widgets)
            {
                // The sheet has its own History tab, so only a step of the guided creation places it.
                if (widget.Widget.Equals("history", StringComparison.OrdinalIgnoreCase))
                {
                    if (!at.EndsWith("creation", StringComparison.Ordinal)) yield return $"{where}: history is for creation; the sheet always has a History tab.";
                    continue;
                }

                foreach (var problem in WidgetProblems(system, kind, widget)) yield return $"{where}: {problem}";
            }
        }
    }

    /// <summary>The keys a built-in widget is narrowed to, or picks by, that the system does not have.</summary>
    private static IEnumerable<string> KeyProblems(SystemDefinition system, LayoutWidget widget)
    {
        bool Field(string key) => system.ActorFields.Any(f => f.Key == key);
        bool Reference(string key) => system.ActorFields.Any(f => f.Key == key && f is { Type: FieldType.EntityReference, Multiple: false });
        switch (widget.Widget.ToLowerInvariant())
        {
            case "fields":
                foreach (var key in widget.Keys.Where(k => !Field(k))) yield return $"fields: {key} is not an actor field.";
                break;
            case "picks":
                foreach (var key in widget.Keys.Where(k => system.SheetRules?.Lists.Any(l => l.Key == k) != true)) yield return $"picks: {key} is not a list of sheetRules.";
                break;
            case "attributes":
                if (widget.Method is { } method && system.SheetRules?.Attributes?.Methods.Contains(method) != true) yield return $"attributes: {method} is not one of sheetRules.attributes.methods.";
                break;
            case "choices":
                foreach (var key in widget.Keys.Where(k => !Reference(k))) yield return $"choices: {key} is not an actor field that holds one entry.";
                break;
            case "entry":
            case "entry-text":
                if (widget.Key is not { Length: > 0 } entry) yield return $"{widget.Widget} needs a key.";
                else if (!Reference(entry)) yield return $"{widget.Widget}: {entry} is not an actor field that holds one entry.";
                if (widget.Widget.Equals("entry-text", StringComparison.OrdinalIgnoreCase) && widget.Columns.Count == 0) yield return "entry-text needs columns, the properties it quotes.";
                break;
        }
    }

    private static IEnumerable<string> WidgetProblems(SystemDefinition system, SheetKindDefinition? kind, LayoutWidget widget)
    {
        var name = widget.Widget;
        if (BuiltinWidgets.TryGetValue(name, out var reads))
        {
            foreach (var problem in KeyProblems(system, widget)) yield return problem;
            // "features" reads sheetRules.features (for a kind the rules apply to), or a sheet kind's own features: it needs one of them.
            if (kind != null && string.Equals(name, "features", StringComparison.OrdinalIgnoreCase))
            {
                if (kind.Features.Count == 0 && !(system.SheetRules is { Features.Count: > 0 } && SheetRuleEngine.AppliesTo(system, kind))) yield return "features shows a sheet kind's feature sources, and this kind has none; it shows nothing.";
            }
            // "actions" shows a sheet kind's own actions (sheetKinds[].actions); it needs some.
            else if (kind != null && string.Equals(name, "actions", StringComparison.OrdinalIgnoreCase))
            {
                if (kind.Actions.Count == 0)
                {
                    // A kind the rules apply to shows sheetRules.actions; one they do not shows only its own.
                    if (!SheetRuleEngine.AppliesTo(system, kind)) yield return "actions shows a sheet kind's own actions, and this kind has none; it shows nothing.";
                    else if (system.SheetRules is { Actions.Count: 0 }) yield return "actions shows the system's sheetRules.actions for this kind, and the system declares none; it shows nothing.";
                }
            }
            else if (kind != null && !SheetRuleEngine.AppliesTo(system, kind)) yield return $"{name} is a built-in widget over {reads}, which a sheet kind does not have; it shows nothing.";
            yield break;
        }

        if (!GenericWidgets.Contains(name))
        {
            // One the system's DLL supplies: whether its type loads is CompiledSuppliers.Problems' to say. It is handed a sheet
            // kind's view, as the generic widgets read one.
            if (system.Widgets.ContainsKey(name))
            {
                if (kind == null) yield return $"{name} is the system's own widget, which reads a sheet kind's view, and the system has no sheet kinds; it shows nothing.";
                yield break;
            }
            yield return string.IsNullOrWhiteSpace(name) ? "a widget needs a name." : $"there is no widget called {name}.";
            yield break;
        }

        if (kind == null)
        {
            yield return $"{name} reads a sheet kind's keys, and the system has no sheet kinds; it shows nothing.";
            yield break;
        }

        var values = kind.Values.Select(v => v.Key)
            .Concat(system.Attributes.Select(a => a.Key))
            .Concat(kind.Tracks.Select(t => t.Key + SheetModel.MaxSuffix))
            .ToHashSet(StringComparer.Ordinal);
        switch (name.ToLowerInvariant())
        {
            case "values":
                if (widget.Keys.Count == 0) yield return "values needs keys.";
                foreach (var key in widget.Keys)
                {
                    var dot = key.IndexOf('.');
                    var known = values.Contains(key) || (dot > 0 && kind.KeyedLists.Any(l => l.Key == key[..dot]));
                    if (!known) yield return $"values: {key} is not a value of {kind.Kind}.";
                }

                break;
            case "track":
                if (widget.Key is not { Length: > 0 } trackKey) yield return "track needs a key.";
                else if (!kind.Tracks.Any(t => t.Each == null ? Matches(trackKey, t.Key) : trackKey.EndsWith('*') && Wildcard(t.Key).StartsWith(trackKey[..^1], StringComparison.Ordinal)))
                    yield return $"track: {trackKey} is not a track of {kind.Kind}.";
                break;
            case "list":
            case "table":
                var list = (object?)kind.Lists.FirstOrDefault(l => l.Key == widget.Key) ?? kind.KeyedLists.FirstOrDefault(l => l.Key == widget.Key);
                if (widget.Key is not { Length: > 0 }) yield return $"{name} needs a key.";
                else if (list == null) yield return $"{name}: {widget.Key} is not a list of {kind.Kind}.";
                else
                {
                    var columns = list is PickListDefinition pick
                        ? pick.ItemFields.Select(f => f.Key)
                        : ((KeyedListDefinition)list).ItemFields.Select(f => f.Key).Concat(((KeyedListDefinition)list).Derive.Keys);
                    var known = columns.Append("name").ToHashSet(StringComparer.Ordinal);
                    foreach (var column in widget.Columns.Where(c => !known.Contains(c))) yield return $"{name}: {widget.Key} has no field {column}.";
                }

                break;
            case "roll":
                if (widget.Roll is not { Length: > 0 } roll) yield return "roll needs a roll.";
                else if (!system.Rolls.Any(r => r.Key == roll)) yield return $"roll: there is no roll called {roll}.";
                break;
            case "text":
                if (widget.Key is not { Length: > 0 }) yield return "text needs a key.";
                break;
            case "modifiers":
                if (widget.Target is not { Length: > 0 }) yield return "modifiers needs a target.";
                break;
            case "moments":
                // The buttons of the moments that touch the sheet; with none declared there is nothing to press.
                if (system.Moments.Count == 0 && system.Vitals?.Rests.Count is null or 0) yield return "moments: the system declares no moments, so it shows nothing.";
                break;
            case "link":
                // The actor this kind's sheet links to (docs/CREW_LINKS_DESIGN.md): a select of the campaign's actors of the link's kind.
                if (widget.Key is not { Length: > 0 } linkKey) yield return "link needs a key.";
                else if (!kind.Links.Any(l => l.Key == linkKey)) yield return $"link: {linkKey} is not a link of {kind.Kind}.";
                break;
            case "members":
                // Who links to this kind's sheets, read only: it needs a kind that links to this one.
                if (!system.SheetKinds.Any(k => k.Links.Any(l => string.Equals(l.Kind, kind.Kind, StringComparison.OrdinalIgnoreCase))))
                    yield return $"members: no sheet kind links to {kind.Kind}, so it shows nothing.";
                break;
        }
    }
}

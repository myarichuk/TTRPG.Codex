# Codex.Rules and Codex.Runtime: design

Status: built 2026-11-28 on `claude/split-rules-runtime`. The namespaces were renamed to match the assemblies on
`claude/rename-rules-runtime-namespaces` (see [Namespaces](#namespaces)).

## Why

The rules engine lived in Codex.Core next to the AI clients, and the live table (`CampaignRuntime`) lived in Codex.Persistence next to
RavenDB. A host that only wants to load a system and run a table (a headless game, a tool, a test harness) had to take RavenDB, the AI
client packages and, through them, SkiaSharp. Two assemblies now hold those parts with none of that:
- **Codex.Rules**: systems, content packs, sheet rules, table rules.
- **Codex.Runtime**: the live table and the documents and repository interfaces it works on. The host brings its own repositories.

A console app that references only Codex.Runtime publishes at 8.5 MB, with no Raven, Skia or AI assembly (the Codex.Persistence output
is 562 MB).

## Assembly map

| Assembly | Holds | References |
| --- | --- | --- |
| Codex.Plugin.Abstractions | the contracts compiled system suppliers build against (unchanged) | nothing of ours |
| **Codex.Rules** (new) | from Codex.Core: `Rules/`, `Systems/`, `Models/`, `CodexWorld`, `Components`, `ContentNames`, `ContentRegistry`, `EntityComponentSync`, `LoadProblems`, `PluginLoader`, `YamlContentPackLoader`, `YamlValues`, `SecretText`, `TextFormatting` | Abstractions, YamlDotNet, Jint, DynamicExpresso, DefaultEcs, Logging.Abstractions |
| **Codex.Runtime** (new) | from Codex.Persistence: `Runtime/*` and the RavenDB-free documents, repository interfaces and helpers (`Models`, `SpatialModels`, `VaultModels`, `CampaignObjectsModels`, `CampaignAccess(+Resolver)`, `EventMessage`, `ActorSheetSync`, `ActorFieldCopy`, `SessionNotes`, `SessionQuotes`, `IActor/ISession/IEncounter/ICampaign/IRegionRepository`) | Codex.Rules, Codex.Localization, Newtonsoft.Json |
| Codex.Core | `AI/` (with `ActionUseGuide` and `EntryGuide`, which use `Codex.Core.AI.FieldSpec`), `Book/`, `Consistency/`, `WorldBuilder/` | Codex.Rules, the AI clients |
| Codex.Persistence | every RavenDB implementation and index | Codex.Runtime, RavenDB |

The split moved the files unchanged, keeping their `Codex.Core.*` and `Codex.Persistence.*` namespaces; the rename that followed
gave each assembly its own namespaces (next section).

## Namespaces

| Assembly | Namespace now | Was |
| --- | --- | --- |
| Codex.Rules | `Codex.Rules` | `Codex.Core`, `Codex.Core.Rules` |
| Codex.Rules | `Codex.Rules.Systems` | `Codex.Core.Systems` |
| Codex.Rules | `Codex.Rules.Models` | `Codex.Core.Models` |
| Codex.Rules | `Codex.Rules.Components` | `Codex.Core.Components` |
| Codex.Runtime | `Codex.Runtime` | `Codex.Persistence.Runtime`, and `Codex.Persistence` for the types in this assembly |
| Codex.Core | `Codex.Core.AI` (`ActionUseGuide`, `EntryGuide`) | `Codex.Core.Rules` |

Everything that stayed in Codex.Core (`Codex.Core`, `.AI`, `.Book`, `.Consistency`, `.WorldBuilder`) and in Codex.Persistence
(`Codex.Persistence`, the RavenDB repositories, indexes, export and backups) keeps its namespace, and so do Codex.Plugin.Abstractions
and Codex.Localization. Flattening `Codex.Core.Rules` into `Codex.Rules` met no type-name collision. The projects' `RootNamespace`
is the assembly name; assembly names and package ids did not change.

What a consumer changes: `using Codex.Core.Rules;`, `using Codex.Core;` (for a type that moved) and `using Codex.Persistence.Runtime;`
become `using Codex.Rules;` and `using Codex.Runtime;`, `Codex.Core.Systems`/`.Models`/`.Components` become `Codex.Rules.*`, and a
type now in Codex.Runtime that was in `Codex.Persistence` is under `using Codex.Runtime;`. Code that also uses the RavenDB side keeps
`using Codex.Persistence;` for it. Compiled system suppliers reference only Codex.Plugin.Abstractions and are unaffected.

## Dependency direction, and the guard

Rules depends on nothing of ours but Abstractions; Runtime on Rules and Localization. Neither may reach back into Codex.Core,
Codex.Persistence or Codex.Web. `HeadlessRuntimeTests.TheReusableAssemblies_ReferenceNoDatabaseAiOrWebAssembly` walks each one's
reference closure and fails on RavenDB, Sparrow, SkiaSharp, the AI clients, ASP.NET Core or those three assemblies.
`FourDegrees_RunsAtATable_OnInMemoryRepositories` runs a four-degrees table (damage to dying, two failed recovery checks to dead) on
in-memory repositories and scripted dice.

## The edits that are not moves

- `ActorRepository`'s pure statics the table calls (`CopyEditableFields`, `PlayerSheet`, `PlayerHistory`, `MergedHistory`, the
  `GivenHistory` table) move to an internal static `ActorFieldCopy`. Codex.Persistence sees it through `InternalsVisibleTo`, because the
  RavenDB read path uses `GivenHistory` too.
- `CampaignAccessResolver.NowAsync` takes an `IDocumentStore`, so it moves to a new `RavenCampaignAccess` in Codex.Persistence; its
  callers (56) are renamed. `RoleOf` and the resolver stay.
- `RavenCampaignObjectsRepository` (was in `CampaignObjectsModels.cs`) and `CharacterRequestsByCampaignIndex` (was in `VaultModels.cs`)
  get files of their own in Codex.Persistence.
- Newtonsoft.Json used to arrive through RavenDB. Codex.Runtime now references it at the same version (13.0.3): the documents'
  `[JsonIgnore]` is Newtonsoft's. Note that RavenDB stores our own types held in `object` members (`LiveHazard`, `HazardLedger.Seat` in
  `EncounterDocument.ActiveEffects`) as `"$type": "FullName, Assembly"`, which is why stored type names need care (below).
- The four repository interfaces the table uses say in their remarks that they hand out copies. An implementation that hands out live
  instances has the table apply a session's events twice.
- `tools/Codex.SystemCheck` and `tools/Codex.TranslationCheck` reference Codex.Rules instead of Codex.Core.
- **Stored type names.** RavenDB names our types in two places: `"$type"` inside a document, for a value held in an `object` member,
  and every document's `Raven-Clr-Type` metadata, which `LoadAsync<object>` resolves (backups, the personal export and the media
  store's write check load that way). The split first kept old documents loading with type forwarders from the old assemblies. A
  forwarder keeps the full name, so after the namespace rename it can no longer answer `Codex.Persistence.Runtime.LiveHazard,
  Codex.Persistence` (written before the split) or `Codex.Persistence.Runtime.LiveHazard, Codex.Runtime` (written between the split
  and the rename). The forwarders are gone; `RavenConventions.Create()` (Codex.Persistence), the conventions `RavenDbService` creates
  its store with, wraps RavenDB's Newtonsoft serialization binder: names are written exactly as RavenDB writes them, and a name RavenDB
  cannot resolve is tried again under its current namespace and assembly (`LegacyTypeNames`, nested and generic names included).
  `ResolveTypeFromClrTypeName` falls back the same way for `Raven-Clr-Type`. `LegacyTypeNameTests` reads byte-exact fixtures of what
  the commit before the split and the last commit before the rename wrote, through those conventions, in memory and through an
  embedded store, and pins every collection and index name (they come from the simple type name and must not change). A new type does
  not need an entry: only names that existed before the rename can be in old documents.
- Only Abstractions, Localization, Rules and Runtime are packable (`IsPackable` is false by default in `Directory.Build.props`). They carry a
  PackageId, a description and the repository `LICENSE` as their license file. Nothing publishes them.

## Follow-ups

- **Publishing**: nothing publishes the packages yet, and the version is always 1.0.0 (GitVersion only reaches `dotnet publish`).
- **License**: PolyForm Noncommercial 1.0.0 has no SPDX expression NuGet accepts, so the packages ship the `LICENSE` file. The owner
  should confirm that before publishing.
- **Repository surface**: `CampaignRuntime` needs five repository methods (actor, session and encounter saves, campaign-object keys, region hazard patch), and
  `CampaignRuntimeManager` needs more. A host that wants
  the manager implements the wider interfaces.
- **Session persistence**: each save goes through a mutate callback over the session's events, so its cost grows with the event count.
- **Binary compatibility**: moving types between assemblies broke external compiled consumers of Codex.Core or Codex.Persistence, and
  the namespace rename breaks them at the source level too (the usings above; a recompile against the new names fixes it). The type
  forwarders are removed. Compiled system suppliers reference only Abstractions and are unaffected.
- **Player-save semantics for third-party stores**: `ActorFieldCopy` is internal, so a host's own `IActorRepository` cannot redact on
  read or apply the player-history rules on save.

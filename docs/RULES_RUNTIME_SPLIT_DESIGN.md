# Codex.Rules and Codex.Runtime: design

Status: built 2026-11-28 on `claude/split-rules-runtime`. Namespaces are unchanged; a rename is a follow-up.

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
| Codex.Core | `AI/`, `Book/`, `Consistency/`, `WorldBuilder/`, `ActionUseGuide`, `EntryGuide` (they use `Codex.Core.AI.FieldSpec`) | Codex.Rules, the AI clients |
| Codex.Persistence | every RavenDB implementation and index | Codex.Runtime, RavenDB |

Files moved unchanged: types keep their `Codex.Core.*` and `Codex.Persistence.*` namespaces, so source that uses them compiles as before.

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
  callers (about 55) are renamed. `RoleOf` and the resolver stay.
- `RavenCampaignObjectsRepository` (was in `CampaignObjectsModels.cs`) and `CharacterRequestsByCampaignIndex` (was in `VaultModels.cs`)
  get files of their own in Codex.Persistence.
- Newtonsoft.Json used to arrive through RavenDB. Codex.Runtime now references it at the same version (13.0.3): the documents'
  `[JsonIgnore]` is Newtonsoft's, and `HazardLedger` reads the `JToken` values RavenDB's deserializer produces.
- The four repository interfaces the table uses say in their remarks that they hand out copies. An implementation that hands out live
  instances has the table apply a session's events twice.
- `tools/Codex.SystemCheck` and `tools/Codex.TranslationCheck` reference Codex.Rules instead of Codex.Core.
- Only Abstractions, Rules and Runtime are packable (`IsPackable` is false by default in `Directory.Build.props`). They carry a
  PackageId, a description and the repository `LICENSE` as their license file. Nothing publishes them.

## Follow-ups

- **Names**: the assemblies are Codex.Rules and Codex.Runtime but their namespaces are still `Codex.Core.*` and
  `Codex.Persistence.*`. A rename is its own PR.
- **Codex.Localization**: Codex.Runtime's package depends on it, and it is not packable. It must be made packable, or embedded, before
  any package is published.
- **License**: PolyForm Noncommercial 1.0.0 has no SPDX expression NuGet accepts, so the packages ship the `LICENSE` file. The owner
  should confirm that before publishing.
- **Repository surface**: `CampaignRuntime` needs three repository methods, but `CampaignRuntimeManager` needs more. A host that wants
  the manager implements the wider interfaces.
- **Session persistence**: each save goes through a mutate callback over the session's events, so its cost grows with the event count.
- **Binary compatibility**: moving types between assemblies breaks external compiled consumers of Codex.Core or Codex.Persistence (a
  recompile fixes it). Compiled system suppliers reference only Abstractions and are unaffected.

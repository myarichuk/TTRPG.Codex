# TTRPG.Codex Specification

Welcome to the central grimoire of the Codex project. This documentation defines the architecture, user experience, and roadmap for the ultimate TTRPG management tool.

## Philosophy
The Codex is designed to be **invisible but omnipresent**. It provides the GM with the tools to manage complex worlds without breaking the flow of narration, and gives players a window into a living, breathing landscape.

## Documentation Index

1. [**Player & GM Modes**](PLAYER_DM_MODES.md)
   - Understanding Role-Based Access and Visibility.
2. [**Core Entities**](ENTITY_SPEC.md)
   - Deep dive into Sessions, Campaigns, Characters, and Lore.
3. [**UI/UX Specification**](UI_SPECIFICATION.md)
   - Screen-by-screen breakdown and design principles.
4. [**Content packs & systems**](CONTENT_PACKS.md)
   - The data format: `system.yaml`, `manifest.yaml`, entries, homebrew, the SRD importer.
5. [**Localization**](LOCALIZATION.md)
   - English, Russian and Hebrew (RTL): UI resources, system label overlays, translation packs, the glossary.
6. [**Audit of 2026-10-18**](AUDIT_2026-10-18.md)
   - Findings (incomplete features, UI/accessibility, licensing) and what was changed in response.
7. [**Review & Remediation Plan (2026-09-25)**](REVIEW_AND_REMEDIATION_PLAN.md)
   - The earlier review; phases 0-4 landed, the rest is superseded by the audit above.

8. [**Companion system for use with Cyberpunk RED (plan)**](CPR_COMPANION_PLAN.md)
   - What its publisher's policy allows, what the engine lacks, and the order of work. Not built yet.

9. [**Guided character creation**](CHARACTER_CREATION_DESIGN.md)
   - The step-by-step builder: how a system lists its steps, and how the app knows what is still open.

10. [**Long campaigns**](LONG_CAMPAIGNS.md)
   - Speed, memory and cold start after two years of play, how to measure them again, and what keeps the pages fast.

11. [**Scripts on homebrew abilities**](ABILITY_SCRIPTS_DESIGN.md)
   - What a script may hear, read and change, the sandbox, and the rules the table keeps around it.

12. [**Changes to book entries**](ENTRY_CHANGES_DESIGN.md)
   - How a campaign changes a creature, spell or item of a pack, what is stored, and what happens when the pack is updated.

## Getting Started for Developers
- The UI is Blazor (Interactive Server) with a small token-based stylesheet (light and dark themes) over a vendored Bootstrap.
- Persistence is an embedded RavenDB.
- Game systems and content are YAML under `content/`; see CONTENT_PACKS.md.

# Seasonal Relay 1.0.1.1

Verified offline on 2027-01-02 with Dalamud API 15. The clean locked Release build completed with zero warnings and errors. All three shared UI sources matched the canonical files. The package script verified all four ZIP members and the bilingual listing.

- 4,353 assertions passed across the relay (100), IPC (34), storage (25), localization (1,237) and headless UI (2,957).
- A simulated town → logout → inn → town sequence used eight empty festival slots on login. The next character started the selected quest once. Separate checks covered completed and locked quests, phase changes, cancellation, recovery, and losing festival data while a quest finishes.
- One festival reading is kept in memory for the current run. Only nonempty data renews the five-minute limit. Each new run requires fresh data. A missing reading after expiry cannot authorize a switch or a new quest. The readiness deadline still applies, and ten simulated waiting ticks made no extra completion checks.
- The optional Questionable lock check runs at most once per switch request. Tests covered an absent provider and a provider disappearing during the call. The outgoing character's result is discarded. No new background work, network requests or persistence was added.
- A separate local sheet check covered 279 festival and phase combinations in each of four game languages. Quest 5377 was eligible for phases 0 through 3 and excluded at phase 4 in all four.
- Live character switching, navigation out of an inn and in-game installation remain untested.

# Seasonal Relay 1.0.1.0

Verified on 2027-01-01 against Dalamud API 15. The shared Commands, Information and Tabs files matched the canonical templates byte for byte. The clean locked Release build completed without warnings or errors.

- The test suite ran 4,268 assertions, including 77 relay, 30 IPC, 25 storage, 1,203 localization and 2,933 UI checks. The UI count includes individual glyph checks.
- The registered root command toggles the window. The only explicit argument branch is `stop`. The headless ImGui test clicked the Commands tab between Settings and Information and rendered both rows in seven languages. The table has one subcommand column. The two copy buttons delivered exactly `/seasonalrelay` and `/seasonalrelay stop` to a test-only UTF-8 clipboard callback in every language. Neither click dispatched a command. The language selector changed Japanese to English and updated command help. No system clipboard content was accessed.
- The package check compares the parsed source and ZIP manifest fields for the same internal name, version, bilingual punchline and description. The release contains the DLL, manifest, MIT license and original icon.
- No changes to switching or quest execution. Live gameplay and the in-game installer were not exercised.

# Seasonal Relay 1.0.0.0

Verified offline on 2026-12-26. Standalone Dalamud API 15 plugin by Roxyz0501, released under MIT.

## Release checks

- Windows .NET SDK 10.0.401, Dalamud.NET.Sdk 15.0.0. Clean locked Release build with warnings treated as errors, zero warnings and zero errors. Both standard UI files matched the project templates byte for byte.
- `./package.ps1` ran 4,098 assertions. Relay 77, IPC 30, storage 25, language resources 1,167 and UI 2,799. This count includes individual glyph and translation assertions.
- Verified the contents and hashes of the four ZIP members against the Release output. Only the plugin DLL, manifest, MIT license and original 512 × 512 PNG are included. The external plugins and game libraries are supplied by the user's installation.
- Shared configuration, localization and test utilities retain the existing Roxyz0501 MIT notice. The catalog, runner and IPC clients use game sheets and plugin interfaces at runtime. No third-party quest data, plugin code or game artwork is included.

## Behavior and compatibility

- Tested sequences with multiple characters, the same name on different worlds, accepted and completed quests, locked quests, missing paths, prerequisite ordering, event expiry, busy states, refusal, missing IPC, wrong login, temporary loss of player state, timeouts, repeated ticks, stop during a switch and stop while a different quest is active. Tests use a synthetic clock and host.
- Inspected installed AutoRetainer 4.6.2.37, Lifestream 2.6.1.10 and Questionable 16.1.0.1 interfaces. Verified actual Dalamud type conversion on a synthetic offline record and all four Lifestream error values. Separate local checks found both paths for the two-quest Starlight example (5464 and 5465). No account data was used.
- An additional local Lumina probe checked 279 festival and phase combinations for each of Japanese, English, German and French, 1,116 checks in total. The tested sheets contain 295 named seasonal quests across 112 festivals, of which 247 quests are nonrepeatable. This is a catalog sanity check, not a count of playable quests today.
- Native ImGui rendered all seven UI languages using the installed Noto Sans CJK faces. Checked labels, accents, Korean and both Chinese variants, and inspected Japanese, German and French output. Simulated clicks tested selecting and reordering characters, confirmation, queuing and cancelling before dispatch, quest selection, dependency status and language switching. Game labels use the host's font and language. Initial language uses IClientState.ClientLanguage and IDalamudPluginInterface.UiLanguage. No separate launcher language API was used.

## Resource bounds

- The idle target is zero IPC requests, network transfers and configuration writes. In a synthetic host, 100,000 hidden update/draw pairs allocated zero managed bytes and made no additional writes. The plugin has no HTTP client or database.
- Each roster snapshot uses two local IPC calls regardless of row count, verified with synthetic gates. Refresh happens on initial use or explicit request, with a fresh snapshot before starting and before a switch. The sheet index is built once on demand. The runner checks status at most twice per second and never resends a switch or quest on an ambiguous result. Counts describe control flow, not measured live game latency or IPC payload sizes.
- Three unchanged periods wrote nothing. 102 edits produced one 88-byte settings commit. Six normal commits wrote 528 logical bytes. Tested reentrant edits, concurrent flushes, logout, disposal, backup rotation, corruption recovery, three failed attempts and explicit retry. Figures describe logical data, not physical SSD writes. There is no persistent transaction history.
- Shutdown removes callbacks and the command. The runner keeps its selection and progress only in memory. A switch already accepted by Lifestream can outlive a cancellation.

## Still to verify in a live game

Actual festival slots and phases, character login queues and transitions across worlds, interaction with other active plugins, live navigation, rewards and quest completion have not been tested. No live relog or automated gameplay was requested during validation.

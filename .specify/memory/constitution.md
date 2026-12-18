# Locomotive Always Leads Constitution

Approved by the Product Owner (PO) on 2026-12-15. Collects decisions that are already recorded, with dates, in the private decision log.

## Core Principles

### I. Never harm the city

- A train is either turned completely or left exactly as the game had it. A refused turn MUST state its reason in the log.
- Passengers, cargo, line assignment and the identity of the vehicles MUST survive a turn.
- If the mod hits an unexpected error, it MUST switch itself off and leave trains running as without the mod.

### II. Nothing in the save file

- The mod MUST NOT store own data in a save file. Settings live with the mod and apply to every city (PO 2026-12-15).
- The mod can be removed at any time without damage to a city.

### III. The player decides which trains turn

- The player's own choice always wins over the list that comes with the mod, also after an update of the mod.
- The mod MUST NOT guess push-pull trains from game data, because the data does not show them reliably.

### IV. Proven, not assumed

- Every release MUST build without warnings and pass the offline test against the game's real code before the PO gets it.
- Findings name their source (log, game code, offline test, PO in the game), the game version and the date. Guesses are called guesses.
- A feature is done only after the PO saw it work in the game.

### V. Small and simple

- Only what a spec asks for. Further ideas are proposed separately.
- As few dependencies as possible. Each one is justified, with its version and release date.

## Constraints

- The cost of the mod is measured and logged; it must stay unnoticeable in a large city.
- Building MUST NOT install the mod. Copying a build to `Mods` needs the PO's agreement for that version, and a closed game.
- Only the PO starts or stops the game. Only the PO publishes, or Claude on an explicit request of the PO for that version (PO 2026-12-18).
- Code, comments, commits and documents are in English. Everything is written so that the repository can become public: no personal data, no secrets.

## Workflow

- Order: specify, clarify, plan, tasks, analyze, implement. No feature code without a spec and a plan that the PO accepted.
- Versions 0.1 and 0.2 are trial code. They may be reused, but only after they are checked against the plan.
- The PO decides scope and priorities. Decisions are recorded with a date.
- Because starting the game takes minutes, changes are grouped into one test round with one checklist.

## Governance

The constitution comes before other project documents. The PO approves each change. Versions follow MAJOR (a principle removed or redefined), MINOR (added or widened), PATCH (wording).

**Version**: 1.1.0 | **Ratified**: 2026-12-15 | **Last Amended**: 2026-12-18

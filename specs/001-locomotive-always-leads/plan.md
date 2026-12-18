# Implementation Plan: Locomotive Always Leads

**Branch**: `claude/project-thread-29v7ug` | **Date**: 2026-12-15 | **Spec**: [spec.md](spec.md)

**Status**: Accepted by the PO on 2026-12-15

## Summary

A train with its locomotive at the rear is turned in place before it drives off, wherever it stands. The turning code of the trial 0.2 is kept and extended to reversals in the middle of a route ([research.md](research.md), R1). Delivery in two steps:

| Step | Version | Content | Requirements |
|---|---|---|---|
| 1 | 0.3 | Every departure, everywhere, trains and trams. Options: off / all (default) | FR-001 to FR-005, FR-009, FR-012; FR-006 and FR-011 without the mode per type |
| 2 | later, only if the PO wants it | Mode "depending on the type", predefined list, control in the train's details, reset | FR-006 to FR-010, FR-013 |
| 2, as built | 0.3.3 to 1.0.0 | Built-in list of exceptions in a JSON file with a reload button, instead of the mode per type and the control in the train's details (PO 2026-12-16) | FR-003a to FR-003c |
| 2, as built | 1.1.0 | The player's own list under `ModsData` and a button that opens its folder | FR-010, FR-014, FR-015 |

PO 2026-12-15: agreed to the split. The interface part of step 2 needs research first.

## Technical Context

**Language/Version**: C#, .NET Framework 4.8, modding toolchain of game 1.7

**Primary Dependencies**: only assemblies of the game. New in step 1: `Colossal.IO.AssetDatabase` and `Colossal.Localization`, for the options

**Storage**: the game's settings file for mods; nothing in the save

**Testing**: offline test against the game's real code (`tests/offline`), then one round in the game

**Target Platform**: Cities: Skylines II on PC

**Project Type**: game mod, one assembly

**Performance Goals**: no more than today's average of about 0.2 ms per update (every 16 simulation frames); measured in the game's log

**Constraints**: main thread only; a turn is complete or does not happen; no patching of game code

**Scale/Scope**: all moving trains and trams of a city

## Constitution Check

| Principle | Result |
|---|---|
| I. Never harm the city | Pass: backup and restore around each turn, switch-off after an error |
| II. Nothing in the save file | Pass: settings only |
| III. The player decides | Pass: off / all in step 1, per type in step 2 |
| IV. Proven, not assumed | Pass with open points: R1, R2 and R3 need the game round |
| V. Small and simple | Pass: step 1 has no list and no own interface |

## Design, step 1

- `TrainTurner`: follows R1 for both kinds of departure. Keeps the rest of the route unchanged.
- `TrainReversalSystem` becomes `TrainDepartureSystem`: reacts to a reversal as today, and to a standing train that starts to move engine-last (R2). Covers trains and trams, skips metro.
- `TrainTurnDecision`: no longer asks for a platform or a list. Still refuses moving and boarding trains and trains with an engine at both ends or none.
- `TurnedTrainList`: removed. It comes back with step 2.
- `LocomotiveAlwaysLeadsSettings` (new): one choice, off / all, default all, with texts in English and Polish.
- Log: every turn and every refusal as today, also for trams, with the kind of departure.

No `data-model.md` and no `contracts/`: step 1 stores one value and offers no interface to others.

## Project Structure

```text
src/
├── LocomotiveAlwaysLeadsMod.cs
├── LocomotiveAlwaysLeadsSettings.cs   # new
├── TrainTurnMode.cs                        # new: off / all
├── TrainDepartureSystem.cs                 # from TrainReversalSystem.cs
├── TrainOrderSnapshotSystem.cs
├── TrainTurnDecision.cs
└── TrainTurner.cs
tests/
├── OfflineTrainRig.cs                      # + branching track
├── TrainDepartureOfflineTest.cs            # from TrainReversalOfflineTest.cs
└── offline/
```

**Structure Decision**: one project, as today.

## Risks

| Risk | What we do |
|---|---|
| Real switches or signals behave differently from the offline track | The train stays as it is if a check fails; the log says why; the game round covers it |
| A turn on open track looks odd | Accepted by the PO ("always"). The mode "off" remains |
| A train that stops often is turned back and forth | A short pause between two turns of the same train, as in 0.2 |
| A game update changes the train code | The offline test runs against the new `Game.dll` first |

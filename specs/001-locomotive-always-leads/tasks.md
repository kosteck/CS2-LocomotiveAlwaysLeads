# Tasks: Locomotive Always Leads, step 1 (version 0.3)

**Input**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [quickstart.md](quickstart.md)

**Scope**: step 1 only (PO 2026-12-15). User Story 3 and the mode "depending on the type" get their own tasks in step 2, if the PO wants it.

**Tests**: required by constitution principle IV; each is written before the code it checks.

**Start**: the PO accepted the plan on 2026-12-15. T001 to T015 were done the same day.

## Phase 1: Setup

- [x] T001 Rename `src/TrainReversalSystem.cs` to `src/TrainDepartureSystem.cs` and `tests/TrainReversalOfflineTest.cs` to `tests/TrainDepartureOfflineTest.cs`, with their classes and all references in `src/LocomotiveAlwaysLeadsMod.cs` and `tests/offline/`; the offline test still passes

## Phase 2: User Story 1 - A train never sets off backwards (P1)

**Goal**: every departure is locomotive-first, anywhere, for trains and trams with an engine at exactly one end.

**Independent test**: offline test; in the game, points 1 to 5 of quickstart.md.

- [x] T002 [US1] Add the branching track of research.md R1 to `tests/OfflineTrainRig.cs`
- [x] T003 [US1] Add departures over the branch (one lane, several lanes, buffer stop, 0, 1 and 3 m to the branch) to `tests/TrainDepartureOfflineTest.cs`; replace the test that expects a refusal there
- [x] T004 [US1] Turn trains whose route goes on over another lane in `src/TrainTurner.cs` (R1), rest of the route unchanged
- [x] T005 [US1] Change the expected decisions in `tests/TrainDepartureOfflineTest.cs`: away from a platform and not on a list means "turn"; engines at both ends, none, moving or boarding stay as they are
- [x] T006 [US1] Remove the platform and list conditions from `src/TrainTurnDecision.cs` and `src/TrainDepartureSystem.cs`; delete `src/TurnedTrainList.cs`
- [x] T007 [US1] Add tests to `tests/TrainDepartureOfflineTest.cs` for a standing train that starts engine-last without a reversal before it (R2), also straight after loading
- [x] T008 [US1] Detect that departure in `src/TrainDepartureSystem.cs` and turn the train before it moves away; keep the pause between two turns of one train
- [x] T009 [US1] Add tram and metro cases to `tests/TrainDepartureOfflineTest.cs`: trams are turned, metro is left alone
- [x] T010 [US1] Cover trams and skip metro by track type in `src/TrainDepartureSystem.cs`; log trams like trains, with the kind of departure

**Checkpoint**: `failures=0`, build without warnings.

## Phase 3: User Story 2 - Choose how much the mod does (P2), without the mode per type

**Goal**: options with "off" and "all trains and trams", default "all".

**Independent test**: offline test for the mode; in the game, point 6 of quickstart.md.

- [x] T011 [US2] Add tests to `tests/TrainDepartureOfflineTest.cs`: in the mode "off" nothing is turned; switching the mode applies from the next departure
- [x] T012 [US2] Create the options page in `src/LocomotiveAlwaysLeadsSettings.cs` (one choice, kept in the game's settings file for mods, texts in English and Polish)
- [x] T013 [US2] Register and load the options in `src/LocomotiveAlwaysLeadsMod.cs`, add the needed game assemblies to the csproj, and read the mode in `src/TrainDepartureSystem.cs`

**Checkpoint**: as above, and the test still runs without the options page.

## Phase 4: Handover

- [x] T014 Set version 0.3.0 in the csproj and in the startup text of `src/LocomotiveAlwaysLeadsMod.cs`; run both commands of quickstart.md
- [x] T015 Review the whole change for errors and update the state in the private decision log
- [x] T016 Ask the PO for the installation of 0.3 with the game closed, then copy the build to `Mods`
- [x] T017 Game round by the PO along quickstart.md; compare with the log and record the results in the private decision log and `specs/001-locomotive-always-leads/research.md`

- [x] T019 Fault from the game round: do not turn a train that is just arriving at a return point or at the end of its route, and turn it after a reversal even if it was turned while standing shortly before (`src/TrainDepartureSystem.cs`, with offline tests); version 0.3.1
- [x] T020 Do not turn a train that the game will soon reverse again (FR-002, exception), with offline tests; version 0.3.2
- [x] T021 Copy 0.3.2 to `Mods` with the game closed (agreed by the PO on 2026-12-15, done on 2026-12-16)
- [x] T022 Game round of 0.3.2: one turn instead of three at the return points, platforms as before, trams with an engine at both ends left alone
- [x] T023 Built-in list of exceptions (PO 2026-12-16): types the PO picked are never turned, one single car with one cab is turned; offline tests; version 0.3.3
- [x] T023a Move the list to `cs2-train-type-exceptions.json`, reload button and status in the options, offline tests for a changed and a damaged file
- [x] T023b Sections `neverTurn` and `alwaysTurn`, the second for any type; log notes for entries without effect and names in both; offline tests
- [x] T024 Install 0.3.3 with the game closed (agreed by the PO and done on 2026-12-16)
- [x] T025 Game round of 0.3.3: a listed type runs both ways, Tatra T3SU, T6A5, T6C5 and MTTA2 run cab first, the reload button picks up a change in the file. Passed on 2026-12-16; single cars: T6A5 and MTTA2 in the log, the PO confirmed that single cars work

## Phase 5: Before publication (PO 2026-12-15)

- [x] T018 After the game round of 0.3 (T017): move the option texts from `src/LocomotiveAlwaysLeadsSettings.cs` to one file per language (`src/Localization/en-US.json`, `src/Localization/pl-PL.json`), so that a translation needs no C#; a missing language or text falls back to English; an offline check finds missing or unknown keys
- [x] T026 Reword the mode option (PO 2026-12-16): "Turn trains: Off" can be read in two ways ("turn the trains off"). Proposed: "Keep the engine in front" with "No" / "Yes, trains and trams"; check the Polish text for the same problem. Also proposed by Claude: show "51 never, 4 always" instead of "51 + 4". Do it together with T018

## Dependencies

T001 first. T002 to T004, T005 to T006, T007 to T008, T009 to T010 in this order, because they share files; none can run in parallel. User Story 2 needs T006. T016 needs the PO's consent.

## Smallest useful version

User Story 1 alone already does what the mod is for. User Story 2 is small and adds the safe way to switch it off, so both go into one game round.

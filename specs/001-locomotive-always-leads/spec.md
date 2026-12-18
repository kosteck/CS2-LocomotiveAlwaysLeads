# Feature Specification: Locomotive Always Leads

**Feature Branch**: `claude/project-thread-29v7ug`

**Created**: 2026-12-15

**Status**: Accepted by the PO on 2026-12-15

**Input**: PO, 2026-12-15: whenever a train sets off, the mod checks whether it runs locomotive-first and turns it if not, at a platform or anywhere else. A predefined list says which train types are turned and which are left alone. In the train's details the player can change this for the type. The choice is kept in the mod's settings, not in the save. The mod's options have three modes: turn nothing, turn depending on the type, turn all trains and trams.

## Status after release (2026-12-18)

Released as 1.0.0 (2026-12-16) and 1.1.0 (2026-12-17), published on Paradox Mods as mod 172430. What was built differs from step 2 below, by decisions of the PO:

- PO 2026-12-16: no mode per type and no control in the train's details. Instead a built-in list of exceptions in a text file (FR-003a to FR-003c). This replaces FR-006 (third mode), FR-007, FR-008, FR-013, User Story 3 and the per-type scenarios of User Story 2.
- PO 2026-12-16: the player's own list in a separate file that updates do not replace (FR-010, FR-014, FR-015), released in 1.1.0.
- A choice in the train's info panel may come back as a new feature with its own spec (002), after a feasibility check.

## Delivery in two steps (PO 2026-12-15)

- **Step 1**: User Story 1 and the modes "turn nothing" and "all trains and trams" of User Story 2. Default: "all". No list. "Listed train" below then means any train or tram with a locomotive at exactly one end.
- **Step 2, only if exceptions turn out to be needed**: the mode "depending on the type", the predefined list, User Story 3 and the reset to defaults.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A train never sets off backwards (Priority: P1)

A player watches a train of one locomotive and coaches. Wherever it changes direction, at a terminus, at a platform in the middle of a line or on open track behind a depot, it sets off with the locomotive in front.

**Why this priority**: It is the purpose of the mod. The trial 0.2 does it only for a path that starts at a platform, not for reversals in the middle of a route.

**Independent Test**: Run a listed train on a line with a terminus, a mid-route reversal at a platform and a reversal behind the depot. Watch each departure and compare it with the log.

**Acceptance Scenarios**:

1. **Given** a listed train that ended its run at a terminus, **When** it sets off again, **Then** the locomotive leads.
2. **Given** a listed train that reverses in the middle of its route at a platform, **When** it sets off, **Then** the locomotive leads.
3. **Given** a listed train that reverses away from any platform, **When** it sets off, **Then** the locomotive leads.
4. **Given** a saved city in which a listed train already runs backwards, **When** that train next stops and sets off, **Then** the locomotive leads.
5. **Given** a train with passengers on board, **When** it is turned, **Then** all of them stay on board and travel on.
6. **Given** a train with a locomotive at both ends, **When** it reverses, **Then** the mod leaves it alone.

---

### User Story 2 - Choose how much the mod does (Priority: P2)

In the mod's options the player picks one of three modes: turn nothing, turn depending on the type, or turn all trains and trams.

**Why this priority**: It gives every player a safe way to switch the mod off, and a way to cover new train packs without a list.

**Independent Test**: Change the mode while the game runs and watch the next departures of a listed and an unlisted train.

**Acceptance Scenarios**:

1. **Given** the mode "turn nothing", **When** any train reverses, **Then** it runs as without the mod.
2. ~~**Given** the mode "depending on the type", **When** an unlisted train reverses, **Then** it is not turned.~~ Replaced on 2026-12-16: there is no such mode.
3. **Given** the mode "all trains and trams", **When** an unlisted train or tram with its engine at one end only reverses, **Then** it sets off engine-first.
4. ~~**Given** the mode "all trains and trams", **When** a train of a type marked "do not turn" reverses, **Then** it is turned like any other.~~ Replaced on 2026-12-16 by FR-003a: listed types are never turned.
5. **Given** a changed mode, **When** the game is restarted, **Then** the mode is kept.

---

### User Story 3 - Change the rule for a train type from its details (Priority: P3)

**Not built.** Replaced on 2026-12-16 by the lists of exceptions (FR-003a to FR-003c, FR-010, FR-014, FR-015). Kept here as the source of a possible spec 002.

The player opens a train's details and sees whether its type is turned. One click changes it: "do not turn this type" for a type that is turned, "always locomotive first for this type" for a type that is not.

**Why this priority**: It is the convenient way to add new packs and push-pull exceptions. Until then the predefined list does the job.

**Independent Test**: Click the control on one train, then watch another train of the same type, in this city and in another one.

**Acceptance Scenarios**:

1. **Given** a type that is turned, **When** the player chooses "do not turn this type", **Then** no train of that type is turned from then on.
2. **Given** a type that is not turned, **When** the player chooses "always locomotive first", **Then** each train of that type sets off locomotive-first from its next departure.
3. **Given** a choice made in one city, **When** the player loads another city, **Then** the choice applies there too.
4. **Given** a choice that differs from the predefined list, **When** a new version of the mod changes that list, **Then** the player's choice stays.
5. **Given** choices made by the player, **When** the player presses "reset to defaults" in the options, **Then** only the predefined list and the default mode apply again.

### Edge Cases

- The train cannot be turned where it stands, for example for lack of track: it stays as the game left it, the reason is logged, and the next departure is a new attempt.
- The train reverses several times within a short time: it must not flicker back and forth.
- The game is saved right after a turn: the saved train is complete and loads without the mod.
- A train pack on the list is not installed, or its name changed: nothing happens, no error.
- A multiple unit that the game data describes with an engine at one end only (BR442): in the mode "all" it is turned too.
- The same train has two locomotives together at one end: both lead after the turn, in their original order.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Whenever a train sets off after standing still, the mod MUST check whether its locomotive leads, whatever made it stop and wherever it stands.
- **FR-002**: If the type is to be turned and the locomotive is at the rear, the mod MUST turn the train in place before it moves away. Exception: if the route leads to another return point within 200 m plus the length of the train, the train is not turned and may run backwards until there (PO 2026-12-15).
- **FR-003**: The mod MUST turn only trains with a locomotive at exactly one end. Single cars are left alone, except listed ones with a driver's cab at the front only (PO 2026-12-16).
- **FR-003a**: Types on the built-in list of exceptions (multiple units and push-pull trains with a driver's cab at both ends, `cs2-train-type-exceptions.json`) MUST NOT be turned (PO 2026-12-16).
- **FR-003c**: Types in the section `alwaysTurn` of that file MUST be turned although the mod leaves such trains alone by default (single cars, metro). "Never" wins over "always" (PO 2026-12-16).
- **FR-003b**: The list MUST be a text file in the package that can be read again from the options without a restart. If no list could be read, the mod MUST NOT turn any train (PO 2026-12-16).
- **FR-004**: A turn MUST keep passengers, cargo, line, route and the original order of vehicles.
- **FR-005**: If a turn is not possible, the train MUST stay unchanged and the log MUST state the reason.
- **FR-006**: The options MUST offer three modes: turn nothing, depending on the type, all trains and trams. Built with two modes: turn nothing, all trains and trams. Replaced on 2026-12-16, see "Status after release".
- **FR-007**: The mod MUST come with a predefined list of types that are turned and types that are left alone. Built as FR-003a and FR-003c.
- **FR-008**: ~~The train's details MUST show the rule for its type and let the player switch it.~~ Not built. Replaced on 2026-12-16, see "Status after release".
- **FR-009**: The mode and the player's choices MUST be kept in the mod's settings, apply to every city and never be written into a save.
- **FR-010**: The player's choice MUST win over the predefined list, also after an update. Since 1.1.0: a list of the player in its own file under `ModsData`, which the mod creates but never changes, and a button in the options that opens its folder (PO 2026-12-16).
- **FR-011**: In the mode "all trains and trams", the mod MUST ignore the rules per type: every train and tram of FR-003 is turned, push-pull trains included (PO 2026-12-15). Replaced by FR-003a on 2026-12-16.
- **FR-012**: Trams MUST be covered by the mode "all" and by the lists of exceptions.
- **FR-013**: ~~The options MUST offer a reset to defaults, which removes the player's choices (PO 2026-12-15).~~ Not built: the player empties or deletes the own list instead. Replaced on 2026-12-16, see "Status after release".
- **FR-014**: The player's list (`cs2-my-train-type-exceptions.json`) MUST be created empty, with instructions, if it is missing, and MUST NOT be changed by the mod afterwards. For a type in both lists, the player's list decides. A damaged player's list MUST NOT stop the mod's list from working; the options show why it could not be read (PO 2026-12-16, 1.1.0).
- **FR-015**: The options MUST offer a button that opens the folder of the player's list, and one button that reads both lists again (PO 2026-12-16, 1.1.0).

### Key Entities

- **Train type**: identified by its locomotive model; each variant of a locomotive counts as its own type.
- **Rule for a type**: "never turn" or "always turn"; comes from the mod's list or from the player's list, which wins.
- **Mode**: "no" or "yes, trains and trams", for the whole mod.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In a test of at least 20 departures after a reversal, of which at least 5 away from platforms, every listed train sets off locomotive-first or the log gives a reason.
- **SC-002**: No passenger leaves a train because of a turn.
- **SC-003**: In the mode "turn nothing" no train is turned during a whole test session.
- **SC-004**: An entry in the player's list takes effect after a reload, without a restart, and is still there after an update of the mod. (Replaced the choice in the train's details on 2026-12-16; passed in the game on 2026-12-18.)
- **SC-005**: A city saved with the mod loads and runs without it.
- **SC-006**: The PO notices no drop in speed or smoothness of the game.

## Assumptions

- After installation the mode is "all trains and trams".
- ~~The predefined "turn" list starts with the Taurus trains of PDX 171197, 167100, 166746 and 171035 (Flixtrain).~~ Not needed: trains with an engine at one end are turned without a list.
- Metro trains are left alone. The PO named trains and trams only.
- The turn stays instant, without animation (PO 2026-12-14). Away from platforms it is therefore visible on open track.
- A train that runs backwards without stopping is corrected at its next stop, not while it moves.
- Turning trams was shown in the game on 2026-12-16 (Flexity NGT, Tatra single cars).
- Reversals in the middle of a route were solved in 0.3 and shown in the game on 2026-12-15.

## Out of Scope

- A locomotive driving round its train.
- A rule for a single train instead of its type.
- A button that turns one train by hand. It is not needed if every departure is checked.

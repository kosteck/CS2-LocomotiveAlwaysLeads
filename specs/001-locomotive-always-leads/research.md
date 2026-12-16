# Research: Locomotive Always Leads

Game version 1.7.0f1, `Game.dll` of 2026-12-03. Sources are named per finding. Trial code was run on a copy of the project outside the repository; nothing of it is in `src/`.

## R1. Reversals in the middle of a route

- **Finding (game code)**: for a reversal on the way, `PathUtils.ExtendReverseLocations` lets the train run on by its own length and marks that point as "return". After the reversal the next lane of the route is the one that branches off there. It is usually not the lane under the leading bogie. 0.2 expected the same lane, so it refused ("the path starts on another lane", twice in the log of 2026-12-15). That this is what happened in those two cases is very likely, but not shown.
- **Decision**: keep the rest of the route untouched. The turned train first runs to the point where the game wanted the leading bogie to leave its lane, then follows the route. If its leading bogie stands on a lane further back, the old front lane is put in front of the route.
- **Evidence (offline)**: 45 departures over a branching lane, with the train on one or several lanes, at a buffer stop and with 0, 1 and 3 m to the branch. All passed: no jump, couplings closed, same distance as the train without the mod. All earlier tests passed as well.
- **Open**: real switches, signals and reservations. Only the game can show that.
- **Limits in 0.3**: the train is left as it is, with the reason in the log, if its route goes on more than 15 m away (an assumption; lanes that follow each other should touch), or if two very short lanes lie between two bogies, because the game remembers only one.
- **Alternative rejected**: ask the game for a new path after the turn. It could choose another way and reverse the train again.

## R2. Every departure, not only after a reversal

- **Decision**: two moments. Right after the game reversed a train, as in 0.2 (proven in the game). In addition, when a standing train that was not just reversed starts to move with its locomotive at the rear, for example in a city that was saved that way.
- **Rationale**: the turn itself does not need a reversal before it; it restores order and direction from the current state.
- **Evidence (offline, 0.3)**: standing trains with the engine at the rear are turned as soon as they have a route and are not boarding, and drive on like the same train without the mod. A train waiting at a signal counts as standing.
- **Limit**: a train that could not be turned is tried again only after it moved or was reversed.
- **Evidence (game, 0.3, 2026-12-15)**: six standing trains were turned, five of them away from platforms.
- **Fault found in the game, fixed in 0.3.1**: a train that is almost at rest just before a return point or the end of its route is not leaving, although the bogie has no mark yet. The mod now looks for the mark up to 5 m ahead. In addition, a turn while standing no longer blocks the turn after a reversal that follows it.

## R3. Trams

- **Finding (game code)**: trams are moved by the same systems and built from the same components as trains. `TransportTrainAISystem` selects vehicles without looking at the type of track.
- **Evidence (offline)**: with the test vehicles declared as trams, all 62 turn-and-drive tests passed. Track type was the only thing changed, so this does not cover tram stops in streets or road traffic.
- **Decision**: trams are covered. Metro trains are filtered out by track type.
- **Open**: which trams have an engine at one end only. If all have one at both ends, the mod never touches them. The log will show it.

## R4. Which trains

- **Decision**: exactly one end has an engine (`TrainEngineData` on the prefab). No list in step 1.
- **Consequence, accepted by the PO**: push-pull trains are turned as well. The multiple unit BR442 counts as one-ended in the game data, so it is turned too.

## R5. Options

- **Decision**: the game's own options page for mods (`Game.Modding.ModSetting`). It stores the values outside the save and needs no further dependency.
- **Alternative rejected**: an own configuration file. More work, and the player would have to edit it by hand.

## R6. Control in the train's details (step 2)

- **Finding**: needs an own interface module next to the C# code, with its own build tools. Not researched further: the PO has not decided yet whether step 2 is needed.

## R7. Several return points in a row (0.3.2)

- **Finding (game code)**: the train AI calls `PathUtils.ExtendReverseLocations` on a new path. It finds every place where the route changes direction, lengthens the way there by the length of the train and marks the last lane with `PathElementFlags.Return`. The mark passes to `TrainNavigationLane` and then to the front bogie.
- **Decision**: after a reversal, and while a train stands, the mod adds up the lanes ahead until the next `Return`. If it is closer than 200 m plus the length of the train, the train is not turned.
- **Limit**: only the route that the game has already found is visible. If the route changes on the way, the train may run backwards until its next stop.
- **Open**: not seen in the game yet. The log states the distance: `not turned: the game reverses it again in N m`.

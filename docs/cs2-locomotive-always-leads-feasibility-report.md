# Feasibility report: the locomotive always leads its train

> **Historical.** Written before any code. The mod now works differently: it also turns trams and cargo trains, turns trains away from platforms, and uses the list in `cs2-train-type-exceptions.json` instead of the recognition rule below. The current behaviour is in the [README](../README.md).

- Date: 2026-12-14. Game 1.7.0f1 (1452.d68f), Unity 2022.3.71f1.
- Method: reading the decompiled `Game.dll` (ilspycmd 11.2.0), the data of installed train packs, and the IL of installed mods. **Nothing was tested in the game and no mod code was written.**
- Line numbers refer to ilspycmd output, not to official sources. They change with game updates.
- Labels: **[proven]** = read directly in code or data. **[inferred]** = follows from the code, not observed. **[open]** = needs a test.

## Verdict

**Feasible with limits.** Recommended: approach A, mirroring the train in place while it stands at a platform.

- The game reverses a train only while it stands, and an own system can run right after that, in the same simulation step.
- The game's own placement and lane helpers are public.
- The train data seems sufficient to tell "locomotive + coaches" from multiple units and from push-pull trains.
- Limits: the vehicles visibly swap places in one frame, and reversals away from platforms stay uncorrected in the first version.
- Main risk: position data that is kept in several places must be rewritten together. If one is missed, trains may block tracks or be drawn wrongly.

## Answers

### 1. Moment

The reversal at a terminus happens **after boarding, before departure, with the train standing**.

- `TransportTrainAISystem.Tick` ends boarding, sets the next waypoint (l.410-423) and requests a path (l.487-492). **[proven]**
- When the path arrives in a later tick, `IsReversedPath` is checked and `ReverseTrain` called (l.261-291). **[proven]** Both ends of the train are offered as path origins (`PathfindTargetSeeker.AddTrainTargets`), so the chosen path decides the direction. **[proven]**
- The train is then still at the platform. **[inferred]**
- Second case, `ReturnEndReached` (l.441-454): the path was extended past a reversal point, the train runs there, stops and reverses. This can be on any track. `EndReached` is set only below speed 0.1 (`TrainNavigationSystem`, l.632-658), so it also stands still. **[proven]**
- The first branch is used for every new path, so depot departures and returns can reverse too. **[inferred]**

### 2. Hook

**Harmony is not needed. Use an own system after `TransportTrainAISystem`.**

- `TransportTrainTickJob` is marked `[BurstCompile]` and the game ships `lib_burst_generated.dll`. **[proven]** A patch on code inside the job would therefore have no effect. **[inferred]**
- Order in `SystemOrder`: `TrainNavigationSystem` (l.323), `TransportTrainAISystem` (l.329), `TrainMoveSystem` (l.350), all in `GameSimulation`, interval 16, offset 3. **[proven]**
- Registration: `UpdateAfter<OwnSystem, TransportTrainAISystem>(SystemUpdatePhase.GameSimulation)` with the same interval and offset. The game uses this form itself (l.364). It runs before `TrainMoveSystem` writes positions.
- Component access goes through the normal `Dependency`; lane object changes go through `LaneObjectUpdater`.

### 3. Data to keep consistent

| Data | What the mod must do |
|---|---|
| `LayoutElement`, `Train.Reversed` | Reverse order and directions back. `ReverseTrain` does this and moves `IgnoreParkedVehicle` to the new first vehicle |
| `Transform`, `TrainCurrentLane`, `TrainNavigation` | `VehicleUtils.UpdateCarriageLocations` (l.1191-1286) writes them from a list of lanes, front to rear. It resets flags, distance and speed |
| `LaneObject` lists of the lanes | **Not** done by that method. Use `TrainNavigationHelpers.CurrentLaneCache` before and `CheckChanges` after |
| `TransformFrame`, `TrainBogieFrame` | Fill all 4 slots. `TrainMoveSystem` writes only one per step |
| Path and navigation lanes | The new first bogie stands elsewhere than the old one. Simplest: mark the path `Obsolete`, so the game asks for a new one |
| Pantograph flags | Recompute as in `UpdatePantograph` |
| Lane reservations, signals, lights, door side | Nothing: recalculated every tick |
| `Controller`, line, target, `PublicTransport` | Nothing: they sit on the controller entity and do not depend on order |

All of the above is **[proven]** by reading, except that a new path is the safest way **[inferred]**. `LaneObjectUpdater`, `CurrentLaneCache`, `ReverseTrain` and `UpdateCarriageLocations` are public.

Open points:

- Building the lane list when the train stands on very short lanes: each bogie remembers only a few lanes. **[open]**
- The new path could again prefer the other direction. The mod needs a guard: at most one mirroring per stop. **[open]**

### 4. Passengers and cargo

**Low risk after boarding has ended.**

- A passenger belongs to a vehicle entity, not to a place. The door position is calculated from the vehicle's current `Transform` (`CreatureUtils.GetVehicleDoorPosition`). **[proven]**
- Normally the train waits until all passengers are ready; it stops waiting 1800 simulation frames after the departure time. Those still walking are then cancelled (`ResidentAISystem`, l.1168-1176). **[proven]**
- A few exit animations may still be running and could jump with the vehicle. Cosmetic only. **[inferred]**
- Cargo is stored per wagon and does not depend on position. **[proven]**

### 5. Which trains

The prefab type is not enough: many real multiple units also have `m_AddReversedEndCarriage: false` and a separate rear cab car. Proposed rule, all conditions together:

1. The train's last vehicle in running order is an engine (`TrainEngineData`) and the first is not.
2. The engine carries no passengers (`m_PassengerCapacity` = 0).
3. The vehicle at the other end has no headlight effect.

Evidence from installed packs:

| Case | Passenger capacity of the front | Cab headlight effect on the last car |
|---|---|---|
| Locomotives (171197, 171035, 166746, 142699, 154333, 155356, 155357, 133250 EU diesel) | 0 | - |
| Fronts of multiple units (ICE-T, BR 442, 422-426, 612, 463, Talent 2, FLIRT) | 50-264 | yes |
| Plain coaches (171195, 166746, 153513, 142699) | - | **no** |
| Driving trailers (142699 `Dostowagen-DBR2nd`, 153513 `Dostostw-DBR01/02/03`) | - | **yes** |

- The effect is the same asset on locomotives and driving trailers (`de32f8ad…`); it is placed as a left/right pair at the cab end. That it is the headlight is **[inferred]** from this placement. On the BR 146 a second asset (`c83cc079…`) has this role.
- In the game it should be visible through the prefab's `Effect` buffer, where the effect has `LightEffectData`. **[open]** To be confirmed by a log in the first version.
- Trains with a locomotive at both ends are left alone, because both ends are engines.
- Two locomotives in front (2+22 in 167100) work too: mirroring restores the whole original order.
- 133250 `EUPassengerEngineDiesel` pulls cars named "DMU Car" without a cab. The rule treats it as a locomotive train.
- A pack whose driving trailer has no such light would be misread. An exclusion list can be added if this occurs. Vanilla trains were not in the scan. **[open]**

### 6. Scope

- `TrainData.m_TrackType == Train` excludes trams and metro. This filter is essential: they use the same components and the same AI system, and several installed trams also have no reversed end car. **[proven]**
- Cargo trains work by the same method (first vehicle a wagon, last an engine). Their engines have another prefab type without passenger capacity, so condition 2 does not apply.
- **PO decision:** passenger only, or cargo too. Recommendation: passenger first, cargo second.

### 7. Savegame

**No own saved data needed.**

- `Train`, `LayoutElement`, `TrainCurrentLane` and `TrainNavigation` are saved; `Controller` and the frame buffers are rebuilt on load. **[proven]**
- A wrong-way train is recognised from its order alone, so the mod needs no memory, and it also corrects trains in existing saves at their next stop.
- After removal, ordinary valid trains remain; the game reverses them as before. **[inferred]**
- Saving runs in another phase (`SaveGameSystem` in `MainLoop`), and the whole change is made within one simulation step, so a save should not catch it half done. **[inferred]**

### 8. Other mods

Static check of the installed versions:

| Mod | Finding |
|---|---|
| Railway Signals 157965 | Only reads train lanes and layout. Its signal system runs before `TrainNavigationSystem` |
| Transit Planner 160828 | **Writes** a flag into `TrainNavigationLane` (line priority). A new path clears these lanes, so it should set them again. **[inferred]** |
| Extended Transport Manager 74238, Train Visuals 95885, First Person Camera 79237 | No writes to train components found |
| Write Everywhere 92908, Smart Transportation 90264 | Only read the layout. Write Everywhere derives car numbers from the order and watches for changes |
| Better Boarding 141997 | Uses the layout to find late passengers. Worth watching in the test |
| Parking Lot Tool 161156 | Only mentions the system name; no use in its code found |

No installed mod was found that replaces or patches `TransportTrainAISystem`. Train Consist Manager 157622 is not installed. A static check cannot exclude effects through reflection.

### 9. Looks and cost

- **Visible:** the locomotive and the coaches swap ends in one frame. The train covers the same stretch of track, because it consists of the same vehicles.
- If only the current frame slot were written, the vehicles would slide through each other for 16 simulation frames (`ObjectInterpolateSystem.CalculateTransform`). Filling all 4 slots gives a clean cut. **[inferred]**
- It cannot be hidden completely, only limited to trains standing at a platform.
- **Cost:** one check of the train controllers every 16 frames, plus one extra path request per correction. Expected to be negligible; not measured. **[open]**

## Approaches compared

| | Approach | Assessment |
|---|---|---|
| **A** | Mirror in place | **Recommended.** Same footprint, needs no free track, uses public game methods |
| B | Move only the locomotive | Needs free track ahead, often missing at a terminus (buffer stop), and the train no longer fits its stop |
| C | Remove and spawn again | Passengers, cargo, line and vehicle identity must be carried over. Highest risk |

## Risks of approach A

| Risk | Effect | Answer |
|---|---|---|
| Lane object lists wrong | Other trains stop for a ghost or run through | Use the game's own cache and updater; offline test against the real `Game.dll`; test on a copy of the save |
| Short or branching lanes at the platform | Train placed wrongly | If the lane list is not complete and connected, skip the train and log it |
| New path turns the train again | Repeated swapping | At most one mirroring per stop |
| Game update changes train code | Mod breaks | Re-check the methods named here after every update |

## Effort estimate

Rough estimate, in working sessions:

| Step | Sessions |
|---|---|
| 0.1 detection only, log | 1 |
| 0.2 mirroring at platforms, with offline tests | 2-3 |
| Fixes after test rounds in the game | 1-3 |
| Cargo, depots, reversals away from platforms | 1-2 each, optional |

## Smallest first version

**0.1, log only.** It changes nothing in the city. For every reversal it writes: train, vehicles in order, place (platform or not), speed, boarding state, and the decision with its reason. This checks questions 1, 2 and 5 in the game at no risk to the save.

**0.2, first visible result.** Passenger trains on train track, only at platforms, only after boarding.

PO test for 0.2, on a copy of the save:

1. A Taurus with UIC-X coaches at a terminus: the locomotive leads on departure.
2. The same train over several round trips: no repeated swapping, no jam.
3. Other trains use the same platform afterwards.
4. An ICE-T, a train with a driving trailer, a tram and a metro: unchanged.
5. Save and load with the train at the platform; then load without the mod.

## Decisions for the PO

1. Accept the visible swap at the platform? Without it there is no approach A.
2. Passenger trains only at first, or cargo too? Recommendation: passenger first.
3. Platforms only at first? Recommendation: yes. A train reversed elsewhere would run wrong way round until its next stop.
4. Start with 0.1 (log only), or go straight to 0.2? Recommendation: 0.1, because it confirms the open points cheaply.

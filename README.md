# Locomotive Always Leads

A code mod for **Cities: Skylines II**. When a train or tram is about to leave with its only engine at the rear, the mod turns it round on the spot, so that the engine leads again.

## The problem

When the game reverses a train, for example at a terminus, it leaves every vehicle where it is and drives the other way. Multiple units with a cab at both ends do not mind. A train made of one locomotive and coaches or wagons then runs with the locomotive at the back, pushing the whole train. Real railways do that only with push-pull trains, which have a driver's cab at the other end; ordinary coaches and wagons have none.

## What the mod does

- It checks every departure: at platforms, at the end of a line, after a reversal on open track, when leaving a depot, and for trains that were saved backwards.
- A train that would leave with its engine at the rear is mirrored in place: same stretch of track, same direction of travel, the coaches in their original order behind the engine. Passengers and cargo stay on board.
- Passenger and cargo trains and trams are handled alike.
- The swap is instant. There is no animation and no run-round.
- Trains that change direction several times within a short distance are not turned each time: if the game is about to reverse a train again within 200 m plus the length of the train, the mod waits until the manoeuvre is over.

It leaves alone:

- trains and trams with an engine at both ends in the game data (the passenger trains, trams and metro of the base game, and many multiple units); the cargo trains of the base game have their engine at the front only, so they are turned;
- known multiple units and push-pull trains with a driver's cab at both ends whose game data shows an engine at one end only (list of exceptions, below);
- metro trains and single cars, unless the list of exceptions says otherwise;
- trains that are moving or still boarding, until they stand ready to leave.

## Options

The mod has a page in the game's options:

- a switch, "Keep the engine in front": "No" or "Yes, trains and trams" (the default);
- a button that reads the list of exceptions again without restarting the game;
- a line that shows how many types are never turned and always turned, or why the file could not be read.

Settings are kept in the game's settings folder, never in a save.

## List of exceptions

`cs2-train-type-exceptions.json` is installed next to the mod's DLL. It holds exact prefab names of engines in two lists; `//` comments are allowed.

```jsonc
{
  // Never turned: a driver's cab at both ends, although the game data shows an engine at one end only.
  "neverTurn": [ "BR612GenericEngineCar01" ],
  // Turned although the mod would leave them alone by default: single cars, metro with an engine at one end.
  "alwaysTurn": [ "komurkaTatraT6A5" ]
}
```

- A name in both lists is not turned; the log warns about it.
- An `alwaysTurn` entry for a train with an engine at both ends changes nothing; the log notes it.
- If the file is missing or damaged when the game starts, no train is turned. If a reload fails, the previous list stays in use.
- The mod logs the exact name of every engine type the first time it sees it, so you can copy names from the log.
- An update of the mod will probably replace the file, together with any changes you made. Keep a copy of your changes.

Version 1.0.0 ships with 51 types in `neverTurn` and 4 single cars in `alwaysTurn`, all from assets on Paradox Mods.

## Known limitations

- The swap is visible: the whole train changes ends at once.
- Multiple units and push-pull trains that are not on the list, and whose game data shows an engine at one end only, are turned engine first. Add them to `neverTurn`.
- Types are recognised by exact prefab name; a renamed or new asset needs a new entry.

## Savegames

The mod stores nothing in the save. A turned train is an ordinary train, so the mod is meant to be removable at any time. Removing it from a running city has not been tested yet.

## Compatibility

Tested on game version 1.7.0f1. Not tested together with other mods that change how trains drive or reverse.

## How it works

The game reverses trains in `TransportTrainAISystem` by calling `VehicleUtils.ReverseTrain`, which flips the order and direction of the vehicles but not their positions. The mod runs two systems in the `GameSimulation` phase:

- `TrainOrderSnapshotSystem`, before the train AI, records the order of every train;
- `TrainDepartureSystem`, after the train AI, finds trains that were just reversed or stand with the engine at the rear, decides with `TrainTurnDecision`, and lets `TrainTurner` place the vehicles again along the same lanes, the way the game places a new train.

No Harmony patches are used.

## Building

Requirements: the Cities: Skylines II modding toolchain (set up from the game's options, it sets `CSII_TOOLPATH`) and the .NET SDK.

```powershell
dotnet build -c Release
```

The build does **not** install the mod: the project replaces the toolchain's `DeployWIP` target. Copy the folder in `bin\package` yourself, with the game closed.

Offline test, which runs the game's own `Game.dll` code without the game (needs the .NET 10 SDK and the toolchain's `CSII_MANAGEDPATH`):

```powershell
powershell -ExecutionPolicy Bypass -File tests\offline\cs2-build-and-run-offline-train-test.ps1
```

## Log

`Logs/CS2LocomotiveAlwaysLeads.log` in the game's data folder holds the version, the list of exceptions, every new train type with its exact name, and problems. Single turns are logged only at the log level DEBUG.

## Translations

The texts of the options are in `src/Localization`, one JSON file per language, named like the game's language (`en-US.json`). A new file is picked up by the build; texts that are missing appear in English.

## Licence

[MIT](LICENSE). Made with the help of Claude Code.

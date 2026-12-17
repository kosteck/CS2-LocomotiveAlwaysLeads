# Changelog

All notable changes to this mod are listed here. Versions follow [Semantic Versioning](https://semver.org/).

## [1.1.0] - 2026-12-17

### Added

- The player's own list of exceptions, `ModsData/CS2LocomotiveAlwaysLeads/cs2-my-train-type-exceptions.json`. Updates of the mod do not change it, and it decides for types that are also in the mod's list.
- Options page: a button that opens the folder of that list, and a line with its status.

### Changed

- After an unexpected error the mod stays off only until the next city is loaded, not until the game is restarted, and its options page says so.

## [1.0.0] - 2026-12-16

First public version, published on Paradox Mods as "Locomotive Always Leads".

### Added

- Trains and trams with their only engine at the rear are turned on the spot before they leave, so that the engine leads. Every departure is checked, not only at platforms.
- Trains that the game will reverse again within 200 m plus their own length are not turned for that short stretch.
- List of exceptions in `cs2-train-type-exceptions.json` next to the DLL: `neverTurn` (51 types with a driver's cab at both ends) and `alwaysTurn` (4 single cars: Tatra T3SU, T6A5, T6C5, MTTA-2).
- Options page: switch to turn the mod off, button to reload the list of exceptions, status of the list.
- English and Polish texts for the options.

### Not included

- Development versions 0.1 to 0.3.3 were never published.

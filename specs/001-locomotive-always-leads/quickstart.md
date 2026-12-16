# Quickstart: checking step 1

## Offline (Claude)

```powershell
dotnet build -c Release
powershell -ExecutionPolicy Bypass -File tests\offline\cs2-build-and-run-offline-train-test.ps1
```

Expected: no warnings, `failures=0`. New cases: branching track, departure without a reversal before it, trams, mode "off".

## In the game (PO), one round

1. Terminus: the train leaves locomotive-first.
2. The station where the Chirpmas Express was refused on 2026-12-15 (x=268 z=-270): it leaves locomotive-first.
3. Depot exit: after its reversal on the way, the train goes on locomotive-first.
4. A city loaded with a train that runs backwards: it is right after its next stop.
5. A tram line with a terminus: trams run as before or engine-first, without getting stuck.
6. Options: "off" stops all turning; the choice is kept after a restart.

Claude reads the log meanwhile and compares it with what the PO saw.

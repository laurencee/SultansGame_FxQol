# Sultan's Game Fx QoL development

## What the mod does

Sultan's Game Fx QoL is a BepInEx plugin. Event Sort, its first feature, helps players choose characters for unstarted events. When an event displays attribute checks, the mod temporarily ranks characters in the current hand group. Eligible characters appear first, then characters rank by the sum of their current values for the displayed attributes, highest first. When ranking with a slot selected, matching cards go first, matching characters are scored, and nonmatching cards follow the underlying hand order.

Character cards show the game's attribute icons and current values, including zero and negative values, below the card name by default. Hovering an icon uses the game's tooltip when supported. Rearranging ranked cards pauses automatic ranking until you use the hand-sort button or open an event anew. Closing the event clears the overlays and restores the prior hand order.

Event character labels is a separate feature that shows named participants beneath map event titles.

## Project setup

- The project lives in `src/SultansGameFxQol`. `FxQolPlugin` is the BepInEx entry point and starts Event Sort, whose code lives in the `EventSort` folder. Event Sort uses runtime hooks because the official Workshop docs expose content editing but list no hooks for live hand ordering or card overlays.
- Build against the Windows x64 IL2CPP game with BepInEx `6.0.0-be.793` and its generated interop assemblies. Launch the game once with the loader on a fresh install to generate `BepInEx/interop`. The project reads dependencies from the installation, so keep game and loader binaries out of Git.

## Build and deploy

To build without installing, run from the repository root in PowerShell 7.

```powershell
.\build.ps1 -BuildOnly
```

By default, the script finds the Steam install, builds the plugin, and installs it. See the [build and install instructions](README.md#build-and-install) for options. For a direct project build, supply the `GameDirectory` MSBuild property. The loader log is `BepInEx/LogOutput.log` and the plugin config is `BepInEx/config/local.sultansgame.eventsort.cfg`.

## Documentation

- Keep `README.md` to top-level features and user help. Omit minor feature behavior and implementation details. Ask the owner when unsure whether a change belongs there.

## Runtime changes and tests

- The native hooks are gated by the `GameAssembly.dll` hash for Steam build `25901963`. After a game update, verify the generated interop and native signatures before changing the hash. Preserve the original IL2CPP `MethodInfo` when forwarding the native comparator.
- Keep event rank temporary. Preserve native slot eligibility and the player's saved hand order.
- For placement tests, back up the active Steam profile under `%USERPROFILE%/AppData/LocalLow/DoubleCross/SultansGame/SAVEDATA/` and use an untouched event. Use **Reverse Current Event** to undo your placement and verify the card and slot returned to their prior state. Close the event and check the prior hand order. Get the player's permission before clicking **End Day**.

# Sultan's Game Fx QoL

This BepInEx plugin adds event sorting, participant labels and book stats to Sultan's Game. Start with the [README](README.md).

## Build and documentation

- Run `.\build.ps1 -BuildOnly` from the repository root in PowerShell 7 to build, or omit `-BuildOnly` to install with the game closed. See [Build and install](README.md#build-and-install) for prerequisites and options.
- Keep game and loader binaries out of Git and reference them from the installed game directory.
- Keep [README.md](README.md) to top-level features and user help. Ask the owner when inclusion is unclear.

## Game data and save lookups

- Read one snapshot of `%USERPROFILE%/AppData/LocalLow/DoubleCross/SultansGame/SAVEDATA/<active Steam ID>/auto_save.json`. Give its round and save time when reporting current state.
- Match saved IDs to the installed game's `Sultan's Game_Data/StreamingAssets/config` definitions and use the sibling `i18n/en/config.json` for English names. Parse JSONC with comments and trailing commas, preserving duplicate keys as separate entries. Map Chinese tag names in `cards.json` to runtime codes via `tag.json`.
- Verify ownership for each copy. The `cards` array and bag numbers also include hidden starting cards and merchant stock. For equipment, apply saved tag changes to the base definition and require a positive effective `own`. For other cards, use the copy's origin and event slot to verify acquisition or player control. Generation history alone cannot establish possession.
- Locate each copy in the hand, nested `equips` or event slots. Identify its wearer or event and check whether it is free or removable. For placement, confirm the target event and slot are open for placement in the same snapshot and the copy meets the slot conditions. Report uncertainty about ownership, availability or eligibility.

## Runtime changes

- Limit definition handling to cases reachable in the shipped game data.
- Keep event ranking temporary and preserve native slot eligibility and the player's saved hand order.
- Attempt startup on every game build regardless of hash. Prefer supported APIs and capability checks over fixed addresses or compiler-generated ordinals. Resolve, validate and install hooks at startup, rolling back partial setup and disabling only the affected feature on failure.
- Before a native detour, verify the current build's generated interop signature, native signature and resolved executable target. Forward the original IL2CPP `MethodInfo` with the native hand comparator.
- To disassemble a game method offline, take the token passed to `GetIl2CppMethodByToken` in current-build interop's static constructor, find the assembly's `Il2CppCodeGenModule` via its `.rdata` name string in `GameAssembly.dll`, and follow the method-pointer table entry at `(token & 0xFFFFFF) - 1` to the method in the `il2cpp` section.
- For attributes displayed by the event, reuse the attribute-view fonts in Event Sort. When an overlay uses a localized text style, resolve that style on each refresh. Apply each font with its own material (see [GameAssets.cs](src/SultansGameFxQol/GameAssets.cs)).
- Create overlay text under an object active in the hierarchy so TextMeshPro runs `Awake` before configuration. Deactivate only after setup.

## Live placement tests

- Back up the active Steam profile and use an untouched event. Undo the placement with **Reverse Current Event**, verify the card and slot are restored, then close the event and check the prior hand order. Get the player's permission before clicking **End Day**.

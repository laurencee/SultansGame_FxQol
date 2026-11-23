# Sultan's Game Fx QoL development

## What the mod does

Sultan's Game Fx QoL is a BepInEx plugin. Event Sort temporarily ranks non-book characters, equipment and eligible support items in the current hand group when an unstarted event displays attribute checks. Eligible scored cards appear first, ordered by their total across the displayed attributes, highest first. Equipment, meaning non-character cards with the `equipment` tag, always shows its stats like a character but ranks after scored characters and support items, ordered the same way. Item rerolls break ties, then cards follow the underlying hand order. Consumable attributes and rerolls are counted per copy. When a slot is selected, matching cards go first and nonmatching cards follow the underlying hand order. Selecting a slot narrows ranking and overlays to the displayed attributes through which a card in that slot raises the event's rolls, including party-wide totals; when a roll is not a plain sum of stats, or the slot also needs an undisplayed attribute, all displayed attributes apply.

Scored cards in the hand and in player slots show the game's attribute icons and current values, including zero and negative values, below the card name by default. When an event has no displayed attributes and all stat requirements in manually filled player slots check one shared attribute directly on characters, such as Stealth in Fire of Punishment, Event Sort shows that value only on character cards in the hand and manually filled player slots and uses the game's normal hand ordering. The default placement leaves room for a two-line name, so overlays line up across cards. Values in an overlay share one font size, and an overlay that does not fit shrinks as a whole. The overlays stay visible while the event is in progress. Hovering an icon uses the game's tooltip when supported. Rearranging ranked cards pauses automatic ranking until you use the hand-sort button, start the event, or close it. Closing the event clears the overlays and restores the prior hand order.

Event character labels is a separate feature that shows named participants beneath the titles of map events the game shows expanded; a collapsed event gets labels once the first hover expands it. Characters labelled **Requires** are listed whether or not the player has them; **Optional** ones, including those in slots that also accept non-character cards, only when the player has them. An untimed event also shows **Requires You** when every start choice needs the player card. The Encyclopedia map label lists Lady Becky only when the current card is Gold tier.

Book stats is a separate feature that shows the nonzero attribute gains of each book, a card with the `read` tag, in the hand, bags and event slots, but not the gallery or result previews. The gains come from the book's reading event, a two-slot event in which one slot accepts only that book: the direct attribute changes the reader gets from the first main settlement without a condition, plus any unconditional prior and extra settlements. Earlier conditional settlements are ignored. The card's own attribute tags are shown instead when the book has no reading event or no such main settlement, when a change cannot be read, e.g. a random or chosen one, or when reading events disagree. Below the gains, a red **Req** heading lists the attribute thresholds of the event's reader slot. Named readers who bypass the threshold are ignored. No requirement is shown when the reader slot is optional, reading events disagree, or the thresholds cannot be listed as one set, e.g. alternatives with different thresholds. Book stats uses the Event Sort placement and size settings.

## Project setup

- The project lives in `src/SultansGameFxQol`. `FxQolPlugin` is the BepInEx entry point and starts Event Sort, whose code lives in the `EventSort` folder. Event Sort uses runtime hooks because the official Workshop docs expose content editing but list no hooks for live hand ordering or card overlays. Book stats lives in the `BookStats` folder and reads gains and requirements from the game's loaded event definitions rather than the config files.
- Event Sort normally copies fonts and icons from the event's attribute views. Overlays for slot requirements and Book stats look them up through `GameAssets`. The game localizes text by text style, a role in the active language's `textstyle.json` such as `@RITE_TITLE`, and a text shows its prefab font until its translation component starts. Resolve a localized font by its style on each refresh instead of caching a font copied from live text, and apply a font together with its own material.
- Create overlay text only under a GameObject that is active in the hierarchy, and deactivate it only after setup. Unity defers `Awake` for inactive objects, and TMP's `Awake` then resets wrapping, font size limits and raycast target.
- Build against the Windows x64 IL2CPP game with BepInEx `6.0.0-be.793` and its generated interop assemblies. Launch the game once with the loader on a fresh install to generate `BepInEx/interop`. The project reads dependencies from the installation, so keep game and loader binaries out of Git.
- Game definitions are JSONC files, with comments and trailing commas, under `Sultan's Game_Data/StreamingAssets/config`, e.g. `cards.json` and `tag.json`. Some objects repeat a key as separate entries, so use a parser that keeps duplicates. Card definitions key tags by Chinese name, and `tag.json` maps each name to the runtime `code`, e.g. 装备 → `equipment`.

## Build and deploy

To build without installing, run from the repository root in PowerShell 7.

```powershell
.\build.ps1 -BuildOnly
```

By default, the script finds the Steam install, builds the plugin, and installs it. See the [build and install instructions](README.md#build-and-install) for options. For a direct project build, supply the `GameDirectory` MSBuild property. The loader log is `BepInEx/LogOutput.log` and the plugin config is `BepInEx/config/local.sultansgame.eventsort.cfg`.

## Documentation

- Keep `README.md` to top-level features and user help. Omit minor feature behavior and implementation details. Ask the owner when unsure whether a change belongs there.

## Runtime changes and tests

- Do not add or change code for cases only custom content can reach, such as Workshop or modded definitions that use forms the shipped definitions never use.
- Attempt startup on every game build regardless of hash. Prefer supported APIs and semantic capabilities over fixed addresses or compiler-generated ordinals. Resolve and validate hooks at startup. If resolution, validation, or installation fails, roll back partial setup and disable only the affected feature. Keep the vanilla game playable.
- For native hooks, verify the generated interop and native signatures and the resolved executable target before detouring. Preserve the original IL2CPP `MethodInfo` when forwarding the native comparator.
- To disassemble a game method offline, take the token its interop type's static constructor passes to `GetIl2CppMethodByToken`, using interop regenerated for the current game build. In `GameAssembly.dll`, find the assembly's `Il2CppCodeGenModule` through its name string in `.rdata`. Its method-pointer table entry at row − 1 (the row is the token's low 24 bits) holds the address of generated code in the `il2cpp` section.
- Keep event rank temporary. Preserve native slot eligibility and the player's saved hand order.
- For placement tests, back up the active Steam profile under `%USERPROFILE%/AppData/LocalLow/DoubleCross/SultansGame/SAVEDATA/` and use an untouched event. Use **Reverse Current Event** to undo your placement and verify the card and slot returned to their prior state. Close the event and check the prior hand order. Get the player's permission before clicking **End Day**.

# Sultan's Game Fx QoL

A BepInEx quality-of-life plugin for Sultan's Game that surfaces card stats, event participants, book bonuses, and slot rewards directly on the board.

Press **F8** in game (once loaded into a save or new game) to toggle any feature or adjust overlay placement and size.

## Event Sort

<details>
<summary>Event Sort preview</summary>
<img width="1520" height="964" alt="event_sort_preview" src="https://github.com/user-attachments/assets/370c4725-c540-4ca2-9f69-807d9dd20eab" />
</details>

- Shows the stats an event checks directly on characters, equipment, and support items in your hand and in player slots.
- Selecting a slot temporarily sorts your hand from highest to lowest total across those stats—eligible characters and support items first, followed by equipment.
- Also highlights and sorts by a single shared attribute requirement when an event has no dice rolls (e.g. Physique in *Sacred Procession*).
- Hover any stat icon for its tooltip. Rearranging cards in your hand pauses sorting (click the hand-sort button to resume), and closing the event restores your original hand order.

## Event Character Labels

<details>
<summary>Event Character Labels preview</summary>
<img width="615" height="218" alt="event_character_labels_preview" src="https://github.com/user-attachments/assets/86ee72a4-9f67-4491-80eb-318c6942afb7" />
</details>

- Lists named characters beneath map event titles so you can see who is needed or eligible at a glance.
- Always shows required characters, plus optional ones you currently have (**You** first).
- Updates as you place or remove cards, and skips routine activities (e.g. *House of Delights*) and auto-placed characters.

## Book Stats

<details>
<summary>Book Stats preview</summary>
<img width="586" height="403" alt="book_stats_preview" src="https://github.com/user-attachments/assets/fb89e564-6db7-4151-973b-f74f64cf0376" />
</details>

- Displays the stat gains of books right on the card across your hand, bags, and event slots.
- Shows any reading stat requirements (e.g. at least 3 Wisdom) beneath a red **Req** label.

## Slot Reward Preview

<details>
<summary>Slot Reward preview</summary>
<img width="1542" height="695" alt="image" src="https://github.com/user-attachments/assets/03bb6e48-d683-4254-8b19-0900ebd8e854" />
</details>

- Previews the personal stat and equipment-slot gains a character can earn from activities like training, reading, and meals—including bonuses from equipment the event equips on them (e.g. Rod of Life) and meals opened through **Methinks**.
- Appears on empty slots and updates live as you place or remove cards.
- Hover any icon for its tooltip; an icon with no number means the amount depends on your setup.

## Build and install

**Requirements:**
* Windows x64 Steam version of Sultan's Game
* [BepInEx `6.0.0-be.793` (Unity IL2CPP)](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip)
* [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows)
* [.NET 6 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/thank-you/sdk-6.0.428-windows-x64-installer)

BepInEx bleeding-edge build required because Sultan's Game uses Unity IL2CPP, which stable BepInEx 5 does not support ([all builds](https://builds.bepinex.dev/projects/bepinex_be))

**Install instructions**
1. **Install BepInEx:** Extract BepInEx into the game folder, launch the game once to generate `BepInEx/interop`, then close it ([installation guide](https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html)).
2. **Build and install the plugin:** With the game closed, run [build.ps1](build.ps1) in PowerShell 7 from the repository root:
   ```powershell
   .\build.ps1
   ```
   This locates your Steam install, builds the Release DLL, installs it to `BepInEx/plugins/`, removes any legacy `SultansGameEventSort.dll`, and keeps existing settings. Use `-BuildOnly` to skip installation or `-GameDirectory "<path>"` for a custom game folder.
3. **Verify:** Launch the game and open an event with stat checks, or check `BepInEx/LogOutput.log` for `Event Sort hooks active`.

The plugin attempts to load on any game build; if a feature's hooks fail compatibility checks or fail to install, only that feature is disabled and the reason is logged.

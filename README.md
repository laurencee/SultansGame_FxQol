# Sultan's Game Fx QoL

Press **F8** to open the plugin menu in game when loaded into a save (or a new game start).

## Event Sort

<details>
<summary>Event sort feature preview</summary>
<img width="3041" height="1929" alt="event_sort_preview" src="https://github.com/user-attachments/assets/370c4725-c540-4ca2-9f69-807d9dd20eab" />
</details>

Open an event with stat checks to see the relevant stat values below the names of character cards, equipment and eligible support items such as Intelligence.
Cards in the hand and in player slots continue to show their stats while the event is in progress.
Select a slot to rank the cards that fit it. Eligible scored cards appear first, sorted from highest to lowest total across those stats. Equipment follows the characters and support items, sorted the same way. Equipment that cannot fill the selected slot still sorts by its stat total after the cards that fit.
When an event lists no roll stats but its character slots share a single attribute requirement, Event Sort shows and sorts characters and equipment by that attribute, e.g. Physique in Sacred Procession.

Hover over an icon for its tooltip. Rearranging cards pauses sorting. Use the hand-sort button to resume, or close the event to restore the previous hand order.

## Event character labels

<details>
<summary>Event sort feature preview</summary>
<img width="615" height="218" alt="event_character_labels_preview" src="https://github.com/user-attachments/assets/86ee72a4-9f67-4491-80eb-318c6942afb7" />
</details>

Map events show named participants beneath the title when the event requires them or a slot optionally accepts them. Required characters always appear; optional ones appear only when you have them.

**You** appears first. A character's entry disappears when placed and returns when removed. Automatically placed characters and routine activities such as House of Delights are excluded.

## Book stats

<details>
<summary>Book stats feature preview</summary>
<img width="586" height="403" alt="book_stats_preview" src="https://github.com/user-attachments/assets/fb89e564-6db7-4151-973b-f74f64cf0376" />
</details>

Books in your hand, bags and event slots show the attributes they grant, using the same placement and size as Event Sort. When reading a book needs certain attribute values, such as at least 3 Wisdom, they appear beneath a red **Req** heading. Turn it on or off in the **F8** menu.

## Slot Reward Preview

Event slots show the personal gains a character can receive from activities such as training, reading and sharing a meal. This includes advertised bonuses from equipment, such as the Rod of Life's Charisma and Physique. The preview starts on the empty slot and updates when you place or remove cards. An icon by itself means the amount depends on the setup. Hover over the icon for the game's tooltip.

Slot Reward Preview starts enabled and has its own toggle in the **F8** menu. It shares placement and size settings with Event Sort and Book Stats. The default placement centers rewards in the slot. Equipment-slot gains use the game's empty-slot icon, including the mount icon for Animal Handling. For food used in **Methinks**, the preview appears on the participant slots of the meal event it opens.

## Build and install

Requires the Windows x64 Steam version of Sultan’s Game, BepInEx `6.0.0-be.793` for Unity IL2CPP, PowerShell 7, and a .NET SDK that can target `net6.0`. The plugin attempts to load on any game build. If a feature's hooks fail their compatibility checks or fail to install, that feature is disabled and the reason is logged.

1. Extract BepInEx into the game directory. Launch the game once to generate `BepInEx/interop`, then exit. [BepInEx IL2CPP installation guide](https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html)
2. With the game closed, run [build.ps1](build.ps1) from the repository root in PowerShell 7.
   The script finds the game in your Steam libraries, builds the Release DLL, and installs it in `BepInEx/plugins/`. It removes the old `SultansGameEventSort.dll` if present. Existing settings carry over. Use `-BuildOnly` to skip installation or `-GameDirectory` to point to a custom install.

3. Launch the game and open an event with attribute checks. You can also check `BepInEx/LogOutput.log` for `Event Sort hooks active` to confirm the plugin loaded.

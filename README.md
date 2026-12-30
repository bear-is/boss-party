# Boss Party

An add-on for **Easy HKMP** (Hollow Knight multiplayer) that keeps everybody together in boss fights, the Colosseum of Fools and Godhome. For Hollow Knight 1.5.12620. This is a test version.

- **Hall of Gods and pantheons:** one player starts, everybody in the room comes along.
- **Come back to a fight:** outside of trials and pantheons a death is a normal death, and you can walk back into the same fight.
- **Colosseum and pantheons:** you go down instead, watch, and come back with the next wave or after 20 seconds. If everybody is down, it starts over.
- **Everybody in the arena wins a Colosseum trial,** and nobody walks out by accident while it runs. `/credit` gives your won trials to the others in the room.
- **Fewer broken fights:** bosses keep their health and Colosseum waves keep coming when the player whose game runs the room leaves.
- **Hits on one player no longer freeze the game for the others.**
- **Result after a won fight:** damage, hits taken and downs of everybody.
- **In the pause menu:** Skins, Back to Bench (without disconnecting) and Unstuck. You are also brought out of walls automatically.
- Chat commands: `/bench`, `/unstuck`, `/stay` (do not go along with a fight).

## Install
Everybody in the game needs it.

Install Easy HKMP first and close the game. Then:

- **Windows:** download [Install-BossParty.bat](https://github.com/bear-is/boss-party/releases/latest/download/Install-BossParty.bat) and double-click it. Windows may warn about it because it is not a signed program: choose *More info*, then *Run anyway*.
- **Linux and Mac:** paste this into a terminal:
  ```
  curl -fsSL https://github.com/bear-is/boss-party/releases/latest/download/install.sh | bash
  ```
- **By hand:** download `BossParty.zip` from [the latest release](https://github.com/bear-is/boss-party/releases/latest) and put the `BossParty` folder into the `Mods` folder, next to `HKMP`.

## Updates
Each time the game starts, the mod downloads the newest version from this page and runs it. It only runs versions signed with the author's key. Without internet it uses the last one. To stop this, remove the mod.

## Build
Set `HK_MANAGED` to the game's `Managed` folder (with the Modding API and HKMP installed). Build `mod`, sign it with `tools/sign`, then build `loader`.

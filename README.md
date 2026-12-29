# Boss Party

An add-on for **Easy HKMP** (Hollow Knight multiplayer) that keeps everybody together in boss fights, the Colosseum of Fools and Godhome. For Hollow Knight 1.5.12620. This is a test version.

- **Hall of Gods and pantheons:** one player starts, everybody in the room comes along.
- **Going down instead of dying:** you watch, then come back with the next Colosseum wave or after 20 seconds in a boss fight. If everybody is down, the fight starts over.
- **Fewer broken fights:** bosses keep their health and Colosseum waves keep coming when the player whose game runs the room leaves.
- **Hits on one player no longer freeze the game for the others.**
- Chat commands: `/bench` (last bench, without disconnecting), `/unstuck`, `/stay` (do not go along with a fight).

## Install
Everybody in the game needs it.

1. Install the Modding API and Easy HKMP first.
2. Download `BossParty.zip` from [the latest release](https://github.com/bear-is/boss-party/releases/latest).
3. Put the `BossParty` folder into the `Mods` folder, next to `HKMP`.

## Updates
Each time the game starts, the mod downloads the newest version from this page and runs it. It only runs versions signed with the author's key. Without internet it uses the last one. To stop this, remove the mod.

## Build
Set `HK_MANAGED` to the game's `Managed` folder (with the Modding API and HKMP installed). Build `mod`, sign it with `tools/sign`, then build `loader`.

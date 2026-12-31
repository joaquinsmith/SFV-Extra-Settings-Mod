# SFV Extra Settings Mod: technical notes

Made for `StreetFighterV.exe` version 07.011 (internal date `0x648ad3a4`). The mod checks that date and the first bytes of every function before touching anything. If something differs, it logs `aborted` and does nothing.

## What happens when you press PLAY

1. The launcher checks that the game is not already open.
2. If any switch is on, it starts `runtime\pythonw.exe engine\sfv_mod.py`, which waits for the game window. It is a single process for everything.
3. It opens `StreetFighterV.exe` in the game folder directly. If the game itself needs Steam, that is up to the game.
4. `sfv_mod.py` attaches Frida and loads `assignments.js`, `commands.js` and `sfv_mod.js` as one script.

With every switch off, nothing is attached.

## How each part works

**Controls.** At the start of a fight the mod reads the character's command table (BCM) and recognizes the character by it. `assignments.js` says which move goes in each slot. LB and LT are hidden from the game and nothing is typed: when the game asks which move is next, the mod shows it the complete command, with that move as the only candidate, and then leaves the memory as it was. The game still decides whether the move is allowed (meter, cancels, V-Trigger).

- A press that cannot come out yet is remembered for 15 frames. If it never can, nothing comes out.
- LB + X or A is the EX version, in either order, within 2 frames. LB alone never spends meter.
- Follow-ups: the game only offers each one at its moment. A new LB press picks the one for that direction.
- Holding LB: the script of some moves asks whether the button is still down. While LB is down, those two functions answer yes for that button and that player.
- V-Reversal or V-Shift: the list of allowed moves only has V-Reversal while blocking, only V-Shift while standing, and both on wake-up. V-Shift is used whenever it is there.

**Instant charge.** Sets direction charges to 1 frame. Button charges are not changed. It also affects the CPU.

**Costumes.** Only in Arcade. Rivals change on the SFV path only; your character can change on any path. If the path is not recognized for certain, nothing changes and the log says `unknown_path`. Only the copy used by the fight is changed, never your saved choice.

**Stages.** Only in Arcade, SFV path. The game has already picked the stage; only the copy about to be loaded is changed. The stored run is not touched. The bonus stage is left alone.

**Not done on purpose: random rivals.** At the end of an Arcade run the game reports the rivals to its server. With changed rivals that report would not match the game's own list, and there is no way to know how the server would treat it.

## Addresses (relative to the start of `StreetFighterV.exe`)

| Function | Address |
|---|---|
| Fight frame | `0x372d00` |
| Set up a character (code, costume, color) | `0x7c6d80` |
| Stage of the Arcade fight, right before loading it | `0x5c27dd` |
| An Arcade run starts | `0x5321c0` |
| Online match flag | `0x7b7260` |
| Move selector (replaced for LB / LT) | `0x4cb550` |
| Command recognizer (only asked) | `0x4c9e40` |
| "Is the button still down?" (two functions) | `0x4ca330`, `0x4cbc70` |

- Arcade is recognized by the object that sets up the fight (`ArcadeBattleSetupState`). The game's mode number is not reliable: it keeps the value of the previous fight.
- Online matches have two checks: the game's flag and the type of that same object.
- The action that really started is read at `+0x90c` of the fighter and compared with `+0x32` of the move in the table.

## Log (`logs\mod.log`)

- `active`: the mod is working. `aborted`: different game version.
- `move`: the expected move came out.
- `MISMATCH`: another one did, or none. It has the button, the direction, `expected` and `actual`. Being hit right at the start can also cause it.
- `expired`: a press that could not come out in time.

## What has been tested

Outside the game:

- The 45 characters, through the game's own command recognizer loaded separately: 84,791 cases, 0 failures. They cover every direction, both sides, ground and air, V-Triggers, early presses, mashing, LB with X or A in any order, with and without meter, X and A alone compared with the game without the mod, the taunt, and V-Reversal or V-Shift. That bench needs files from the game, so it is not included.
- Which move comes out in each slot, against the game's own lists of allowed moves. LB move names were checked against the command stored by the game.
- The launcher drawn in its 11 languages, with no cut or overlapping text.

Seen in the game, with earlier versions of the mod: instant charge (Chun-Li and M. Bison) and Arcade costumes.

Not tested in the game:

- This version, including the bundled Python, started from the launcher.
- The current controls in a real fight, with any character: EX, taunt, V-Shift, follow-ups and held versions.
- Random costumes for you and random stages in a real Arcade run.
- Select in Training and in the trials. Locked characters. Real online matches.

## Known limits

- Only pad 1, with the default button layout.
- The names of Critical Arts, V-Skills, V-Triggers and V-Reversals come from a public list and could not be checked: they carry a `?` in the move list.
- 45 costumes have no name in the game. They are in the "Unnamed" group and start turned off.
- Balrog's Turn Punch is not on LB: its level depends on how long it is held.
- Birdie's Hanging Chain: holding only keeps the chain spinning.
- Some follow-ups are still done by hand, for example those that start by pressing V-Trigger.

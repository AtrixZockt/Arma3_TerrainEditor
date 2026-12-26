# When something goes wrong

## Objects are boxes

- The models are still loading. The bottom line counts them.
- View › Objects as models is off.
- The project drive was not found, or the files of the game are not on it. See [What you need](what-you-need.md).
- The model is from a mod that is not on the drive. Objects › Mods and DLCs used… can add it.

## The scene is slow

Turn down the settings in File › Settings › Graphics. Hiding layers with many trees in the Hierarchy helps too.

## Packing fails

The Build panel says why, at the top. The usual reasons:

| Message | What helps |
| --- | --- |
| The drive P: is not there | start Arma 3 Tools and mount the project drive |
| DePbo opens no WRP | install DePbo 10.13 from Mikero's tools |
| Another program holds the packed file | close Arma 3, then try again |
| Not enough memory | close other programs, above all the game |
| No room | the packer needs space for a second copy of the terrain on the project drive |

"Full log" in the same panel shows everything the packer said.

## The terrain is not in the game

- Look whether the mod is on in the launcher. **Play in Arma** does that by itself.
- Arma 3 loads a terrain only when it starts. Close the game before you pack.

## The ground looks wrong in the game

- A tile has more than six surfaces: see [Surfaces](surfaces.md).
- "Generate layers" in Terrain Builder wrote its own files over those from here. Pack again.

## The program crashed

Start it again. If something was not saved, it offers the last safety copy.

## Getting the old files back

Every file the program replaces is copied first. File › Settings › General › Show backups opens the folder.

## Telling us

Help › About… › Report a problem opens the form on GitHub. These help most:

1. what you did, step by step
2. what happened, and what you expected
3. "Copy version and PC details" from the same window
4. the log: Help › Open the log file. After a crash take `log-before.txt` from the same folder.

Look through the log before you send it. It holds the names of folders on your PC.

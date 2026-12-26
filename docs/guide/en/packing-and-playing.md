# Packing and playing

Two buttons in the middle of the toolbar bring the terrain into the game:

- **Pack** (<kbd>F8</kbd>) writes the files of the terrain and packs them into a mod.
- **Play in Arma** (<kbd>F5</kbd>) does the same and starts Arma 3 where your camera is.

You need the project drive as P:, and pboProject or HEMTT. See [What you need](what-you-need.md).

## The first time

The Build tab opens beside the Inspector. Look at these, then click again:

- **With:** pboProject or HEMTT
- **Into the mod:** the folder of the mod the terrain is packed into
- **Sign:** a key, if servers should accept it
- **Start:** on foot or in the Eden editor, with time and weather
- **With mods:** those the terrain uses are ticked for you

## What happens

1. The terrain is checked.
2. The ground tiles you changed are written, then the world file (`.wrp`) and the files for the game.
3. The packer packs the folder.
4. Arma 3 starts, if you chose Play.

The Build panel below the scene shows each step with its time. If something goes wrong, the reason is at the top, often with a button that helps. The last packed file stays when a pack fails or is cancelled.

**Only start** in the Build tab starts the game with the last packed file.

## Files of others

A world file that another program wrote is only replaced after a question, and copied to the backups first.

## Giving it to others

The mod folder is what you upload to the Workshop, with the Publisher of Arma 3 Tools. Before that:

- Objects › Mods and DLCs used… says which mods players need.
- Ask the makers of compositions and models that are not yours.

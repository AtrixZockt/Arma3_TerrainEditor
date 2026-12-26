# Your first terrain

From nothing to walking on it in the game. Take a small one for the first try.

![A generated island, seen from above](../pictures/generator.jpg)

## Make it

1. Click **New terrain** on the start page, or press <kbd>Ctrl+N</kbd>.
2. Type a name. Under **Terrain folder** stands where its game files go, for example `z\yourtag\addons\myisland`. "yourtag" is a short name you use for all your mods.
3. At **Start from** choose **Generated terrain**, then click **Generate…**
4. Pick an island, islands, a coast or inland, and flat land, hills or mountains. Six suggestions come up. "Six others" shows more.
5. Click **Use this terrain**, then **Create terrain**.

Instead of a generated terrain you can start from flat ground, from a heightmap (ASC, XYZ, GeoTIFF, PNG, RAW), or from the heights of a WRP.

## Put something on it

- Fly with <kbd>W</kbd> <kbd>A</kbd> <kbd>S</kbd> <kbd>D</kbd> and look around with the right mouse button.
- Drag a model from the Assets panel into the scene. A new terrain has no models yet: the + above the list there makes a library from a folder of models. See [Models and libraries](models-and-libraries.md).
- Fill a forest with a [zone](zones.md), draw a [road](roads.md), paint the ground with [surfaces](surfaces.md).
- Give it a satellite picture: Terrain › Satellite picture › Import or make…, then **From the ground**. No photo is needed.

## Try it in the game

1. Save with <kbd>Ctrl+S</kbd>.
2. Press <kbd>F5</kbd>. The first time, the Build tab opens so that you can check the settings.
3. Press <kbd>F5</kbd> again. The terrain is checked and packed, and Arma 3 starts where your camera is.

More about this in [Packing and playing](packing-and-playing.md).

## Good to know

- **Size.** Arma needs grid × cell, so 7000 m becomes 7040 m. The window says so when it changes a number.
- **Common sizes** go from 5.12 to 30.72 km. A large terrain takes longer to fill, pack and load.
- **The project** is one file, `.dtsproj`. It holds everything you make here. Copy it to have a backup.
- **The same number and settings** always give the same generated terrain, so you can tell somebody else yours.

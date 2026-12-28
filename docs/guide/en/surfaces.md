# Surfaces

A surface says what the ground is: grass, rock, sand. In the game it decides which texture you see close up, which [small plants](plants.md) grow and how steps sound.

Press <kbd>G</kbd> for the Ground mode.

![The colours of the surfaces on the ground](../pictures/surfaces.jpg)

## The tools

| Key | Tool | What it does |
| --- | --- | --- |
| <kbd>1</kbd> | Paint | paints the surface picked in the Surfaces panel |
| <kbd>2</kbd> | Blend borders | makes a hard border uneven |
| <kbd>3</kbd> | Fill a patch | changes a whole patch with one click |
| <kbd>4</kbd> | Along roads | paints beside a road |
| <kbd>5</kbd> | Whole terrain | paints by rules, for example rock wherever it is steep |
| <kbd>6</kbd> | Restore | brings back what was there |
| <kbd>7</kbd> | Fill an area | see [Filling an area](filling-an-area.md) |

Ctrl + click takes the surface under the mouse. Shift restores. Ctrl and the wheel change the size.

**Satellite**, **Surfaces** and **Textures** at the right above the scene change what you see.

## Not more than six in a tile

The ground is divided into tiles, and the game draws at most six surfaces in each. In a full tile the rarest one makes room if there is little of it. Otherwise the brush stops and says why. The Surfaces panel lists tiles with too many, and **Fix all** brings them down to six.

## Other surfaces

**Add surface…** in the Surfaces panel takes one of the game's surfaces, or makes one from a picture of yours (**Own picture…**). Click its colour patch to change the colour it has in the mask.

## A mask

The mask is a picture in which each colour stands for a surface. Terrain › Surfaces › Import mask… puts one (PNG or TIFF) below what you painted. Export mask… writes one, for Terrain Builder for example.

## Into the game

The next pack writes the tiles you changed into `data\layers`, and only those. Files that are replaced are copied to the backups first. **Generate layers…** writes all of them into a folder you choose.

What you paint also colours the satellite picture. "Colour it too" in the Ground panel switches that off.

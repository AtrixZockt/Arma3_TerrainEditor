# Shaping the ground

Press <kbd>T</kbd> for the Terrain mode. The tools become brushes that work on the ground, in the scene and on the map.

![The brush on a hillside, coloured by height](../pictures/terrain.jpg)

## The brushes

| Key | Brush | What it does |
| --- | --- | --- |
| <kbd>1</kbd> | Raise and lower | Ctrl lowers |
| <kbd>2</kbd> | Smooth | takes out bumps |
| <kbd>3</kbd> | Flatten | to the height where you start, or one you pick with Ctrl + click |
| <kbd>4</kbd> | Ramp | drag from one end to the other |
| <kbd>5</kbd> | Roughen | makes it uneven |
| <kbd>6</kbd> | Erode | as if water had run down |
| <kbd>7</kbd> | Terraces | steps in a slope |
| <kbd>8</kbd> | Restore | brings back what was there |
| <kbd>9</kbd> | Fill an area | see [Filling an area](filling-an-area.md) |
| <kbd>0</kbd> | Rivers | see [Rivers](rivers.md) |

Hold the left mouse button and drag. Shift smooths with every brush. Ctrl and the wheel change the size. One stroke is one undo step.

## What stays as it is

The ground under buildings and roads is left alone, so nothing starts to float. You can switch that off in the Terrain panel, and also protect the water line there. Other objects go up and down with the ground.

## Height layers

What you do with the brushes goes into a layer above the first heights. Those are never changed.

- The Hierarchy lists the layers. Hide, lock, rename, merge or delete them there.
- **Strength** in the Terrain panel turns a layer down without losing it.
- A layer of its own for a harbour or an airfield lets you take that part back later.
- Roads and rivers have a layer of their own that follows them.

## Heights from a file

Terrain › Heights › Import… puts other heights below your layers. What you shaped stays on top. **Generate…** in the same menu does this with a generated terrain. Export writes the ground as it is now, as ASC, GeoTIFF, 16-bit PNG or XYZ.

## Good to know

- **Height** and **Slope** above the scene colour the ground, which shows steep places at once.

See also: [Filling an area](filling-an-area.md), [Rivers](rivers.md), [Roads](roads.md), [Measuring](measuring.md)

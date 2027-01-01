# Rivers

Draws a river into the terrain. The only real water of Arma 3 is the sea, so a river has two parts: near the coast its bed is dug below the sea and fills with real water, and farther up it is a dry bed with stones.

![A river from the hills to the sea, with the handle for the water](../pictures/rivers.jpg)

## How it is done

1. Press <kbd>T</kbd> for the Terrain mode and <kbd>0</kbd> for the tool.
2. Click point after point along the river, from either end. A double click or <kbd>Enter</kbd> ends the line, and the river is dug.
3. For water, the lower end has to lie in the sea.
4. Drag the blue handle "Water up to here" to let the sea come farther up.

Everything happens in one step: the bed is dug, trees and rocks are taken out of it, the ground is painted and stones are placed.

## Changing it

| Do this | To |
| --- | --- |
| Drag a point | move it |
| Shift and drag a point | make the river wider or narrower there |
| Click the line | add a point |
| <kbd>Del</kbd> | remove the point, or the river when no point is picked |

The river is dug again after each change, from the ground as it was before. Trees it no longer covers come back.

## In the panel

- **Width**, **Depth** and **Banks** give the bed its shape. The terrain has one height every few metres, so a river narrower than that comes out uneven.
- **Falls** keeps the bed from going uphill on its way down. It cuts through a rise instead.
- **From the sea** is how far the water comes up the river.
- **Ground** paints the bed and the banks.
- **Checks** tells you about roads that need a bridge, buildings in the way and a river that does not reach the sea.

## Good to know

- Buildings keep the ground they stand on, and bridges stay where they are. A road does not fill the bed: place a bridge there.
- "Take back" gives the old ground, the plants and the surfaces back and keeps the line.
- "Release" leaves everything as it is and turns the bed into an ordinary height layer.
- All water can look like the river of Livonia, greener and less clear. Switch it on in the [terrain settings](terrain-settings.md). It changes the sea too.

See also: [Shaping the ground](shaping-the-ground.md), [Roads](roads.md), [Terrain settings](terrain-settings.md)

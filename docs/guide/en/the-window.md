# The window

![The window with an object selected](../pictures/window.jpg)

- **Middle:** the scene in 3D, and the map in the tab beside it. <kbd>M</kbd> switches between them.
- **Left edge of the scene:** the tools. Their options are in the strip above the scene.
- **Left:** the Hierarchy, with everything on the terrain: names, airfields, roads, lines, zones and layers.
- **Right:** the Inspector with the values of what is selected. The panel of the tool in use opens beside it.
- **Below:** the Assets, which are the models you can place, and tabs for checks, build and messages.
- **Bottom line:** what the mouse and keys do at the moment.

Blue marks what is selected and the tool in use. Orange is what you are changing in the scene.

## Four modes

The buttons at the top left change what the tools work on. Pressing the same key again goes back to the objects.

| Mode | Key | What it is for |
| --- | --- | --- |
| Objects | | placing, brush, zones, lines, names, measuring, airfields |
| Terrain | <kbd>T</kbd> | [shaping the ground](shaping-the-ground.md) |
| Ground | <kbd>G</kbd> | [surfaces](surfaces.md) and the [satellite picture](satellite-picture.md) |
| Roads | <kbd>R</kbd> | [roads](roads.md) |

In each mode the numbers <kbd>1</kbd> to <kbd>9</kbd> pick a tool, and <kbd>0</kbd> the tenth.

## Flying

The keys are those of the Eden editor.

- <kbd>W</kbd> <kbd>A</kbd> <kbd>S</kbd> <kbd>D</kbd> or the arrow keys fly, <kbd>Q</kbd> goes up and <kbd>Z</kbd> down. Shift is faster.
- The right mouse button looks around, the middle one shifts the view, the wheel goes towards the cursor.
- <kbd>F</kbd> goes to what is selected, <kbd>Home</kbd> shows the whole terrain.

## The map

![The map with contour lines and names](../pictures/map.jpg)

The map shows the terrain from above. All tools work on it, and long outlines are quicker to draw there. The right mouse button shifts it and the wheel zooms. A double-click with one of the tools 1 to 4 sends the camera there.

Above the map you choose the ground (satellite picture, height, slope) and what lies on it: contour lines, objects, roads, names, grid.

## The light

The sun button above the scene opens a small panel.

- **Always the same** is the usual light, with a high sun that never moves.
- **Time of day** puts the sun where it stands at that time. Drag along the bar, or click Morning, Noon, Evening or Night. With [shadows](settings.md) on, you see where they fall.
- **Day** and the terrain's place on the globe decide how high the sun gets. The place is in the [terrain settings](terrain-settings.md).
- **Start at …** makes missions on the terrain start at that day and time. If you wrote `config.cpp` yourself, the button copies the lines for it.

It is a picture of the light, not the game's own: the sun stands highest at 12:00, and the night is bright enough to work in. A terrain always opens in the usual light. The map and the picture for the menu keep it too.

## Full screen

<kbd>F11</kbd> leaves only the scene or the map on the screen. The button at the right end of the bar above the view does the same. The tools, their options and all keys stay, and <kbd>M</kbd> changes between scene and map.

<kbd>F11</kbd>, the button or Esc with nothing selected bring the panels back where they were. So does anything that needs a panel, like the checks.

## Values

- Drag in a number field like a slider, or click it to type.
- A value that is not the usual one is bold. The arrow beside it brings the usual one back.
- <kbd>Ctrl+Z</kbd> takes back the last step, up to 500 of them.

## Panels

Drag a panel by its tab to another edge, onto other panels, or out of the window. The button at the right of the toolbar keeps the arrangement under a name. Window › Reset the layout puts everything back.

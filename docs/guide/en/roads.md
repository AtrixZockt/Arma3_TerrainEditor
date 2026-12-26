# Roads

Press <kbd>R</kbd> for the Roads mode.

![A new road with its bends on a slope](../pictures/roads.jpg)

## The tools

| Key | Tool | What it does |
| --- | --- | --- |
| <kbd>1</kbd> | Edit points | drag a point, or the line to add one |
| <kbd>2</kbd> | Draw a road | click point after point, <kbd>Enter</kbd> ends it |
| <kbd>3</kbd> | Find a gentle way | click a start and an end |
| <kbd>4</kbd> | Cut in two | click where |

<kbd>Backspace</kbd> takes back the last point. An end near another road joins it and stays there when that road moves.

**Find a gentle way** looks for a way that is no steeper than you allow and goes around buildings. <kbd>Enter</kbd> takes it.

## The ground under it

The ground is made level across the road, no steeper along it than you want, with slopes at the sides. This is a height layer of its own. Take the road away and the old ground comes back. The Height profile panel shows where earth is dug off and banked up.

Plants and rocks on the road are taken away, and come back when the road goes. **Paint** in the Road panel paints a surface beside it.

## Kinds of road

The Road types panel has the usual ones, and you can add more. They stand in the terrain's `roadslib.cfg`. If you wrote that file by hand, it is only read.

## Into the game

The next pack writes `roads.shp`, if you changed roads here. If another program wrote the file, you are asked first, and it is copied.

Lines from a [shapefile](shapefiles.md) can become roads too.

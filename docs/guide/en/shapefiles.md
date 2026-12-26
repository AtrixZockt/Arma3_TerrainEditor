# Shapefiles

A shapefile holds points, lines or areas with a table. QGIS, Terrain Builder and many map programs read and write them. It is more than one file: `.shp`, `.shx` and `.dbf` with the same name belong together.

Open the window with Terrain › Shapefiles…

![Fields and olive trees from two files](../pictures/shapefiles.jpg)

## Import

1. Click **Add files…** and pick one or more `.shp` files.
2. Say what each one becomes:
   - areas: zones, heights or ground
   - lines: walls and fences, or roads
   - points: objects or place names
3. Look at the map. It shows where everything will lie.
4. Click **Import**. All files together are one undo step.

Models, names, surfaces, heights and road types can come from a column of the table.

## If they lie in the wrong place

Terrain Builder counts from 200,000 east, other programs from the corner of the terrain. The program finds out which by itself. If it is wrong, change **Counted from** or **Move by**. Shapes outside the terrain are left out.

## Export

Zones, lines, roads, place names, the selected objects and the frame of the terrain, each as a file of its own. The frame helps to line up your map in QGIS. What you export can be imported again.

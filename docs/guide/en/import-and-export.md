# Import and export

All of it is in the File menu under Import and Export.

| What | In | Out |
| --- | --- | --- |
| World file | WRP, with Open… | WRP |
| Heights | ASC, XYZ, GeoTIFF, PNG, RAW, WRP | ASC, GeoTIFF, 16-bit PNG, XYZ |
| Surface mask | PNG, TIFF | PNG |
| Satellite picture | PNG, TIFF, GeoTIFF, JPG, BMP | PNG |
| Objects | text file of Terrain Builder | the same |
| Areas, lines, points | [shapefiles](shapefiles.md) | shapefiles |
| Eden compositions | [as prefabs](prefabs-and-compositions.md) | |

## Objects as a text file

The file does not say whether its heights count from the ground or from the sea, so the menu asks. Imported objects go into a new layer. Names that are not known are left out and listed in the Console.

## A picture of the terrain

![A map with heights in colour](../pictures/picture.jpg)

File › Export › Picture of the terrain… draws a map for a briefing or a web page: heights in colour or grey, light and shade, slope or the satellite picture. Contour lines, roads, names, a scale and a legend can go on top.

It shows the whole terrain, or what the Map tab shows when you have zoomed in there. Save it with up to 8192 pixels as PNG, JPG or TIF, or copy it.

Heights in grey are a heightmap with 16 bits that other programs can read.

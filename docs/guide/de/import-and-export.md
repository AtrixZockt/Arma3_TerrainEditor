# Import und Export

Alles steht im Menü Datei unter Importieren und Exportieren.

| Was | Hinein | Heraus |
| --- | --- | --- |
| Weltdatei | WRP, mit Öffnen… | WRP |
| Höhen | ASC, XYZ, GeoTIFF, PNG, RAW, WRP | ASC, GeoTIFF, 16-Bit-PNG, XYZ |
| Oberflächenmaske | PNG, TIFF | PNG |
| Satellitenbild | PNG, TIFF, GeoTIFF, JPG, BMP | PNG |
| Objekte | Textdatei von Terrain Builder | dieselbe |
| Flächen, Linien, Punkte | [Shapedateien](shapefiles.md) | Shapedateien |
| Eden-Kompositionen | [als Prefabs](prefabs-and-compositions.md) | |

## Objekte als Textdatei

Die Datei sagt nicht, ob ihre Höhen vom Boden oder vom Meer aus zählen, darum fragt das Menü. Importierte Objekte kommen in eine neue Ebene. Unbekannte Namen werden ausgelassen und in der Konsole aufgelistet.

## Ein Bild des Terrains

![Eine Karte mit farbigen Höhen](../pictures/picture.jpg)

Datei › Exportieren › Bild des Terrains… zeichnet eine Karte für ein Briefing oder eine Webseite: Höhen in Farbe oder Grau, Licht und Schatten, Neigung oder das Satellitenbild. Höhenlinien, Straßen, Namen, ein Maßstab und eine Legende können darauf.

Sie zeigt das ganze Terrain, oder das, was der Karten-Tab nach dem Hineinzoomen zeigt. Speichere sie mit bis zu 8192 Pixeln als PNG, JPG oder TIF, oder kopiere sie.

Höhen in Grau sind eine Heightmap mit 16 Bit, die andere Programme lesen können.

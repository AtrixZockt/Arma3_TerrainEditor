# Aus Terrain Builder

Öffne deine `.tv4p` mit Datei › Aus Terrain Builder importieren…, oder ziehe sie auf das Fenster. Das Terrain-Builder-Projekt wird nur gelesen. Darin wird nichts geändert.

## Was mitkommt

- die Größe des Terrains, das Höhenraster und die Lage auf der Karte
- die Höhen
- jede Objektebene, mit denen, die ausgeblendet oder gesperrt sind
- die Vorlagenbibliotheken in ihrer Reihenfolge
- die Oberflächen des Bodens, aus der exportierten WRP
- das Satellitenbild, aus den Kacheln in `data\layers`
- Straßen und Ortsnamen, aus `roads.shp` und `names.hpp`

Wenn du die WRP schon einmal aus Terrain Builder exportiert hast, übernehmen die Objekte daraus ihre genaue Lage. Ohne die WRP wird die Lage aus den Vorlagen berechnet. Aufrechte Objekte stimmen dann auf 1 cm, geneigte können etwas weiter abweichen.

## Speichern

Datei › Speichern macht eine `.dtsproj`, das Projekt dieses Programms. Ab dann öffnest du diese Datei. Das alte Projekt bleibt, wie es war, du kannst also dorthin zurück.

## Hin und her

Du musst Terrain Builder nicht sofort aufgeben.

- **Objekte:** Datei › Exportieren › Objekte als Textdatei, und diese dort importieren.
- **Höhen:** Datei › Exportieren › Höhen als ASC.
- **Oberflächen und Satellitenbild:** Datei › Exportieren schreibt die Maske und das Bild als Bilder.
- **Bibliotheken:** „Bibliothek speichern“ im Assets-Panel schreibt die `.tml`. Terrain Builder findet seine Objekte über den Namen der Vorlage, darum fragt das Programm vorher, wenn du eine benutzte umbenannt hast.

Auf eines musst du achten: „Generate layers“ in Terrain Builder schreibt seine eigene Maske über den Boden, den du hier gemalt hast.

## Eine WRP ohne Projekt

Datei › Öffnen… nimmt auch eine WRP, exportiert oder binarisiert. Sie hat keine Ebenen und keine Bibliotheken, nur die Objekte. Speichere sie als Projekt, um damit weiterzuarbeiten.

Bitte öffne nur Terrains, die du selbst gemacht hast oder ändern darfst.

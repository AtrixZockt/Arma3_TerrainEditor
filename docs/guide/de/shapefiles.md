# Shapedateien

Eine Shapedatei enthält Punkte, Linien oder Flächen mit einer Tabelle. QGIS, Terrain Builder und viele Kartenprogramme lesen und schreiben sie. Sie besteht aus mehreren Dateien: `.shp`, `.shx` und `.dbf` mit demselben Namen gehören zusammen.

Du öffnest das Fenster mit Terrain › Shapedateien…

![Felder und Olivenbäume aus zwei Dateien](../pictures/shapefiles.jpg)

## Importieren

1. Klicke auf **Dateien hinzufügen…** und wähle eine oder mehrere `.shp`.
2. Lege fest, was aus jeder wird:
   - Flächen: Zonen, Höhen oder Boden
   - Linien: Mauern und Zäune, oder Straßen
   - Punkte: Objekte oder Ortsnamen
3. Sieh auf die Karte. Sie zeigt, wo alles liegen wird.
4. Klicke auf **Importieren**. Alle Dateien zusammen sind ein Schritt zum Rückgängigmachen.

Modelle, Namen, Oberflächen, Höhen und Straßenarten können aus einer Spalte der Tabelle kommen.

## Wenn sie am falschen Ort liegen

Terrain Builder zählt ab 200,000 Ost, andere Programme ab der Ecke des Terrains. Das Programm findet von selbst heraus, was gilt. Liegt es falsch, ändere **Gezählt ab** oder **Verschieben um**. Formen außerhalb des Terrains werden ausgelassen.

## Exportieren

Zonen, Linien, Straßen, Ortsnamen, die ausgewählten Objekte und der Rahmen des Terrains, jedes als eigene Datei. Mit dem Rahmen lässt sich deine Karte in QGIS ausrichten. Was du exportierst, lässt sich wieder importieren.

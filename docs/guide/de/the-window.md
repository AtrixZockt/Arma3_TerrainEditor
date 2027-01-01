# Das Fenster

![Das Fenster mit einem ausgewählten Objekt](../pictures/window.jpg)

- **Mitte:** die Szene in 3D, und im Tab daneben die Karte. <kbd>M</kbd> wechselt zwischen beiden.
- **Linker Rand der Szene:** die Werkzeuge. Ihre Optionen stehen im Streifen über der Szene.
- **Links:** die Hierarchie mit allem, was auf dem Terrain ist: Namen, Flugplätze, Straßen, Linien, Zonen und Ebenen.
- **Rechts:** der Inspektor mit den Werten des Ausgewählten. Das Panel des benutzten Werkzeugs öffnet sich daneben.
- **Unten:** die Assets, also die Modelle zum Platzieren, und Tabs für Prüfung, Build und Meldungen.
- **Unterste Zeile:** was Maus und Tasten gerade tun.

Blau zeigt, was ausgewählt ist und welches Werkzeug benutzt wird. Orange ist, was du in der Szene gerade änderst.

## Vier Modi

Die Knöpfe oben links legen fest, woran die Werkzeuge arbeiten. Dieselbe Taste noch einmal bringt dich zurück zu den Objekten.

| Modus | Taste | Wofür |
| --- | --- | --- |
| Objekte | | platzieren, Pinsel, Zonen, Linien, Namen, messen, Flugplätze |
| Gelände | <kbd>T</kbd> | [den Boden formen](shaping-the-ground.md) |
| Boden | <kbd>G</kbd> | [Oberflächen](surfaces.md) und das [Satellitenbild](satellite-picture.md) |
| Straßen | <kbd>R</kbd> | [Straßen](roads.md) |

In jedem Modus wählen die Zahlen <kbd>1</kbd> bis <kbd>9</kbd> ein Werkzeug, und <kbd>0</kbd> das zehnte.

## Fliegen

Die Tasten sind die des Eden-Editors.

- <kbd>W</kbd> <kbd>A</kbd> <kbd>S</kbd> <kbd>D</kbd> oder die Pfeiltasten fliegen, <kbd>Q</kbd> geht hoch und <kbd>Z</kbd> runter. Mit Shift geht es schneller.
- Mit der rechten Maustaste siehst du dich um, die mittlere verschiebt die Ansicht, das Mausrad bringt dich zum Mauszeiger hin.
- <kbd>F</kbd> geht zum Ausgewählten, <kbd>Pos1</kbd> zeigt das ganze Terrain.

## Die Karte

![Die Karte mit Höhenlinien und Namen](../pictures/map.jpg)

Die Karte zeigt das Terrain von oben. Alle Werkzeuge arbeiten auch dort, und lange Umrisse sind auf ihr schneller gezeichnet. Die rechte Maustaste verschiebt sie, das Mausrad zoomt. Ein Doppelklick mit einem der Werkzeuge 1 bis 4 schickt die Kamera dorthin.

Über der Karte wählst du den Untergrund (Satellitenbild, Höhe, Neigung) und was darauf liegt: Höhenlinien, Objekte, Straßen, Namen, Raster.

## Das Licht

Der Sonnenknopf über der Szene öffnet ein kleines Feld.

- **Immer gleich** ist das übliche Licht, mit einer hohen Sonne, die sich nie bewegt.
- **Tageszeit** stellt die Sonne dorthin, wo sie um diese Zeit steht. Ziehe am Balken, oder klicke auf Morgen, Mittag, Abend oder Nacht. Sind die [Schatten](settings.md) an, siehst du, wohin sie fallen.
- **Tag** und die Position des Terrains auf dem Globus bestimmen, wie hoch die Sonne steigt. Die Position steht in den [Terrain-Einstellungen](terrain-settings.md).
- **Start um …** lässt Missionen auf dem Terrain an diesem Tag und um diese Zeit beginnen. Hast du die `config.cpp` selbst geschrieben, kopiert der Knopf die Zeilen dafür.

Es ist ein Bild des Lichts, nicht das des Spiels: Die Sonne steht um 12:00 am höchsten, und die Nacht ist hell genug zum Arbeiten. Ein Terrain öffnet sich immer im üblichen Licht. Auch die Karte und das Bild fürs Menü behalten es.

## Vollbild

<kbd>F11</kbd> lässt nur die Szene oder die Karte auf dem Bildschirm. Der Knopf rechts in der Leiste über der Ansicht macht dasselbe. Die Werkzeuge, ihre Optionen und alle Tasten bleiben, und <kbd>M</kbd> wechselt zwischen Szene und Karte.

<kbd>F11</kbd>, der Knopf oder Esc, wenn nichts ausgewählt ist, bringen die Panels an ihren Platz zurück. Das tut auch alles, was ein Panel braucht, zum Beispiel die Prüfung.

## Werte

- In einem Zahlenfeld kannst du ziehen wie an einem Regler, oder es anklicken und tippen.
- Ein Wert, der nicht der übliche ist, ist fett. Der Pfeil daneben bringt den üblichen zurück.
- <kbd>Strg+Z</kbd> nimmt den letzten Schritt zurück, bis zu 500 Schritte.

## Panels

Ziehe ein Panel an seinem Tab an einen anderen Rand, auf andere Panels oder aus dem Fenster heraus. Der Knopf rechts in der Werkzeugleiste behält die Anordnung unter einem Namen. Fenster › Layout zurücksetzen bringt alles wieder an seinen Platz.

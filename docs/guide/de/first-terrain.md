# Dein erstes Terrain

Von nichts bis zum Spaziergang im Spiel. Nimm für den ersten Versuch ein kleines.

![Eine erzeugte Insel von oben](../pictures/generator.jpg)

## Machen

1. Klicke auf der Startseite auf **Neues Terrain**, oder drücke <kbd>Strg+N</kbd>.
2. Gib einen Namen ein. Unter **Terrain-Ordner** steht, wohin die Dateien für das Spiel kommen, zum Beispiel `z\yourtag\addons\myisland`. „yourtag“ ist ein kurzer Name, den du für alle deine Mods benutzt.
3. Wähle bei **Ausgehen von** ein **Erzeugtes Terrain** und klicke auf **Erzeugen…**
4. Wähle eine Insel, Inseln, eine Küste oder Inland, und flaches Land, Hügel oder Berge. Es kommen sechs Vorschläge. „Sechs andere“ zeigt mehr.
5. Klicke auf **Dieses Terrain nehmen**, dann auf **Terrain erstellen**.

Statt von einem erzeugten Terrain kannst du von flachem Boden ausgehen, von einer Heightmap (ASC, XYZ, GeoTIFF, PNG, RAW) oder von den Höhen einer WRP.

## Etwas daraufsetzen

- Fliege mit <kbd>W</kbd> <kbd>A</kbd> <kbd>S</kbd> <kbd>D</kbd> und sieh dich mit der rechten Maustaste um.
- Ziehe ein Modell aus dem Assets-Panel in die Szene. Ein neues Terrain hat noch keine Modelle: Das + über der Liste dort macht eine Bibliothek aus einem Ordner mit Modellen. Siehe [Modelle und Bibliotheken](models-and-libraries.md).
- Fülle einen Wald mit einer [Zone](zones.md), zeichne eine [Straße](roads.md), bemale den Boden mit [Oberflächen](surfaces.md).
- Gib ihm ein Satellitenbild: Terrain › Satellitenbild › Importieren oder machen…, dann **Aus dem Boden**. Ein Foto brauchst du nicht.

## Im Spiel ausprobieren

1. Speichere mit <kbd>Strg+S</kbd>.
2. Drücke <kbd>F5</kbd>. Beim ersten Mal öffnet sich der Build-Tab, damit du die Einstellungen ansehen kannst.
3. Drücke noch einmal <kbd>F5</kbd>. Das Terrain wird geprüft und gepackt, und Arma 3 startet dort, wo deine Kamera ist.

Mehr dazu unter [Packen und spielen](packing-and-playing.md).

## Gut zu wissen

- **Größe.** Arma braucht Raster × Zelle, darum werden aus 7000 m 7040 m. Das Fenster sagt es, wenn es eine Zahl ändert.
- **Übliche Größen** gehen von 5.12 bis 30.72 km. Ein großes Terrain zu füllen, zu packen und zu laden dauert länger.
- **Das Projekt** ist eine einzige Datei, `.dtsproj`. Darin ist alles, was du hier machst. Kopiere sie, dann hast du eine Sicherung.
- **Dieselbe Nummer mit denselben Einstellungen** ergibt immer dasselbe erzeugte Terrain. So kannst du anderen sagen, wie sie an deines kommen.

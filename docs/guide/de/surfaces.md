# Oberflächen

Eine Oberfläche sagt, was der Boden ist: Gras, Fels, Sand. Im Spiel hängt davon ab, welche Textur du von nahem siehst, welche [kleinen Pflanzen](plants.md) wachsen und wie Schritte klingen.

Drücke <kbd>G</kbd> für den Bodenmodus.

![Die Farben der Oberflächen auf dem Boden](../pictures/surfaces.jpg)

## Die Werkzeuge

| Taste | Werkzeug | Was es tut |
| --- | --- | --- |
| <kbd>1</kbd> | Malen | malt die im Oberflächen-Panel gewählte Oberfläche |
| <kbd>2</kbd> | Grenzen vermischen | macht eine harte Grenze uneben |
| <kbd>3</kbd> | Fleck füllen | ändert einen ganzen Fleck mit einem Klick |
| <kbd>4</kbd> | An Straßen entlang | malt neben einer Straße |
| <kbd>5</kbd> | Ganzes Terrain | malt nach Regeln, zum Beispiel Fels überall, wo es steil ist |
| <kbd>6</kbd> | Wiederherstellen | bringt zurück, was vorher da war |
| <kbd>7</kbd> | Fläche füllen | siehe [Eine Fläche füllen](filling-an-area.md) |

Strg + Klick nimmt die Oberfläche unter der Maus auf. Shift stellt wieder her. Strg und das Mausrad ändern die Größe.

**Satellit**, **Oberflächen** und **Texturen** rechts über der Szene ändern, was du siehst.

## Höchstens sechs in einer Kachel

Der Boden ist in Kacheln geteilt, und das Spiel zeichnet in jeder höchstens sechs Oberflächen. In einer vollen Kachel macht die seltenste Platz, wenn wenig von ihr da ist. Sonst hält der Pinsel an und sagt, warum. Das Oberflächen-Panel listet Kacheln mit zu vielen auf, und **Alle beheben** bringt sie auf sechs.

## Andere Oberflächen

**Oberfläche hinzufügen…** im Oberflächen-Panel nimmt eine aus dem Spiel oder macht eine aus einem Bild von dir (**Eigenes Bild…**). Klicke auf ihr Farbfeld, um die Farbe zu ändern, die sie in der Maske hat.

## Eine Maske

Die Maske ist ein Bild, in dem jede Farbe für eine Oberfläche steht. Terrain › Oberflächen › Maske importieren… legt eine (PNG oder TIFF) unter das, was du gemalt hast. Maske exportieren… schreibt eine, zum Beispiel für Terrain Builder.

## Ins Spiel

Das nächste Packen schreibt die geänderten Kacheln nach `data\layers`, und nur diese. Dateien, die ersetzt werden, kommen vorher zu den Sicherungen. **Ebenen erzeugen…** schreibt alle in einen Ordner deiner Wahl.

Was du malst, färbt auch das Satellitenbild. „Auch einfärben“ im Boden-Panel schaltet das ab.

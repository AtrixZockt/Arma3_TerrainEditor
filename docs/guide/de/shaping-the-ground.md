# Den Boden formen

Drücke <kbd>T</kbd> für den Geländemodus. Die Werkzeuge werden zu Pinseln, die den Boden bearbeiten, in der Szene und auf der Karte.

![Der Pinsel an einem Hang, nach Höhe gefärbt](../pictures/terrain.jpg)

## Die Pinsel

| Taste | Pinsel | Was er tut |
| --- | --- | --- |
| <kbd>1</kbd> | Heben und senken | Strg senkt |
| <kbd>2</kbd> | Glätten | nimmt Buckel weg |
| <kbd>3</kbd> | Ebnen | auf die Höhe, bei der du anfängst, oder eine, die du mit Strg + Klick aufnimmst |
| <kbd>4</kbd> | Rampe | von einem Ende zum anderen ziehen |
| <kbd>5</kbd> | Aufrauen | macht ihn uneben |
| <kbd>6</kbd> | Erodieren | als wäre Wasser hinuntergelaufen |
| <kbd>7</kbd> | Terrassen | Stufen in einem Hang |
| <kbd>8</kbd> | Wiederherstellen | bringt zurück, was vorher da war |
| <kbd>9</kbd> | Fläche füllen | siehe [Eine Fläche füllen](filling-an-area.md) |
| <kbd>0</kbd> | Flüsse | siehe [Flüsse](rivers.md) |

Halte die linke Maustaste und ziehe. Shift glättet mit jedem Pinsel. Strg und das Mausrad ändern die Größe. Ein Strich ist ein Schritt zum Rückgängigmachen.

## Was bleibt, wie es ist

Der Boden unter Gebäuden und Straßen bleibt unberührt, damit nichts zu schweben beginnt. Das lässt sich im Gelände-Panel abschalten, und dort kannst du auch die Wasserlinie schützen. Andere Objekte gehen mit dem Boden auf und ab.

## Höhenebenen

Was du mit den Pinseln machst, kommt in eine Ebene über den ersten Höhen. Diese werden nie geändert.

- Die Hierarchie listet die Ebenen auf. Dort kannst du sie ausblenden, sperren, umbenennen, zusammenlegen oder löschen.
- **Stärke** im Gelände-Panel dreht eine Ebene herunter, ohne sie zu verlieren.
- Mit einer eigenen Ebene für einen Hafen oder einen Flugplatz kannst du diesen Teil später zurücknehmen.
- Straßen und Flüsse haben eine eigene Ebene, die ihnen folgt.

## Höhen aus einer Datei

Terrain › Höhen › Importieren… legt andere Höhen unter deine Ebenen. Was du geformt hast, bleibt darüber. **Erzeugen…** im selben Menü tut das mit einem erzeugten Terrain. Exportieren schreibt den Boden, wie er jetzt ist, als ASC, GeoTIFF, 16-Bit-PNG oder XYZ.

## Gut zu wissen

- **Höhe** und **Neigung** über der Szene färben den Boden, damit siehst du steile Stellen sofort.

Siehe auch: [Eine Fläche füllen](filling-an-area.md), [Flüsse](rivers.md), [Straßen](roads.md), [Messen](measuring.md)

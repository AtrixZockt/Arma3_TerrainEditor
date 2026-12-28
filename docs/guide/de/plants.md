# Gras und Pflanzen

Auf jeder Oberfläche stehen kleine Pflanzen: Gras, Blumen, Disteln, Steinchen. Das Spiel stellt sie rund um den Spieler auf. Auch die Szene zeigt sie, damit du siehst, wie der Boden aussehen wird.

![Trockenes Gras und Unkraut in der Szene](../pictures/plants.jpg)

Der Knopf mit dem Blatt über der Szene blendet sie aus, ebenso Ansicht › Pflanzen am Boden. Datei › Einstellungen › Grafik › **Bodenpflanzen** legt fest, wie weit sie in der Szene gezeichnet werden; bei 0 gar nicht.

Das Spiel lost aus, wo welche Pflanze steht. Im Spiel stehen sie an anderen Stellen als hier, aber von jeder gleich viele.

## Was auf einer Oberfläche wächst

Drücke <kbd>G</kbd>, wähle eine Oberfläche im Oberflächen-Panel und öffne den Reiter **Pflanzen** neben Boden. Er listet jede Pflanze mit ihrem Anteil an den Stellen auf. Der Rest bleibt kahl.

Solange der Reiter offen ist, steht im Oberflächen-Panel unter jeder Oberfläche, was auf ihr wächst.

## Eigene Pflanzen

- **Wie im Spiel** lässt die Oberfläche, wie sie ist.
- **Eigene** lässt dich bestimmen.
- **Nichts** lässt den Boden kahl.

Das geht auf Oberflächen mit einem eigenen Bodenbild. Das Spiel erkennt eine Oberfläche am Dateinamen ihres Bildes, auf jeder Karte gleich. Was auf den Bildern des Spiels wächst, lässt sich deshalb nicht ändern.

**Eigenes Bild…** macht aus einem PNG, JPG, TIFF oder BMP von dir eines, zum Beispiel aus einem Foto von Gras von oben. Es bedeckt ein paar Meter Boden und wird wiederholt; seine Ränder werden aneinander angepasst. Gespeichert wird es in `data\gdt` deines Terrains. Was auf der Oberfläche wuchs, bleibt, und von da an kannst du es ändern. Derselbe Knopf ist im Fenster für eine neue Oberfläche. **Eigenes Material…** daneben kann mehr: Es nimmt auch ein Relief und zeigt, wie der Boden aussehen wird, siehe [Oberflächen](surfaces.md). Auf Seiten wie ambientCG und Poly Haven gibt es Bodentexturen, die jeder verwenden darf.

**Mischung…** beginnt mit dem, was auf einer Oberfläche des Spiels wächst. **Hinzufügen…** fügt einzelne Pflanzen aus allen Karten hinzu. Die Suche oben findet Pflanzen nach dem Namen und Mischungen nach dem, was in ihnen ist. Danach ziehst du die Anteile. Klicke auf den Namen einer Pflanze, um ihre Größe zu ändern und wie stark der Wind sie bewegt.

Darunter legst du fest, wie Schritte klingen, wie viel Staub aufsteigt und wie schnell Fahrzeuge dort fahren.

## Auf dem ganzen Terrain

**Eine Pflanze alle** ist der Abstand von Stelle zu Stelle. **Zu sehen bis** ist, wie weit das Spiel sie zeichnet. Dichter und weiter sieht besser aus und kostet im Spiel Leistung.

## Ins Spiel

Das nächste Packen schreibt `plants.hpp` und `surfaces.hpp`. Pflanzen, die die Basiskarte nicht hat, kommen mit in dein Terrain, zum Beispiel Gras von Livonia auf einem Terrain, das auf Altis aufbaut. Geschrieben werden nur die Einstellungen; die Modelle sind die des Spiels, und Spieler ohne das DLC, aus dem eine Pflanze stammt, sehen sie vielleicht nicht.

Hast du die `config.cpp` selbst geschrieben, rührt das Programm sie nicht an. **Zeilen dafür kopieren** legt in die Zwischenablage, was sie braucht.

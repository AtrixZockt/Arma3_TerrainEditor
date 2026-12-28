# Flugplätze

Sagt dem Spiel, wo Flugzeuge landen, starten und rollen, damit Computerpiloten eine Landebahn benutzen können. Drücke <kbd>0</kbd>. Das Panel Flugplatz zeigt eine Liste aller Flugplätze des Terrains; einer, den es schon in seiner `config.cpp` hat, ist von Anfang an da. Klicke einen in der Liste oder seine Landebahn in der Szene an, um ihn zu bearbeiten. **Alle Flugplätze** oder <kbd>Esc</kbd> bringt die Liste zurück.

![Ein Flugplatz mit dem Anflug und seinen Rollwegen](../pictures/airfields.jpg)

Die Landebahn selbst, den Asphalt mit seinen Markierungen, baust du wie bisher aus Objekten: Suche in den Assets nach „runway“. Das Werkzeug zeigt, wo sie hingehört.

## Eine neue Landebahn

Klicke auf **Neuer Flugplatz** und ziehe von einem Ende zum anderen. Mit Shift geht die Richtung in Schritten von 10°. Das Programm wählt für Landung und Start die Richtungen mit dem meisten Platz und schlägt die Rollwege vor. Alles lässt sich im Panel Flugplatz ändern.

- Ziehe an einem Ende, um Länge und Richtung zu ändern, oder an der Landebahn selbst, um alles zu verschieben.
- Ziehe an einem Punkt eines Rollwegs, um ihn zu verschieben. Ein Klick auf die Linie setzt einen Punkt dazu, <kbd>Entf</kbd> entfernt den ausgewählten.
- Mit **Neu zeichnen** klickst du einen Rollweg Punkt für Punkt. **Beide vorschlagen** bringt die üblichen zurück, und noch einmal gedrückt legt es sie auf die andere Seite.

Blau ist die Landung: der Weg herunter und der zum Parkplatz. Orange ist der Start: der Weg zurück zur Landebahn und hinaus.

## Taugt er etwas?

Das sagen die Prüfungen unten im Panel: Ist der Boden eben, steht etwas auf der Landebahn oder einem Rollweg, ist beim An- und Abflug Platz über Hügeln und Bäumen? Der Knopf neben einer Warnung behebt sie.

- **Landebahn ebnen** macht den Boden eben, in einer eigenen Höhenebene. Verschiebe die Landebahn und drücke **Neu ebnen**: Es beginnt wieder beim Boden, wie er war.
- **Räumen** entfernt Pflanzen und Steine. Vor Gebäuden warnt es nur; die räumst du selbst weg.

Das Panel **Flugbahnen** darunter zeigt die Landebahn von der Seite, mit einem Kilometer davor und dahinter. Zeige darauf, und die Szene markiert die Stelle.

## Mehr als einer

Ein Terrain hat einen Hauptflugplatz und beliebig viele weitere. **Art** im Panel sagt, welcher was ist. Skripte kennen sie nach der Nummer: `plane landAt 0` ist der Hauptflugplatz, 1 der erste der weiteren.

## Ins Spiel

Das nächste Packen schreibt die Flugplätze in die `config.cpp`. Hast du diese Datei selbst geschrieben, rührt das Programm sie nicht an: **Zeilen dafür kopieren** legt sie in die Zwischenablage, und du fügst sie anstelle der alten ein.

Probiere es mit einem Flugzeug aus, bevor du das Terrain veröffentlichst. Wie gut Computerpiloten fliegen, hängt auch vom Flugzeug ab; große Jets brauchen mehr als 1.000 m.

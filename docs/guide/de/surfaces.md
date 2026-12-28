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

## Ein eigenes Material

**Eigenes Material…** im Panel Oberflächen macht aus den Bildern einer Textur einen Boden und zeigt, wie er aussehen wird. Denselben Knopf gibt es im Fenster für eine neue Oberfläche und im Panel Pflanzen, neben **Eigenes Bild…**. Das ist der schnelle Weg: ein Bild, keine Einstellungen.

Zieh einen Ordner auf das Fenster oder wähle einen. Ordner von Poly Haven und ambientCG funktionieren, wie sie sind, denn die Dateinamen verraten, welches Bild welches ist.

| Bild | Nötig? | Wenn es fehlt | Im Dateinamen |
| --- | --- | --- | --- |
| Farbe | ja | | diff, color, albedo |
| Relief (Normal Map) | nein | aus der Höhe erstellt, sonst aus der Farbe geschätzt | nor, normal, nrm |
| Höhe (Displacement) | nein | aus dem Relief berechnet, sonst aus der Farbe geschätzt | disp, height, bump |
| Roughness, Ambient Occlusion und andere | nie | der Boden im Spiel nutzt sie nicht | |

PNG, JPG, TIFF, BMP und EXR können gelesen werden. Ein einzelnes Foto genügt, aber ein echtes Relief sieht besser aus als ein geschätztes.

- **Daneben** zeigt einen Boden des Spiels im selben Licht. **Angleichen** macht deinen so hell und so farbig wie diesen. Texturen aus dem Netz sind für Arma oft zu hell.
- **Gemacht für** sagt, wie das Relief gemeint ist, OpenGL oder DirectX. Das Programm erkennt es am Namen oder am Bild. Sehen Beulen wie Dellen aus, nimm das andere.
- **Ein Bild bedeckt** 4, 2 oder 1 m Boden. Bei weniger sind Einzelheiten kleiner, und das Bild wiederholt sich öfter.
- **Flecken ausgleichen** entfernt große helle und dunkle Stellen, an denen man sieht, dass sich ein Bild wiederholt.

Die fertigen Dateien kommen nach `data\gdt` in deinem Terrain. Die Bilder, aus denen sie gemacht sind, werden in einen Ordner neben deinem Projekt kopiert, damit du das Material später mit **Bearbeiten…** ändern kannst. Dieser Ordner wird nicht gepackt. Wurde das Projekt noch nie gespeichert oder liegt es im Ordner des Terrains selbst, bleiben sie, wo sie sind.

## Eine Maske

Die Maske ist ein Bild, in dem jede Farbe für eine Oberfläche steht. Terrain › Oberflächen › Maske importieren… legt eine (PNG oder TIFF) unter das, was du gemalt hast. Maske exportieren… schreibt eine, zum Beispiel für Terrain Builder.

## Ins Spiel

Das nächste Packen schreibt die geänderten Kacheln nach `data\layers`, und nur diese. Dateien, die ersetzt werden, kommen vorher zu den Sicherungen. **Ebenen erzeugen…** schreibt alle in einen Ordner deiner Wahl.

Was du malst, färbt auch das Satellitenbild. „Auch einfärben“ im Boden-Panel schaltet das ab.

# Wenn etwas nicht klappt

## Objekte sind Kisten

- Die Modelle laden noch. Die unterste Zeile zählt sie.
- Ansicht › Objekte als Modelle ist aus.
- Das Projektlaufwerk wurde nicht gefunden, oder die Dateien des Spiels sind nicht darauf. Siehe [Was du brauchst](what-you-need.md).
- Das Modell ist aus einem Mod, der nicht auf dem Laufwerk ist. Objekte › Benutzte Mods und DLCs… kann ihn hinzufügen.

## Die Szene ist langsam

Drehe die Einstellungen unter Datei › Einstellungen › Grafik herunter. Es hilft auch, Ebenen mit vielen Bäumen in der Hierarchie auszublenden.

## Das Packen scheitert

Das Build-Panel sagt oben, warum. Die üblichen Gründe:

| Meldung | Was hilft |
| --- | --- |
| Das Laufwerk P: ist nicht da | Arma 3 Tools starten und das Projektlaufwerk einbinden |
| DePbo öffnet keine WRP | DePbo 10.13 aus Mikeros Tools installieren |
| Ein anderes Programm hält die gepackte Datei fest | Arma 3 schließen, dann noch einmal versuchen |
| Zu wenig Arbeitsspeicher | andere Programme schließen, vor allem das Spiel |
| Kein Platz | das Packprogramm braucht Platz für eine zweite Kopie des Terrains auf dem Projektlaufwerk |

„Ganzes Protokoll“ im selben Panel zeigt alles, was das Packprogramm gesagt hat.

## Das Terrain ist nicht im Spiel

- Sieh nach, ob der Mod im Launcher eingeschaltet ist. **In Arma spielen** macht das von selbst.
- Arma 3 lädt ein Terrain nur beim Start. Schließe das Spiel, bevor du packst.

## Der Boden sieht im Spiel falsch aus

- Eine Kachel hat mehr als sechs Oberflächen: siehe [Oberflächen](surfaces.md).
- „Generate layers“ in Terrain Builder hat seine eigenen Dateien über die von hier geschrieben. Packe noch einmal.

## Das Programm ist abgestürzt

Starte es wieder. War etwas nicht gespeichert, bietet es die letzte Sicherheitskopie an.

## Alte Dateien zurückholen

Jede Datei, die das Programm ersetzt, wird vorher kopiert. Datei › Einstellungen › Allgemein › Sicherungen zeigen öffnet den Ordner.

## Uns Bescheid geben

Hilfe › Über… › Problem melden öffnet das Formular auf GitHub. Schreibe auf Deutsch oder Englisch. Das hier hilft am meisten:

1. was du getan hast, Schritt für Schritt
2. was geschehen ist, und was du erwartet hast
3. „Version und PC-Angaben kopieren“ aus demselben Fenster
4. das Protokoll: Hilfe › Protokolldatei öffnen. Nimm nach einem Absturz `log-before.txt` aus demselben Ordner.

Sieh das Protokoll durch, bevor du es schickst. Darin stehen Namen von Ordnern auf deinem PC.

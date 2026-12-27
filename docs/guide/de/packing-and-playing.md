# Packen und spielen

Zwei Knöpfe in der Mitte der Werkzeugleiste bringen das Terrain ins Spiel:

- **Packen** (<kbd>F8</kbd>) schreibt die Dateien des Terrains und packt sie in einen Mod.
- **In Arma spielen** (<kbd>F5</kbd>) tut dasselbe und startet Arma 3 dort, wo deine Kamera ist.

Du brauchst das Projektlaufwerk als P: und pboProject oder HEMTT. Siehe [Was du brauchst](what-you-need.md).

## Beim ersten Mal

Neben dem Inspektor öffnet sich der Build-Tab. Sieh dir das hier an, dann klicke noch einmal:

- **Mit:** pboProject oder HEMTT
- **In den Mod:** der Ordner des Mods, in den das Terrain gepackt wird
- **Signieren:** ein Schlüssel, falls Server es annehmen sollen
- **Start:** zu Fuß oder im Eden-Editor, mit Uhrzeit und Wetter
- **Mit Mods:** die vom Terrain benutzten sind schon angehakt

## Was geschieht

1. Das Terrain wird geprüft.
2. Die geänderten Bodenkacheln werden geschrieben, dann die Weltdatei (`.wrp`) und die Dateien für das Spiel.
3. Das Packprogramm packt den Ordner.
4. Arma 3 startet, wenn du spielen gewählt hast.

Das Build-Panel unter der Szene zeigt jeden Schritt mit seiner Zeit. Geht etwas schief, steht der Grund oben, oft mit einem Knopf, der hilft. Die zuletzt gepackte Datei bleibt, wenn das Packen scheitert oder abgebrochen wird.

**Nur starten** im Build-Tab startet das Spiel mit der zuletzt gepackten Datei.

## Dateien von anderen

Eine Weltdatei, die ein anderes Programm geschrieben hat, wird nur nach einer Frage ersetzt und vorher zu den Sicherungen kopiert.

## Weitergeben

Den Mod-Ordner lädst du in den Workshop hoch, mit dem Publisher der Arma 3 Tools. Vorher:

- Objekte › Benutzte Mods und DLCs… sagt, welche Mods Spieler brauchen.
- Frage die Urheber von Kompositionen und Modellen, die nicht von dir sind.

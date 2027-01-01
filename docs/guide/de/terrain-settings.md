# Terrain-Einstellungen

Was das Spiel über dein Terrain wissen muss. Du öffnest sie mit Terrain › Terrain-Einstellungen…

- **Name im Spiel** und **Autor**
- **Kurzname:** der Name der Klasse und der Weltdatei. Nur Buchstaben, Ziffern und _.
- **Ordner** auf dem Projektlaufwerk
- **Licht und Wetter:** von einer der Karten des Spiels übernommen
- **Position** auf dem Globus und das Datum, an dem es beginnt. Davon hängt ab, wie hoch die Sonne steht.
- **Außerhalb der Karte:** was rund um das Terrain liegt
- **Wasser:** Alles Wasser, auch das Meer, kann wie der Fluss von Livonia aussehen, grüner und weniger klar
- **Bilder:** die Karte, das Bild im Menü und das beim Laden

## Die Dateien

Aus diesen Einstellungen schreibt das Programm `config.cpp`, `mapinfos.hpp`, `names.hpp`, `$PBOPREFIX$`, die Straßenarten und die Bilder. Das Fenster listet jede Datei auf und was mit ihr geschieht.

Schreibst oder änderst du eine dieser Dateien selbst, wird sie ab dann nur noch gelesen. Das Fenster zeigt dann, was in ihr steht. So geht deine eigene Arbeit nie verloren.

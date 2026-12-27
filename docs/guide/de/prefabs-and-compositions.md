# Prefabs und Kompositionen

Ein Prefab ist eine Gruppe von Objekten unter einem Namen: ein Lager, ein Bauernhof, ein Kontrollpunkt. Du kannst es auf jedem Terrain benutzen.

![Ein Lager, aus einem Prefab platziert](../pictures/prefabs.jpg)

## Eines machen

Wähle die Objekte aus, dann Objekte › Als Prefab speichern…

## Eines platzieren

Wähle im Assets-Panel **Prefabs** und ziehe es in die Szene.

- Auf **Geländehöhe** behält jedes Objekt seine Höhe über dem Boden, ein Lager folgt also dem Hang.
- Auf **Meereshöhe** bleibt die Gruppe, wie sie gebaut wurde. Manche sehen nur so richtig aus.
- Halte Strg, bevor du loslässt, um das andere zu sehen.

Platziert werden gewöhnliche Objekte. Wird das Prefab später geändert, ändern sie sich nicht.

## Kompositionen aus dem Eden-Editor

Objekte › Kompositionen importieren… listet die aus deinen Arma-3-Profilen und deinen Workshop-Abos auf. Hake an, was du willst, und importiere es. Daraus werden Prefabs.

Fahrzeuge, Waffen, Einheiten und unsichtbare Objekte werden ausgelassen, ebenso Objekte, deren Mod fehlt.

Kompositionen aus dem Workshop sind die Arbeit anderer. Frage sie, bevor du ein Terrain damit veröffentlichst.

## Mods auf dem Projektlaufwerk

Braucht eine Komposition Modelle aus einem Mod, den du installiert hast, fragt das Programm, ob es sie auf das Projektlaufwerk entpacken soll. „Nur die gebrauchten Dateien“ reicht meistens. Dateien, die schon da sind, werden nie geändert. Verschlüsselte Dateien (`.ebo`) lassen sich nicht entpacken.

## Weitergeben

Jedes Prefab ist eine `.dtsprefab`-Datei. Ein Rechtsklick darauf zeigt den Ordner. Lege dort auch Dateien von anderen hinein.

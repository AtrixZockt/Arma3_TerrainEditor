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

## Verknüpfte Prefabs

Was du platzierst, bleibt mit seinem Prefab verknüpft. Ein Klick wählt alles davon aus, und du verschiebst, drehst, kopierst und löschst es als Ganzes. Die anderen desselben Prefabs haben einen blauen Umriss. Die Hierarchie führt sie unter **Prefabs**.

Um eines zu ändern, doppelklicke es in der Szene oder drücke im Inspektor **Prefab bearbeiten**. Der Rest des Terrains wird dunkel, und du wählst, verschiebst, ergänzt und löschst seine Objekte wie sonst. Die Leiste über der Szene beendet das:

- **Auf alle anwenden** (Enter) ändert das Prefab, und alles, was auf diesem Terrain damit platziert ist, folgt. Ausgenommen sind die, die du einzeln geändert hast.
- **Nur dieses** behält die Änderung in dem, das du geöffnet hast. Ab dann bleibt es, wie es ist, wenn sich das Prefab ändert. **Zurücksetzen** im Inspektor macht es wieder wie das Prefab, und es folgt ihm wieder.
- **Abbrechen** (Esc) lässt alles, wie es war.

**Als neues Prefab speichern…** im Inspektor macht aus deiner Änderung ein zweites Prefab.

Wählst du ein anderes Werkzeug oder speicherst, während ein Prefab offen ist, bleibt die Änderung nur in diesem.

Auf deinen anderen Terrains fragt das Programm beim nächsten Öffnen: **Alle aktualisieren** oder **So lassen**. Die, die du einzeln geändert hast, bleiben, wie sie sind. Um die Änderungen des Prefabs zu übernehmen und deine zu behalten, wähle eines aus und drücke im Inspektor **Aktualisieren**.

**Lösen** im Inspektor macht aus einem platzierten Prefab gewöhnliche Objekte. Um gleich gewöhnliche Objekte zu platzieren, schalte im Assets-Panel **Verknüpft platzieren** aus. Die Objekte, aus denen du ein Prefab machst, werden nicht damit verknüpft. Terrains aus Versionen vor 0.10 haben keine verknüpften Prefabs.

## Kompositionen aus dem Eden-Editor

Objekte › Kompositionen importieren… listet die aus deinen Arma-3-Profilen und deinen Workshop-Abos auf. Hake an, was du willst, und importiere es. Daraus werden Prefabs.

Fahrzeuge, Waffen, Einheiten und unsichtbare Objekte werden ausgelassen, ebenso Objekte, deren Mod fehlt.

Kompositionen aus dem Workshop sind die Arbeit anderer. Frage sie, bevor du ein Terrain damit veröffentlichst.

## Mods auf dem Projektlaufwerk

Braucht eine Komposition Modelle aus einem Mod, den du installiert hast, fragt das Programm, ob es sie auf das Projektlaufwerk entpacken soll. „Nur die gebrauchten Dateien“ reicht meistens. Dateien, die schon da sind, werden nie geändert. Verschlüsselte Dateien (`.ebo`) lassen sich nicht entpacken.

## Weitergeben

Jedes Prefab ist eine `.dtsprefab`-Datei. Ein Rechtsklick darauf zeigt den Ordner. Lege dort auch Dateien von anderen hinein.

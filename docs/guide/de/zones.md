# Zonen

Eine Zone füllt eine umrandete Fläche mit Objekten: ein Wald, ein Obstgarten, ein Feld voller Steine. Du kannst sie später ändern, dann wird sie neu gefüllt. Drücke <kbd>6</kbd>.

![Ein Wald, von einer Zone gefüllt](../pictures/zones.jpg)

## So geht es

1. Klicke über der Szene auf **Zone zeichnen**, dann Ecke für Ecke. Klicke noch einmal die erste an oder drücke <kbd>Enter</kbd>.
2. Die Zone wird sofort gefüllt, beim ersten Mal mit einem Kiefernwald.
3. Ändere sie im Zonen-Panel. Mit **Beim Ändern neu füllen** siehst du jede Änderung sofort.

Ziehe an einer Ecke, um sie zu verschieben, klicke eine Kante an, um eine hinzuzufügen, <kbd>Entf</kbd> entfernt die gewählte.

## Womit sie gefüllt wird

Eine Zone hat eigene Ebenen, zum Beispiel Bäume, dann Büsche, dann Steine. Ziehe Modelle aus dem Assets-Panel auf eine davon. Jede hat:

- die Modelle und ihre Anteile
- die Dichte, auch am Rand
- die Größe, und Gruppen, die zusammenstehen
- Regeln für Neigung, Straßen, Gebäude, das Meer und den Abstand vom Rand
- die Objektebene, die sie füllt

## Der Waldrand

**Rand hinzufügen** gibt einer Zone einen Streifen aus Büschen und niedrigen Bäumen am Umriss, dahinter steht der Wald. Das Rezept **Kiefernwald mit Rand** hat schon einen. Die Szene zeigt den Streifen in hellem Grün.

- **Breite** ist, wie tief der Streifen ist, **Überlappung**, wie weit der Wald hineinkommt.
- **Neben Wald** sagt, was dort passiert, wo eine andere Zone mit Bäumen diese berührt oder schon Bäume stehen: **Kein Rand** lässt beide Wälder weitergehen, **Vermischen** mischt dazu ihre Bäume nahe der Grenze, **Auch Rand** lässt den Streifen auch dort wachsen. Für eine Mischung auf beiden Seiten stellst du beide Zonen auf Vermischen.
- Der Streifen wächst auch um Lichtungen und, wenn du willst, an Straßen.

**Unebener Rand** versteckt den geraden Umriss. **Mischen** versucht eine andere Anordnung.

## Lichtungen

**Lichtung zeichnen** umrandet Boden, den alle Zonen leer lassen.

## Was dir gehört, bleibt

Neues Füllen ersetzt nur, was die Zone gesetzt hat. Ein Objekt, das du von Hand verschoben hast, bleibt, wo es ist. Wo du eines gelöscht, verschoben oder gedreht hast, wächst nichts nach, auch nicht nach dem **Mischen** oder mit einem anderen Rezept. Weiße Kreuze markieren diese Plätze. **Wieder wachsen lassen**, unter **Frei gehalten**, vergisst sie.

Löschst du alles auf einmal, was eine Zone hat, ist sie leer, und kein Platz wird frei gehalten. **Objekte freigeben** macht aus allen gewöhnliche Objekte.

## Gut zu wissen

- Zonen mit mehr als etwa 20,000 Objekten warten, bis du auf **Neu füllen** klickst.
- **Rezepte** behalten die Füllung unter einem Namen, für jedes Terrain.
- Umrisse können aus einer [Shapedatei](shapefiles.md) oder vom [Messwerkzeug](measuring.md) kommen.

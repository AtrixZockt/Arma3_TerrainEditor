# Straßen

Drücke <kbd>R</kbd> für den Straßenmodus.

![Eine neue Straße mit ihren Kurven an einem Hang](../pictures/roads.jpg)

## Die Werkzeuge

| Taste | Werkzeug | Was es tut |
| --- | --- | --- |
| <kbd>1</kbd> | Punkte bearbeiten | an einem Punkt ziehen, oder an der Linie, um einen hinzuzufügen |
| <kbd>2</kbd> | Straße zeichnen | Punkt für Punkt klicken, <kbd>Enter</kbd> beendet sie |
| <kbd>3</kbd> | Sanften Weg finden | einen Anfang und ein Ende anklicken |
| <kbd>4</kbd> | Durchschneiden | die Stelle anklicken |

<kbd>Rücktaste</kbd> nimmt den letzten Punkt zurück. Ein Ende nahe an einer anderen Straße schließt an sie an und bleibt daran, wenn diese verschoben wird.

**Sanften Weg finden** sucht einen Weg, der nicht steiler ist, als du erlaubst, und um Gebäude herumgeht. <kbd>Enter</kbd> nimmt ihn.

## Der Boden darunter

Der Boden wird quer zur Straße eben und längs nicht steiler, als du willst, mit Böschungen an den Seiten. Das ist eine eigene Höhenebene. Nimmst du die Straße weg, kommt der alte Boden zurück. Das Höhenprofil-Panel zeigt, wo Erde abgetragen und aufgeschüttet wird.

Pflanzen und Felsen auf der Straße werden weggenommen und kommen zurück, wenn die Straße verschwindet. **Malen** im Straßen-Panel malt eine Oberfläche daneben.

## Straßenarten

Das Straßenarten-Panel hat die üblichen, und du kannst weitere hinzufügen. Sie stehen in der `roadslib.cfg` des Terrains. Hast du diese Datei von Hand geschrieben, wird sie nur gelesen.

## Ins Spiel

Das nächste Packen schreibt `roads.shp`, wenn du hier Straßen geändert hast. Hat ein anderes Programm die Datei geschrieben, wirst du vorher gefragt, und sie wird kopiert.

Auch Linien aus einer [Shapedatei](shapefiles.md) können Straßen werden.

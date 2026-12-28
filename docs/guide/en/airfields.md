# Airfields

Tells the game where planes land, take off and roll, so that computer pilots can use a runway. Press <kbd>0</kbd>. The Airfield panel lists all airfields of the terrain; an airport it already has in its `config.cpp` is there from the start. Click one in the list, or its runway in the scene, to work on it. **All airfields** or <kbd>Esc</kbd> brings the list back.

![An airfield with the way in and its taxiways](../pictures/airfields.jpg)

The runway itself, the asphalt with its markings, you build from objects as before: search the Assets for "runway". The tool shows where it belongs.

## A new runway

Click **New airfield** and drag from one end to the other. With Shift the direction goes in steps of 10°. The program picks the directions with the most room for landing and taking off, and suggests the taxiways. All of it can be changed in the Airfield panel.

- Drag an end to change length and direction, or the runway itself to move it all.
- Drag a point of a taxiway to move it. Click the line to add a point, <kbd>Del</kbd> removes the one you picked.
- **Draw anew** lets you click a taxiway point by point. **Suggest both** gives you the usual ones back, and once more puts them on the other side.

Blue is landing: the way down and the way to the parking place. Orange is taking off: the way back to the runway and out.

## Is it any good?

The checks at the foot of the panel say so: is the ground even, does something stand on the runway or a taxiway, is there room over hills and trees where planes come in and leave. The button beside a warning puts it right.

- **Level the runway** makes the ground even, in a height layer of its own. Move the runway and press **Level again**: it starts from the ground as it was.
- **Clear** removes the plants and stones. It only warns about buildings; those you move yourself.

The **Flight paths** panel below shows the runway from the side with a kilometre before and behind it. Point at it, and the scene marks the place.

## More than one

A terrain has one main airfield, and any number of others. **Kind** in the panel says which is which. Scripts know them by number: `plane landAt 0` is the main one, 1 the first of the others.

## Into the game

The next pack writes the airfields into `config.cpp`. If you wrote that file yourself, the program does not touch it: **Copy the lines for it** puts them on the clipboard, and you paste them in place of the old ones.

Try it with a plane before you publish the terrain. How well computer pilots fly also depends on the plane; big jets need more than 1,000 m.

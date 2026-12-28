# Grass and plants

Every surface has small plants: grass, flowers, thistles, pebbles. The game sets them up around the player. The scene shows them too, so you see how the ground will look.

![Dry grass and weeds in the scene](../pictures/plants.jpg)

The leaf button above the scene hides them, as does View › Plants on the ground. File › Settings › Graphics › **Ground plants** sets how far they are drawn in the scene; 0 draws none.

The game draws lots for where each plant stands. In the game they stand on other spots than here, but there are as many of each.

## What grows on a surface

Press <kbd>G</kbd>, pick a surface in the Surfaces panel, and open the **Plants** tab beside Ground. It lists each plant with its share of the spots. The rest stays bare.

While the tab is open, the Surfaces panel says under each surface what grows on it.

## Plants of your own

- **As in the game** leaves the surface as it is.
- **Own mix** lets you decide.
- **Nothing** leaves the ground bare.

This works on surfaces with a ground picture of your own. The game knows a surface by the file name of its picture, on every map alike, so what the game's own pictures grow cannot be changed.

**Own picture…** turns a PNG, JPG, TIFF or BMP of yours into one: a photo of grass from above, for example. It covers a few metres of ground and is repeated, and its edges are made to fit each other. It is saved in `data\gdt` of your terrain. What grew on the surface stays, and from then on you can change it. The same button is in the window for a new surface. **Custom material…** beside it does more: it takes a relief too and shows how the ground will look, see [Surfaces](surfaces.md). Sites like ambientCG and Poly Haven have ground textures that anyone may use.

**Take a mix…** starts with what grows on one of the game's surfaces. **Add plants…** adds single ones out of all maps. The search at the top finds plants by name, and mixes by what is in them. Then drag the shares. Click a plant's name to change its size and how much the wind moves it.

Below that you set how steps sound, how much dust rises and how fast vehicles drive there.

## On the whole terrain

**A plant every** is the distance from spot to spot. **Seen up to** is how far the game draws them. Closer together and further away look better and cost speed in the game.

## Into the game

The next pack writes `plants.hpp` and `surfaces.hpp`. Plants the base map does not have are written into your terrain, for example grass of Livonia on a terrain built upon Altis. Only the settings are written; the models are the game's, and players without the DLC a plant comes from may not see it.

If you wrote `config.cpp` yourself, the program does not touch it. **Copy the lines for it** puts what it needs on the clipboard.

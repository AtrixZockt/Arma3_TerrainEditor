# Terrain settings

What the game needs to know about your terrain. Open it with Terrain › Terrain settings…

- **Name in the game** and **Author**
- **Short name:** the name of the class and of the world file. Letters, digits and _ only.
- **Folder** on the project drive
- **Light and weather:** taken from one of the game's maps
- **Position** on the globe and the date it starts at, which decide how high the sun stands
- **Outside the map:** what lies around the terrain
- **Water:** all of it, the sea too, can look like the river of Livonia, greener and less clear
- **Pictures:** the map, the picture in the menu and the one while loading

## The files

From these settings the program writes `config.cpp`, `mapinfos.hpp`, `names.hpp`, `$PBOPREFIX$`, the road types and the pictures. The window lists each file and what happens to it.

If you write or change one of these files yourself, it is only read from then on. The window then shows what it says. So your own work is never lost.

# Settings

File › Settings… The window can stay open while you work, and every change shows at once.

## General

- **Language:** as in Windows, English or German. It counts from the next start. "Restart now" opens your terrain again right away.
- **Project drive** and **Arma 3:** where they are, if they were not found.
- **Author** and **Addon folder** of new terrains.
- **Safety copy every:** while something is not saved, a copy of the terrain is written every few minutes. It never goes over your project. After a crash the next start offers to open it.
- **Backups kept:** how many copies are kept of a file the program replaces. "Show backups" opens their folder.
- **Open the last terrain** at the start.

## Graphics

Low, Medium and High, and each setting by itself. The line at the bottom says what the scene costs now. If it is slow, turn down "Visible up to", "Shadows" and "Model textures" first.

**Relief** lights the ground close to the camera as rough as it is. It shows where the textures of the surfaces show.

**Shadows** says how far from the camera there are shadows. From high above the ground they reach further. 0 turns them off, and Low has none. The map never shows them.

## Camera

Speed, mouse and field of view. With **Keep the height** the camera stays at its height while it flies. Without it, it flies where it looks.

## Keys

Click a key and press another one. If another command has it too, a note says so.

## Updates

The program looks for a new version at the start, loads it in the background and installs it when you close it. You can choose to be told only, or to look yourself. **Test versions too** gives you versions that are newer and less tried out.

The program only asks GitHub for the list of versions. Nothing about you or your terrains is sent.

## Where things are kept

Your settings, saved brushes, prefabs, safety copies, backups and the log are in `%LOCALAPPDATA%\DiGii Terrain Studio`. Paste that into the address line of the Explorer to get there. Uninstalling the program leaves this folder alone.

The folder `cache` in it holds pictures of models. You can delete it, and they are made again.

A new terrain is saved in the folder `DiGii Terrain Studio` on the project drive, unless you choose another place.

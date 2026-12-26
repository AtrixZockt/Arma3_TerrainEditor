# What you need

You can shape a terrain with nothing but this program. To see the real models and textures, and to bring the terrain into Arma 3, it needs three things. Arma 3 Tools and HEMTT are free.

| What | What it is for |
| --- | --- |
| Arma 3 | trying the terrain in the game |
| The game's unpacked files | models, textures and surfaces in the 3D view |
| pboProject or HEMTT | packing the terrain into a mod |

## The project drive

The game keeps its files in packed form. The program reads them unpacked, from a drive with the letter P:. This is how you get it:

1. Install [Arma 3 Tools](https://store.steampowered.com/app/233800/Arma_3_Tools/) from Steam and start them once. Their "Mount the Project Drive" makes the drive P:.
2. Install [Mikero's tools](https://mikero.bytex.digital/Downloads). One of them, Arma3P, unpacks the game onto the drive. Afterwards there is a folder `P:\a3`.
3. Start this program again. It finds the drive by itself. If not, choose it in File › Settings › General.

The unpacked files take a lot of space, so look at how much is free first. The drive is a folder on one of your disks, and it can be a slow one.

Without these files objects show as boxes, and the ground has no close-up textures. Everything else works.

## A program that packs

One of these is enough. The Build tab lets you choose if you have both.

- **pboProject** is one of Mikero's tools. It also needs his library DePbo in a version that opens world files, such as 10.13.
- **[HEMTT](https://hemtt.dev)** is free and open source.

## Mods on your terrain

Models from a mod have to lie on the project drive too. The program can unpack them for you: see [Prefabs and compositions](prefabs-and-compositions.md).

## Next

[Your first terrain](first-terrain.md), or [From Terrain Builder](from-terrain-builder.md) if you have one already.

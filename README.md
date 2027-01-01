# DiGii Terrain Studio

A free, open-source terrain editor for Arma 3 that replaces Terrain Builder: shape the ground, paint
surfaces, place objects and roads in a real 3D view, then build and test with Mikero's tools or HEMTT.

![The icon: two peaks and a sun](src/DiGii.TerrainStudio.App/Assets/icon.svg)

It opens Terrain Builder projects (`.tv4p`, only read, never changed), exported WRPs and its own projects, or makes a new terrain
from a heightmap, a WRP's heights or a generated island. Terrains show in 3D with their satellite picture, grass and every object as its
real model, and as a map. You shape the ground on layers, paint surfaces and the satellite picture, draw roads and rivers, fill zones with
forest, set walls, fences and power lines along a line, place prefabs and Eden compositions, set place names and lay out airfields. The Build panel
packs the terrain with pboProject or HEMTT and starts Arma 3 on it. It needs neither Terrain Builder nor GameRealisticMap.

**Status:** version 0.10. It is still young, so keep a copy of terrains you care about.

## Installing

Windows 10 or 11, 64-bit. Take `DiGiiTerrainStudio-win-Setup.exe` from the [releases](../../releases). It needs no administrator and no
.NET, and puts the program into your user folder. Or take the `Portable.zip`, unpack it anywhere and start it from there.

- Windows may warn about an unknown publisher, because the setup is not signed: More info › Run anyway.
- For models, textures and surfaces the program needs the unpacked files of the game on a project drive (`P:\a3`): Arma 3 Tools make the
  drive, Mikero's Arma3P unpacks the game onto it. To bring a terrain into the game you need pboProject or HEMTT.
- **New versions** are loaded in the background and installed when you close the program; a note in the title bar says so. File › Settings ›
  Updates changes that. The program only asks GitHub for the list of versions.
- Uninstalling (Windows settings › Apps) leaves your terrains, settings and backups where they are: `%LOCALAPPDATA%\DiGii Terrain Studio`.
- **Something is wrong?** Help › About… › Report a problem. After a crash, the log is `log.txt` in the folder above, or `log-before.txt` once
  the program has been started again.

## Building

Needs Windows and the .NET 10 SDK.

```
dotnet build DiGii.TerrainStudio.slnx -c Release
dotnet test --solution DiGii.TerrainStudio.slnx -c Release
```

## Manual

The [manual](docs/guide/en/SUMMARY.md) explains every tool with pictures. In the program it opens with F1, at the page of the tool in use. The program and the manual are in English and [German](docs/guide/de/SUMMARY.md).

- **Start:** [what you need](docs/guide/en/what-you-need.md), [your first terrain](docs/guide/en/first-terrain.md), [from Terrain Builder](docs/guide/en/from-terrain-builder.md)
- **Ground:** [shaping](docs/guide/en/shaping-the-ground.md), [rivers](docs/guide/en/rivers.md), [surfaces](docs/guide/en/surfaces.md), [plants](docs/guide/en/plants.md), [satellite picture](docs/guide/en/satellite-picture.md)
- **Objects:** [placing and moving](docs/guide/en/placing-and-moving.md), [brush](docs/guide/en/object-brush.md), [zones](docs/guide/en/zones.md), [lines](docs/guide/en/lines.md), [roads](docs/guide/en/roads.md), [airfields](docs/guide/en/airfields.md)
- **Into the game:** [checks](docs/guide/en/checks.md), [packing and playing](docs/guide/en/packing-and-playing.md)

![The window](docs/guide/pictures/window.jpg)

## Running from the source

```
dotnet run --project src/DiGii.TerrainStudio.App -c Release -- "P:\z\yourtag\addons\yourmap\yourmap.wrp"
```

or start it without a file to get the list of your terrains.

## Command line

```
dts wrp <file.wrp> [--pdrive P:\] [--models]   summary of a WRP (8WVR or OPRW)
dts tiles <data\layers folder>                  where the satellite tiles lie, from the tile RVMATs
dts layers <terrain> <out folder> [--dry]       writes the satellite tiles, mask tiles and materials into another folder;
                                                --dry only counts what differs there
dts paa <file.paa>                              format, size and mip levels of a texture
dts heights <file>                              what a heightmap holds and the mapframe it suggests
dts new <Name> <out.dtsproj> [--heights file] [--size m] [--low m --high m] [--addon z\tag\addons\name]
                                                a new terrain project, flat or from a heightmap
dts tb <project.tv4p> [--pdrive P:\] [--save out.dtsproj] [--check]
                                                imports a Terrain Builder project and lists its layers and libraries;
                                                --check compares the worked-out positions with the exported WRP
dts thumbs <file.wrp|.dtsproj|.tv4p|.tml|model.p3d> <out folder> [--size 128] [--filter text] [--max n]
                                                pictures of models as the asset browser shows them, and one sheet
dts map <file.wrp|.dtsproj|.tv4p> <out.png> [--size 1200x800] [--at x,z] [--metres m] [--looks "satellite;height contours;slope grid shapes"]
dts render <file.wrp|.dtsproj|.tv4p> <out.png> [--size 1600x900] [--at x,z | --start] [--heading deg] [--pitch deg] [--distance m] [--grid]
           [--boxes] [--detail px] [--pick x,y;x,y]
                                                a 3D view of the terrain as a picture, without the editor; waits for
                                                the models in view; --pick names the object under a pixel
dts models <file.wrp|.dtsproj> [--pdrive P:\]   reads every model and texture of a terrain and reports what fails
dts model <game path of a .p3d> [--all]         the visual LODs of one model and what each part is drawn with
dts check <file.wrp|.dtsproj|.tv4p> [--kind plantinbuilding] [--max 20] [--pdrive P:\]
                                                looks for mistakes: missing models, objects outside the terrain, doubles,
                                                plants in buildings, things on roads, gaps under buildings, objects in the
                                                air, under the sea or under the ground; exit code 2 when there are errors
dts find <file.wrp|.dtsproj|.tv4p> "Kind=Tree; Road=Near; RoadDistance=4" [--max 12] [--at x,z --within m]
                                                counts the objects something is true for, by model; several searches with | between.
                                                Also: Model, Layer, Surface, SlopeMin/Max, GroundMin/Max, AboveMin/Max, ScaleMin/Max;
                                                dts render --find lights them in the picture
dts compositions [--filter name|workshop number] [--save folder] [--pictures folder] [--size px] [--pdrive P:\]
                                                the Arma 3 compositions of your profiles and the Workshop, how much of each
                                                can stand on a terrain and which mods it needs; --save makes prefabs of them
dts used <file.wrp|.dtsproj|.tv4p> [--unpack folder [--whole]] [--pdrive P:\]
                                                the mods and DLCs a terrain uses and what its config.cpp has to require;
                                                --unpack puts the files that are missing on the project drive into a folder
```

## Use of AI

I used AI tools while making this program: for research, for writing some of the code, and for help with testing and the design of the windows.
If something looks wrong, please [report it](../../issues/new/choose).

## Licence

MIT, see [LICENSE](LICENSE). Third-party code is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
Arma 3 is a trademark of Bohemia Interactive a.s.; this project is not affiliated with or endorsed by Bohemia Interactive.

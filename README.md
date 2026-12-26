# DiGii Terrain Studio

A free, open-source terrain editor for Arma 3 that replaces Terrain Builder: shape the ground, paint
surfaces, place objects and roads in a real 3D view, then build and test with Mikero's tools or HEMTT.

![The icon: two peaks and a sun](src/DiGii.TerrainStudio.App/Assets/icon.svg)

It opens Terrain Builder projects (`.tv4p`, only read, never changed), exported WRPs and its own projects, or makes a new terrain
from a heightmap, a WRP's heights or a generated island. Terrains show in 3D with their satellite picture and every object as its
real model, and as a map. You shape the ground on layers, paint surfaces and the satellite picture, draw roads, fill zones with
forest, set walls, fences and power lines along a line, place prefabs and Eden compositions, and set place names. The Build panel
packs the terrain with pboProject or HEMTT and starts Arma 3 on it. It needs neither Terrain Builder nor GameRealisticMap.

**Status:** version 0.9, the first for others to try. See [docs/DESIGN.md](docs/DESIGN.md) for the research, decisions and roadmap.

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

## Running the editor

```
dotnet run --project src/DiGii.TerrainStudio.App -c Release -- "P:\z\yourtag\addons\yourmap\yourmap.wrp"
```

or start it without a file to get the list of your terrains, with New terrain, Open (a `.dtsproj` project or a WRP)
and Import from Terrain Builder. A `.wrp` or `.dtsproj` can also be dropped on the window. File › Terrains goes back
to the list; F1 shows all keys. The project drive is found from
the WRP's path (the nearest folder above it that holds an `a3` folder), so a P: drive mounted from another
folder works too. Model sizes come from the P3D files and the satellite image from the `.paa` tiles in
`data\layers`.

**The window.** Blue marks what is selected and the tool in use, orange what is being edited in the scene. A setting
that differs from its saved or usual value is bold, with an arrow that brings the old value back. A slider lies in the
number field itself: drag it, or click it to type. The tools stand at the left edge of the scene, their options in the
strip above it, and the status bar says what mouse and keys do at the moment. Panels can be dragged to any edge, into
tabs or out of the window; Window › Reset the layout puts them back.

**Settings** (File menu). The window can stay open while you work, and every change shows at once.

- **General:** the project drive and the folder of Arma 3, if they are not found by themselves; author and addon folder of new
  terrains; whether the last terrain opens at the start; how many backups are kept of a file.
- **Safety copies:** while something is not saved, a copy of the terrain is written every ten minutes to
  `%LOCALAPPDATA%\DiGii Terrain Studio\safety`, never over your project. After a crash the next start offers to open it.
- **Graphics:** Low, Medium and High, and each setting by itself. The line at the bottom says what the scene costs now. The frame time in
  the status bar opens this page.
- **Camera:** speed, mouse, field of view.
- **Keys:** click a key and press another one; Esc leaves it. If another command has it too, that is said in yellow.

**Asset browser.** The Assets panel shows the models in use, or the templates of one library, as tiles with
a picture of each model (the size slider at its far left makes it a list). The selected model's picture
also heads the Inspector. Pictures are made in the background, after the models in view have loaded, and kept
in `%LOCALAPPDATA%\DiGii Terrain Studio\cache\model-thumbs`; a model is drawn again only when its P3D changes.

**Template libraries.** The list at the left of the Assets panel holds the terrain's libraries. The + above it makes a
new one, loads `.tml` files (several at once) or makes one of a folder of models. Models get into a library by dragging
them onto it or with Add to library in their right-click menu; a right click on a library renames, moves, saves or tidies
it (delete the templates that are not placed). Beside the search box you can look for templates that are placed, not
placed, without their model, or with a name another library has too: then the first library in the list counts.

A template picked in the panel shows its settings in the Inspector: name, model, scale, random size, turn, pitch and roll,
whether it follows the slope, and its colours on Terrain Builder's map. With several picked (Ctrl or Shift + click) a
value goes to all of them. They count for what is placed from then on; objects already there stay as they are. F2
renames, Del deletes, Ctrl+Z undoes.

The project keeps every change. The `.tml` file is written only with Save library (the library has a * until then), and
the old file is first copied to `%LOCALAPPDATA%\DiGii Terrain Studio\backups`. Terrain Builder can open what is
written. It finds its objects by the template's name, so the editor asks before it saves a library in which a template
in use was renamed or deleted: a Terrain Builder project using that file would lose those objects.

**Models.** Objects first show as boxes; their models then load in the background, the largest on screen
first, and replace the boxes one by one (the status bar counts the ones still loading). Each model is drawn
with the LOD that fits its size on screen. View › Objects as models switches back to boxes. Without a project drive
(the WRP opened from somewhere else) objects stay boxes and the console says why. Not drawn yet: normal and
specular maps, shadows, doors in other positions.

**New terrain.** The New terrain window (Ctrl+N) holds Terrain Builder's mapframe: terrain size, height grid and
cell, texture layer, satellite resolution, tile size, easting and northing. Any size can be typed; Arma needs
grid × cell, so the nearest such size is taken (7000 m becomes 7040 m, 1024 × 6.875 m) and the form says so.
Changing the grid keeps the size, changing the cell changes it. Presets go from 5.12 to 30.72 km; those of
Arma's own maps (Stratis, Livonia, Tanoa, Altis) copy that map's grid and texture layer. The
tile layout is worked out as Terrain Builder and GameRealisticMap do it (Meravos: 22 x 22 tiles, step 480 px,
overlap 32 px) and impossible combinations are refused with the reason. Heights come from flat ground, a
heightmap file (ASC, XYZ, GeoTIFF, 8/16-bit PNG, RAW) or a WRP; a file that knows its spacing and origin
(ASC, XYZ, GeoTIFF, WRP) sets the mapframe to match it, and images ask for the height of black and white.

**Generated terrain.** Without a heightmap, pick "Generated terrain" under Start from. Choose an island, islands, a coast or
inland, then flat land, hills or mountains, and the size (any, or a preset). Check boxes add beaches, cliffs, small islands,
level valley floors and level ground for an airfield; "Advanced settings" shows the rest, from the steepest slope to the depth
of the sea. Six terrains are suggested at a time. The chosen one shows from above, by slope or in 3D (drag to turn), with how much
of it is level enough to build on. The same number and settings always give the same terrain. For a terrain that is open already,
Terrain › Heights › Generate… puts generated heights below the height layers.

**Terrain Builder projects.** File › Import from Terrain Builder (or File › Open, or drop the
`.tv4p` on the window) reads the project as it is: the mapframe, the heights from the project's own height
cache, every object layer (`<project>.Layers\*.tv4l`, with its hidden and locked state) and the template
libraries in the project's order. Objects are stored by template name in the layers; when the project's
exported WRP is found (the mapframe's WRP export folder), each object takes its exact position and id from
it, so nothing moves. Without the WRP the position is worked out from the template the way Terrain Builder
does it (upright objects within 1 cm). Ground surfaces come from the exported WRP for now. The Hierarchy
panel lists the layers, in folders by the first word of their names, with an eye to hide each; the Assets panel can show each template library.
Nothing is written into the Terrain Builder project: File › Save keeps the result as a Terrain Studio project.

**Projects** (`.dtsproj`) are single SQLite files: settings, heights, surfaces, layers, template libraries,
models and objects. The new
terrain is saved where the form says (by default `<project drive>\DiGii Terrain Studio\<name>\`, outside the
addon folder so the packer never picks it up); a WRP becomes a project with File › Save. Settings and the
recent list live in `%LOCALAPPDATA%\DiGii Terrain Studio\settings.json`.

**Panels** can be dragged to any edge, onto each other as tabs, or out into a window of their own. The panels of a tool are there while it is in
use, unless you gave one a place of its own. The button at the right of the toolbar keeps the arrangement under a name and switches between
layouts; "Default layout" puts everything back. The next start finds the panels where they were.

The camera starts over the most built-up place of the terrain; Home shows the whole terrain.

Camera and tools have the keys of the Eden editor. W A S D (or the arrow keys) fly at any time, Q goes up and Z down (Y on a
German keyboard), Shift is faster, and the right mouse button looks around. The camera keeps its height while it flies; File › Settings ›
Camera switches that off, and it flies where it looks. Every key can be set to another one there. The middle button pans, the wheel moves
towards the cursor, F frames the selection. The keys go by position, so they are the same on QWERTZ and AZERTY. They also
work after a click in a panel, only not while you type in a text field; Enter in a field of the Inspector gives them back.

**Map.** The Map tab beside the Scene shows the terrain from straight above; M switches between the two, and the tab can be
dragged to an edge to see both at once. Every tool works on it as in the scene, so a long zone outline is quicker to draw here.

- **Moving:** the right (or middle) mouse button shifts the map, the wheel zooms at the cursor, W A S D shift it too, Home
  shows the whole terrain. A double-click with one of the tools 1 to 4 sends the camera of the scene there; a blue marker shows where it stands.
- **Ground:** the satellite picture, coloured by height, or coloured by slope, with a legend.
- **On top, each with its own switch:** contour lines with their heights, objects (small ones as coloured shapes: buildings
  beige, plants green), roads from `roads.shp`, place names, grid.

**Shaping the ground.** T, or Terrain at the left of the toolbar, swaps the tools for objects for eight brushes; T again goes
back. They work in the scene and on the map.

- **Brushes** (1 to 8): raise and lower, smooth, flatten, ramp, roughen, erode, terraces, restore. Hold the left mouse button;
  a stroke is one undo step, Escape takes it back while it runs. Ctrl lowers instead of raising, Shift smooths, Ctrl + wheel
  changes the size. With flatten, Ctrl + click takes the height of a place. A ramp is dragged from one end to the other; the
  heights of its ends can be typed in the Terrain panel until the next step.
- **What stays:** the ground under buildings and roads, unless switched off in the panel, and on request the water line. Other
  objects go up and down with the ground.
- **Height layers:** what the brushes do goes into a layer above the imported heights, which are never changed. The Hierarchy
  lists the layers: hide, lock, rename, reorder, merge or delete them there. A layer's strength can be turned down.
- **Files:** Import again… (or Terrain › Heights › Import) puts other heights below the layers and keeps their changes. Export
  heights writes the ground as it is now as ASC, GeoTIFF, 16-bit PNG or XYZ.
- **Colours:** Height and Slope above the scene colour the ground, with a legend.

**Painting the ground.** G, or Ground in the toolbar, swaps the tools for six surface tools; G again goes back.

- **Tools** (1 to 6): paint, blend borders, fill a patch, along roads, the whole terrain by rules (slope, height, only over some
  surfaces; Enter paints), restore. Ctrl + click picks the surface under the mouse, Shift takes painting back, Ctrl + wheel
  changes the size.
- **Six surfaces a tile:** the game draws no more. In a full tile the rarest surface gives way when it is small, else the brush
  stops and says why. The Surfaces panel lists tiles with too many, and Fix all brings them down to six.
- **Surfaces:** Add surface… takes one of the game's or your own; a click on the colour patch opens a colour picker for the mask colour. Satellite, Surfaces and Textures at the right above the scene change the view.
- **Masks:** Import… puts another mask (PNG, TIFF) below what was painted. Export… writes one for Terrain Builder. The painting is
  saved in the project.
- **Into the game:** what was painted lies in the tiles of `data\layers`, and the WRP names their materials. Export WRP asks whether
  to write the changed tiles too, and only those. Terrain › Surfaces › Generate layers… writes all of them into a folder you choose. They come
  with the painted colour in the satellite picture. Files that are replaced are copied to
  `%LOCALAPPDATA%\DiGii Terrain Studio\backups` first. Terrain Builder is not needed for it, and knows nothing of it: its next
  "Generate layers" writes its own mask over them.

**Painting the satellite picture.** Satellite picture, above the scene in the Ground mode, swaps the surface tools for six that work on
the picture itself. Surfaces goes back.

- **Tools** (1 to 6): paint a colour, copy from another spot, lighten, darken or tint, soften edges, from the ground, restore.
  Shift restores with every tool, Ctrl + wheel changes the size.
- **Paint a colour:** the light and dark spots of the picture stay visible under it. Ctrl + click takes the colour under the mouse. The Colours
  panel has those of the surfaces, those used on this terrain, and your own.
- **Copy from another spot:** Ctrl + click sets the spot, then paint where it goes. The colours are fitted to what lies around.
- **From the ground:** draws the spot anew from surfaces, slopes and roads, as set in the window for the satellite picture.
- **Restore** brings back the imported picture, also after the tiles were written.
- **As in the game:** the 3D view lays the game's fine grain over the picture and shows the ground textures close up. Picture only shows it plain.

**Roads.** R, or Roads in the toolbar, swaps the tools for four road tools, in the scene and on the map; R again goes back.

- **Tools** (1 to 4): edit points, draw a road, find a gentle way, cut in two. To draw, click point after point and press Enter or
  double-click; Backspace takes the last point back. An end near another road goes onto its middle line and stays there when that road moves.
- **Find a gentle way:** click a start and an end. The way found is no steeper than the limit above the scene where that can be done,
  and goes around buildings. Drag an end to look again, Enter takes it.
- **Ground:** it is made level across the road, no steeper along it than wanted, with banks at the sides. This is a height layer of
  its own that follows the roads; taking a road away brings the old ground back. The Height profile panel shows cuts and banks.
- **Plants and rocks** on the road are taken away, and come back when the road goes. "Paint beside it" paints a surface along the road.
- **Kinds of road** come from the terrain's `roadslib.cfg`. A new terrain starts with the usual ones and can have more (Road types
  panel). A `roadslib.cfg` written by hand is only read.
- **Into the game:** a pack or Export WRP writes `roads.shp` only when roads were changed here, asks before it goes over a file the
  editor did not write, and copies that file first. Any shapefile with lines can become roads (Terrain › Shapefiles…).

**Shapefiles** (File › Import or Export, also Terrain › Shapefiles…) come in from QGIS, Terrain Builder and other programs, and go out to them.

- **Import:** add one or more `.shp` files and say what each becomes: areas become zones, heights or ground, lines become walls and
  fences or roads, points become objects or place names. Models, names, surfaces, heights and road types can come from a column of
  the file's table. All files together are one undo step.
- **Where they lie:** whether a file counts from Terrain Builder's 200,000 or from the corner is found by itself, and the map shows
  the shapes before anything is changed. Shapes outside the terrain are left out.
- **Export:** zones, lines, roads, place names, the selected objects and the frame of the terrain, each as a file of its own with
  a table. What was exported can be imported again.

**A picture of the terrain** (File › Export or Terrain › Picture of the terrain…) for a briefing, a web page or another program.

- **Ground:** heights in colour, heights in grey (16 bits, as a heightmap), only light and shade, how steep it is, or the satellite picture.
- **On top:** light and shade from any side, contour lines each 10, 20 or 50 m, roads, place names, a scale and a legend.
- **Shows** the whole terrain, what the Map tab shows once you zoom in there, or the surroundings of the picked zone.
- **Saved** with 2048, 4096 or 8192 pixels as PNG, JPG or TIF; a TIF says where it lies, for QGIS. "Copy" puts it on the clipboard.
  Lines and text grow with the picture, so the preview shows how it will look.

**Crop or enlarge** (Terrain › Crop or enlarge…) makes a new terrain out of the open one, which stays as it is.
- **Frame:** drag it on the map or pull its corners; or take a size, type one, or put it around the land.
- **Heights:** point for point where the distance between them stays the same, else fitted to the new grid. The second row of
  buttons makes them coarser or finer, also without another size.
- **Beyond the old edge** there is new sea with a depth of its own, or ground that goes on as the edge is. Both blend in.
- **What comes along:** height layers, surfaces, satellite picture, objects, roads, place names, layers, folders, zones, lines and
  template libraries. Roads and zones are cut at the edge; a wall or fence across it stays as single objects.
- **Files:** the new terrain is saved as a project of its own. Materials of ground and roads that lie in the old addon folder are
  copied into the new one, never over a file that is there.

**Satellite picture** (Terrain › Satellite picture › Import or make…): the old picture is left of the line in the preview, the new one right; drag the line.

- **From a file:** PNG, TIFF or GeoTIFF, JPG, BMP. It lies over the whole terrain, where the file's coordinates say (GeoTIFF, or a world
  file such as `.tfw` beside it) or where you put it. What it does not cover stays as it is, and its edge blends in.
- **Colours:** aerial photos are mostly too bright for Arma. "Like" gives the land the colours of Livonia, Tanoa or Malden and only
  darkens the sea; brightness, contrast and saturation come on top.
- **From the ground:** made from the painted surfaces, light on the slopes, the roads and the depth of the sea. No photo is needed.
- **Into the game:** the tiles are written with the next pack or Export WRP, and those replaced are copied first. Until then the
  project keeps the picture. Ctrl+Z takes it back, also after the tiles were written; they are then written again.
- **To work on it elsewhere:** Terrain › Satellite picture › Export… saves it as one PNG, which can be imported again.

**Editing objects:**

- **Select:** a left click selects an object, Ctrl+click adds or removes one, Shift+click adds. A drag on
  empty ground draws a box that selects every object whose middle is inside it. With "Lasso" above the scene you draw around
  them freely. Shift adds what is drawn around, Ctrl takes it out. Escape clears the selection. "Take only" limits clicks, box and lasso of
  the select tool to one kind, buildings for example, even if other things stand in front.
- **Find:** Ctrl+F opens a panel that looks for objects by name, kind, layer, zone, surface, distance to a road, slope, height, size
  and height above the ground. What fits lights up and is counted by model; click a model for only its objects. "Select", "Add" and
  "Take out" change the selection. Searches can be saved and work on every terrain.
- **Saved selections and views:** at the end of the Edit and the View menu. They are kept in the terrain's project.
- **Tools:** 1 select, 2 move, 3 rotate, 4 scale, 5 brush, 6 zones, 7 lines, 8 place names, 9 measure. The same tools stand at the left edge of the scene.
- **Move:** drag an arrow (red east, green north, blue up), the square (flat on the ground plane) or the
  object itself (it follows the ground under the mouse). You can fly on while you drag; the object comes along.
- **Rotate and scale:** drag the ring to turn about the vertical; one object turns in place, several turn
  about their middle. The centre cube scales; Arma scales all sides alike.
- **Snapping** (the strip above the scene, also in the Edit menu). The first two are the switches of the Eden editor, on
  the same keys, and they work in the middle of a drag:
  - "Terrain level" / "Sea level" (vertical mode, key `'`, on a German keyboard `Ä`): objects keep their height over the
    ground while they move, or their height over the sea;
  - "Surfaces" (key `\`, on a German keyboard `#`): objects stand on floors, roofs, tables and piers too, not only on the
    ground;
  - "Ends": walls, fences and piers join end to end;
  - "Slope" leans objects with the ground (only at terrain level);
  - "Grid": moved, placed and pasted objects go to where the lines cross, shown on the ground around them. The arrow beside it sets how
    far the lines are apart (1, 2, 5 or 10 m), whether they are counted from the terrain's corner or from the selected object, and how they
    are turned. Of several objects the one picked last is on the grid, the others keep their distance to it. It is the point where the
    handles stand that lies on the grid. Ctrl moves without it; "Onto the grid" in the Inspector sets what is already there on it.
    While it is on, "Move" steps count for heights only and walls do not pull at each other's ends;
  - "Move" and "Turn" set the steps, or none;
  - Ctrl while dragging does the opposite of the step setting, Shift lets go of surfaces and ends.
- **Copy:** Alt while dragging moves copies and leaves the originals. Ctrl+C and Ctrl+V paste at the mouse,
  each copy as high above what it stands on as its original (at sea level the group stays one piece); Ctrl+D duplicates
  in place, Ctrl+X cuts. Delete deletes.
- **Select all, invert:** Ctrl+A takes every object, Ctrl+I everything that isn't selected. Hidden and locked layers are left out.
- **Undo:** Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z), 500 steps; a whole drag is one step.
- **Inspector:** one object shows its position, rotation and scale as fields. X and Y are map metres
  (Terrain Builder's X is shown below with the easting added). Z is the height of the model's zero point over
  the ground, the value Terrain Builder writes. Type a value and press Enter. Buttons put objects on the
  ground, upright, or along the slope. Several objects are listed by model; click one and "Keep only" to go on with its objects.
- **Hierarchy:** place names, roads, lines, zones and layers each have a heading that stays in place, with a + to add one. The tool
  in use opens its own. A layer lists its models by kind: trees, bushes, rocks, buildings and so on.
- **Layers** (right-click in the Hierarchy, also on its empty space): new, rename, lock, delete (undoable), show only one, move the
  selection into a layer, select all of a layer, a kind or a model. "Split by kind" makes a layer of its own for each kind of object,
  "Merge into" puts a layer into another one, with its zones and lines.
  Objects of a locked layer can be selected but not changed.
- **Folders** keep layers together in the list and change nothing on the terrain. The + of "Layers" and a right-click make a
  new one. Drag a layer onto it, or onto another layer to put both into a new folder; drag it onto the heading "Layers" to take it out. "Move to folder" in its menu does the same. Layers start
  in folders by the first word of their names (`City_chora`, `City_kalamia`). Removing a folder keeps its layers.
- **Where new objects go:** into the layer with the blue pencil. Right-click another layer and choose "New objects go here" to change it.

**Placing models:** drag a model or template from the Assets panel into the scene. It stands on the ground, or on the floor
or roof, under the mouse until it is dropped, in the layer with the blue pencil in the Hierarchy. A wall held near the end of
another goes on in line with it. Shift places it freely.

**Replacing models:** select objects and press Ctrl+H (or "Replace…" in the Inspector). To change every object of a
model, right-click it in the Assets panel or in the Hierarchy; there it can be one layer only.

- Pick the new model from the models in use or a template library. Ctrl+click picks several, which are mixed evenly.
- Each new model stands where the old one's zero point was, with its turn, lean and size, in the same layer.
  "Turn by" turns each on its spot, for models that face another way. Without "Keep the size" they get the template's.
- Objects in hidden or locked layers stay as they are. One undo step takes everything back.
- To put a model straight in for the selection, right-click it in the Assets panel.

**Prefabs** are groups of objects kept under a name, for every terrain.

- **Save:** select the objects, then Objects › Save as prefab (or the button in the Inspector).
- **Place:** drag it from Assets › Prefabs into the scene. At terrain level each object keeps its own height over the
  ground, so a camp follows a slope; at sea level the group stays one piece as it was built. Some compositions only look
  right one way: hold Ctrl before dropping to see the other.
- What is placed are ordinary objects: changing the prefab later does not change them.
- Each prefab is a `.dtsprefab` file in `%LOCALAPPDATA%\DiGii Terrain Studio\prefabs`. Right-click one to rename it,
  delete it or show the file; files from other people can be put into that folder.

**Compositions** from Arma 3's own editor become prefabs with Objects › Import compositions (also in Assets › Prefabs).

- The list holds those of your Arma 3 profiles and of your Workshop subscriptions; "Add folder" adds others.
- Each shows its author, how many of its objects can be used, the mods it is made with, and a picture. Left out are
  vehicles, weapons, units, invisible objects, and objects whose mod is missing or encrypted.
- Tick what you want and import. A composition imported again replaces its prefab, never one of your own.
- Workshop compositions are other people's work: ask before you release a terrain with them.

**Mods on the project drive:** models have to lie on the project drive to be shown and packed.

- When a composition needs models of an installed mod, importing asks whether to add them. "Add to project drive" beside a
  mod does the same, also for a terrain that is open (Objects › Mods and DLCs used).
- "Only the needed files" takes the models with their textures, materials and parts; "The whole mods" takes everything.
- Files that are on the drive already are never changed. Encrypted DLCs (`.ebo`) cannot be unpacked.

**Mods and DLCs used** (Objects menu) lists where everything on the terrain comes from: objects, ground and road textures.

- For each mod and DLC: how many objects and models, what is missing on the project drive, and the addons `config.cpp` has to
  require. "Copy the line" gives the finished `requiredAddons[]` line; `config.cpp` itself is only read.
- "Copy the list of mods" gives their names with the Workshop pages, for your terrain's description and required items.
- The addon names of an encrypted DLC cannot be read; the file names are shown instead and marked as unconfirmed.

**Object brush** (5) paints trees, bushes, stones or anything else from a mix of models.
Its panel is a tab beside the Inspector, so the Assets stay in view to drag from.

- **Mix:** drag models or templates from the Assets panel into the brush (or right-click one there), and set each
  one's share with its slider. "Add from selection" takes in the models selected in the scene.
- **Paint:** hold the left mouse button. The circle shows beforehand where each object will stand and how wide it is;
  a click places exactly those. Painting over the same ground again only fills gaps. One stroke is one undo step,
  Escape during a stroke takes it back.
- **Erase:** with Ctrl the brush takes out the models of its mix, from every layer that is shown and not locked.
  With Shift it takes out everything of the layer it paints into.
- **Size:** Ctrl and the mouse wheel, or the two keys right of P.
- **Density** is in objects per hectare (100 × 100 m). For comparison: about 40 in open woodland, 110 to 140 trees in
  the forests of Stratis and Altis.
- **Random turn, scale and lean** come on top of what a template asks for.
- **Only where:** slope range, distance from roads (shown as
  light strips around the brush), distance from what houses, walls, rocks and other solid objects cover, and height
  above the sea. It can also keep to
  chosen surfaces, such as trees only on forest ground. Zones have the same rules.
- **Into:** painted objects go into the layer named above the scene.
- **Saved brushes:** Save as… keeps a brush under a name, for every terrain. What you change afterwards is bold, the
  name gets a `*`, and it goes into the saved brush only with Save. The menu beside it goes back to the saved values
  or starts an empty brush. Picking another brush with unsaved changes asks first. The brush size is not part of a saved brush.

**Checks** (F7, or Check in the toolbar) look through the whole terrain for what is likely a mistake: missing models,
objects outside the terrain, twice in one spot, plants in buildings, things on roads, in the air, under the ground or the
sea, and gaps under buildings.

- **Click a finding** and the camera goes there, with the object selected. The road it stands on, or the box of what is
  buried, is drawn over the scene. The arrow keys go through the list; Ctrl and Shift pick several.
- **The buttons** above the list fix it (delete, replace, move off the road, put on the ground, lower), as one undo step, and
  the next finding comes up. What stands in a building does not move with it.
- **Ignore** is for what you meant that way: it goes to the list "Ignored", is saved with the project and not reported again.
- After the first check the list follows your edits by itself. Roads are known when the terrain has its `roads.shp`.

**Zones** (6) fill an outlined area with objects: a forest, an orchard, a field of stones.

- **Draw zone** (above the scene, or the button in the Zone panel): click corner after corner; click the first one
  again or press Enter to close the outline. The zone is filled at once by the recipe used last, at first a pine forest
  with the densities measured in the forests of Altis. Backspace takes a corner back, Escape gives up.
- **Edit corners:** drag a corner, click or drag an edge to add one, Delete removes the picked one. A click inside an
  outline picks that zone; the Hierarchy lists all of them.
- **Layers:** a zone is filled layer by layer, for example trees, then bushes, then stones. Each has its own models with
  their shares, density (also at the edge), size, groups, rules for slope, roads, buildings, sea and distance from the
  edge, and the object layer it fills. Drag models from the Assets panel onto a layer. The menu of a layer copies,
  moves, renames or removes it; its checkbox switches it off.
- **Refill as I edit** fills the zone again after each change, as one undo step. Zones of more than about 20,000 objects
  wait for "Fill again" (or Enter in the scene).
- **What is yours stays:** filling again replaces only what the zone placed. An object you moved by hand stays where
  you put it; one you deleted comes back. "Release objects" turns all of them into ordinary objects.
- **Draw clearing** outlines ground that all zones leave empty.
- **Uneven edge** lets the edge wander inwards, so the straight outline does not show. The random seed decides where
  things stand; Shuffle tries another.
- **Recipes** are saved like brushes, for every terrain.
- **From a shapefile:** Terrain › Shapefiles… takes its areas as zones and their holes as clearings.

**Lines** (7) set objects along a line: walls, fences, barriers, street lamps, rows of trees, and poles with their wires.

- **Draw line:** click corner after corner; Enter or a double click ends the line, a click on the first point closes it.
  Backspace takes a corner back, Escape gives up.
- **Along a road:** drag along a road and the line runs beside it, on the side of the mouse (Ctrl: the other side). It goes
  along when the road is moved. "Let go of the road" gives it points of its own.
- **Edit points:** drag a point or an opening, click or drag the line to add a point, Delete removes what is picked.
- **Whole pieces** (on at first): points of walls go where whole pieces fill the sides, so corners close exactly. Hold Shift for any
  length; the pieces of a side then overlap a little, never past the corner.
- **Walls and fences:** a shorter piece, a post and a gate can go with the long piece. "Add opening" makes room for a gate, which can be
  dragged along the line. The line stays open where a road crosses it.
- **Power lines:** the poles keep off roads and houses, and the wires hang from pole to pole as on the game's own maps.
- **Rows:** a distance, how far out of line, random size and turn.
- **Plants and rocks** in the way of walls and wires are taken away, and come back when the line moves or goes.
- **Recipes:** ten to start with (Line recipes panel, below the scene). Your own are saved like brushes, for every terrain, and can
  be exported to a file (right-click) and imported.
- **What is yours stays:** setting a line again replaces only what the line placed. "Release objects" turns all of them into ordinary objects.

**Filling an area** brings all the ground inside an outline to a height, or covers it with a surface: a place for a village, a helipad, a
field. It is the last tool of the Terrain mode (9) and of the Ground mode (7), in the scene and on the map.

- **Draw it:** click corner after corner and then the first one again. It is filled at once. An outline can also come from a zone, from a
  shapefile, or from the measuring tool ("Fill it…").
- **A height:** "To a height" makes it level, at the average of its edge or at a height you type or pick from the ground. "Raise or lower"
  keeps its shape. "Even out" takes bumps and hollows out and leaves the edge as it is. "Slope around" is how far the ground outside goes
  along. The panel says how much earth is dug off and banked up. Ground under buildings and roads stays as it is.
- **A surface:** exactly along the outline or with an uneven edge, all of it or in patches, and only on some slopes or surfaces. Where a
  tile has 6 surfaces already, the rarest one makes room, or the area is not filled there.
- **It stays adjustable:** click an area later to drag its corners or change its settings, and it is filled again from the ground as it was
  before. What you shaped or painted on it by hand stays. "Take back" gives the old ground back and keeps the outline.
- The areas are listed in the Hierarchy, those of heights under their height layer. They are saved in the project.

**Measuring** (9) changes nothing on the terrain. It works in the scene and on the map.

- **Way:** click point after point. The length stands on each side and the total at the end; the Measure panel has the length as on a map
  and on the ground, the straight line with its direction, the heights, how far it goes up and down, and how steep it is (the steepest
  10 m). The Height profile below the scene shows the ground along the way; the mouse over it marks the place in the scene.
- **Area:** size in m² and hectares, the way around it, and the heights of its corners. A click on the first point of a way closes it to one.
- Drag a point to move it. Enter or a double click ends it, and the next click starts a new one; Backspace takes the last point back,
  Escape clears it. It stays while you use other tools.
- **"Stay on the ground"** off: points can be set on roofs, floors and piers too, and the lengths go straight from point to point. That
  way you can measure how high a house is.
- **"Make a road", "Make a line", "Make a zone", "Fill it…"** use the points as they are. "Copy" (Ctrl+C) puts all numbers on the clipboard as text.

**Place names** (8) are the names on the game's map: towns, hills, bays. The tool works in the scene and on the map.

- **Add name:** click where it belongs and type it. The Place panel holds the kind: capital, city, village, local name, hill, water,
  airport or viewpoint, and shows about how the game writes it.
- **Pick and move:** drag a name to move it, double-click it (or press Enter) to type another one, Delete removes it. Where two names would
  overlap, the more important one is written and the other is a dot until you zoom in.
- **Summits without a name** are marked with triangles: clear summits with no name within 500 m. Click one and type.
- **Area:** each name has one, turned and sized in the panel. The game does not draw it, but scripts and modules read it. New names start
  with the usual size of their kind on the game's own maps.
- **Into the game:** on a terrain made here, packing writes `names.hpp`. A file you wrote by hand is only changed after a question ("Write…" in the
  panel, or when you pack), it is copied to the backups first, and only the names you changed are touched. "Copy as text" gives all of them to
  paste in yourself. What you change in the file is taken over here.

**Packing and playing.** Pack (F8) and Play in Arma (F5) are in the middle of the toolbar. The first time for a terrain they open the Build tab,
so you can check the packer, mod folder and start options; the second click builds. Both check the terrain, write the ground
tiles, the WRP and the game files that are out of date, and pack the terrain's folder into its mod; Play in Arma then starts the game
where the 3D camera is.

- **Build panel** (below the scene): the steps with their times, what came of them in plain words, the packer's full log, and the last
  ten builds of the terrain. When something goes wrong, the reason is at the top, with a button that helps where there is one. The last packed file stays when a build
  fails or is cancelled.
- **Build tab** (beside the Inspector): pboProject or HEMTT, the mod to pack into, signing, what happens before packing, and how the
  game starts: on foot or in Eden, time, weather, in a window, with which mods. "Only start" starts it with the last packed file.
- **World file:** a WRP that Terrain Builder or another program wrote is only replaced after a question, and copied to the backups first.
- **Terrain settings** (Terrain menu) write `config.cpp`, `mapinfos.hpp`, `names.hpp`, `$PBOPREFIX$`, the road types and the map
  pictures of a new terrain: its name, the map its light and weather come from, position, date, what lies around it. A file you wrote or
  changed yourself is only read from then on; with a `config.cpp` of your own the window shows what it says, and the only file a build
  adds is a missing `$PBOPREFIX$`.
- **Needs:** the project drive as P:, and pboProject (with a DePbo that opens WRPs, such as 10.13) or HEMTT.

**Export and import** (File menu):

- **Export WRP** (File › Export › WRP…) writes the 8WVR file pboProject packs. A file already there is copied to
  `%LOCALAPPDATA%\DiGii Terrain Studio\backups` first (the five newest are kept, or as many as the settings say). The console lists what may
  cause trouble: models not found, objects outside the terrain, ground without material.
- **Import objects** reads a Terrain Builder object text file into a new layer named after the file, as one undo
  step. Names are looked up in the template libraries, then among the models in use; unknown names are skipped
  and listed. The file does not say whether its heights count from the ground or the sea, so the menu asks.
- **Export objects** writes the same kind of file for the selection or for everything.

Unsaved changes put a `*` in the title. What you change while a save is being written still counts as unsaved. Closing the terrain or the window, or opening another, asks whether to
save them.
The log is also written to `%LOCALAPPDATA%\DiGii Terrain Studio\log.txt`; model sizes are cached in
`%LOCALAPPDATA%\DiGii Terrain Studio\cache` and read again only for P3D files that changed.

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

## Licence

MIT, see [LICENSE](LICENSE). Third-party code is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
Arma 3 is a trademark of Bohemia Interactive a.s.; this project is not affiliated with or endorsed by Bohemia Interactive.

# From Terrain Builder

Open your `.tv4p` with File › Import from Terrain Builder…, or drop it on the window. The Terrain Builder project is only read. Nothing in it is changed.

## What comes along

- the size of the terrain, the height grid and the position on the map
- the heights
- every object layer, with those that are hidden or locked
- the template libraries, in their order
- the ground surfaces, from the exported WRP
- the satellite picture, from the tiles in `data\layers`
- roads and place names, from `roads.shp` and `names.hpp`

If you exported the WRP from Terrain Builder before, objects take their exact position from it. Without the WRP, positions are worked out from the templates. Upright objects are then within 1 cm, leaning ones can be a little further off.

## Save it

File › Save makes a `.dtsproj`, the project of this program. From then on you open that one. The old project stays as it was, so you can go back to it.

## Going back and forth

You don't have to leave Terrain Builder at once.

- **Objects:** File › Export › Objects as a text file, and import that there.
- **Heights:** File › Export › Heights as ASC.
- **Surfaces and satellite picture:** File › Export writes the mask and the picture as images.
- **Libraries:** "Save library" in the Assets panel writes the `.tml` file. Terrain Builder finds its objects by the name of the template, so the program asks first if you renamed one that is in use.

One thing to look out for: "Generate layers" in Terrain Builder writes its own mask over the ground you painted here.

## A WRP without a project

File › Open… takes a WRP too, exported or binarized. It has no layers and no libraries, only the objects. Save it as a project to go on with it.

Please open only terrains you made or may change.

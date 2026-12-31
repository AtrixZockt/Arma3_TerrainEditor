# Prefabs and compositions

A prefab is a group of objects kept under a name: a camp, a farm, a checkpoint. You can use it on every terrain.

![A camp placed from a prefab](../pictures/prefabs.jpg)

## Making one

Select the objects, then Objects › Save as prefab…

## Placing one

Choose **Prefabs** in the Assets panel and drag it into the scene.

- At **Terrain level** each object keeps its height over the ground, so a camp follows the slope.
- At **Sea level** the group stays as it was built. Some look right only this way.
- Hold Ctrl before you let go to see the other one.

## Linked prefabs

What you place stays linked to its prefab. A click selects all of it, and you move, turn, copy and delete it as one. The others of the same prefab show a blue outline. The Hierarchy lists them under **Prefabs**.

To change one, double-click it in the scene, or press **Edit prefab** in the Inspector. The rest of the terrain goes dark, and you pick, move, add and delete its objects as usual. The bar above the scene ends it:

- **Apply to all** (Enter) changes the prefab, and everything placed with it on this terrain follows, except the ones you changed on their own.
- **Only this one** keeps the change in the one you opened. From then on it stays as it is when the prefab changes. **Reset** in the Inspector makes it like the prefab again, and it follows again.
- **Cancel** (Esc) leaves everything as it was.

**Save as a new prefab…** in the Inspector makes a second prefab of what you changed.

If you choose another tool or save while a prefab is open, the change stays in this one only.

On your other terrains the program asks the next time you open them: **Update all** or **Leave them**. The ones you changed on their own stay as they are. To bring in the prefab's changes and keep your own, select one and press **Update** in the Inspector.

**Release** in the Inspector makes ordinary objects of a placed prefab. To place ordinary objects from the start, turn off **Place linked** in the Assets panel. The objects you make a prefab from are not linked to it. Terrains made before version 0.10 have no linked prefabs.

## Compositions from the Eden editor

Objects › Import compositions… lists those of your Arma 3 profiles and of your Workshop subscriptions. Tick what you want and import it. They become prefabs.

Vehicles, weapons, units and invisible objects are left out, and objects whose mod is missing.

Compositions from the Workshop are other people's work. Ask them before you release a terrain with them.

## Mods on the project drive

If a composition needs models of a mod you have installed, the program asks whether to unpack them to the project drive. "Only the needed files" is mostly enough. Files that are there already are never changed. Encrypted files (`.ebo`) cannot be unpacked.

## Sharing

Each prefab is a `.dtsprefab` file. A right-click on it shows the folder. Put files from other people in there.

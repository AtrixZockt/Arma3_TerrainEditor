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

What is placed are ordinary objects. Changing the prefab later does not change them.

## Compositions from the Eden editor

Objects › Import compositions… lists those of your Arma 3 profiles and of your Workshop subscriptions. Tick what you want and import it. They become prefabs.

Vehicles, weapons, units and invisible objects are left out, and objects whose mod is missing.

Compositions from the Workshop are other people's work. Ask them before you release a terrain with them.

## Mods on the project drive

If a composition needs models of a mod you have installed, the program asks whether to unpack them to the project drive. "Only the needed files" is mostly enough. Files that are there already are never changed. Encrypted files (`.ebo`) cannot be unpacked.

## Sharing

Each prefab is a `.dtsprefab` file. A right-click on it shows the folder. Put files from other people in there.

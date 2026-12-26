# Zones

A zone fills an outlined area with objects: a forest, an orchard, a field of stones. You can change it later, and it is filled again. Press <kbd>6</kbd>.

![A forest filled by a zone](../pictures/zones.jpg)

## How it is done

1. Click **Draw zone** above the scene, then corner after corner. Click the first one again or press <kbd>Enter</kbd>.
2. The zone is filled at once, the first time with a pine forest.
3. Change it in the Zone panel. With **Refill as I edit** every change shows at once.

Drag a corner to move it, click an edge to add one, <kbd>Del</kbd> removes the picked one.

## What fills it

A zone has layers of its own, for example trees, then bushes, then stones. Drag models from the Assets panel onto one of them. Each has:

- the models and their shares
- density, also at the edge
- size, and groups that stand together
- rules for slope, roads, buildings, the sea and the distance from the edge
- the object layer it fills

**Uneven edge** hides the straight outline. **Shuffle** tries another arrangement.

## Clearings

**Draw clearing** outlines ground that all zones leave empty.

## What is yours stays

Filling again replaces only what the zone placed. An object you moved by hand stays where you put it. One you deleted comes back, so use a clearing for that. **Release objects** turns all of them into ordinary objects.

## Good to know

- Zones with more than about 20,000 objects wait until you click **Fill again**.
- **Recipes** keep the filling under a name, for every terrain.
- Outlines can come from a [shapefile](shapefiles.md) or the [measuring tool](measuring.md).

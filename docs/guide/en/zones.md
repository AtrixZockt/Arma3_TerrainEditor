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

## The edge of a forest

**Add edge** gives a zone a strip of bushes and low trees along its outline, with the forest behind it. The recipe **Pine forest with edge** has one already. The scene shows the strip in pale green.

- **Width** is how deep the strip is, **Others reach in** how far the forest comes into it.
- **Beside forest** says what happens where another zone with trees touches this one, or where trees stand already: **No edge** lets both forests go on, **Blend** also mixes their trees near the border, **Edge too** grows the strip there as well. For a mix on both sides set both zones to Blend.
- The strip also grows around clearings and, if you like, along roads.

**Uneven edge** hides the straight outline. **Shuffle** tries another arrangement.

## Clearings

**Draw clearing** outlines ground that all zones leave empty.

## What is yours stays

Filling again replaces only what the zone placed. An object you moved by hand stays where you put it. Where you deleted, moved or turned one, nothing grows again, also after **Shuffle** or with another recipe. White crosses mark these places. **Let them grow again**, under **Kept free**, forgets them.

Deleting everything a zone has at once empties it, and no place is kept. **Release objects** turns all of them into ordinary objects.

## Good to know

- Zones with more than about 20,000 objects wait until you click **Fill again**.
- **Recipes** keep the filling under a name, for every terrain.
- Outlines can come from a [shapefile](shapefiles.md) or the [measuring tool](measuring.md).

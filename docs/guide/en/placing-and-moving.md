# Placing and moving

## Placing

Drag a model from the Assets panel into the scene. It stands on the ground, a floor or a roof under the mouse until you let go. Hold Shift to place it freely.

It goes into the layer with the blue pencil in the Hierarchy. Right-click another layer and choose "New objects go here" to change that.

## Selecting

- Click an object. Ctrl + click adds or removes one, Shift + click adds.
- Drag on empty ground to draw a box around several.
- <kbd>Esc</kbd> selects nothing.

More ways are in [Finding and selecting](finding-and-selecting.md).

## Moving, turning, scaling

![A wall that goes on from the end of another](../pictures/placing.jpg)

| Key | Tool | How |
| --- | --- | --- |
| <kbd>2</kbd> | Move | drag an arrow for one direction, or the object itself along the ground |
| <kbd>3</kbd> | Rotate | drag the ring; several objects turn around their middle |
| <kbd>4</kbd> | Scale | drag the cube; Arma scales all sides alike |

You can fly while you drag. A whole drag is one undo step. The Inspector takes exact numbers: type one and press Enter.

## Copying

- Alt while dragging moves a copy.
- <kbd>Ctrl+C</kbd> and <kbd>Ctrl+V</kbd> paste at the mouse, <kbd>Ctrl+D</kbd> duplicates in place, <kbd>Ctrl+X</kbd> cuts.
- <kbd>Del</kbd> deletes.

## Snapping

The switches are in the strip above the scene. They also work in the middle of a drag.

- **Terrain level / Sea level** (<kbd>'</kbd>): objects keep their height over the ground, or over the sea.
- **Surfaces** (<kbd>\\</kbd>): objects also stand on floors, roofs, tables and piers.
- **Ends:** walls, fences and piers join end to end.
- **Slope:** objects lean with the ground.
- **Grid:** objects go to where the lines cross. The arrow beside it sets the distance and the direction of the lines.
- **Move** and **Turn:** the steps, or none.

Ctrl while dragging does the opposite of the steps and the grid. Shift lets go of surfaces and ends.

## On the ground

Buttons in the Inspector put objects on the ground, upright, or along the slope. The same is in the Objects menu.

## Another model in its place

Select objects and press <kbd>Ctrl+H</kbd>. Pick the new model, or several with Ctrl + click, which are then mixed. Position, turn and layer stay. To change every object of a model, right-click it in the Assets panel or in the Hierarchy.

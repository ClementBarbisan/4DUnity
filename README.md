# 4D Space

An interactive simulation of a space with four spatial dimensions, made in Unity. You fly around a 4D
room, throw 4D solids that collide and tumble with 4D physics, and turn ordinary 3D models into 4D
objects. Objects can be animated through the fourth dimension, have 4D colliders and triggers, and make
sounds that are heard from their place in 4D.

![The 4D room](Docs/screenshot.png)

## Getting started

1. Open the project with **Unity 6000.3.13f1** (it uses URP and the Input System package).
2. Open `Assets/FourD/FourDSpace.unity`.
3. Press **Play** and click in the Game view to capture the mouse.

## What you are looking at

You only ever see a 3D *slice* of the 4D room, much as a flat creature would only see a 2D slice of
ours. The fourth axis is called **W**; its two directions are **ana** (+) and **kata** (-).

- **Solid objects** are exact cross-sections. They change shape, appear and vanish as they, or you, move
  along the hidden axis.
- **Ghost outlines** show whole objects flattened into 3D. Orange parts lie towards ana, blue parts
  towards kata, and white parts are in your slice.
- **The gauge on the right** shows how far each object is from you along the hidden axis.
- **Room colour** shows your position along W: blue is -W, orange is +W. Pink grid lines mark steps along
  W, and appear once you turn into the fourth axis.

## Controls

| Input | Action |
| --- | --- |
| Mouse | Look around |
| W A S D | Move |
| Space / Left Ctrl | Up / down |
| Left Shift | Move faster |
| E / Q | Move ana / kata along the hidden axis |
| Arrow keys, or right mouse drag | Turn into the fourth axis |
| C | Turn smoothly back |
| 1 - 5 | Pick tesseract, 5-cell, 16-cell, 24-cell or hypersphere |
| 6 - 9 | Pick one of the converted 3D models |
| Left click | Throw the picked shape |
| M | Cycle how the models are converted to 4D |
| Tab | Ghosts: projection, perspective, off |
| B | Bump into objects, or pass through them |
| K | Show colliders: green is solid, yellow is a trigger |
| G / P / R | Gravity / pause / restart |
| N | Sound on / off |
| H | Hide or show the help |
| Esc | Release the mouse |

Keys go by their position on a US keyboard.

## Turning a 3D model into a 4D object

1. Put the model in a scene that has a `World4D`, such as `FourDSpace`.
2. Right-click it in the Hierarchy and choose **4D > Convert to 4D**, then one of the methods below.
3. Press Play.

| Method | Result | Example |
| --- | --- | --- |
| Extrude | The same model all along W | Cube to tesseract |
| Inflate | Full size in the middle, shrinking to a point at both ends of W | |
| Revolve | The model's +X half swept around the X-W plane | Ball to hypersphere |

This adds a `Model4D` component, where you can also set the thickness along W, the smoothness, the
starting W position, the spin, and whether physics applies. Child objects, skinned meshes, base colours
and base textures are supported.

Tips:

- Models should be closed (watertight), or the ends of an extrusion may not fill in.
- Meshes need **Read/Write** enabled in their import settings. The menu command does this for imported
  models; adding the component by hand does not.
- Slicing runs on the CPU every frame, so prefer models with up to a few thousand triangles.

## Colliders

Converted models collide without any setup, using one convex shape wrapped around them. For more control,
right-click an object and choose **4D > Add 4D Collider**. Where you put the `Collider4D` component decides
what it does:

- **On a converted model, or a child of one**, it replaces the automatic shape. Add several to build a
  compound. Colliders on child objects follow the model's animation.
- **On any other object**, it is an invisible obstacle that follows the object's position and rotation, so it
  can be a wall, a ramp or a moving platform.

| Shape | Use |
| --- | --- |
| Box | A size along each of X, Y, Z and W |
| Hypersphere | A radius, the same in all four directions |
| Hull | The automatic shape: one convex wrap, which fills hollows (models only) |
| Pieces | Several convex wraps that follow hollows and holes (models only) |

Every shape can have its own bounciness and friction. Box and Hypersphere can also be shifted along W and
turned in all six planes.

**Triggers.** Tick **Is Trigger** to detect things without stopping them. *On Enter* and *On Exit* work for
solid colliders too, and can be set in the Inspector or from code:

```csharp
GetComponent<Collider4D>().onEnter.AddListener(body => Debug.Log($"Touched by {body.shape.name}"));
```

Other scripts that change a collider's settings should call `Refresh()` afterwards.

In the sample scene the torus uses Pieces, so small things can pass through its hole, and the star has a trigger
around it that plays a sound. You are solid too: a hypersphere of radius 0.3 around the camera. Press **B** to
pass through objects, or untick **Solid** on the `Player Camera`.

## Animation

**Movement through 4D.** Right-click an object and choose **4D > Add 4D Motion**. The `Motion4D` component
plays keyframes of position (including W), rotation in all six planes, and size. Right-click the component's
title in the Inspector for ready-made motions: drift through W, double rotation, orbit into W, and breathe.
*Face Travel* points the model along its path, even when that leads into the fourth dimension. Animated
objects push others aside but cannot be pushed.

**The model's own animation.** Tick **Animated** on `Model4D` to follow an Animator, skinned mesh, blend
shapes or moving parts live. The menu command ticks it for you when the model has an animator. Movement of
the root object is ignored, so use `Motion4D` to move the model around.

The eel in the sample scene uses both. Thrown shapes also grow in, and objects flash when they collide.

## Sound

Every sound is generated in code, so the project contains no audio files.

- **Place:** volume falls with 4D distance, faster than in 3D because sound has more room to spread. Along the
  hidden axis a sound has no left or right: it comes from everywhere, muffled, and slightly higher towards
  ana or lower towards kata.
- **Collisions:** each shape rings with its own tones, worked out from its geometry.
- **You:** moving or turning along the fourth axis makes a rush of air, and the room's tone rises towards +W.
- **Crossings:** a soft blip marks an object entering or leaving your slice.

To give an object its own sound, right-click it and choose **4D > Add 4D Sound**. The `SoundSource4D` component
plays your audio clip or, if you leave it empty, a hum made from the model's proportions. The overall volume
is on the `4D World` object.

## Known simplifications

- Animated models use at most about 40,000 tetrahedra, and their collision hull updates five times a second.

- Colliders fitted to a model are slightly larger than it. With Pieces, a hole is a little narrower than it
  looks: the sample torus's hole has a radius of 0.36, of which about 0.2 to 0.27 is open.
- Colliders change what an object touches, not its mass or how it balances.
- Very fast objects are not tracked between physics steps. Throws are safe down to walls 0.04 thick.
- Their rotational inertia is averaged into one value, so long thin models tumble too uniformly.
- Collisions between two solids test corners and inscribed hyperspheres. Some edge-to-edge contacts can
  overlap slightly.

## Code

Everything is in `Assets/FourD`.

| File | Purpose |
| --- | --- |
| `Scripts/Math4D.cs` | 4D rotations, and the observer's slice (`View4D`) |
| `Scripts/Shape4D.cs` | Regular solids, split into cells and tetrahedra |
| `Scripts/ModelShape4D.cs` | Builds a 4D solid from a 3D mesh |
| `Scripts/Physics4D.cs` | Rigid bodies, collisions and friction in 4D |
| `Scripts/SliceMesher.cs`, `ModelSlicer.cs` | Cross-sections and ghost outlines |
| `Scripts/World4D.cs` | The room, its bodies and drawing; main settings |
| `Scripts/Player4D.cs` | Camera, controls and on-screen display |
| `Scripts/Model4D.cs` | Component that converts a model, and follows its animation |
| `Scripts/Collider4D.cs` | Component for 4D colliders, triggers and obstacles |
| `Scripts/Motion4D.cs` | Component for keyframe animation through 4D |
| `Scripts/Audio4D.cs` | Makes, places and plays all sounds |
| `Scripts/SoundSource4D.cs` | Component that gives an object a sound |
| `Scripts/AudioLimiter.cs` | Keeps the mix from distorting |
| `Editor/Model4DMenu.cs` | The Hierarchy menu commands |
| `Resources/FourD` | Shaders |
| `Samples` | Meshes, materials and the eel animation used by the scene |

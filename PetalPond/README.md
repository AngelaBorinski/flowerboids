# Petal Pond

**IMDM 327, Assignment 2: Interactive Computation**

Cherry blossom petals floating on a pond. The petals are simulated as a Boids system, and your hand, tracked by a webcam with MediaPipe, changes how the swarm behaves. The water ripples in response too.

- **Wave your hand across the pond.** The petals part around your path and leave an open trail. A wake ripples out behind your hand. After a couple of seconds the petals drift back in until the pond is evenly scattered again.
- **Close your hand into a fist.** The petals bunch together under your palm, and the water dips. A fast fist pulls them in hard. A slow fist drifts them together gently.
- **Open your hand.** The bunch scatters outward and a splash ring spreads across the water. A fast flash of the hand bursts the petals far. A slow open lets them relax.
- **Do nothing.** The petals slowly spread back out to an even scatter, rocking on a gentle swell.

> Add your 15-second demo video here (drag the .mp4 into the README editor on GitHub, or paste a YouTube link).

---

## Requirements

- **Unity 6000.3.0f1**, the same version as the IMDM 327 course project. Other Unity 6000.3.x versions should also work.
- **Windows.** The bundled MediaPipe plugin library (`mediapipe_c.dll`) is the Windows build from the course repository.
- **A webcam.** If no hand is visible, the mouse stands in for it.

## Opening the project

1. In Unity Hub, click **Add → Add project from disk** and choose this folder.
2. Open it. The first import takes a few minutes.
3. The **Petal Pond** scene builds itself automatically the first time the project opens. This creates `Assets/PetalPond/PetalPond.unity` along with its materials and textures.
   - If the scene doesn't appear, use the menu **Petal Pond → Open Scene**.
   - To reset everything to the defaults, use **Petal Pond → Rebuild Scene**.
4. Press **Play**. The webcam preview appears in the top-left corner. Show one hand, palm toward the camera.

### Calibrating the fist (about 30 seconds)

People's hands and webcams differ, so check this once:

1. In Play mode, look at **Raw ratio** in the panel at the bottom left.
2. Make a fist and note the number. Then spread your hand wide and note that number.
3. Select the **MediaPipe** object. On **Hand Gesture Input**, set **Closed Ratio** to your fist number and **Open Ratio** to your open-hand number.

**Openness** in the panel should now go from 0 (fist) to 1 (open).

### Controls

| Input | Effect |
| --- | --- |
| Hand: wave across the pond | Leaves a wake trail through the petals and ripples the water |
| Hand: close into a fist | Gathers the petals under the palm; the water dips |
| Hand: open | Scatters the petals; the water splashes |
| Mouse (when no hand is visible) | Moves the "hand" |
| Hold left mouse button | Closes the "fist" slowly |
| Shift + hold or release the mouse button | Closes or opens fast |
| **R** | Scatters the petals evenly again |
| **H** | Hides or shows the info panel |

---

## Gesture → Boids parameters → behavior

| Gesture (how it's measured) | System parameters it changes | Resulting behavior |
| --- | --- | --- |
| **Hand speed and path.** Palm position each frame, projected onto the water. | Above 1.5 units/s, the palm drops **wake points** along its path. Each one repels petals for 2.6 s, with strength scaled by hand speed. The palm also **sweeps** nearby petals along. The water gets a **trough** dragged along the path. | Petals part around the path and leave an open trail with a V-shaped ripple wake. As the wake points fade, the spread and gap-filling forces close the trail. |
| **Closing speed.** How fast the openness (fingertip-to-wrist distance ÷ palm length) drops. | A **gather pull** toward the palm with strength = gain × closing speed². While the fist is held, **separation drops to 20%** and **cohesion rises 5×** near the hand. The water **dips** under the palm. | The petals bunch into a tight raft under the fist. A fast fist snaps them in; a slow one drifts them together. |
| **Opening speed.** How fast the openness rises. | A **scatter push** away from the palm with strength = gain × opening speed². Separation and cohesion return to normal. The water gets a **splash** proportional to speed². | A fast flash of the hand blows the raft apart, leaving an empty hole. A slow open lets the raft relax outward. |
| **No hand / idle** | Default weights: strong spread (separation), light alignment, almost no cohesion, plus a **long-range gap-filling** drift from crowded areas toward empty ones. | The pond gradually returns to an evenly scattered rest state, drifting on a slow current. |

The hand never switches behaviors on or off. It continuously changes the forces and rule weights inside the Boids update, and the strength of every effect scales with how fast the hand moves.

---

## How it works

The project is in `Assets/PetalPond/Scripts`.

| File | What it does |
| --- | --- |
| `PetalBoids.cs` | The Boids system, with about 2,900 petals. Each frame, every petal applies Reynolds' three rules to its neighbors, found through a spatial grid: **separation** (a soft spread pressure that keeps petals evenly spaced), **alignment** and **cohesion**. On top of those it adds: a gap-filling drift based on a blurred density map, a noise-based water current, the slope of the ripples (so waves push petals), pond walls, and the hand forces above. Petals are drawn with GPU instancing (`Graphics.RenderMeshInstanced`). Each one takes the water height and slope under it, tilts with the surface, rocks on the waves and spins slowly, so it floats instead of sitting flat. |
| `WaterSurface.cs` | A height-field ripple simulation on the CPU (the classic two-buffer wave equation, with absorbing edges) plus a gentle swell. It displaces a grid mesh each frame. Because the heights live in C#, the petals can ride the waves. The hand pushes the water down along its wake, dips it under a fist and splashes it on an open. |
| `HandGestureInput.cs` | Reads the MediaPipe hand landmarks and turns them into palm position and velocity on the water, openness (0–1), and open/close speed. Falls back to the mouse when no hand is visible. |
| `PetalMeshBuilder.cs` | Generates a cherry petal mesh: narrow base, notched tip, cupped edges. |
| `PondMaterials.cs` | Generates the petal texture (cream base, pink tip, faint veins) and the pond-bed texture (silt, moss, pebbles), plus fallback materials. |
| `HandRing.cs`, `PondHud.cs` | The ring on the water that shows the hand's position and openness, and the info panel. |
| `Shaders/PondWater.shader` | URP water: see-through body color, sky reflection that strengthens at grazing angles (Fresnel), sun glint, faint petal shadows on the surface, and a pale tint on freshly disturbed water. |
| `Editor/PetalPondSetup.cs` | Builds the scene, materials and textures. |
| `Scripts/MediaPipe/MediaPipeInput.cs` | From the IMDM 327 course project: feeds the webcam into MediaPipe's holistic tracking graph. |

The petals cast real-time shadows onto the pond bed 0.55 units below the surface. That offset shadow is the main visual cue that they are floating on top of the water.

### Useful settings

These are on the objects in the scene, so you can tune them in Play mode:

- **Petals:**
  - `Petal Count`
  - `Spread Radius` / `Spread Strength`: how even the rest state is
  - `Fill Strength`: how quickly trails and holes refill
  - `Wake Lifetime`: how long a trail stays open
  - `Gather Gain` / `Scatter Gain`
  - `Speed Exponent`: 2 means the effect grows with speed
- **Water:**
  - `Wake Depth`, `Fist Dip`, `Splash Height`
  - `Damping`: how long ripples last
  - `Idle Drops Per Second`
- **MediaPipe:**
  - `Mirror X`: turn this off if the ring moves opposite to your hand
  - `Mouse Fallback`: turn this off while recording if the mouse interferes
  - The smoothing sliders
- **Water material** (`Materials/Water.mat`): colors, clarity, reflection, glint.

## Troubleshooting

- **"No webcam" or a black preview.** Close other apps that use the camera (Zoom, Teams, the browser). If you have more than one camera, change **Camera Index** on **MediaPipe Input**.
- **Pink materials.** URP isn't active. Check **Edit → Project Settings → Graphics** and choose the URP asset in `Assets/Settings/Project Configuration`. Then run **Petal Pond → Rebuild Scene**.
- **The ring moves the opposite way to your hand.** Toggle **Mirror X** on both **MediaPipe Input** and **Hand Gesture Input**.
- **Low frame rate.** Lower **Petal Count** to about 1,800 or the water **Resolution** to about 140.
- **The fist doesn't register.** Recalibrate **Closed Ratio** and **Open Ratio** (see above). Keep your palm facing the camera.

## Why no Asset Store assets

The petals had to be individual Boids agents that C# steers one by one, and they had to ride the water's ripples. That rules out the candidate assets:

- **Petal Particles – Cherry Petals** (BG Studio) is a particle-system asset made for Unity 2017.1, last updated in 2019. Its particles are driven by an emitter, not by Boids code, and its older materials would need converting for URP.
- **WebGPU Interactive Water** and **One Click Add Water** are URP water shaders. The interactive one is listed for Unity 6000.3.9 and is 107 MB. Shader-based water computes its waves on the GPU, so the C# petal simulation can't read the water height under each petal. Without that, the petals would look pasted on top.
- **Japanese Garden Pack** is trees and garden scenery for a wider scene, not petals on water.

So the petals, water and pond bed are generated in code. The project has no external dependencies besides MediaPipe, and it opens ready to run.

## Credits and references

- Craig Reynolds, "Boids", https://www.red3d.com/cwr/boids/
- The *hanaikada* (花筏, "flower raft") motif: cherry blossom petals gathering into drifting rafts on water.
- MediaPipe Unity Plugin by homuler (MIT License), https://github.com/homuler/MediaPipeUnityPlugin
- `MediaPipeInput.cs`, `MediaPipeBodyTracker.cs` and the MediaPipe setup are from the IMDM 327 course materials by Dr. Myungin Lee (MIT License), https://github.com/MyunginLee/IMDM327-2026F

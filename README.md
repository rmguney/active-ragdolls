<div align="center">

# Active Ragdolls

**Humanoids that follow their animation through physics: they lean, stumble, trip, fall and get back up.**

[![Unity 2022.3 LTS](https://img.shields.io/badge/Unity-2022.3_LTS-000?logo=unity)](ProjectSettings/ProjectVersion.txt)
[![Unity 6](https://img.shields.io/badge/package-Unity_6_ready-000?logo=unity)](Packages/com.rmguney.activeragdoll/README.md)
[![Package 0.3.0](https://img.shields.io/badge/com.rmguney.activeragdoll-0.3.0-2f6fde)](Packages/com.rmguney.activeragdoll/CHANGELOG.md)
[![License: MIT](https://img.shields.io/badge/license-MIT-2f6fde)](LICENSE)

<img src=".github/readme/demo-hits.gif" width="49%" alt="A hit reaction, then the sweeper trips the mannequin and it gets back up"> <img src=".github/readme/demo-run.gif" width="49%" alt="Running, a running jump and running up the stairs">

</div>

Refactored version. The original lives on the [`legacy`](https://github.com/rmguney/active-ragdolls/tree/legacy) branch; its README is [below](#original-readme).

## What's new

- **Package:** the old `PhysicAnimator` script is now [`com.rmguney.activeragdoll`](Packages/com.rmguney.activeragdoll/README.md): mass-independent joint muscles, a capped pull from the animated hips, and a builder that fits colliders to the mesh.
- **Reactions:** directional hit reactions, tripping when the legs are swept, and animated get-ups from the back and the front.
- **Feet:** foot IK keeps the feet on stairs and slopes.
- **Tests:** play mode tests in the package and for the scene.
- **Project:** one playground scene with a mannequin replaces the twelve course scenes. The performance numbers below were measured on the course version and have not been redone.

## Quick start

Open with **Unity 2022.3.62f3** (Built-in RP), load `Assets/Scenes/Playground.unity` and press Play.

| Input | Action | Input | Action |
| :-- | :-- | :-- | :-- |
| WASD | Move | Left mouse | Throw a ball |
| Shift / Ctrl | Sprint / walk | P / T | Push / stagger |
| Space | Jump | F / G | Fall / get up |
| Right mouse, wheel | Orbit, zoom | N / R | Spawn mannequins / respawn |
| Tab | Slow motion | H | Hide the panel |

Try the ramp and deck ahead, the stairs, the pendulum (left), the ankle-height sweeper (right), and the crates, balls and mannequins behind.

## Credits and license

Code: [MIT](LICENSE). Mannequin model, idle, face-down get-up and hit reactions: [Mixamo](https://www.mixamo.com) (Adobe's terms). Locomotion, jump and face-up get-up: Quaternius' [Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html) (CC0).

<br>

---

<a id="original-readme"></a>

<sub>Original README of the course version, as it was.</sub>

# Active Ragdolls in Unity

An implementation of active ragdolls in Unity, blending physics and animation for responsive character behavior. Developed as a term project for the CMPE585 class, dated 17 Apr 2024.

The project compiles cleanly; the scenes below are the ones used for the course report. Play mode has not been re-tested since the project was archived.

---

## Getting Started

- **Unity version:** 2021.3.35f1 (see `ProjectSettings/ProjectVersion.txt`). Open the project with exactly this version through Unity Hub. Opening it in a newer editor (for example Unity 6) upgrades the project files and some physics APIs used by the scripts (`Rigidbody.drag`, `angularDrag`, `velocity`) are renamed there.
- **Render pipeline:** Built-in.
- **Start scene:** `Assets/Scenes/2.0.0 Mannequin Demo.unity` (scene 0 in Build Settings). Open it and press Play.

### Controls

| Input | Action | Where |
| :-- | :-- | :-- |
| WASD / arrow keys | Move | all player scenes |
| Left Shift (hold) | Sprint | cat ragdoll scenes (`PlayerController`) |
| Space | Jump (cat: only when standing on a collider tagged `Ground`) | all player scenes |
| Left mouse button | Spawn a batch around the `Spawner` object: cats in 1.x scenes, active-ragdoll mannequins in 2.0.0 | 1.0.0, 1.1.0, 1.2.1 (500 per click); 1.2.0, 1.3.0, 2.0.0 (10 per click) |

The `2.1.x` performance scenes have no player; their `TimedSpawner` spawns prefabs automatically on Play and logs the FPS at each spawn to the Console.

### Scene Map

Scenes live in `Assets/Scenes`. The version prefix is the order they were built in.

| Scene | What it shows |
| :-- | :-- |
| 1.0.0 Cat Spawner | Animated LittleCat model, mass-spawned with the mouse (stress test) |
| 1.1.0 Cat Spawner Tweaked | Same as 1.0.0 with a few values changed |
| 1.2.0 Cat Ragdoll CopyMotion | Cat ragdoll whose joints copy the animated cat (`CopyMotion`), driven by `PlayerController` |
| 1.2.1 Cat Ragdoll Rig Only | Hand-rigged cat ragdoll (colliders, rigidbodies, joints) without animation copying |
| 1.2.2 Cat Ragdoll Timed Spawner | Cat ragdoll with `CopyMotion` and `PlayerController`; `TimedSpawner` clones a cat from the scene every 0.05 s (no click spawner) |
| 1.3.0 Cat Ragdoll Isometric | Cat ragdoll with `CopyMotion` and `PlayerController`, an isometric follow camera (`IsometricCamera`) and obstacle cubes |
| 2.0.0 Mannequin Demo | **Main demo.** Mannequin (`Ch36_nonPBR`) as an active ragdoll (`PhysicAnimator`) following an animated target (`MannequinController`) |
| 2.1.0 Perf Active Ragdoll | Performance test 1: active ragdolls (`Prefabs/Player`) |
| 2.1.1 Perf Active Ragdoll No Anim | Performance test 2: active ragdolls without animation (`Prefabs/WithoutAnim`) |
| 2.1.2 Perf Passive Ragdoll | Performance test 3: passive ragdolls (`Prefabs/Passive`) |
| 2.1.3 Perf Animated Model | Performance test 4: animated model without ragdoll physics (`Prefabs/Trad`) |
| 2.1.4 Perf Plain Mesh | Performance test 5: plain mesh, the baseline (`Prefabs/NoAnim`) |

Note: the report below uses 100 spawns at 0.5 s for every test. Scenes 2.1.1 to 2.1.4 are set up that way; 2.1.0 is currently set to 10 spawns at 2 s.

---

## Scripts

Located in `Assets/Scripts` (assembly `PhysicAnimator`):

- **PhysicAnimator.cs**
  Drives the mannequin ragdoll: every physics step it sets each `ConfigurableJoint`'s target rotation to the matching bone of a hidden animated model. Exposes joint spring strength/damper, a "limp" mode and hip locking.

- **ConfigurableJointExtensions.cs**
  Helper that converts a desired local rotation into a `ConfigurableJoint` target rotation (accounts for the joint's axis and starting rotation).

- **CopyMotion.cs**
  Simpler per-limb version used on the cat ragdoll: copies the target limb's rotation into its joint's target rotation.

- **PlayerController.cs**
  Rigidbody-based movement for the cat ragdoll (move, sprint, jump with a ground raycast).

- **MannequinController.cs**
  `CharacterController`-based movement for the mannequin's animated target; sets the Animator's `isRunning` flag.

- **Spawner.cs**
  Spawns a batch of prefabs around itself on left click.

- **TimedSpawner.cs**
  Spawns a prefab at a fixed interval up to a total count and logs FPS per spawn (used by the performance tests).

- **IsometricCamera.cs**
  Smooth isometric follow camera.

---

## Course Report

### Introduction

Active ragdolls combine the reactive power of physics with controlled animation, producing characters that feel dynamic yet purposeful. This hybrid technique enhances immersion and is increasingly common in modern gameplay scenarios.

### What is an Active Ragdoll?

An **active ragdoll** uses rigidbody physics while following keyframe animations. This enables both physically reactive behavior and intentional movement, yielding smoother and more lifelike transitions during interaction.

### Implementation Challenges

- **Animation-Physics Balance**: Overanimation = stiff. Overphysics = floppy. Precision tuning is critical.
- **Performance**: Requires optimized physics and collision usage.
- **State Transitions**: Smooth switches between animated and ragdoll states via IK and interpolation.
- **Stability**: Feedback systems (e.g., PD controllers) maintain posture after impacts.

### Implementation & Parameters

Each limb was manually rigged (Figure 1), and components were added to support simulation (Figure 2):

![image](.github/readme/image.png)  
Figure 1: Rigged limbs with their custom colliders

![image](.github/readme/image-1.png)  
Figure 2: Added components on spine part

Each limb was assigned a proportionate mass using Rigidbodies (Figure 3), and colliders were configured to match limb shapes (Figure 4):

![image](.github/readme/image-2.png)  
Figure 3: Rigidbody controlling mass

![image](.github/readme/image-3.png)  
Figure 4: Capsule collider of a limb

Joint settings (Figure 5) were essential. Spring values and motion constraints maintained the body's cohesion. Low spring values = floppy (Figure 6). High = stiff.

![image](.github/readme/image-4.png)  
Figure 5: Configurable joint of a limb

![image](.github/readme/gif-1.gif)  
Figure 6: Low spring values causing ragdoll-like collapse

Animation was introduced by syncing the ragdoll with a static animation model using a script (Figures 7 and 8):

![image](.github/readme/gif-2.gif)  
Figure 7: Jiggle physics on an unanimated mesh next to our animation target

![image](.github/readme/gif-3.gif)  
Figure 8: Physics mesh copying animation from the target and blending both

To better showcase limb behavior, the model was replaced with a mannequin. A side-by-side comparison was created with and without active ragdoll physics (Figure 9):

![image](.github/readme/gif-4.gif)  
Figure 9: Active ragdoll passing limbo; static model fails and falls

### Performance Tests & Conclusions

A new test scene was built (Figure 10) to measure performance under 5 configurations, with identical conditions (spawn interval: 0.5s, total: 100). Metrics: memory usage, FPS, CPU load.

![image](.github/readme/gif-5.gif)  
Figure 10: Performance test platform

#### Test 1: Active Ragdolls
![image](.github/readme/image-5.png)  
Figure 11: Performance graph of active ragdolls

#### Test 2: Active Ragdolls Without Animations
![image](.github/readme/image-6.png)  
Figure 12: Performance graph of active ragdolls without animations

#### Test 3: Passive Ragdolls
![image](.github/readme/image-7.png)  
Figure 13: Performance graph of passive ragdolls

#### Test 4: Animated Model Without Ragdoll Physics
![image](.github/readme/image-8.png)  
Figure 14: Performance graph of animated model without ragdoll physics

#### Test 5: Plain Mesh
![image](.github/readme/image-9.png)  
Figure 15: Performance graph of plain mesh

#### Performance Summary

Percentages are relative to Test 5 (plain mesh).

| Test | Memory (GB) | FPS | Memory vs. Baseline (%) | FPS vs. Baseline (%) |
| :--: | :---------: | :-: | :---------------------: | :------------------: |
| 1 | 1.63 | 100 | +167.21% | -96.67% |
| 2 | 1.25 | 500 | +104.92% | -83.33% |
| 3 | 1.54 | 250 | +152.46% | -91.67% |
| 4 | 0.63 | 800 | +3.28% | -73.33% |
| 5 | 0.61 | 3000 | 0.00% | 0.00% |

Figure 16: Summary Table

#### Evaluation

Test 1 consumed the most resources due to full animation + physics blending. Test 5 (plain mesh) was the baseline. Surprisingly, passive ragdolls (Test 3) were heavier than active ragdolls without animations (Test 2), likely due to higher collision calculations.

![image](.github/readme/image-10.png)  
Figure 17: Performance comparison graphs

# Active Ragdolls in Unity

An implementation of active ragdolls in Unity, blending physics and animation for responsive character behavior. Developed as part of the CMPE585 class.

---

## Technical Overview of Scripts

Located in `Assets/Scripts`:

- **PhysicAnimator.cs**  
  Blends animation and physics by synchronizing rigidbody transforms with a target animated model, applying forces or setting joint targets.

- **CopyMotion.cs**  
  Copies poses from the animated model to the ragdoll, ensuring physics-driven tracking.

- **ConfigurableJointExtensions.cs**  
  Utility functions for `ConfigurableJoint`—simplifies drive/limit setup for stability and control.

- **PlayerController.cs / PlayerController1.cs / PlayerController2.cs**  
  Handle input, movement, animation-ragdoll switching, and interaction response.

- **Spawner.cs / Spawner2.cs / Spawner3.cs**  
  Spawn multiple character instances for testing; control interval, position, prefab type.

- **IsometricCamera.cs / ThirdPersonCamera.cs**  
  Camera control scripts for different viewpoints.

- **PhysicAnimator.asmdef**  
  Assembly definition for better organization and faster compilation.

---

## Introduction

Active ragdolls combine the reactive power of physics with controlled animation, producing characters that feel dynamic yet purposeful. This hybrid technique enhances immersion and is increasingly common in modern gameplay scenarios.

---

## What is an Active Ragdoll?

An **active ragdoll** uses rigidbody physics while following keyframe animations. This enables both physically reactive behavior and intentional movement, yielding smoother and more lifelike transitions during interaction.

---

## Implementation Challenges

- **Animation-Physics Balance**: Overanimation = stiff. Overphysics = floppy. Precision tuning is critical.
- **Performance**: Requires optimized physics and collision usage.
- **State Transitions**: Smooth switches between animated and ragdoll states via IK and interpolation.
- **Stability**: Feedback systems (e.g., PD controllers) maintain posture after impacts.

---

## 🛠️ Implementation & Parameters

Each limb was manually rigged (Figure 1), and components were added to support simulation (Figure 2):

![image](ReadmeAssets/image.png)  
Figure 1: Rigged limbs with their custom colliders

![image](ReadmeAssets/image-1.png)  
Figure 2: Added components on spine part

Each limb was assigned a proportionate mass using Rigidbodies (Figure 3), and colliders were configured to match limb shapes (Figure 4):

![image](ReadmeAssets/image-2.png)  
Figure 3: Rigidbody controlling mass

![image](ReadmeAssets/image-3.png)  
Figure 4: Capsule collider of a limb

Joint settings (Figure 5) were essential. Spring values and motion constraints maintained the body's cohesion. Low spring values = floppy (Figure 6). High = stiff.

![image](ReadmeAssets/image-5.png)  
Figure 5: Configurable joint of a limb

![image](ReadmeAssets/gif-1.gif)  
Figure 6: Low spring values causing ragdoll-like collapse

Animation was introduced by syncing the ragdoll with a static animation model using a script (Figures 7 and 8):

![image](ReadmeAssets/gif-2.gif)  
Figure 7: Jiggle physics on an unanimated mesh next to our animation target

![image](ReadmeAssets/gif-3.gif)  
Figure 8: Physics mesh copying animation from the target and blending both

To better showcase limb behavior, the model was replaced with a mannequin. A side-by-side comparison was created with and without active ragdoll physics (Figure 9):

![image](ReadmeAssets/gif-4.gif)  
Figure 9: Active ragdoll passing limbo; static model fails and falls

---

## Performance Tests & Conclusions

A new test scene was built (Figure 10) to measure performance under 5 configurations, with identical conditions (spawn interval: 0.5s, total: 100). Metrics: memory usage, FPS, CPU load.

![image](ReadmeAssets/gif-5.gif)  
Figure 10: Performance test platform

### 4.1 Active Ragdolls  
![image](ReadmeAssets/image-5.png)  
Figure 11: Performance graph of active ragdolls

### 4.2 Active Ragdolls Without Animations  
![image](ReadmeAssets/image-6.png)  
Figure 12: Performance graph of active ragdolls without animations

### 4.3 Passive Ragdolls  
![image](ReadmeAssets/image-7.png)  
Figure 13: Performance graph of passive ragdolls

### 4.4 Animated Model Without Ragdoll Physics  
![image](ReadmeAssets/image-8.png)  
Figure 14: Performance graph of animated model without ragdoll physics

### 4.5 Plain Mesh  
![image](ReadmeAssets/image-9.png)  
Figure 15: Performance graph of plain mesh

---

### Performance Summary

| Test | Memory (GB) | FPS | Memory Usage (%) | FPS Increase (%) |
| :--: | :---------: | :-: | :---------------: | :---------------: |
| 1 | 1.63 | 100 | 167.21% | -96.67% |
| 2 | 1.25 | 500 | 104.92% | -83.33% |
| 3 | 1.54 | 250 | 152.46% | -91.67% |
| 4 | 0.63 | 800 | 3.28% | -73.33% |
| 5 | 0.61 | 3000 | 0.00% | 0.00% |

Figure 16: Summary Table

---

### Evaluation

Test 1 consumed the most resources due to full animation + physics blending. Test 5 (plain mesh) was the baseline. Surprisingly, passive ragdolls (Test 3) were heavier than active ragdolls without animations (Test 2), likely due to higher collision calculations.

![image](ReadmeAssets/image-10.png)  
Figure 16: Performance comparison graphs

---

## Technical Overview

- **PhysicAnimator.cs**  
  Blends animation and physics by synchronizing rigidbody transforms with a target animated model, applying forces or setting joint targets.

- **CopyMotion.cs**  
  Copies poses from the animated model to the ragdoll, ensuring physics-driven tracking.

- **ConfigurableJointExtensions.cs**  
  Utility functions for `ConfigurableJoint`—simplifies drive/limit setup for stability and control.

- **PlayerController.cs / PlayerController1.cs / PlayerController2.cs**  
  Handle input, movement, animation-ragdoll switching, and interaction response.

- **Spawner.cs / Spawner2.cs / Spawner3.cs**  
  Spawn multiple character instances for testing; control interval, position, prefab type.

- **IsometricCamera.cs / ThirdPersonCamera.cs**  
  Camera control scripts for different viewpoints.

- **PhysicAnimator.asmdef**  
  Assembly definition for better organization and faster compilation.

---

## Introduction

Active ragdolls combine the reactive power of physics with controlled animation, producing characters that feel dynamic yet purposeful. This hybrid technique enhances immersion and is increasingly common in modern gameplay scenarios.

---

## What is an Active Ragdoll?

An **active ragdoll** uses rigidbody physics while following keyframe animations. This enables both physically reactive behavior and intentional movement, yielding smoother and more lifelike transitions during interaction.

---

## Implementation Challenges

- **Animation-Physics Balance**: Overanimation = stiff. Overphysics = floppy. Precision tuning is critical.
- **Performance**: Requires optimized physics and collision usage.
- **State Transitions**: Smooth switches between animated and ragdoll states via IK and interpolation.
- **Stability**: Feedback systems (e.g., PD controllers) maintain posture after impacts.

---

## Implementation & Parameters

Each limb was manually rigged (Figure 1), and components were added to support simulation (Figure 2):

![image](ReadmeAssets/image.png)  
Figure 1: Rigged limbs with their custom colliders

![image](ReadmeAssets/image-1.png)  
Figure 2: Added components on spine part

Each limb was assigned a proportionate mass using Rigidbodies (Figure 3), and colliders were configured to match limb shapes (Figure 4):

![image](ReadmeAssets/image-2.png)  
Figure 3: Rigidbody controlling mass

![image](ReadmeAssets/image-3.png)  
Figure 4: Capsule collider of a limb

Joint settings (Figure 5) were essential. Spring values and motion constraints maintained the body's cohesion. Low spring values = floppy (Figure 6). High = stiff.

![image](ReadmeAssets/image-5.png)  
Figure 5: Configurable joint of a limb

![image](gif-1.gif)  
Figure 6: Low spring values causing ragdoll-like collapse

Animation was introduced by syncing the ragdoll with a static animation model using a script (Figures 7 and 8):

![image](gif-2.gif)  
Figure 7: Jiggle physics on an unanimated mesh next to our animation target

![image](gif-3.gif)  
Figure 8: Physics mesh copying animation from the target and blending both

To better showcase limb behavior, the model was replaced with a mannequin. A side-by-side comparison was created with and without active ragdoll physics (Figure 9):

![image](gif-4.gif)  
Figure 9: Active ragdoll passing limbo; static model fails and falls

---

## Performance Tests & Conclusions

A new test scene was built (Figure 10) to measure performance under 5 configurations, with identical conditions (spawn interval: 0.5s, total: 100). Metrics: memory usage, FPS, CPU load.

![image](gif-5.gif)  
Figure 10: Performance test platform

### Active Ragdolls
![image](ReadmeAssets/image-5.png)  
Figure 11: Performance graph of active ragdolls

### Stiff Ragdolls Without Animations
![image](ReadmeAssets/image-6.png)  
Figure 12: Performance graph of stiff ragdolls without animations

### Passive Ragdolls
![image](ReadmeAssets/image-7.png)  
Figure 13: Performance graph of passive ragdolls

### Animated Model Without Ragdoll Physics
![image](ReadmeAssets/image-8.png)  
Figure 14: Performance graph of animated model without ragdoll physics

### Plain Mesh
![image](ReadmeAssets/image-9.png)  
Figure 15: Performance graph of plain mesh

---

### Performance Summary

| Test | Memory (GB) | FPS | Memory Usage (%) | FPS Increase (%) |
| :--: | :---------: | :-: | :---------------: | :---------------: |
| 1 | 1.63 | 100 | 167.21% | -96.67% |
| 2 | 1.25 | 500 | 104.92% | -83.33% |
| 3 | 1.54 | 250 | 152.46% | -91.67% |
| 4 | 0.63 | 800 | 3.28% | -73.33% |
| 5 | 0.61 | 3000 | 0.00% | 0.00% |

Figure 16: Summary Table

---

### Evaluation

Test 1 consumed the most resources due to full animation + physics blending. Test 5 (plain mesh) was the baseline. Surprisingly, passive ragdolls (Test 3) were heavier than active ragdolls without animations (Test 2), likely due to higher collision calculations.

![image](ReadmeAssets/image-10.png)  
Figure 16: Performance comparison graphs

# Active Ragdolls (Unity package)

Animation-driven physics for humanoid characters. The animation decides where the character goes and what pose it is in. Physics decides how the body carries its weight and how it reacts to hits, slopes, obstacles and falls.

The design follows the common animation-driven approaches (Unreal's Physical Animation component, PuppetMaster, the physical animation in Star Wars Jedi: Fallen Order): joint motors in local space for the pose, and a single world-space constraint from the animated hips for position and balance.

- **Muscles (joint space).** Each `ConfigurableJoint` has a slerp drive towards the animated local rotation, with the animated joint velocity fed forward.
  - The drives are acceleration-based: gains are a frequency (Hz) and a damping ratio, so one profile behaves the same on a 35 kg or a 140 kg character.
  - Each body group has its own stiffness and damping. By default the legs are stiff, while the spine, head and arms are softer and under-damped, so the upper body bends, sways and settles after stops, landings and hits.
  - Every muscle also holds up the weight of the parts it moves (joint-space gravity compensation), so soft muscles spring back instead of sagging. It scales with muscle strength, so a limp body still drops.
  - Each joint is scaled by the inertia of the limb chain it moves, so the hips are as responsive as the wrists.
  - Stance legs (foot on the ground) are driven as if they carried the whole body, so they hold its weight instead of buckling.
  - Light parts (hands, feet) get a minimum inertia, so contact friction cannot twist them around.
- **Pins (world space).** The hips are pulled towards the animated hips by a stable-PD acceleration (Tan, Liu and Turk 2011), capped in g. The force moves the whole body, like a constraint from the animation; part of it (`hipsPinSpread`) is applied to every body by mass, so following the animation does not whip the trunk about the hips. Other groups can be pinned too, but are not by default, so limbs and trunk move freely.
  - Gravity always acts; the pin only corrects the error, so a hit or a missing support wins once it beats the cap.
  - The pin only carries the whole body while a leg supports it: a grounded foot near where the animation plants it, unless the animated character is in the air. Sweep or kick the feet away and the body is left to gravity, so it trips.
  - Hits to the legs and feet that change the body's speed by more than `tripSpeed` trip it: it goes limp and falls the way the legs were swept. A body left without support for `maxUnsupportedTime` falls too.
  - `hipsGravityCompensation` lets the hips pin hold the body's weight up in advance, for characters whose legs are too short to carry it.
  - A rotation-only joint drive from a kinematic anchor keeps the trunk upright with the whole body's inertia (core balance). PhysX integrates joint drives implicitly, so this stays stable at any gain.
- **Behaviour.**
  - Hits unpin the hit part and, with falloff, its neighbours; they regain strength over time. Large hits stagger or knock the character down.
  - While staggering, the animated character steps after the body (`staggerFollowRate`) instead of pulling it back, and an optional hit-reaction state is played for the side the hit came from.
  - Losing the animated pose horizontally, or tilting too far for a short while, counts as losing balance.
  - Fallen characters go nearly limp under gravity, settle, and get up again.
- **Visual mapping.** The visible skeleton is posed after interpolation: simulated bones from their bodies, every other bone (neck, clavicles, upper chest, fingers, toes) from the animation. `MappingWeight` blends it back to pure animation.
- **Ragdoll Builder.** One step from a Humanoid character to an active ragdoll, like a physics asset generator:
  - Colliders are fitted to the skinned mesh: capsules along the limbs, a sphere for the head, trunk boxes from one spine bone to the next, and level feet that end at the ball of the foot.
  - Masses come from Winter's anthropometric table (human proportions), with connected bodies kept within a safe mass ratio. `massFromVolume` uses the collider volumes instead, for bodies far from human proportions.
  - Hand or foot bones without any skin get no body; the limb above them ends the chain and stands on the ground.
  - 1 to 3 trunk bodies, hands optional, as a flat set of rigidbodies.
  - Anatomical joint frames and limits; knees and elbows bend one way unless the rig needs both.
  - Without readable mesh data, colliders are sized from human proportions too.

Unity 2022.3 or newer (`JointDrive.useAcceleration`; Unity 6 code paths compile and the package tests pass there). It has no rendering code, so it works with any render pipeline; it is tested with Built-in.

## Install

Package Manager → **Add package from git URL**:

```
https://github.com/rmguney/active-ragdolls.git?path=Packages/com.rmguney.activeragdoll
```

## Quick start

1. Put a character with a **Humanoid** avatar (model import: Rig → Animation Type: Humanoid) in a scene, with an Animator Controller.
2. Select it and use **GameObject > Active Ragdolls > Build Active Ragdoll**, or **Tools > Active Ragdolls > Ragdoll Builder** for options (total mass, trunk bodies, hands, joint limits, one-way hinges, mesh fitting, masses from volume, mass ratio, thickness, profile).
3. You get:
   ```
   <Character> (Active Ragdoll)   ActiveRagdoll
   ├─ <Character>                 the original: the animated target (renderers hidden at runtime)
   ├─ Visual                      a stripped copy: the visible skeleton, posed from the bodies
   └─ Ragdoll                     rigidbodies, colliders and ConfigurableJoints (a flat set)
   ```
4. Move the original (the target) with your own controller, such as a `CharacterController` or AI.
   - Move it in `FixedUpdate`, so the pose and the bodies stay in step. The demo project's `MannequinController` shows how.
   - Read `ActiveRagdoll.CanMove` to pause input while the character is down.
   - Call `AddVelocity` when the target jumps, so the body flies the same arc, and `TeleportToTarget` after moving it somewhere at once.

Hand-made ragdolls work too, including ones where the rigidbodies are the visible bones. Add **ActiveRagdoll** to the object holding the hierarchies, then press **Auto Detect** and **Auto Map** in the inspector. Bones are paired by name, ignoring `prefix:` parts.

## Tuning: `ActiveRagdollProfile`

Create a profile with **Assets > Create > Active Ragdolls > Profile**. Without one, a default profile is used. Gain and behaviour values are read every physics step, so you can tune them while playing. The physics values (solver iterations, interpolation, friction, self-collision, animator update mode) are applied once at start.

| Group | Fields |
| :-- | :-- |
| Muscles | `muscleFrequency` (Hz), `muscleDampingRatio`, `inertiaCompensation`, `stanceSupport`, `muscleGravityCompensation`, `velocityFeedForward` |
| Pins | `pinFrequency`, `pinDampingRatio`, `maxPinAcceleration` (g), `hipsPinCarriesBody`, `hipsPinSpread`, `hipsGravityCompensation`, `maxPinAngularAcceleration`, `balance` |
| Body groups | per group (hips, spine, head, arm, hand, leg, foot): `muscle`, `stiffness`, `damping`, `pinPosition`, `pinRotation`; per-bone `boneOverrides` |
| Physics | solver iterations, max angular and depenetration velocity, `minInertiaRadius`, interpolation, body and foot friction, `footSlip`, `ignoreSelfCollisions`, `forceAnimatePhysics` |
| Hit reactions | `impactLayers`, `ignoreSupportContacts`, `hitDeadZone`, `hitResistance` (m/s), `unpinFalloff`, `hitMuscleLoss`, `regainRate`, `legHitUnpinsHips` |
| Support, tripping and stagger | `supportDistance`, `supportLossTime`, `maxUnsupportedTime`, `tripSpeed` (m/s), `staggerFollowRate`, optional `staggerFromFrontState` / `BackState` / `LeftState` / `RightState` |
| Balance | `staggerSpeed`, `knockDownSpeed` (whole-body speed change, m/s), `knockOutDistance`, `knockOutTime`, `fallAngle`, stagger and fallen weights |
| Get up | `autoGetUp`, fallen and settle times, `getUpDuration`, `getUpAssist`, `getUpMaxAcceleration`, optional `getUpProneState` / `getUpSupineState`, `getUpClipBlend`, `groundLayers` |

Hit thresholds are speed changes, not impulses, so they mean the same on every character. A hit unpins a part by `(Δv_part − hitDeadZone) / hitResistance`. A hit staggers or knocks the character down when `Δv_body = impulse / totalMass` passes `staggerSpeed` or `knockDownSpeed`; impulses arriving within a few hundredths of a second count together, since one blow usually lands on several parts.

To get a rotation-only rig, set every group's `pinPosition` to 0: the body keeps its orientation but nothing holds it up, so it drops, slides and tumbles. Balance checks and getting up are then off, because nothing can lift the body.

For a character with very short legs, turn `stanceSupport` and `footSlip` off, set `hipsGravityCompensation` to 1 and lower `footFriction`: the hips pin carries the body and the legs just animate.

## API

```csharp
var ragdoll = GetComponent<ActiveRagdoll>();

ragdoll.MuscleWeight = 0.5f;                                   // global muscle strength 0..1
ragdoll.PinWeight = 1f;                                        // global pin strength 0..1
ragdoll.MappingWeight = 1f;                                    // 1 = show physics, 0 = show animation
ragdoll.SetBoneMuscle(HumanBodyBones.LeftUpperArm, 0f);       // limp arm
ragdoll.SetBonePin(HumanBodyBones.LeftHand, 0f);
ragdoll.ApplyImpulse(HumanBodyBones.Chest, hitDir * 80f);     // N·s; reacts like a hit
ragdoll.AddVelocity(Vector3.up * 4.4f);                        // e.g. with a jumping target
ragdoll.Stagger(); ragdoll.Fall(); ragdoll.GetUp();
ragdoll.TeleportToTarget();                                    // after moving the target somewhere at once

ragdoll.StateChanged += (from, to) => Debug.Log($"{from} -> {to}");
ragdoll.Impact += (bone, impulse) => { /* sounds, damage; ragdoll.LastHitCollider */ };
bool canMove = ragdoll.CanMove;                                // false while Fallen / GettingUp
float drift = ragdoll.PoseDistance;                            // hips distance from the animation (m)
Vector3 com = ragdoll.CenterOfMass;
```

`RagdollBuilder.Build(animator, settings)` also works at runtime.

## How getting up works

When the character has been down long enough and has settled:

1. The animated target is moved under the body and put back on the ground. It faces the feet if the body lies face up, and the head if it lies face down.
2. The muscles come back first, so the body gathers into the pose.
3. The pins then blend in over `getUpDuration`. `getUpAssist` raises every group's pins towards full, each body's pin target travels from where it lay to the animated pose as the blend progresses, and the acceleration cap stays near 1.4 g, so the body rises at the pace of the blend rather than being launched.
4. While getting up, feet slide on low friction into place under the body.

If something keeps the body from reaching the pose (it is wedged or pinned), each attempt times out; after `teleportAfterFailedGetUps` failures in a row the next get-up stands the body up on the spot, so the character never loops. A character that was knocked out but never went down just takes the pose back.

Without a get-up animation this is a physical lift into the pose. If the target's Animator has get-up states, name them in `getUpProneState` and `getUpSupineState`. The target is then put on the clip's first frame where the body lies, the pins come back over `getUpClipBlend` and the body follows the clip. The clip's first frame must lie the same way as the convention above (face up: head behind the character; face down: head in front). When the clip hands back to the standing animation, the root is moved under the clip's final hips, so a clip that ends a step away from where it started does not make the hips jump.

## Uneven ground

The muscles follow the animation, so on stairs and slopes an animation made for flat ground leaves the physical feet hovering or catching on edges. Add `FootGrounder` to the target's Animator (and tick IK Pass on its layer): it puts planted feet on the surface under them, lifts swinging feet onto a step ahead (further ahead the faster it moves), and lowers the hips for the lower foot. It stops grounding while a `CharacterController` above it is in the air.

## Tests

The package tests build a procedural humanoid, so no assets are needed. To see them in a project's Test Runner, add `"testables": ["com.rmguney.activeragdoll"]` to `Packages/manifest.json`. They check:
- **Builder:** flat bodies, human-proportion masses without a mesh, anatomical joint directions and prefixed bone names.
- **Joint math:** a drive in a rotated joint frame reaches its target, and feed-forward spin is correct.
- **Gravity:** a limp body falls at g, rests crumpled, and its knee never bends backwards.
- **Standing:** no jitter.
- **Tracking:** stiff arms follow a 1 Hz swing, feed-forward reduces lag, and the response is the same at any mass.
- **Hits:** local unpinning with recovery; stagger and knock-down thresholds; leg sweeps trip only past `tripSpeed`; ground contacts are not hits.
- **States:** going limp when fallen, getting up without being yanked, rotation-only pins, muscle-weight scaling.
- **Mapping:** the visible skeleton matches the bodies and the animation.

## Limitations

- The design is animation-first: there is no stepping or balance controller that places feet by itself. Feet slide into place while standing or getting up, and a character pushed past its pins falls.
- Getting up is a physical lift into the pose unless you provide get-up animations for both face up and face down.
- Feet are single boxes that end at the ball of the foot, so toe poses are only shown by the animated toes.
- Mesh fitting reads the mesh in the editor; at runtime in a player build the model needs Read/Write enabled, otherwise human proportions are used.
- Nothing is network-synchronised.

## License

MIT. See [LICENSE.md](LICENSE.md).

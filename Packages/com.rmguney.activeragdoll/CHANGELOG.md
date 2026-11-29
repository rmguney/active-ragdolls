# Changelog

## [0.3.0] - 2026-11-29

### Changed
- Only the hips are pinned in world space by default. Their pin moves the whole body (`hipsPinCarriesBody`), like a constraint from the animated hips, and every other part follows through its joints. Spine, head and arms are no longer held upright in world space.
- Body groups have their own muscle `stiffness` and `damping`. The defaults keep the legs stiff and make the spine, head and arms softer and under-damped, so the upper body bends and settles after stops, landings and hits.
- The builder fits colliders to the skinned mesh. Trunk boxes span from one spine bone to the next and are as wide as the skin at those heights. Masses stay on Winter's table by default (volumes give a human chest far too much mass, which made the trunk lag); `massFromVolume` is optional. Connected bodies are kept within `maxMassRatio`. Feet are level boxes that end at the ball of the foot; before, a foot's box followed the bone and stood on the ground tilted by about 35 degrees.
- Builder options: `torsoBodies` (1 to 3, replaces `splitSpine`), `oneWayHinges`, `fitToMesh`, `massFromVolume`, `maxMassRatio`. Skinless hand and foot bones get no body; the lower leg then acts as the foot.
- Inertia compensation caps are relative to each body's physical inertia.
- Spine and neck limits are a little wider.
- Stagger and knock-down look at the impulse received over the last few hundredths of a second, so a blow spread over several parts counts as one.
- Getting up brings the muscles back over 0.8 s (was 0.4), leads each pin's target from where the body lay to the pose as the blend progresses, and caps the lift at 1.4 g (was 1.6).
- With a get-up clip, the target starts on the clip's first frame where the body lies, the pins come back over `getUpClipBlend` (0.3 s) and the state lasts the clip. When the clip hands back to the standing animation, the root is moved under the clip's final hips so they do not jump. Before, the clip was cross-faded in while the body was lifted as if there were none.
- The hips pin only carries the whole body while a leg supports it (a grounded foot within `supportDistance` of a planted animated foot). Sweep both feet away and the body falls instead of hanging from the hips.
- A hit to a leg or foot also weakens the hips pin (`legHitUnpinsHips`).
- A body left without a supporting leg for `maxUnsupportedTime` falls rather than hanging half-held. No support is expected while the animated character is in the air (its `CharacterController` is not grounded, or without one, its hips move up or down fast), so running jumps keep their hips carry and upright drive.
- Tripping (only while standing): hits to the legs and feet that change the body's speed by `tripSpeed` (0.8 m/s) knock it down, and it falls the way the legs were swept.
- While staggering, the animated character steps after the body (`staggerFollowRate`). Optional hit-reaction states per direction (`staggerFromFrontState` and the others) are picked by the way the body is falling, so legs knocked back play a reaction to a hit from behind.

### Added
- MIT license.
- Joint-space gravity compensation for the muscles (`muscleGravityCompensation`, on by default): soft muscles hold their parts' weight and spring back instead of sagging.
- `hipsGravityCompensation`, `hipsPinSpread`, `minInertiaRadius`, `footSlip` and `hipsPinCarriesBody` profile settings.
- `teleportAfterFailedGetUps`: after repeated get-ups that cannot reach the pose (the body is blocked), the next one stands the body up on the spot instead of looping. Getting up while still upright returns straight to following.
- `FootGrounder`: foot IK for the animated target. Planted feet are placed on the surface under them, swinging feet are lifted onto a step ahead, and the hips are lowered for the lower foot, so the physical feet stand on stairs and slopes instead of hovering or catching on edges. The step look-ahead grows with speed (`lookAheadTime`), the hips drop at most `maxHipsDrop`, and grounding fades out while the character controller is in the air.
- `TeleportToTarget()` and `TryGetBodyFor(HumanBodyBones)`. `ApplyImpulse` on a bone without a body hits the nearest simulated bone above it.

## [0.2.0] - 2026-11-29

Rewrite of the simulation core.

### Changed
- Muscles use acceleration-based slerp drives:
  - Gains are frequency and damping ratio.
  - Each joint is scaled by the inertia of the limb chain it moves.
  - Stance legs get whole-body support gains.
  - The animated joint velocity is fed forward.
- World-space pins (stable PD, capped in g, weighted per body group) replace the single force-limited hips anchor. A rotation-only implicit joint drive keeps the trunk upright (core balance).
- Hit reactions unpin the hit part and its neighbours, which then regain strength. Thresholds are speed changes (m/s) instead of impulses.
- Losing balance is judged on the horizontal hips error held for `knockOutTime`, so jumps and drops do not count.
- Getting up raises all pins with a low acceleration cap, lets the feet slide into place, and finishes once the pose is reached.
- The builder makes a flat set of 16 bodies (split spine, hands) with Winter's segment masses and anatomical joint frames and limits. A stripped copy of the character is the visible skeleton.
- The visible skeleton is posed after interpolation: simulated bones from their bodies, all other bones from the animation.
- The joint target math is re-derived and documented in `JointMath`, replacing the earlier helper of unknown origin.

### Added
- `PinWeight`, `MappingWeight`, `SetBonePin`, `AddVelocity`, `CenterOfMass`, `TotalMass`, `PoseHorizontalDistance`, `LastHitCollider`.
- `FootContact` (stance detection) and foot slip handling.
- Tests: free fall at g, joint conventions, jitter, tracking with and without feed-forward, mass independence, local hits, mapping.

### Removed
- `ConfigurableJointExtensions` and the balance anchor settings (`anchor*`, `staggerImpulse`, `fallImpulse`, `fallDistance`). `AnchorWeight` is now `PinWeight`; serialized values carry over.

## [0.1.0] - 2026-11-28

### Added
- `ActiveRagdoll` component. It replaces the course project's `PhysicAnimator` and keeps its script GUID, so existing references carry over. It has:
  - auto-detect, auto-map and validation;
  - joint targets relative to the connected body's animated counterpart;
  - a force-limited balance anchor;
  - Following, Staggering, Fallen and GettingUp states;
  - an impulse API and events.
- `ActiveRagdollProfile` asset with per-bone overrides.
- `RagdollBuilder` (runtime and editor) and the Ragdoll Builder window.
- Custom inspector with Auto Detect, Auto Map, Validate and runtime test buttons.
- EditMode and PlayMode tests using a procedural humanoid.
- `RigidbodyCompat` for the Rigidbody APIs renamed in Unity 6.

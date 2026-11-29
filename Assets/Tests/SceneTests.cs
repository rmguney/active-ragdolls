using System.Collections;
using System.Linq;
using ActiveRagdolls;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>Play mode checks of the playground scene (the package has its own tests).</summary>
public class SceneTests
{
    const string Playground = "Playground";

    ActiveRagdoll player;
    MannequinController controller;
    Transform walkDirection;

    static IEnumerator Seconds(float s)
    {
        float end = Time.time + s;
        while (Time.time < end) yield return new WaitForFixedUpdate();
    }

    IEnumerator Load()
    {
        SceneManager.LoadScene(Playground);
        yield return null;
        player = Object.FindObjectsOfType<ActiveRagdoll>().FirstOrDefault(r => r.GetComponentInChildren<MannequinController>()?.readInput == true);
        Assert.NotNull(player, "the playground has a keyboard-driven mannequin");
        controller = player.GetComponentInChildren<MannequinController>();
        controller.readInput = false;
        walkDirection = new GameObject("Walk Direction").transform;
        controller.cameraTransform = walkDirection;
    }

    // Puts the player somewhere at once, standing, facing along the given direction (which is also "forward" input).
    IEnumerator Place(Vector3 position, Vector3 facing)
    {
        walkDirection.rotation = Quaternion.LookRotation(facing);
        controller.moveInput = Vector2.zero;
        controller.sprintInput = false;
        controller.Teleport(position, Quaternion.LookRotation(facing));
        player.TargetAnimator.Update(0f);
        player.TeleportToTarget();
        yield return Seconds(0.8f);
    }

    IEnumerator UntilStanding(float max)
    {
        float end = Time.time + max;
        while (Time.time < end && player.State != RagdollState.Following) yield return new WaitForFixedUpdate();
    }

    float HipsHeightError => Mathf.Abs(player.RootBone.body.position.y - player.RootBone.TargetPosition.y);

    [UnityTest, Timeout(120000)]
    public IEnumerator Playground_EveryCharacterIsValidAndStands()
    {
        yield return Load();
        yield return Seconds(2f);
        var all = Object.FindObjectsOfType<ActiveRagdoll>();
        Assert.GreaterOrEqual(all.Length, 4, "the player and the crowd");
        foreach (var c in all)
        {
            Assert.IsEmpty(c.Validate(), $"{c.name}: {string.Join("; ", c.Validate())}");
            Assert.AreEqual(RagdollState.Following, c.State, c.name);
            Assert.Less(c.PoseDistance, 0.1f, $"{c.name} stands where its animation is");
        }
    }

    /// <summary>Drives the player at several frame rates (-1 = unlimited): walk, sprint, stop, jump.</summary>
    [UnityTest, Timeout(180000)]
    public IEnumerator Player_WalksSprintsAndJumps([Values(30, 60, 144, -1)] int fps)
    {
        int prevFps = Application.targetFrameRate;
        Application.targetFrameRate = fps;
        try
        {
            yield return Load();
            yield return Place(new Vector3(0f, 0f, -18f), Vector3.back);
            Vector3 start = player.RootBone.body.position;
            float worstHeight = 0f, worstDistance = 0f;
            controller.moveInput = new Vector2(0f, 1f);
            for (float t = 0; t < 2f; t += Time.fixedDeltaTime)
            {
                yield return new WaitForFixedUpdate();
                worstHeight = Mathf.Max(worstHeight, HipsHeightError);
                worstDistance = Mathf.Max(worstDistance, player.PoseDistance);
            }
            controller.sprintInput = true;
            yield return Seconds(1.5f);
            controller.moveInput = Vector2.zero;
            controller.sprintInput = false;
            yield return Seconds(1.5f);
            Assert.AreEqual(RagdollState.Following, player.State, "walking, sprinting and stopping keep it up");
            Assert.Greater(Vector3.Distance(start, player.RootBone.body.position), 5f, "the body travelled with its animation");
            Assert.Less(worstHeight, 0.05f, "the body carries its height while walking (no sag)");
            Assert.Less(worstDistance, 0.15f, "the body keeps up with the animation");

            float ground = player.RootBone.body.position.y;
            controller.Jump();
            float peak = ground;
            for (float t = 0; t < 1.5f; t += Time.fixedDeltaTime)
            {
                yield return new WaitForFixedUpdate();
                peak = Mathf.Max(peak, player.RootBone.body.position.y);
            }
            Assert.Greater(peak - ground, 0.5f, "the body flies the jump");
            Assert.AreEqual(RagdollState.Following, player.State, "and lands on its feet");
        }
        finally
        {
            Application.targetFrameRate = prevFps;
        }
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Player_FallsAndGetsBackUp()
    {
        yield return Load();
        yield return Place(new Vector3(0f, 0f, -18f), Vector3.back);
        player.ApplyImpulse(HumanBodyBones.Head, Vector3.forward * 200f);
        yield return Seconds(0.5f);
        Assert.AreEqual(RagdollState.Fallen, player.State, "a big push knocks it over");
        yield return UntilStanding(10f);
        Assert.AreEqual(RagdollState.Following, player.State, "it gets back up by itself");
        yield return Seconds(1f);
        Assert.Less(player.PoseAngle, 15f, "upright again");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Player_WalksOffTheDeckWithoutFalling()
    {
        yield return Load();
        yield return Place(new Vector3(-2f, 1.2f, 17f), Vector3.left);
        controller.moveInput = new Vector2(0f, 1f);
        float lowest = float.MaxValue;
        bool fell = false;
        for (float t = 0; t < 3f; t += Time.fixedDeltaTime)
        {
            yield return new WaitForFixedUpdate();
            lowest = Mathf.Min(lowest, player.RootBone.body.position.y);
            fell |= player.State == RagdollState.Fallen;
        }
        Assert.Less(lowest, 1.2f, "it dropped to the ground below the 1.2 m deck");
        Assert.IsFalse(fell, "a 1.2 m drop is landed, not a knock-out");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Pendulum_KnocksThePlayerDown()
    {
        yield return Load();
        yield return Place(new Vector3(-10f, 0f, -1f), Vector3.forward);
        controller.moveInput = new Vector2(0f, 1f);
        bool hit = false, fell = false;
        player.Impact += (b, impulse) => hit |= impulse > 20f;
        for (float t = 0; t < 6f && !fell; t += Time.fixedDeltaTime)
        {
            yield return new WaitForFixedUpdate();
            fell |= player.State == RagdollState.Fallen;
        }
        Assert.IsTrue(hit, "the hammer hits it");
        Assert.IsTrue(fell, "and knocks it over");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Player_JumpsWhileRunningAndLandsUpright([Values(false, true)] bool sprint)
    {
        yield return Load();
        yield return Place(new Vector3(-16f, 0f, 19f), Vector3.back);
        controller.moveInput = Vector2.up;
        controller.sprintInput = sprint;
        yield return Seconds(1f);
        float worstTilt = 0f;
        var chest = player.Bones.First(b => b.humanBone == HumanBodyBones.Chest);
        for (int jump = 0; jump < 2; jump++)
        {
            controller.Jump();
            for (float t = 0; t < 1.6f; t += Time.fixedDeltaTime)
            {
                yield return new WaitForFixedUpdate();
                worstTilt = Mathf.Max(worstTilt, Vector3.Angle(chest.body.position - player.RootBone.body.position, Vector3.up));
                Assert.AreEqual(RagdollState.Following, player.State, "a running jump does not knock it over");
            }
        }
        Assert.Less(worstTilt, 35f, "the body stays upright through the jumps and landings");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Sweeper_TripsThePlayer()
    {
        yield return Load();
        yield return Place(new Vector3(10f, 0f, 6.5f), Vector3.forward);
        bool legHit = false, fell = false;
        player.Impact += (b, impulse) => legHit |= b.group == BodyGroup.Leg || b.group == BodyGroup.Foot;
        for (float t = 0; t < 6f && !fell; t += Time.fixedDeltaTime)
        {
            yield return new WaitForFixedUpdate();
            fell |= player.State == RagdollState.Fallen;
        }
        Assert.IsTrue(legHit, "the bar hits the legs");
        Assert.IsTrue(fell, "and trips it");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Player_GetsUpWithTheClipFaceUpAndFaceDown([Values("GetUp", "GetUpProne")] string clip)
    {
        yield return Load();
        yield return Place(new Vector3(0f, 0f, -15f), Vector3.forward);
        bool played = false, gotUp = false;
        float push = clip == "GetUp" ? -150f : 150f;
        player.Bones.First(b => b.humanBone == HumanBodyBones.Chest).body.AddForce(Vector3.forward * push, ForceMode.Impulse);
        player.Fall();
        for (float t = 0; t < 12f && !(gotUp && player.State == RagdollState.Following); t += Time.fixedDeltaTime)
        {
            yield return new WaitForFixedUpdate();
            if (player.State != RagdollState.GettingUp) continue;
            gotUp = true;
            played |= player.TargetAnimator.GetCurrentAnimatorStateInfo(0).IsName(clip);
        }
        Assert.IsTrue(played, $"lying {(clip == "GetUp" ? "face up" : "face down")} it gets up with the {clip} clip");
        Assert.AreEqual(RagdollState.Following, player.State, "and stands again");
        yield return Seconds(1f);
        Assert.AreEqual(RagdollState.Following, player.State, "and stays up");
        Assert.Less(HipsHeightError, 0.1f, "at the animated height");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Ball_HitMakesThePlayerStagger()
    {
        yield return Load();
        yield return Place(new Vector3(0f, 0f, -18f), Vector3.back);
        var keys = Object.FindObjectOfType<RagdollDebugKeys>();
        bool hit = false, staggered = false;
        player.Impact += (b, impulse) => hit = true;
        // Aim at the chest, above it by the ball's drop on the way.
        Vector3 chest = player.Bones.First(b => b.humanBone == HumanBodyBones.Chest).body.position;
        Vector3 from = chest + Vector3.right * 4f;
        float flight = 4f / keys.ballSpeed;
        Vector3 aim = chest + Vector3.up * (0.5f * 9.81f * flight * flight);
        keys.ThrowBall(new Ray(from, (aim - from).normalized));
        for (float t = 0; t < 1.5f; t += Time.fixedDeltaTime)
        {
            yield return new WaitForFixedUpdate();
            staggered |= player.State == RagdollState.Staggering;
        }
        Assert.IsTrue(hit, "the ball hits it");
        Assert.IsTrue(staggered, "and it staggers");
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Spawner_SpawnsStandingMannequins()
    {
        yield return Load();
        var spawner = Object.FindObjectOfType<Spawner>();
        spawner.SpawnObjects();
        yield return Seconds(3f);
        Assert.AreEqual(spawner.numberOfInstances, spawner.Spawned.Count);
        foreach (var go in spawner.Spawned)
        {
            var r = go.GetComponent<ActiveRagdoll>();
            Assert.AreEqual(RagdollState.Following, r.State, go.name);
            Assert.Less(r.PoseDistance, 0.1f, $"{go.name} stands where its animation is");
        }
        spawner.Clear();
    }

    [UnityTest, Timeout(120000)]
    public IEnumerator Player_RespawnsAfterFallingOffTheWorld()
    {
        yield return Load();
        yield return Place(new Vector3(38.5f, 0f, -18f), Vector3.right);
        controller.moveInput = new Vector2(0f, 1f);
        bool fellOff = false;
        float end = Time.time + 8f;
        while (Time.time < end)
        {
            yield return new WaitForFixedUpdate();
            fellOff |= player.RootBone.body.position.y < -2f;
            if (fellOff && player.RootBone.body.position.y > -1f) break;
        }
        controller.moveInput = Vector2.zero;
        yield return Seconds(1f);
        Assert.IsTrue(fellOff, "ran off the edge of the ground");
        Assert.Less(Vector3.Distance(player.RootBone.body.position, Vector3.zero), 2f, "respawned at the start");
        Assert.AreEqual(RagdollState.Following, player.State);
    }

    /// <summary>Frame time with many cats (reported, not asserted).</summary>
    [UnityTest, Explicit, Timeout(300000)]
    public IEnumerator Perf_ManyMannequins()
    {
        yield return Load();
        var spawner = Object.FindObjectOfType<Spawner>();
        spawner.numberOfInstances = 10;
        spawner.maxAlive = 0;
        spawner.maxOffset = 8f;
        for (int i = 0; i < 4; i++) spawner.SpawnObjects();
        yield return Seconds(3f);
        int frames = 0;
        float start = Time.realtimeSinceStartup;
        while (frames < 300) { frames++; yield return null; }
        float ms = (Time.realtimeSinceStartup - start) * 1000f / frames;
        Debug.Log($"PERF {Object.FindObjectsOfType<ActiveRagdoll>().Length} mannequins: {ms:F2} ms/frame ({1000f / ms:F0} fps)");
    }
}

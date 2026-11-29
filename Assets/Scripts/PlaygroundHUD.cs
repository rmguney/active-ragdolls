using ActiveRagdolls;
using UnityEngine;

/// <summary>
/// On-screen panel for the playground: controls, the player's ragdoll state, sliders for muscle and pin weight,
/// and buttons for the ragdoll API. H hides it.
/// </summary>
public class PlaygroundHUD : MonoBehaviour
{
    public ActiveRagdoll player;
    public MannequinController playerController;
    public RagdollDebugKeys keys;
    public Spawner spawner;
    [Tooltip("Where R puts the player back.")]
    public Transform respawnPoint;
    [Tooltip("Below this height a character has fallen off the world: the player respawns, others are removed.")]
    public float killHeight = -10f;

    bool visible = true;
    bool showTarget;
    bool slowMotion;
    Rect panel = new Rect(10, 10, 300, 0);
    Vector2 scroll;
    float defaultFixedDelta;
    float nextBoundsCheck;

    /// <summary>True while the mouse is over the panel (so clicks there don't throw balls).</summary>
    public static bool PointerOverPanel { get; private set; }

    void Awake() => defaultFixedDelta = Time.fixedDeltaTime;

    void OnDisable()
    {
        Time.timeScale = 1f;
        Time.fixedDeltaTime = defaultFixedDelta;
        PointerOverPanel = false;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.H)) visible = !visible;
        if (Input.GetKeyDown(KeyCode.R)) Respawn();
        if (Input.GetKeyDown(KeyCode.N) && spawner != null) spawner.SpawnObjects();
        if (Input.GetKeyDown(KeyCode.Tab)) SetSlowMotion(!slowMotion);
        if (Time.time >= nextBoundsCheck)
        {
            nextBoundsCheck = Time.time + 0.5f;
            RemoveFallenOffWorld();
        }
        var m = Input.mousePosition;
        PointerOverPanel = visible && panel.Contains(new Vector2(m.x, Screen.height - m.y));
    }

    void RemoveFallenOffWorld()
    {
        foreach (var r in FindObjectsOfType<ActiveRagdoll>())
        {
            var root = r.RootBone;
            if (root == null || root.body.position.y > killHeight) continue;
            if (r == player) Respawn();
            else Destroy(r.gameObject);
        }
    }

    /// <summary>Puts the player back at the respawn point, standing.</summary>
    public void Respawn()
    {
        if (player == null || playerController == null || respawnPoint == null) return;
        playerController.Teleport(respawnPoint.position, respawnPoint.rotation);
        if (player.TargetAnimator != null) player.TargetAnimator.Update(0f);
        player.TeleportToTarget();
    }

    void SetSlowMotion(bool on)
    {
        slowMotion = on;
        Time.timeScale = on ? 0.25f : 1f;
        Time.fixedDeltaTime = defaultFixedDelta * Time.timeScale;
    }

    void SetTargetVisible(bool on)
    {
        showTarget = on;
        if (player == null || player.Target == null) return;
        foreach (var r in player.Target.GetComponentsInChildren<Renderer>(true)) r.enabled = on;
    }

    void OnGUI()
    {
        if (!visible)
        {
            GUI.Label(new Rect(10, 10, 300, 22), "H: show help");
            return;
        }
        panel.height = Mathf.Min(Screen.height - 20, 520);
        GUILayout.BeginArea(panel, GUI.skin.box);
        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.Label("<b>Active Ragdoll Playground</b>", new GUIStyle(GUI.skin.label) { richText = true });
        GUILayout.Label("WASD move, Shift sprint, Space jump\nRight mouse drag: orbit, wheel: zoom\n" +
                        "Left click: throw a ball\nP push, T stagger, F fall, G get up\nN spawn mannequins, R respawn, Tab slow motion, H hide");
        if (player != null)
        {
            GUILayout.Space(4);
            GUILayout.Label($"State: {player.State}   off pose: {player.PoseDistance:F2} m, {player.PoseAngle:F0}°");
            GUILayout.Label($"Muscle weight {player.MuscleWeight:F2}");
            player.MuscleWeight = GUILayout.HorizontalSlider(player.MuscleWeight, 0f, 1f);
            GUILayout.Label($"Pin weight {player.PinWeight:F2}");
            player.PinWeight = GUILayout.HorizontalSlider(player.PinWeight, 0f, 1f);
            if (keys != null)
            {
                GUILayout.Label($"Ball mass {keys.ballMass:F1} kg, speed {keys.ballSpeed:F0} m/s");
                keys.ballMass = GUILayout.HorizontalSlider(keys.ballMass, 0.2f, 20f);
                keys.ballSpeed = GUILayout.HorizontalSlider(keys.ballSpeed, 4f, 40f);
            }
            bool t = GUILayout.Toggle(showTarget, "Show animated target");
            if (t != showTarget) SetTargetVisible(t);
            bool s = GUILayout.Toggle(slowMotion, "Slow motion");
            if (s != slowMotion) SetSlowMotion(s);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Push") && keys != null) keys.Push();
            if (GUILayout.Button("Stagger")) player.Stagger();
            if (GUILayout.Button("Fall")) player.Fall();
            if (GUILayout.Button("Get up")) player.GetUp();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Limp")) { player.MuscleWeight = 0f; player.PinWeight = 0f; }
            if (GUILayout.Button("Full")) { player.MuscleWeight = 1f; player.PinWeight = 1f; }
            if (GUILayout.Button("Respawn")) Respawn();
            GUILayout.EndHorizontal();
        }
        if (spawner != null)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Spawn")) spawner.SpawnObjects();
            if (GUILayout.Button("Clear spawned")) spawner.Clear();
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }
}

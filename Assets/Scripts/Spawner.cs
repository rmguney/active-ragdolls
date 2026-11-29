using System.Collections.Generic;
using UnityEngine;

/// <summary>Spawns a batch of prefabs around this object, spread out on the ground below it.</summary>
public class Spawner : MonoBehaviour
{
    public GameObject prefabToSpawn;
    public int numberOfInstances = 5;
    [Tooltip("Radius (m) of the area the instances are spread over.")]
    public float maxOffset = 3f;
    [Tooltip("Minimum distance (m) between instances of one batch.")]
    public float spacing = 1.5f;
    [Tooltip("Instances beyond this count remove the oldest ones (0 = no limit).")]
    public int maxAlive = 40;

    readonly List<GameObject> spawned = new List<GameObject>();

    /// <summary>Instances spawned so far that still exist.</summary>
    public IReadOnlyList<GameObject> Spawned
    {
        get { spawned.RemoveAll(g => g == null); return spawned; }
    }

    /// <summary>Spawns one batch.</summary>
    public void SpawnObjects()
    {
        if (prefabToSpawn == null)
        {
            Debug.LogError("Prefab to spawn is not assigned!", this);
            return;
        }
        var placed = new List<Vector3>();
        for (int i = 0; i < numberOfInstances; i++)
        {
            Vector3 pos = transform.position;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                Vector2 o = Random.insideUnitCircle * Mathf.Max(maxOffset, spacing * Mathf.Sqrt(numberOfInstances));
                pos = transform.position + new Vector3(o.x, 0f, o.y);
                if (placed.TrueForAll(p => (p - pos).sqrMagnitude >= spacing * spacing)) break;
            }
            placed.Add(pos);
            // Stand on the ground below the spawn point instead of dropping onto each other.
            if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out var hit, 20f, ~0, QueryTriggerInteraction.Ignore))
                pos.y = hit.point.y;
            spawned.Add(Instantiate(prefabToSpawn, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f)));
        }
        spawned.RemoveAll(g => g == null);
        while (maxAlive > 0 && spawned.Count > maxAlive)
        {
            Destroy(spawned[0]);
            spawned.RemoveAt(0);
        }
    }

    /// <summary>Removes everything this spawner created.</summary>
    public void Clear()
    {
        foreach (var g in spawned) if (g != null) Destroy(g);
        spawned.Clear();
    }
}

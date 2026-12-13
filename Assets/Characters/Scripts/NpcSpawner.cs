using System.Collections;
using UnityEngine;

/// <summary>
/// Creates a small, fixed group around the player only after the streamed world
/// has a real collider. This is intentionally not a chunk/grass-style spawner.
/// </summary>
public class NpcSpawner : MonoBehaviour
{
    [Header("References")]
    public GameObject NpcPrefab;
    public Transform PlayerTransform;
    public LayerMask GroundMask = ~0;

    [Header("Small NPC group")]
    [Range(1, 8)] public int SpawnCount = 4;
    [Min(4f)] public float MinRadius = 10f;
    [Min(5f)] public float MaxRadius = 20f;
    [Min(0.05f)] public float RetryDelay = 0.5f;

    void Start()
    {
        StartCoroutine(SpawnGroupWhenGroundIsReady());
    }

    IEnumerator SpawnGroupWhenGroundIsReady()
    {
        while (NpcPrefab == null || PlayerTransform == null)
            yield return null;

        CharacterController playerController = PlayerTransform.GetComponent<CharacterController>();
        while (playerController != null && !playerController.enabled)
            yield return null;

        int spawned = 0;
        while (spawned < SpawnCount)
        {
            Vector2 circle = Random.insideUnitCircle;
            if (circle.sqrMagnitude < 0.001f)
                circle = Vector2.right;
            circle = circle.normalized * Random.Range(MinRadius, Mathf.Max(MinRadius, MaxRadius));

            Vector3 candidate = PlayerTransform.position + new Vector3(circle.x, 500f, circle.y);
            if (Physics.Raycast(candidate, Vector3.down, out RaycastHit hit, 1000f, GroundMask, QueryTriggerInteraction.Ignore))
            {
                GameObject npc = Instantiate(NpcPrefab, hit.point, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), transform);
                npc.name = $"NPC {spawned + 1}";
                spawned++;
            }
            else
            {
                yield return new WaitForSeconds(RetryDelay);
            }
        }
    }
}

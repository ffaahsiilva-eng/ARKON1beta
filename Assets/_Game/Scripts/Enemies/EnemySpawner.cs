using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Survival2D.Core;

namespace Survival2D.Enemies
{
    public class EnemySpawner : MonoBehaviour
    {
        [Header("Spawn Settings")]
        [SerializeField] private GameObject enemyPrefab;
        [SerializeField] private float initialSpawnInterval = 2.0f;
        [SerializeField] private float minSpawnInterval = 0.4f;
        [SerializeField] private float difficultyRampTime = 120f; // time in seconds to reach max difficulty
        [SerializeField] private float spawnRadius = 12f;
        [SerializeField] private int maxEnemiesAlive = 50;

        private Transform playerTarget;
        private float currentSpawnInterval;
        private float timer;
        private List<GameObject> activeEnemies = new List<GameObject>();

        private void Start()
        {
            currentSpawnInterval = initialSpawnInterval;
            FindPlayer();
        }

        private void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.IsGameOver) return;

            if (playerTarget == null)
            {
                FindPlayer();
                return;
            }

            // Clean up destroyed enemies from list
            activeEnemies.RemoveAll(enemy => enemy == null);

            // Progressive difficulty ramp
            float progress = Mathf.Clamp01(Time.timeSinceLevelLoad / difficultyRampTime);
            currentSpawnInterval = Mathf.Lerp(initialSpawnInterval, minSpawnInterval, progress);

            timer += Time.deltaTime;
            if (timer >= currentSpawnInterval)
            {
                timer = 0f;
                if (activeEnemies.Count < maxEnemiesAlive)
                {
                    SpawnEnemy();
                }
            }
        }

        private void FindPlayer()
        {
            var playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null)
            {
                playerTarget = playerObj.transform;
            }
        }

        private void SpawnEnemy()
        {
            if (enemyPrefab == null || playerTarget == null) return;

            // Pick random point on circle around player
            Vector2 randomDirection = Random.insideUnitCircle.normalized;
            Vector3 spawnPosition = playerTarget.position + (Vector3)(randomDirection * spawnRadius);

            // The world outside the plaza is gone, so pull any spawn that lands past the walls back in.
            if (!SafeZone.IsInsideSafePlaza(spawnPosition, -0.35f))
            {
                spawnPosition = playerTarget.position + (Vector3)(randomDirection * (spawnRadius * 0.45f));
            }
            if (!SafeZone.IsInsideSafePlaza(spawnPosition, -0.35f))
            {
                spawnPosition = playerTarget.position + (Vector3)(randomDirection * 3.5f);
            }

            GameObject enemy = Instantiate(enemyPrefab, spawnPosition, Quaternion.identity);
            activeEnemies.Add(enemy);
        }

        public void SetEnemyPrefab(GameObject prefab)
        {
            enemyPrefab = prefab;
        }
    }
}

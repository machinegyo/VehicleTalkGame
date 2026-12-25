// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public class SpawnManager : MonoBehaviour
{
    public GameObject spawnPrefab;  // スポーン対象のプレハブ
    public int spawnTeamId = 1;    // このスポーナーが数える・湧かせる車両のチーム
    public List<Transform> spawnPoints;  // スポーンポイントのリスト
    public int maxEnemies = 128;  // 最大湧き数
    public int maxAlive = 16;   // 現在の最大湧き数
    private int aliveCount = 0;  // 現在の敵数
    public float spawnInterval = 1.0f;  // スポーン間隔
    public float minDistance = 10.0f;  // 周辺に敵がいる場合でも湧くことが可能な距離

    public int maxTotalSpawns = 5;      // 生成上限数（0以下で無制限のまま）
    private int totalSpawnedSoFar = 0;  // スポーン済みの数
    public bool startOnAwake = true;    // falseならTriggerZone等からActivate()を呼ぶまで待機

    private void Start()
    {
        // 敵の総数を取得する
        UpdateAliveCount();

        if (startOnAwake)
        {
            // スポーンを開始
            StartCoroutine(SpawnEnemies());
        }
    }

    // TriggerZoneのonTriggeredから呼べる公開メソッド
    public void Activate()
    {
        StartCoroutine(SpawnEnemies());
    }

    // 敵の総数を取得する
    private void UpdateAliveCount()
    {
        int count = 0;
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v != null && v.teamId == spawnTeamId) count++;
        }
        aliveCount = count;
    }

    private IEnumerator SpawnEnemies()
    {
        if (spawnPrefab == null || spawnPoints == null || spawnPoints.Count == 0)
        {
            Debug.LogWarning($"{name}: 生成対象か生成地点が未設定です", this);
            yield break;
        }

        while (maxTotalSpawns <= 0 || totalSpawnedSoFar < maxTotalSpawns)
        {
            yield return new WaitForSeconds(spawnInterval);
            yield return null; // 1フレーム待機

            UpdateAliveCount(); // コルーチン内で参照する前にaliveCountの値を取得！

            if (aliveCount < maxAlive)
            {
                // スポーンポイントをランダムに選択
                Transform spawnPoint = GetRandomSpawnPoint();

                // スポーンポイントの周囲に他の敵がいないか確認
                if (!IsSameTeamNearby(spawnPoint.position))
                {
                    //スポーンポイントに最も近いNavMesh上の座標に敵を生成
                    NavMeshHit navHit;
                    if (NavMesh.SamplePosition(spawnPoint.position, out navHit, 50.0f, NavMesh.AllAreas))
                    {
                        GameObject actor = Instantiate(spawnPrefab, navHit.position, spawnPoint.rotation);

                        totalSpawnedSoFar++;
                        UpdateAliveCount();
                    }
                    UpdateAliveCount(); // 敵追加時に総数を再カウント
                    //Debug.Log("!!!Spawn!!!" + aliveCount);
                    
                }
            }
        }
    }

    // スポーンポイントをランダムに選択
    private Transform GetRandomSpawnPoint()
    {
        // ランダムなインデックスを選択
        int randomIndex = Random.Range(0, spawnPoints.Count);

        // 選択したインデックスのスポーンポイントを返す
        return spawnPoints[randomIndex];
    }

    // スポーンポイントの周囲に他の同チームActorがいないか確認
    private bool IsSameTeamNearby(Vector3 spawnPosition)
    {
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v == null || v.teamId != spawnTeamId)
            {
                continue;
            }

            // スポーンポイントと他のActorの距離を計算
            // 一定範囲内に他のActorがいる場合はtrueを返す
            if (Vector3.Distance(spawnPosition, v.transform.position) < minDistance)
            {
                return true;
            }
        }
        return false;
    }
}

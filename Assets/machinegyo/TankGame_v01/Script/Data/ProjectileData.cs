// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

[CreateAssetMenu(fileName = "ProjectileData", menuName = "TankGame/ProjectileData")]
public class ProjectileData : ScriptableObject
{
    public string projectileName;
    public GameObject projectilePrefab;
    public float speed = 619.0f;
    public float mass = 6.8f;      // kg
    public float caliber = 0.075f; // m
    public float damage = 40.0f;
}

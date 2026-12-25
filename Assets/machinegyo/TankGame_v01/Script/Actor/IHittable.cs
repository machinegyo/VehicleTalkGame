// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 弾を受ける側の窓口。弾は、相手の具体的なクラスを知らずに、これだけを使う
public interface IHittable
{
    int TeamId { get; }                // 所属がなければ -1
    float ArmorThicknessMm { get; }

    void OnAttacked(Vector3 impactDirection);          // 弾が触れた(1発につき1回)
    void OnProjectileHit(float damage, bool byPlayer);     // 貫通した
}

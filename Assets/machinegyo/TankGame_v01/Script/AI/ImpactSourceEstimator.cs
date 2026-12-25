// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 攻撃が来た方向の推定。回数を重ねるほど、誤差が小さくなる。どう行動するかは、使う側が決める
public class ImpactSourceEstimator
{
    private int count = 0;

    public void Reset() => count = 0;

    // impactDirection: 飛んできたものの進行方向。direction: 推定した攻撃元の向き(水平)
    public bool TryRegister(Vector3 impactDirection, float firstUncertainty, float decay, float minUncertainty,
                            out Vector3 direction)
    {
        count++;
        direction = Vector3.zero;

        Vector3 toSource = -impactDirection;
        toSource.y = 0f;
        if (toSource.sqrMagnitude < 0.0001f) return false;
        toSource.Normalize();

        float uncertainty = Mathf.Max(minUncertainty, firstUncertainty * Mathf.Pow(decay, count - 1));
        direction = Quaternion.AngleAxis(Random.Range(-uncertainty, uncertainty), Vector3.up) * toSource;
        return true;
    }
}

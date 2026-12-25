// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System;
using UnityEngine;

// 弾道の計算(空気抵抗なしの放物線)。特定の操作主体や車両に依存しない
public static class Ballistics
{
    // 目標に当たる発射の仰角(ラジアン、上向きが正)。低い方の弾道を選ぶ。届かなければ null
    // speed: 初速(m/s)、height: 目標の高さの差(m)、distance: 水平距離(m)
    public static float? ElevationAngle(float speed, float height, float distance)
    {
        // 水平距離がほぼ0(真上・真下)だと0で割るので、解なしにする
        if (distance < 0.001f) return null;

        double g = -(Physics.gravity.y);
        double v = speed;
        double h = height;
        double s = distance;

        double b = -1 * (2 * v * v * s) / (g * s * s);
        double c = 1 + (2 * v * v * h) / (g * s * s);
        double discriminant = b * b - 4 * c;
        if (discriminant < 0) return null;

        float theta0 = (float)Math.Atan((-b - (float)Math.Sqrt(discriminant)) / 2);
        float theta1 = (float)Math.Atan((-b + (float)Math.Sqrt(discriminant)) / 2);
        return Math.Min(theta0, theta1);
    }

    // from から to に当てるための、発射方向(単位ベクトル)。届かなければ false
    public static bool TryGetLaunchDirection(Vector3 from, Vector3 to, float speed, out Vector3 direction)
    {
        direction = Vector3.zero;
        Vector3 horizontal = new Vector3(to.x - from.x, 0f, to.z - from.z);

        float? theta = ElevationAngle(speed, to.y - from.y, horizontal.magnitude);
        if (!theta.HasValue) return false;

        // 水平方向に、仰角をつける
        Vector3 flat = horizontal.normalized;
        direction = Quaternion.AngleAxis(Mathf.Rad2Deg * theta.Value, Vector3.Cross(flat, Vector3.up)) * flat;
        return true;
    }
}

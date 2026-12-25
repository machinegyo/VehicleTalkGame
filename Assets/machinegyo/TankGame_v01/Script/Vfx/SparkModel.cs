// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System;
using UnityEngine;

/// <summary>
/// 火花の見た目を決めるための、素材ごとの設定。
/// 値は「見た目の予算」に合わせた調整用の数値で、物理定数ではない。
/// </summary>
[Serializable]
public struct MaterialSparkProfile
{
    [Header("基準")]
    [Tooltip("この消費エネルギー(J)のとき、基準の見た目(本数・速度・色)になる")]
    public float referenceEnergy;

    [Header("本数")]
    [Tooltip("基準のエネルギーのときの本数")]
    public float baseCount;
    [Tooltip("エネルギー比に対する本数の増え方。1より小さくして、大きな衝撃で粒子が爆発しないようにする(0.5〜0.7ほど)")]
    public float countExponent;
    [Tooltip("本数の上限")]
    public int maxCount;

    [Header("速度")]
    [Tooltip("基準のエネルギーのときの初速(m/s)。エネルギー比の平方根で増減する")]
    public float baseSpeed;
    [Tooltip("初速の上限(m/s)")]
    public float maxSpeed;
    [Tooltip("衝突速度に対する、初速の上限の割合(破片は、衝突の速さを超えない)")]
    public float maxSpeedRatio;

    [Header("大きさ")]
    [Tooltip("粒の表示サイズ(m)。素材で決まり、エネルギーにはほぼ依存させない")]
    public float grainSize;
    [Tooltip("エネルギー比に対する、大きさの増え方(0に近いほど、エネルギーに依存しない)")]
    public float sizeExponent;

    [Header("広がり")]
    [Tooltip("破砕率(0〜1)。大きいほど、正面から当たったときに、広く散る")]
    [Range(0f, 1f)] public float brittleness;
    [Tooltip("広がり角の最小(度)。かすめたとき")]
    public float minAngle;
    [Tooltip("広がり角の最大(度)。垂直に当たって、完全に砕けるとき")]
    public float maxAngle;

    [Header("温度(見た目用)")]
    [Tooltip("最も弱い衝撃のときの、見た目の温度(K)。色の変換の範囲は1000〜40000K")]
    public float baseTemperature;
    [Tooltip("最も強い衝撃のときの、見た目の温度(K)。物理の値ではなく、色味を決めるための値")]
    public float maxTemperature;
    [Tooltip("エネルギー比が、この値のとき、温度が基準と最大の中間になる(飽和の速さ)")]
    public float tempHalfEnergyRatio;

    [Header("輝度(HDR)")]
    [Tooltip("最も低い温度のときの、発光の倍率")]
    public float minIntensity;
    [Tooltip("最も高い温度のときの、発光の倍率")]
    public float maxIntensity;
    [Tooltip("温度の位置(0〜1)に対する、輝度の増え方。1=直線、1より大きいと、高温で急に明るくなる")]
    public float intensityExponent;

    /// <summary>鉄の装甲用の、仮の既定値。見た目を見ながら調整する。</summary>
    public static MaterialSparkProfile Steel => new MaterialSparkProfile
    {
        referenceEnergy = 1000000f,
        baseCount = 24f,
        countExponent = 0.6f,
        maxCount = 120,
        baseSpeed = 10f,
        maxSpeed = 30f,
        maxSpeedRatio = 0.5f,
        grainSize = 0.06f,
        sizeExponent = 0.1f,
        brittleness = 0.6f,
        minAngle = 2f,
        maxAngle = 85f,
        baseTemperature = 1200f,
        maxTemperature = 4200f,
        tempHalfEnergyRatio = 2f,
        minIntensity = 0.8f,
        maxIntensity = 4f,
        intensityExponent = 1f
    };
}

/// <summary>火花の計算の入力。</summary>
public struct SparkInput
{
    public float consumedEnergy;    // 装甲に奪われたエネルギー(J)
    public float impactSpeed;       // 衝突速度(m/s)
    public float alignment;         // 正面度(0=かすめた 〜 1=垂直)
    public Vector3 normal;          // 当たった面の外向きの法線
    public Vector3 outDirection;    // 跳ね返った(または抜けた)後の進行方向
    public bool penetrated;         // 貫通したか
}

/// <summary>火花の計算の結果。</summary>
public struct SparkParams
{
    public float energyRatio;   // エネルギー比 r(消費エネルギー ÷ referenceEnergy。制限後)。確認用
    public int count;       // 本数
    public float speed;     // 初速(m/s)
    public float size;      // 粒の大きさ(m)
    public float angle;     // 広がりの半角(度)
    public Vector3 axis;    // 広がりの中心の向き
    public float temperature;   // 見た目の温度(K)
    public Color color;         // 粒の色(0〜1に正規化。最大の成分が1)。明るさは含まない
    public float intensity;     // 発光の倍率(HDR)。マテリアルと光源へ、別の経路で渡す
}

/// <summary>
/// 消費エネルギーを基本に、火花の本数・速度・大きさ・広がり・向き・温度(色と輝度)を決める、純粋な関数。
/// Unityのオブジェクトに依存しないので、数値だけを変えて、結果を確かめられる。
/// </summary>
public static class SparkModel
{
    private const float MinRatio = 0.02f;
    private const float MaxRatio = 50f;
    private const float MinKelvin = 1000f;     // CorrelatedColorTemperatureToRGB の範囲
    private const float MaxKelvin = 40000f;

    public static SparkParams Compute(in SparkInput input, in MaterialSparkProfile m)
    {
        // エネルギー比(基準に対する倍率)。極端な値で、見た目が壊れないように制限する
        float r = Mathf.Clamp(input.consumedEnergy / Mathf.Max(1f, m.referenceEnergy), MinRatio, MaxRatio);
        float a = Mathf.Clamp01(input.alignment);

        // 本数・初速・大きさ
        int count = Mathf.Clamp(Mathf.RoundToInt(m.baseCount * Mathf.Pow(r, m.countExponent)), 1, Mathf.Max(1, m.maxCount));
        float speed = m.baseSpeed * Mathf.Sqrt(r);
        if (input.impactSpeed > 0f) speed = Mathf.Min(speed, input.impactSpeed * m.maxSpeedRatio);
        speed = Mathf.Min(speed, m.maxSpeed);
        float size = m.grainSize * Mathf.Pow(r, m.sizeExponent);

        // 広がり: かすめるほど細く、垂直で砕けやすいほど広く
        float angle = Mathf.Lerp(m.minAngle, m.maxAngle, a * Mathf.Clamp01(m.brittleness));

        // 向き: 貫通は、手前(法線)側へ散る。跳弾は、かすめるほど反射方向へ流れ、垂直に近いほど法線方向へ散る
        Vector3 n = input.normal.sqrMagnitude > 1e-6f ? input.normal.normalized : Vector3.up;
        Vector3 axis = n;
        if (!input.penetrated && input.outDirection.sqrMagnitude > 1e-6f)
        {
            axis = Vector3.Slerp(input.outDirection.normalized, n, a);
        }

        // 温度: エネルギー比が大きいほど高温。飽和する曲線で、上限(maxTemperature)に近づく
        float tMin = Mathf.Clamp(m.baseTemperature, MinKelvin, MaxKelvin);
        float tMax = Mathf.Clamp(Mathf.Max(m.maxTemperature, tMin), MinKelvin, MaxKelvin);
        float heat01 = r / (r + Mathf.Max(0.01f, m.tempHalfEnergyRatio));
        float temperature = Mathf.Lerp(tMin, tMax, heat01);

        // 色味: 温度から黒体放射の色へ。最大の成分を1にそろえ、明るさ(輝度)とは分ける
        Color c = Mathf.CorrelatedColorTemperatureToRGB(temperature);
        float peak = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (peak > 1e-4f) c = new Color(c.r / peak, c.g / peak, c.b / peak, 1f);
        else c = Color.white;
        c.a = 1f;

        // 輝度: 温度の位置(0〜1)から、圧縮した範囲(minIntensity〜maxIntensity)へ
        float pos = tMax > tMin ? Mathf.Clamp01((temperature - tMin) / (tMax - tMin)) : 0f;
        float intensity = Mathf.Lerp(m.minIntensity, m.maxIntensity, Mathf.Pow(pos, Mathf.Max(0.01f, m.intensityExponent)));

        return new SparkParams
        {
            energyRatio = r,
            count = count,
            speed = speed,
            size = size,
            angle = angle,
            axis = axis,
            temperature = temperature,
            color = c,
            intensity = intensity
        };
    }
}

// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System;
using UnityEngine;

/// <summary>発砲の事実。武器ごとの見た目は、データ(.asset)側のプレハブと大きさを渡して決める。</summary>
public struct FireInfo
{
    public GameObject effectPrefab;   // この武器の砲口の演出。nullなら、VfxHubに登録した標準の演出を使う
    public float scale;               // 演出の大きさの倍率。0以下は 1 として扱う
    public bool detached;             // true なら、砲口に追従させず、その場に残す。既定(false)は、砲口に追従する
}

/// <summary>当たった事実。見た目や音は、これを受け取った側が決める。</summary>
public struct HitInfo
{
    public Vector3 point;       // 当たった位置
    public Vector3 normal;      // 当たった面の法線
    public bool penetrated;     // 通ったか(falseなら弾いた)
    public float damage;
    public int attackerTeam;
    public float scale;         // 演出の大きさの倍率(口径などから決める)。0以下は 1 として扱う。火花の物理モデルを使わない演出に効く

    // 火花の物理モデルの入力。consumedEnergy が 0 以下のときは、モデルを使わず、scale だけで再生する
    public float consumedEnergy;    // 装甲に奪われたエネルギー(J)
    public float impactSpeed;       // 衝突速度(m/s)
    public float alignment;         // 正面度(0=かすめた 〜 1=垂直)
    public Vector3 outDirection;    // 跳ね返った(または抜けた)後の進行方向
}

/// <summary>
/// 車両で起きた「事実」の通知窓口。ゲームロジックは、ここで通知するだけ。
/// 演出(VehicleVfxEmitter)、音、カメラ揺れ、UI(被弾マーカー等)は、必要なものが購読する。
/// </summary>
[DisallowMultipleComponent]
public class VehicleEvents : MonoBehaviour
{
    public event Action<FireInfo> Fired;    // 発砲した
    public event Action<HitInfo> Hit;       // 被弾した
    public event Action Died;               // 撃破された

    public void RaiseFired(FireInfo info = default) => Fired?.Invoke(info);
    public void RaiseHit(HitInfo info) => Hit?.Invoke(info);
    public void RaiseDied() => Died?.Invoke();
}

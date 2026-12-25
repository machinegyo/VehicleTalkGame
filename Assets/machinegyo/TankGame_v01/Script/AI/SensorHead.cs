// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 車長の頭。砲塔とは独立して、見る向き（水平）を変える。VisionSensorのeyeに設定して使う。
public class SensorHead : MonoBehaviour
{
    public enum Mode { Scan, Look, FullScan }

    [Header("車体を警戒中心の基準にするなら車体を登録")]
    public Transform scanReference;    // 通常警戒の中心にする基準（車体）。インスペクターで車体が入ってる場合のみ。空なら親の正面。

    [Header("動き")]
    public float turnSpeed = 90f;         // 見る向きを変える速さ（度/秒）
    public float fullScanSpeed = 70f;     // 全周警戒で回る速さ（度/秒）

    [Header("通常警戒（左右に首を振る）")]
    public float scanHalfAngle = 60f;     // 正面から左右にこの角度まで振る
    public float scanPeriod = 8f;         // 1往復にかかる秒数

    public Mode CurrentMode { get; private set; } = Mode.Scan;

    private float yaw;                    // 親（車体）基準の水平角
    private bool usePoint;
    private Vector3 lookDir;
    private Vector3 lookPoint;
    private float fullScanSign = 1f;

    // 通常警戒：左右に首を振る
    public void SetScan()
    {
        CurrentMode = Mode.Scan;
    }

    // 方向（ワールド）を見る
    public void SetLookDirection(Vector3 worldDirection)
    {
        CurrentMode = Mode.Look;
        usePoint = false;
        lookDir = worldDirection;
    }

    // 位置（ワールド）を見る
    public void SetLookAt(Vector3 worldPoint)
    {
        CurrentMode = Mode.Look;
        usePoint = true;
        lookPoint = worldPoint;
    }

    // 全周警戒：ぐるぐる回って見回す。すでに回っている間に呼んでも、やり直さない
    public void SetFullScan()
    {
        if (CurrentMode == Mode.FullScan) return;
        CurrentMode = Mode.FullScan;
        fullScanSign = Random.value < 0.5f ? -1f : 1f;
    }

    void Update()
    {
        float dt = Time.deltaTime;

        switch (CurrentMode)
        {
            case Mode.Scan:
                {
                    float period = Mathf.Max(0.1f, scanPeriod);
                    float sweep = Mathf.Sin(Time.time * 2f * Mathf.PI / period) * scanHalfAngle;
                    float target = sweep;

                    if (scanReference != null && transform.parent != null)
                    {
                        // 基準の正面を、親から見た角度に直してから、振り幅を足す
                        Vector3 local = transform.parent.InverseTransformDirection(scanReference.forward);
                        target = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg + sweep;
                    }

                    yaw = Mathf.MoveTowardsAngle(yaw, target, turnSpeed * dt);
                    break;
                }
            case Mode.Look:
                {
                    Vector3 dir = usePoint ? lookPoint - transform.position : lookDir;
                    if (dir.sqrMagnitude > 0.0001f)
                    {
                        Transform parent = transform.parent;
                        Vector3 local = parent != null ? parent.InverseTransformDirection(dir) : dir;
                        float target = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                        yaw = Mathf.MoveTowardsAngle(yaw, target, turnSpeed * dt);
                    }
                    break;
                }
            case Mode.FullScan:
                yaw += fullScanSpeed * dt * fullScanSign;
                break;
        }

        transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
    }
}

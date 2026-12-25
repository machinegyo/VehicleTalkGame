// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

/// <summary>
/// 車両1両ぶんの演出係。VfxHub を使って、発砲・排煙・砂煙・被弾・撃破を出す。
/// 車両のロジックからは次のメソッドを呼ぶだけ:
///   OnPrimaryAction(), OnContact(point, normal, penetrated), OnDeactivated()
/// 速度は Rigidbody から自動取得する(なければ Transform の移動量から推定)。
/// </summary>
[DisallowMultipleComponent]
public class VehicleVfxEmitter : MonoBehaviour
{
    [Header("取り付け位置")]
    [SerializeField] private Transform primary;                 // フラッシュの位置
    [SerializeField] private Transform[] exhausts;              // 排気口
    [SerializeField] private Transform[] trackDustPoints;       // 砂煙の出る位置

    [Header("排煙")]
    [SerializeField] private float exhaustIntervalIdle = 0.35f;   // 停止時の発生間隔(秒)
    [SerializeField] private float exhaustIntervalMax = 0.08f;    // 全速時の発生間隔(秒)
    [SerializeField] private float exhaustBurstOnStart = 1.0f;    // 始動・急加速時に濃くする倍率

    [Header("砂煙")]
    [SerializeField] private float dustMinSpeed = 1.5f;            // これ以下では出さない(m/s)
    [SerializeField] private float dustIntervalAtMinSpeed = 0.25f;
    [SerializeField] private float dustIntervalAtMaxSpeed = 0.06f;
    [SerializeField] private LayerMask groundMask = ~0;            // 地面判定のレイヤー
    [SerializeField] private float groundCheckDistance = 1.5f;

    [Header("速度の基準")]
    [SerializeField] private float maxSpeed = 12f;                 // 全速の目安(m/s)

    [Header("壊れた")]
    [SerializeField] private float burstEffectScale = 1.0f;
    [Tooltip("撃破の演出を、車両の子として出し、残骸が動いても追従させる。ループする演出を入れるなら、オンのまま")]
    [SerializeField] private bool burstFollowsVehicle = true;

    [Header("被弾の火花(この車両の装甲の素材)")]
    [SerializeField] private MaterialSparkProfile armorSpark = MaterialSparkProfile.Steel;

    private Rigidbody rb;
    private Vector3 lastPos;
    private float speed;
    private float exhaustTimer;
    private float dustTimer;
    private float lastSpeed;
    private bool deactivated;
    private GameObject burstInstance;    // 撃破の演出(ループなら、ResetState で止める)

    private void Awake()
    {
        rb = GetComponentInParent<Rigidbody>();
        lastPos = transform.position;
    }

    // VehicleEvents があれば、通知を購読して自動で演出する(ロジック側から直接呼ぶ必要がなくなる)
    private VehicleEvents events;

    private void OnEnable()
    {
        events = GetComponentInParent<VehicleEvents>();
        if (events == null) return;
        events.Fired += OnPrimaryAction;
        events.Hit += HandleHit;
        events.Died += OnDeactivated;
    }

    private void OnDisable()
    {
        if (events == null) return;
        events.Fired -= OnPrimaryAction;
        events.Hit -= HandleHit;
        events.Died -= OnDeactivated;
        events = null;
    }

    private void HandleHit(HitInfo h) => OnContact(h);

    private void Update()
    {
        if (deactivated) return;

        UpdateSpeed();
        TickExhaust();
        TickDust();
    }

    // ---------- 外部から呼ぶ ----------

    /// <summary>主動作(発砲など)の瞬間に呼ぶ。武器のプレハブと大きさが渡されれば、それを使う。</summary>
    public void OnPrimaryAction(FireInfo info = default)
    {
        if (deactivated || primary == null) return;
        float s = info.scale > 0f ? info.scale : 1f;
        // 既定は、砲口の子として再生して、砲身が動いても、発生点に追従させる
        Transform follow = info.detached ? null : primary;

        if (info.effectPrefab != null)
        {
            // 武器ごとのデータで指定された演出
            VfxHub.Play(info.effectPrefab, primary.position, primary.rotation, follow, s);
        }
        else
        {
            // 指定がなければ、VfxHubに登録した標準の演出(未登録の種類は、何も出ない)
            VfxHub.Play(VfxKind.PrimaryFlash, primary.position, primary.rotation, follow, s);
            VfxHub.Play(VfxKind.PrimarySmoke, primary.position, primary.rotation, follow, s);
        }
    }

    /// <summary>
    /// 当たったときに呼ぶ。消費エネルギーなどが渡されていれば、火花の物理モデルで、本数・速度・大きさ・向き・色を決める。
    /// 渡されていない、またはプレハブに SparkEffect がなければ、scale だけで再生する。
    /// </summary>
    public void OnContact(HitInfo h)
    {
        if (deactivated) return;

        VfxKind kind = h.penetrated ? VfxKind.ContactDebris : VfxKind.ContactSpark;
        float scale = h.scale > 0f ? h.scale : 1f;
        bool useModel = h.consumedEnergy > 0f;

        SparkParams p = default;
        Vector3 axis = h.normal.sqrMagnitude > 1e-6f ? h.normal : Vector3.up;
        if (useModel)
        {
            p = SparkModel.Compute(new SparkInput
            {
                consumedEnergy = h.consumedEnergy,
                impactSpeed = h.impactSpeed,
                alignment = h.alignment,
                normal = h.normal,
                outDirection = h.outDirection,
                penetrated = h.penetrated
            }, armorSpark);
            axis = p.axis;
        }

        GameObject go = VfxHub.Play(kind, h.point, Quaternion.LookRotation(axis), null, scale);
        if (go == null || !useModel) return;

        var spark = go.GetComponent<SparkEffect>();
        if (spark != null) spark.Apply(p);    // 大きさは、モデルが決める(Apply が、ルートの大きさを 1 に戻す)
    }

    /// <summary>当たったときに呼ぶ(物理モデルを使わない、簡易版)。通ったか跳ね返ったかで見た目を変える。</summary>
    public void OnContact(Vector3 point, Vector3 normal, bool penetrated, float scale = 1f)
    {
        if (deactivated) return;
        var rot = Quaternion.LookRotation(normal);
        VfxHub.Play(penetrated ? VfxKind.ContactDebris : VfxKind.ContactSpark, point, rot, null, scale > 0f ? scale : 1f);
    }

    /// <summary>壊れたときに呼ぶ。排煙・砂煙は止まる。</summary>
    public void OnDeactivated()
    {
        if (deactivated) return;
        deactivated = true;
        burstInstance = VfxHub.Play(VfxKind.BurstEffect, transform.position, Quaternion.identity,
            burstFollowsVehicle ? transform : null, burstEffectScale);
    }

    /// <summary>復活・再配置時に状態を戻す。</summary>
    public void ResetState()
    {
        deactivated = false;
        // ループする撃破の演出を止める(まだこの車両の子のときだけ。再利用されていたら触らない)
        if (burstInstance != null && burstFollowsVehicle && burstInstance.transform.IsChildOf(transform))
            VfxHub.Stop(burstInstance);
        burstInstance = null;
        exhaustTimer = 0f;
        dustTimer = 0f;
        lastPos = transform.position;
        lastSpeed = 0f;
        speed = 0f;
    }

    // ---------- 内部 ----------

    private void UpdateSpeed()
    {
        lastSpeed = speed;
        if (rb != null)
        {
#if UNITY_6000_0_OR_NEWER
            speed = rb.linearVelocity.magnitude;
#else
            speed = rb.velocity.magnitude;
#endif
        }
        else
        {
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            speed = (transform.position - lastPos).magnitude / dt;
        }
        lastPos = transform.position;
    }

    private void TickExhaust()
    {
        if (exhausts == null || exhausts.Length == 0) return;

        float t = Mathf.Clamp01(speed / maxSpeed);
        float interval = Mathf.Lerp(exhaustIntervalIdle, exhaustIntervalMax, t);

        // 急加速したら一時的に間隔を詰めて濃くする
        float accel = (speed - lastSpeed) / Mathf.Max(Time.deltaTime, 0.0001f);
        if (accel > 2.0f) interval /= exhaustBurstOnStart + 1f;

        exhaustTimer -= Time.deltaTime;
        if (exhaustTimer > 0f) return;
        exhaustTimer = interval;

        for (int i = 0; i < exhausts.Length; i++)
        {
            var e = exhausts[i];
            if (e == null) continue;
            VfxHub.Play(VfxKind.ExhaustSmoke, e.position, e.rotation, null, Mathf.Lerp(0.8f, 1.4f, t));
        }
    }

    private void TickDust()
    {
        if (trackDustPoints == null || trackDustPoints.Length == 0) return;
        if (speed < dustMinSpeed) return;

        float t = Mathf.InverseLerp(dustMinSpeed, maxSpeed, speed);
        float interval = Mathf.Lerp(dustIntervalAtMinSpeed, dustIntervalAtMaxSpeed, t);

        dustTimer -= Time.deltaTime;
        if (dustTimer > 0f) return;
        dustTimer = interval;

        for (int i = 0; i < trackDustPoints.Length; i++)
        {
            var p = trackDustPoints[i];
            if (p == null) continue;

            // 地面に接しているときだけ出す(浮いている・空中では出さない)
            if (!Physics.Raycast(p.position + Vector3.up * 0.2f, Vector3.down,
                    out RaycastHit hit, groundCheckDistance, groundMask, QueryTriggerInteraction.Ignore))
                continue;

            VfxHub.Play(VfxKind.DustTrail, hit.point, Quaternion.LookRotation(Vector3.up), null, Mathf.Lerp(0.7f, 1.5f, t));
        }
    }
}

// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 砲手への指示の種類。指示待ち: 車長の割り当てに従う / 自由判断: 砲手が自分の観測から決める / 保留: 撃たない
public enum GunnerOrder { SensorHeadAssigned, SelfDecide, Hold }

// 砲手の判断：指示に応じた目標の扱い、狙う点、照準が定まったかどうか。
// 砲塔や砲身は動かさず、発射もしない(使う側が行う)
public class Gunner
{
    private readonly Transform body;          // 本体(伝達の方向の起点)
    private readonly VisionSensor sensor;     // 砲手の目。なければ null
    private readonly TargetMemory memory;     // なければ null

    private readonly bool startWithSelfDecide;     // 各個判断: 車長の割り当てに戻さない
    private readonly bool allowSelfDecide;         // 車長の目標がなくなったら、自分で判断する
    private readonly float noAssignFreeTime;       // 車長の目標がない状態が、この秒数続いたら自分で判断する
    private readonly float acquireTime;            // 目標を捉え続けてから、撃てるようになるまでの秒数
    private readonly float lockGrace;              // 一瞬見失っても、ロックを保つ猶予(秒)

    public GunnerOrder Order { get; private set; }
    public bool CanSee => sensor != null && sensor.canSee;
    public bool IsLocked => lockTimer >= acquireTime;

    private float lockTimer;
    private float lostTimer;
    private float noAssignTimer;
    private float nextSelfPickTime;
    private ActorIdentity pendingTarget;    // 自分で選んだ候補(まだ判断中)
    private float pendingSince;               // その候補を選び始めた時刻

    public Gunner(Transform body, VisionSensor sensor, TargetMemory memory, GunnerOrder initialOrder,
                  bool startWithSelfDecide, bool allowSelfDecide, float noAssignFreeTime,
                  float acquireTime, float lockGrace)
    {
        this.body = body;
        this.sensor = sensor;
        this.memory = memory;
        this.startWithSelfDecide = startWithSelfDecide;
        this.allowSelfDecide = allowSelfDecide;
        this.noAssignFreeTime = noAssignFreeTime;
        this.acquireTime = acquireTime;
        this.lockGrace = lockGrace;
        Order = startWithSelfDecide ? GunnerOrder.SelfDecide : initialOrder;
    }

    public void SetOrder(GunnerOrder order)
    {
        Order = order;
        // 指示待ちに戻すときは、車長の割り当てを砲手のセンサーに戻す
        if (order == GunnerOrder.SensorHeadAssigned && sensor != null && memory != null)
        {
            sensor.SetTarget(memory.CurrentTarget);
        }
    }

    public void ResetLock()
    {
        lockTimer = 0f;
        lostTimer = 0f;
    }

    // 毎回呼ぶ
    public void Update()
    {
        UpdatePreOrder();
        UpdateSelfTarget();
        UpdateLock();
    }

    // 狙う点。自分で捉えていればその点を使い、捉えていなければ車両の記憶(捜索の手がかり)を使う
    public bool TryGetAimPosition(out Vector3 p)
    {
        if (CanSee && sensor.TryGetAimPoint(out p)) return true;
        // 捉えていなければ、車長からの伝達の方向を、探す手がかりにする(方向だけなので、距離は仮の100m先)
        if (memory != null && memory.TryGetCueDirection(out Vector3 cue))
        {
            p = body.position + cue * 100f;
            return true;
        }

        p = Vector3.zero;
        return memory != null && memory.TryGetAimPosition(out p);
    }

    // 事前指示: 車長の目標がなくなって一定時間たったら自由判断。車長の目標が戻ったら、指示待ちに戻す
    private void UpdatePreOrder()
    {
        if (!allowSelfDecide || memory == null) return;

        if (memory.CurrentTarget == null)
        {
            noAssignTimer += Time.deltaTime;
            if (Order == GunnerOrder.SensorHeadAssigned && noAssignTimer >= noAssignFreeTime)
            {
                SetOrder(GunnerOrder.SelfDecide);
            }
        }
        else
        {
            noAssignTimer = 0f;
            if (Order == GunnerOrder.SelfDecide && !startWithSelfDecide) SetOrder(GunnerOrder.SensorHeadAssigned);
        }
    }

    // 自由判断のときは、自分の観測から目標を選び直す(1秒ごと)
    private void UpdateSelfTarget()
    {
        if (Order != GunnerOrder.SelfDecide || sensor == null || memory == null || Time.time < nextSelfPickTime) return;
        nextSelfPickTime = Time.time + 1f;

        // 同じ標的を、判断の遅れの間ずっと選び続けたときだけ、目標にする
        ActorIdentity pick = memory.PickSelfTarget(sensor);
        if (pick != pendingTarget)
        {
            pendingTarget = pick;
            pendingSince = Time.time;
        }

        float decisionDelay = Mathf.Lerp(1f, 0.3f, memory.GunnerSkill);    // 熟練度から決める(0: 新兵 1秒、1: 熟練 0.3秒)
        ActorIdentity confirmed = (pick != null && Time.time - pendingSince >= decisionDelay) ? pick : null;
        if (sensor.Target != (confirmed != null ? confirmed.transform : null))
        {
            sensor.SetTarget(confirmed);
        }
    }

    // 目標を捉えている時間を数える。自分のセンサーだけで判定し、一瞬の見失いではリセットしない
    private void UpdateLock()
    {
        if (CanSee)
        {
            lockTimer += Time.deltaTime;
            lostTimer = 0f;
        }
        else
        {
            lostTimer += Time.deltaTime;
            if (lostTimer > lockGrace) lockTimer = 0f;
        }
    }
}

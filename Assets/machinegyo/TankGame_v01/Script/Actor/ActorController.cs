// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
// ゲーム内の照準用。空気抵抗なしの放物線で、仰角を求める
public class ActorController : MonoBehaviour, IHittable
{
    // IHittable
    public int TeamId => TryGetComponent(out ActorIdentity id) ? id.teamId : -1;
    public float ArmorThicknessMm => vehicleData.armorThicknessMm;

    // エフェクト
    private VehicleEvents events;
    private FireInfo fireInfo;

    // 共通
    private ProjectileLauncher launcher;
    public GameObject projectilePrefab;
    public GameObject emitPoint;

    private GunElevation barrel;

    public Transform scopeAnchor;    // スコープ時のカメラ位置。TpsCameraのscopeTargetに入れているものと同じ物を、各車両で設定する
    public bool IsDead => isDead;
    private bool isPlayer => Control == ControlMode.Player;    // Control を見る読み取り専用
    public enum ControlMode { Player, AI }
    // 生成直後にプレイヤー扱いにならないよう、初期値をAIに
    public ControlMode Control { get; private set; } = ControlMode.AI;
    private Vector3 lastHitNormal = Vector3.up;  // 前回の地形法線（初期値は水平）

    // 車両の性能
    public VehicleData vehicleData;           // プレハブごとに割り当てるScriptableObject
    private float currentHitPoint;            // 実行時のHPはScriptableObjectを直接減らさずここで持つ
    private float currentSpeed = 0f;        　// 現在の速度

    // NPCの挙動パラメーター
    private float stopDistance = 20.0f;     // ターゲットの追尾を停止する距離
    private float safeDistance = 5.0f;      // ターゲットが近すぎたら距離を置く距離
    private float maxTriggerDistance = 200.0f;  // 射撃可能距離

    //private float separationDistanceThreshold = 30.0f;  // 分離を始める距離の閾値
    public float agentSpeed = 15.0f;                    // エージェントの移動速度

    private NavMeshAgent navAgent;

    // ステート用
    [Header("AIステート")]
    public AIState state = AIState.Idle;        // 初期ステート（個体ごとにInspectorで変えられる）
    public float reactionTimeIdle = 1.0f;       // 待機中に発見するまでの反応時間
    public float reactionTimeSearch = 0.3f;     // 捜索中に再発見するまでの反応時間
    public float lostSightDelay = 0.5f;         // 見失ってから交戦をやめるまでの猶予
    public float searchDuration = 15f;          // 目的地に着いてから数える、捜索を続ける時間の上限
    private float searchTotalTimer = 0f;        // Search に入ってから数える、捜索を続ける時間
    public float searchTotalMax = 60f;　　　　　// Search に入ってから数える、捜索を続ける時間の上限
    public float searchArriveDistance = 8f;     // 捜索地点に着いたとみなす距離
    public float searchSpeedRatio = 0.7f;       // 捜索中の移動速度の割合
    private float seenTimer = 0f;
    private float lostTimer = 0f;
    private float searchTimer = 0f;
    public enum AIState { Idle, Engage, Search, Alert }    // ステートの種類
    public enum EngageStyle { StopAndShoot, Chase }
    public enum EngagePhase { Hold, Relocate, Retreat, Cover, Advance, Evade, Reaim, Rout }
    private enum SpotKind { Cover, HullDown, Exposed }
    private struct Spot { public Vector3 pos; public float cost; }
    public enum Routine { Hold, Patrol }
    public enum PatrolMode { Loop, PingPong, Once }

    [Header("交戦")]
    public EngageStyle engageStyle = EngageStyle.StopAndShoot;    // 停止射撃（基本）/ 追撃（常に追い続ける）
    public float holdRangeRatio = 0.9f;       // 射程のこの割合以内なら、止まって撃つ
    public float holdResumeRatio = 1.1f;      // 射程のこの割合を超えたら、動き出す
    public float holdLostSightTime = 0.5f;    // 射線がこの秒数以上切れたら、動き出す
    private bool holding = false;             // 今、停止射撃で止まっているか
    private float noLineTimer = 0f;

    [Header("撃ったら動く")]
    public float relocateDistance = 35f;          // 横へ動く距離
    public float relocateArriveDistance = 6f;     // 着いたとみなす距離
    public float relocateMaxTime = 8f;            // 移動にかける最大の秒数
    public float relocateSpeedRatio = 0.6f;       // 移動の速度の割合
    public float triggerSpeedLimit = 4f;             // 停止射撃タイプは、この速度以下でないと撃たない
    private EngagePhase phase = EngagePhase.Hold;

    private Vector3 phaseDest;
    private float phaseTimer = 0f;
    private float coverWait = 0f;
    private bool advanceIsHullDown = false;
    private int coverRayMask;
    private readonly List<Spot> spotBuffer = new List<Spot>();

    [Header("停止射撃中の向き")]
    public float hullFacingTolerance = 30f;    // 標的の方向からこの角度以内なら、車体の向きは変えない

    [Header("開けた場所での後退")]
    public float backoffDistance = 20f;       // 下がる距離
    public float backoffConeAngle = 30f;      // 標的と反対の方向から、この角度の範囲で探す（±この角度）

    [Header("遮蔽と再進出")]
    public float hullHeight = 1.3f;           // 車体の高さ（遮蔽判定のレイの高さ）
    public float turretHeight = 2.3f;         // 砲塔・車長の目の高さ
    public float[] spotRadii = { 20f, 40f, 60f };    // 遮蔽を探す距離
    public float retreatSpeedRatio = 0.9f;
    public float retreatMaxTime = 10f;
    public float coverWaitMin = 0.5f;         // 装填後、隠れたまま待つ秒数（最小）
    public float coverWaitMax = 2.0f;         // 同（最大）
    public float advanceSpeedRatio = 0.7f;
    public float advanceMaxTime = 12f;

    [Header("被弾への反応")]
    public float firstHitUncertainty = 90f;   // 最初の被弾で分かる方向の誤差（±度）
    public float uncertaintyDecay = 0.65f;    // 被弾ごとに、誤差に掛ける倍率
    public float minHitUncertainty = 15f;     // これ以上は、精度が上がらない
    public float alertDuration = 10f;         // 警戒を続ける時間。alertLookTimeのあと一周見終える時間が必要。短いと見終わる前に終わる。
    private Vector3 alertDirection = Vector3.forward;
    private float alertTimer = 0f;
    private readonly ImpactSourceEstimator impactSourceEstimator = new ImpactSourceEstimator();
    [SerializeField] private float alertTurretDelay = 1.0f;    // 被弾してから、砲塔が反応して動き出すまでの秒数
    private bool alertTurretReacted = false;                   // 反応して、動き出したか

    [Header("被弾して位置を変える")]
    public float evadeAssumedRange = 120f;    // 撃った相手までの距離の仮定（遮蔽の判定に使う）
    public float evadeMaxTime = 6f;           // 移動にかける最大の秒数
    public float evadeSpeedRatio = 1.0f;
    public float evadeCooldown = 8f;          // 一度動いたら、この秒数は、また動かない
    private float nextEvadeTime = 0f;

    [Header("仰角・俯角の限界")]
    public float aimLimitMargin = 1.0f;       // 限界の少し手前で「届かない」と判断する余裕（度）
    public float unreachableAimTime = 1.5f;   // 届かない状態がこの秒数続いたら、対処する
    private bool aimOutOfLimits = false;
    private float aimLocalAngle = 0f;
    private float aimOutTimer = 0f;

    [Header("撃てる位置への移動")]
    public float aimSpotMargin = 2.0f;           // 位置の判断では、角度に余裕を多めに見る（度）。車体のロールを無視した推定のため
    public float[] reaimRadii = { 8f, 16f, 30f };    // 近い所から探す
    public float reaimMaxTime = 8f;
    public float reaimSpeedRatio = 0.7f;
    public int maxReaimAttempts = 3;             // 移動しても撃てない場合はEngagePhase{ Rout }
    private int aimFailCount = 0;

    [Header("撃てない時の対処")]
    public float aimChaseMinDistance = 50f;    // これ以上遠ければ、まず詰める
    public float aimChaseTime = 6f;
    public float routSpeedRatio = 1.0f;
    public float routMaxTime = 12f;
    public float routWaitTime = 8f;            // 敗走先で隠れて待つ秒数
    public float[] routRadii = { 40f, 70f, 100f };
    private float chaseUntil = 0f;
    private bool aimChaseTried = false;

    // TargetMemory用
    private VisionSensor vision;
    private TargetMemory memory;
    private TurretTraverse turret;
    [SerializeField] private GunnerOrder gunnerOrder = GunnerOrder.SensorHeadAssigned;
    public GunnerOrder CurrentGunnerOrder => gunner != null ? gunner.Order : gunnerOrder;
    private Gunner gunner;    // 砲手の判断。設定値は、このクラスのInspectorの値を渡す

    [Header("事前指示")]
    [SerializeField] private bool startWithSelfDecide = false;     // 各個判断: 最初から砲手が自分の観測で判断する。車長の割り当てに戻さない
    [SerializeField] private bool allowGunnerSelfDecide = false;   // 車長の目標がなくなったら、砲手に任せる
    [SerializeField] private float noAssignFreeTime = 2f;          // 車長の目標がない状態が、この秒数続いたら砲手に任せる

    public void SetGunnerOrder(GunnerOrder order)
    {
        if (gunner != null) gunner.SetOrder(order);
        else gunnerOrder = order;    // Start より前は、初期値として持っておく
    }

    private SensorHead commander;
    private VisionSensor gunnerSensor;
    [SerializeField] private float gunnerAcquireTime = 1.0f;    // 砲手が目標を捉え続けてから、撃てるようになるまでの秒数
    [SerializeField] private float gunnerLockGrace = 0.3f;      // 一瞬見失っても、ロックを保つ猶予（秒）
    [SerializeField] private float alertLookTime = 1.5f;    // 被弾方向や最後の目撃位置を注視している時間。過ぎたら全周警戒へ

    [Header("平時の行動")]
    public Routine routine = Routine.Hold;
    public PatrolMode patrolMode = PatrolMode.Loop;
    public Transform[] waypoints;               // 巡回する地点（シーン上の空オブジェクト）
    public float waitAtWaypoint = 2f;           // 地点に着いてから、次へ向かうまでの待ち時間
    public float routineArriveDistance = 8f;    // 地点に着いたとみなす距離
    public float routineSpeedRatio = 0.6f;      // 平時の移動速度の割合（最高速度に対して）
    private int waypointIndex = 0;
    private bool patrolForward = true;
    private float waitTimer = 0f;
    private bool routineArrived = false;    // 今の巡回地点に着いて、待っているか

    private PathDriver driver;
    private TrackedLocomotion loco;    // 付いていれば、物理で動く。付いていなければ、従来の移動
    private ActorIdentity selfId;

    [Header("車間距離")]
    public float trafficLookRange = 200f;     // この距離より先の車両は見ない(最高速度での制動距離より長くする)
    public float trafficStopGap = 1.5f;       // 止まるときに、残しておく隙間(m)
    public float trafficSideMargin = 0.8f;    // 進路の左右に、余裕として見る幅(m)
    public float trafficLeadTrust = 0.7f;     // 先行車の速度を、どれだけ当てにするか(0〜1)。急に止まる場合に備えて、1より下げる
    public float trafficLimitRatio = 1f;      // 確認用: 1より小さければ、車間距離で速度を制限中

    public float avoidScanRange = 25f;         // 横ずらしを考えるときに、前方のどこまでの車両を見るか(m)
    public float avoidMaxOffset = 5f;          // 通常の横ずらしの上限(m)
    public float detourMaxOffset = 10f;        // 詰まったときに許す、大きな迂回の上限(m)
    public float detourDelay = 2f;             // 詰まってから、大きな迂回を許すまでの秒数
    public float avoidApproachSlope = 0.4f;    // 横ずらしを増やす速さ(進む速さに対する割合。最低2m/s)
    public float avoidReturnSlope = 0.15f;     // 横ずらしを戻す速さ(割合)。小さいほど、すれ違った後も、車体の後ろが接触しにくい
    public float trafficOffset = 0f;           // 確認用: 今の横ずらし量(右が+)
    public float blockedTime = 0f;             // 確認用: 詰まっている時間
    public float avoidWindow = 12f;    // 最寄りの障害物から、この範囲(m)の車両だけを同時に避ける。奥は、近づいてから考える

    public float trafficLimitMargin = 0.3f;   // 速度を制限する側の、進路の余裕(m)。回避の余裕(trafficSideMargin)より小さくする
    public float trafficPassBand = 3f;        // 進路のすぐ外で、速度を抑える幅(m)
    public float trafficPassRange = 15f;      // すぐ横を通るときに、速度を抑える範囲(m)
    public float trafficPassSpeed = 6f;       // すぐ横を通るときの、速度の上限(m/s)

    public bool dbgEdgeBraking;    // 確認用: 縁の安全装置が、ブレーキをかけているか

    public float trafficReactionTime = 0.4f;    // 制動を始めるまでの反応時間(秒)。速いほど、手前から減速する(0で従来どおり)

    private float departUntil = 0f;     // 出発したばかりの優先を、いつまで保つか
    private float partialTimer = 0f;    // 部分経路の終点で、足止めされている時間

    public float trafficYawAllowance = 0.5f;   // 横ずらし中に車体が傾く分の余裕(m)。自分の横の張り出しに足す
    public float avoidPassedMargin = 0.5f;     // 相手が完全に後ろへ通り過ぎたと判断するまでの余裕(m)

    // 停止の診断用
    private float dbgRawX, dbgRawZ;    // Drive が出した入力(車間距離の制限の前)
    private bool dbgHasDest;           // 移動先があったか
    private float stallTimer = 0f;
    private ActorIdentity dbgBlocker;
    private float dbgBlockerAlong, dbgBlockerSide, dbgBlockerAllowed;
    private string dbgPickInfo = "";

    private float avoidOffsetCur = 0f;
    private int avoidSide = 0;
    private float avoidSideUntil = 0f;
    private float blockedTimer = 0f;

    [Header("渋滞からの復帰(後退して間隔を空け、やり直す)")]
    public float recoverDelay = 3f;            // 詰まってから、後退を始めるまでの基準の秒数(譲る側)
    public float recoverPatience = 4f;         // 譲る側でないときに、さらに待つ秒数
    public float recoverBackMargin = 1f;       // 旋回の余裕に足す隙間(m)
    public float recoverBackMax = 12f;         // 1回で下がる距離の上限(m)
    public float recoverReverseSpeed = 4f;     // 後退の速さ(m/s)
    public float recoverHoldMin = 1f;          // 下がった後に待つ秒数(最小)
    public float recoverHoldMax = 3f;          // 同(最大)。ランダムにして、双方が同時に動き出さないようにする
    public int recoverMaxAttempts = 3;         // この回数やり直しても詰まったら、巡回地点を諦めて次へ

    private enum Recover { None, Back, Hold }
    private Recover recoverState = Recover.None;
    private Vector3 recoverStartPos;
    private float recoverBackDist, recoverTimer, recoverHoldTime;
    private float recoverJitter = -1f;
    private float recoverCooldownUntil = 0f;
    private float unblockedTime = 0f;
    private int recoverAttempts = 0;
    private ActorIdentity corridorBlocker;    // 進路を塞いでいる、一番近い車両

    [Header("その場旋回の事前確認")]
    public float pivotBlockDelay = 1.5f;       // 旋回できない状態が、この秒数続いたら、押しのけ要求・後退に進む
    public float pivotPivotRegionMargin = 0.3f;    // 旋回の円に足す余裕(m)

    private float pivotBlockedTimer = 0f;
    private ActorIdentity pivotBlocker;
    public bool dbgPivotBlocked;    // 確認用

    [Header("別経路(後退してもだめなとき、塞いでいる車両を回る中継点を使う)")]
    public float detourRadiusExtra = 6f;      // 中継点を置く距離: 相手と自分の旋回半径の和に、これ(m)を足す
    public float detourViaArrive = 7f;        // 中継点に着いたとみなす距離
    public float detourViaMaxTime = 20f;      // 中継点を目指す最長の秒数
    public int detourAfterAttempts = 1;       // 後退でのやり直しが、この回数失敗したら、別経路を試す

    private bool viaActive = false;
    private Vector3 viaPoint;
    private float viaTimer = 0f;
    private Vector3 lastDest;
    private bool hasLastDest = false;
    private ActorIdentity recoverBlocker;

    [Header("押しのけ要求(止まっている味方に、脇へ寄ってもらう)")]
    public float yieldRequestWait = 6f;       // 要求した後、相手が動くのを待つ秒数。過ぎたら、自分が下がる
    public float yieldMoveMargin = 1.5f;      // 脇へ寄るときの、通り道との隙間(m)
    public float yieldMaxHold = 12f;          // 脇に寄っている最長の秒数
    public float yieldPassDistance = 8f;      // 要求した車両が、これ以上先へ進んだら(通過後)、元の位置へ戻る
    public float yieldCooldown = 5f;          // 戻った後、次の要求を受けるまでの秒数

    private enum YieldState { None, Moving, Waiting, Returning }
    private YieldState yieldState = YieldState.None;
    private ActorController yieldFor;          // 要求してきた車両
    private Vector3 yieldDest, yieldHome;
    private float yieldTimer, yieldCooldownUntil;

    [Header("汎用の詰まり検出(動こうとしているのに動けない)")]
    public float stuckWindow = 3f;          // この秒数の間、動こうとして、ほとんど動けなければ、詰まりとみなす
    public float stuckMoveMin = 0.5f;       // 動いた距離が、これ(m)未満で、
    public float stuckTurnMin = 5f;         // 回った角度が、これ(度)未満なら、動けていない
    public float stuckForgetTime = 20f;     // この秒数、詰まらなければ、詰まりの回数を忘れる

    private Vector3 stuckRefPos;
    private float stuckRefYaw, stuckRefTime;
    private bool stuckRefValid = false;
    private int stuckCount = 0;
    private float lastStuckTime = -999f;

    private struct Obst
    {
        public float oMin, oMax;   // 基準の線に対する、相手の横の範囲(右が+)。砲身を含む
        public float dist;         // 自分の前端から、相手の手前の端までの距離(進行方向)。0以上
        public float allowed;      // 許される速さ(m/s)
        public ActorIdentity who;
    }
    private readonly List<Obst> obstBuffer = new List<Obst>();
    private readonly List<float> offsetCandidates = new List<float>();

    private bool wasOnMesh = true;
    private float offMeshSince = 0f;
    public bool edgeProbe = true;

    // プレイヤー用
    private bool isTriggerButton = false;  // Input用フラグ
    private bool isDead = false;    // 勝敗判定用
    // 撃破で止めた部品と、止める前の enabled(Revive で元に戻す)
    private readonly List<(Behaviour comp, bool wasEnabled)> deathSuspended = new List<(Behaviour, bool)>();

    // Input System用
    private Vector2 moveInput = Vector2.zero;
    private bool isBraking = false;
    private Vector2 lookDelta = Vector2.zero;    // スコープ中のマウス移動量。Update で貯めて、FixedUpdate で使う

    [Header("プレイヤーの照準")]
    public float aimCastRadius = 0.3f;       // 砲塔のない車両が使う、狙点の判定の半径(砲塔があれば、砲塔の設定を使う)
    public float aimMaxDistance = 3000f;     // 同、距離

    void Start()
    {
        barrel = GetComponentInChildren<GunElevation>();

        // vehicleDataの最初の武装(weapons[0])
        WeaponData weapon = vehicleData.weapons[0];
        if (weapon == null || weapon.compatibleProjectiles == null)
        {
            Debug.LogError($"{name}: {vehicleData.name} の weapons[0] か compatibleProjectiles が未設定です", this);
            enabled = false;
            return;
        }
        ProjectileData projectile = weapon.compatibleProjectiles[weapon.defaultProjectileIndex];
        launcher = new ProjectileLauncher(projectile, emitPoint, weapon.reloadTime, null);  // ProjectileLauncher には、エフェクトのプレハブを渡さない(VfxHub経由で出すため、二重になる)

        // 反動: 設定が足りなければ、反動なしで続ける
        string recoilMissing = weapon.MissingRecoilFields();
        if (recoilMissing.Length > 0)
        {
            Debug.LogError($"{name}: {weapon.name} の反動の項目が未設定です(反動なしで続けます): {recoilMissing}", this);
        }
        else if (barrel != null)
        {
            barrel.SetupRecoil(weapon.recoilMass, weapon.recoilStroke, weapon.recoilReturnTime);
            recoilMomentum = weapon.RecoilMomentum(projectile);
        }

        // エフェクト(WeaponData を取得したあとに)
        events = GetComponent<VehicleEvents>();
        fireInfo = new FireInfo
        {
            effectPrefab = weapon.muzzleFlashPrefab,
            scale = weapon.muzzleEffectScale
        };

        currentHitPoint = vehicleData.hitPoint;

        // 初期の操作モードだけは、今はタグから決める
        Control = CompareTag("Player") ? ControlMode.Player : ControlMode.AI;

        // AI用の部品は、操作主体に関係なく、全車両で取得しておく（付いていなければnull）
        navAgent = GetComponent<NavMeshAgent>();
        // NavMeshAgentから進行方向だけ取得したい
        if (navAgent != null)
        {
            navAgent.updatePosition = false;  // エージェントが位置を更新しないようにする
            navAgent.updateRotation = false;  // エージェントが回転を更新しないようにする
            navAgent.updateUpAxis = false;    // 起伏追従のため上方向の自動固定を解除する
            navAgent.speed = agentSpeed;
        }

        // TargetMemory用
        vision = GetComponent<VisionSensor>();
        // 砲手のセンサー：自分の子のうち、車長用（vision）以外のVisionSensor
        foreach (VisionSensor sensor in GetComponentsInChildren<VisionSensor>())
        {
            if (sensor != vision)
            {
                gunnerSensor = sensor;
                break;
            }
        }
        memory = GetComponent<TargetMemory>();
        gunner = new Gunner(transform, gunnerSensor, memory, gunnerOrder,
                            startWithSelfDecide, allowGunnerSelfDecide, noAssignFreeTime,
                            gunnerAcquireTime, gunnerLockGrace);
        turret = GetComponentInChildren<TurretTraverse>();
        commander = GetComponentInChildren<SensorHead>();

        // PathDriver用（プレイヤー操作の車両には、自動では付けない）
        driver = GetComponent<PathDriver>();
        if (driver == null && !isPlayer)
        {
            driver = gameObject.AddComponent<PathDriver>();
        }

        coverRayMask = ~LayerMask.GetMask("Vehicle");
        loco = GetComponent<TrackedLocomotion>();
        selfId = GetComponent<ActorIdentity>();
        if (selfId != null && emitPoint != null) selfId.SetGunLengthFromMuzzle(emitPoint.transform.position);
    }

    void FixedUpdate()
    {
        if (loco != null) currentSpeed = loco.ForwardSpeed;    // AIの判断や経路追従が使う速度を、実測に合わせる

        if (Control == ControlMode.Player)
        {
            HandlePlayerControl();
        }
        else
        {
            HandleAIControl();
        }
    }

    // マウスの移動量はフレームごとの値なので、Update で読む
    void Update()
    {
        TpsCamera cam = TpsCamera.tpsCamera;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (!isPlayer || cam == null || !cam.isScoping || mouse == null || Time.timeScale == 0f)
        {
            lookDelta = Vector2.zero;    // 使わない間の移動量は、持ち越さない
            return;
        }
        lookDelta += mouse.delta.ReadValue();
    }

    // 共通の移動・地形追従処理（x=旋回入力, z=前後入力）
    private void Move(float x, float z, bool brake = false)
    {
        if (loco != null)
        {
            MoveWithLocomotion(x, z, brake);
            return;
        }

        // 旋回（速度が出ているときの旋回はゆっくり）
        float speedRatio = Mathf.Abs(currentSpeed) / vehicleData.maxSpeed;
        float currentRotateSpeed = vehicleData.maxTurnSpeed * (1f - speedRatio * vehicleData.speedTurndecelerationRate);
        Quaternion TurnedRotation = transform.rotation * Quaternion.Euler(Vector3.up * x * currentRotateSpeed * Time.deltaTime);

        // 地形の法線に合わせる
        int layerMask = ~LayerMask.GetMask("Vehicle");
        RaycastHit hitvalue;
        if (Physics.SphereCast(transform.position + Vector3.up * vehicleData.groundCheckOffset, vehicleData.sphearCastRadius, Vector3.down, out hitvalue, vehicleData.groundCheckDistance, layerMask))
        {
            lastHitNormal = hitvalue.normal;    // 法線を保存
            Debug.DrawRay(hitvalue.point, hitvalue.normal * 3f, Color.red);

            Vector3 newForward = Vector3.ProjectOnPlane(TurnedRotation * Vector3.forward, hitvalue.normal).normalized;
            Quaternion huggedRotation = Quaternion.LookRotation(newForward, hitvalue.normal);
            Quaternion finalRotation = Quaternion.Slerp(TurnedRotation, huggedRotation, vehicleData.huggingRotateSpeed);
            transform.rotation = finalRotation;
        }
        else
        {
            transform.rotation = TurnedRotation;
        }

        // 斜度から最高速度を計算
        float slope = Vector3.Angle(lastHitNormal, Vector3.up);

        // 前進方向が下り坂かどうか判定（前進・後退を考慮）
        Vector3 moveDirection = currentSpeed >= 0f ? transform.forward : -transform.forward;
        float downhillFactor = Vector3.Dot(moveDirection, Vector3.down);
        float slopeMultiplier;

        // 下りならdownhillFactorがプラス、上りならマイナス
        if (downhillFactor > 0f)
        {
            // 下り：速度が増す
            slopeMultiplier = 1f + downhillFactor * vehicleData.slopeSpeedBoost;
        }
        else
        {
            // 上り：速度が落ちる
            slopeMultiplier = Mathf.Max(vehicleData.minSpeedMultiplier, 1f - Mathf.Clamp01(slope / vehicleData.maxClimbAngle));
        }
        float targetSpeed = vehicleData.maxSpeed * slopeMultiplier * (brake ? 0f : z);

        // 加速・減速：目標の速度が、今より遅い（または逆向き）なら減速度、速いなら加速度を使う
        bool speedingUp = Mathf.Abs(targetSpeed) > Mathf.Abs(currentSpeed)
                          && (currentSpeed == 0f || Mathf.Sign(targetSpeed) == Mathf.Sign(currentSpeed));
        float rate = brake ? vehicleData.brakeDeceleration
                   : (speedingUp ? vehicleData.acceleration : vehicleData.deceleration);
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * Time.deltaTime);

        // 前後移動
        Vector3 wantedPosition = transform.position + (transform.forward * currentSpeed * Time.deltaTime);

        // NPCのみ：進む先がNavMesh外なら、その場で止まる（安全装置）
        if (edgeProbe && !isPlayer && driver != null && Mathf.Abs(currentSpeed) > 0.01f)
        {
            Vector3 dir = currentSpeed > 0f ? transform.forward : -transform.forward;
            Vector3 probe = transform.position + dir * 3f;   // 3m先を調べる（車体長等から決めたい）

            bool aheadOk = driver.IsWalkableXZ(probe);
            bool hereOk = driver.IsWalkableXZ(transform.position);

            if (hereOk && !aheadOk)
            {
                //bool near = NavMesh.SamplePosition(probe, out NavMeshHit ph, 15f, new NavMeshQueryFilter { agentTypeID = navAgent != null ? navAgent.agentTypeID : 0, areaMask = NavMesh.AllAreas });
                //Debug.LogWarning($"[縁プローブ停止] {name} 3m先のメッシュまで={(near ? ph.distance : -1):F2}m 高さ差={(near ? probe.y - ph.position.y : 0):F2} 前方のy成分={transform.forward.y:F2}");
                ////Debug.LogWarning($"[縁プローブ停止] {name} 位置={transform.position} 3m先={probe}");
                currentSpeed = 0f;
                wantedPosition = transform.position;
            }
        }

        // 地形の高さに合わせる
        wantedPosition.y = Terrain.activeTerrain.SampleHeight(wantedPosition) + vehicleData.hoverHeight;
        transform.position = wantedPosition;
    }

    private float recoilMomentum;    // 1発ぶんの反動の運動量(N・s)。0なら反動なし

    // 発射して、撃てたら砲に反動を伝える
    private bool TryFire()
    {
        if (!launcher.Fire(TeamId, isPlayer, gameObject)) return false;
        if (barrel != null && recoilMomentum > 0f) barrel.Recoil(recoilMomentum);
        events?.RaiseFired(fireInfo);
        return true;
    }

    protected virtual void HandlePlayerControl()
    {
        float x = moveInput.x;   // 旋回 (A/D)
        float z = moveInput.y;   // 前後 (W/S)

        if (isTriggerButton)
        {
            TryFire();    // 発射
        }
        launcher.Update();

        Move(x, z, isBraking);

        // スコープ中はマウスで直接動かし、それ以外はレティクルの先を狙う
        TpsCamera cam = TpsCamera.tpsCamera;
        if (cam == null) return;    // カメラがなければ、照準は動かさない

        if (cam.isScoping)
        {
            AimManually();
        }
        else
        {
            AimAtReticle(cam);
        }
    }

    private void AimManually()
    {
        Vector2 delta = lookDelta;
        lookDelta = Vector2.zero;    // 一度使ったら空にする(二重に適用しない)
        if (turret != null) turret.RotateManually(delta.x);
        barrel.RotateManually(delta.y);
    }

    private void AimAtReticle(TpsCamera cam)
    {
        // レティクルの先の座標を取得(砲塔と砲身で、同じ点を狙う)
        float radius = turret != null ? turret.sphereCastRadius : aimCastRadius;
        float distance = turret != null ? turret.maxDistance : aimMaxDistance;
        Vector3 lookAtPos = cam.GetLookAtPos(radius, distance);
        if (turret != null) turret.SetAimPosition(lookAtPos);
        Debug.DrawRay(lookAtPos, Vector3.right, Color.red);
        Debug.DrawRay(lookAtPos, Vector3.up, Color.green);
        Debug.DrawRay(lookAtPos, Vector3.forward, Color.blue);

        // 軌道計算して、届く場合は砲身を向ける
        Vector3 muzzle = emitPoint.transform.position;
        if (Ballistics.TryGetLaunchDirection(muzzle, lookAtPos, launcher.GetProjectileSpeed(), out Vector3 aimDirection))
        {
            barrel.SetAimPosition(muzzle + aimDirection * 1000f);
        }
    }

    public EngagePhase Phase => phase;
    public bool IsHolding => holding;
    public bool IsGunnerLocked => gunner != null && gunner.IsLocked;
    protected virtual void HandleAIControl()
    {
        UpdateAIState();
        UpdateCommander();
        gunner.Update();

        // 照準と射撃：警戒中は撃たれた方向を向く。発砲は、交戦中で、今見えているときだけ
        if (state == AIState.Alert)
        {
            // 反応時間が過ぎたら、撃たれた方向へ向ける。一度反応したら、警戒が終わるまで保つ
            if (alertTimer >= alertTurretDelay)
            {
                alertTurretReacted = true;
            }
            if (turret != null)
            {
                if (alertTurretReacted)
                {
                    turret.SetAimPosition(transform.position + alertDirection * 100f);
                }
                else
                {
                    turret.ClearAim();    // 反応するまでは、車体に対する今の向きを保つ(ワールドの向きを保つと、車体が回るたびに砲塔が逆に回り続ける)
                }
            }
        }
        else if (state == AIState.Idle)
        {
            // 平時：砲塔と砲身は、車体の前方に戻しておく
            if (turret != null) turret.SetAimPosition(transform.position + transform.forward * 100f);
            barrel.SetAimPosition(emitPoint.transform.position + transform.forward * 1000f);
        }
        else if (state != AIState.Idle && vision != null && gunner.TryGetAimPosition(out Vector3 aimPos))
        {
            if (turret != null) turret.SetAimPosition(aimPos);
            bool aligned = AimBarrelAt(aimPos);

            if (state == AIState.Engage && vision.canSee && aimOutOfLimits) aimOutTimer += Time.deltaTime;
            else aimOutTimer = 0f;

            if (aimOutTimer >= unreachableAimTime)
            {
                TryGetRequiredElevationAt(transform.position, aimPos, out float est);
                Debug.LogWarning($"[仰角俯角の範囲外] {name} 実測={-aimLocalAngle:F1}° 推定={est:F1}° (上向き正。上限+{barrel.maxElevation} / 下限-{barrel.maxDepression})");
                aimOutTimer = 0f;
                BeginReaim(aimPos);
            }

            bool inRange = Vector3.Distance(transform.position, aimPos) <= maxTriggerDistance;

            bool slowEnough = engageStyle == EngageStyle.Chase || Time.time < chaseUntil || Mathf.Abs(currentSpeed) <= triggerSpeedLimit;
            if (state == AIState.Engage && aligned && inRange && gunner.IsLocked && slowEnough && !CheckLineObstruction()
                && gunner.Order != GunnerOrder.Hold)
            {
                if (TryFire())
                {
                    aimFailCount = 0;
                    aimChaseTried = false;
                    BeginRetreat();
                }
            }
        }
        launcher.Update();

        if (HandleYieldOrder()) return;

        // 移動先の決定
        bool hasDestination = false;
        Vector3 destination = Vector3.zero;
        float stopDist = stopDistance;
        float safeDist = safeDistance;
        float speedRatio = 1f;    // 速度の割合

        if ((state == AIState.Engage || state == AIState.Search) && memory != null && memory.TryGetAimPosition(out Vector3 movePos))
        {
            destination = movePos;
            if (driver.ClampToMesh(movePos, out Vector3 clamped)) destination = clamped;    // 目標がメッシュ外にいても目的地がその最寄りのメッシュ点に
            hasDestination = true;

            if (state == AIState.Search)
            {
                stopDist = searchArriveDistance;
                safeDist = 0f;
                speedRatio = searchSpeedRatio;
            }
        }
        else if (state == AIState.Idle && TryGetRoutineDestination(out Vector3 routineDest))
        {
            destination = routineDest;
            hasDestination = true;
            //stopDist = routineArriveDistance;
            stopDist = Mathf.Max(1f, routineArriveDistance - 2f);    // routineArriveDistanceの内側で止まる
            safeDist = 0f;
            speedRatio = routineSpeedRatio;
        }
        dbgHasDest = hasDestination;
        dbgRawX = 0f;
        dbgRawZ = 0f;

        // 被弾して位置を変える（状態に関係なく動く）
        if (phase == EngagePhase.Evade && HandleEngagePhase(destination)) return;

        // Alert のときは、hasDestination が false
        if (!hasDestination)
        {
            driver.ResetPath();
            Move(0f, 0f);
            return;
        }

        // 近づきすぎたら、まっすぐ下がって距離を取る（交戦中だけ。経路は使わない）
        if (safeDist > 0f)
        {
            Vector3 toDest = destination - transform.position;
            toDest.y = 0f;
            if (toDest.magnitude < safeDist)
            {
                Vector3 behind = transform.position - transform.forward * 3f;
                if (driver.IsWalkableXZ(behind))
                {
                    driver.ResetPath();
                    Move(0f, -0.5f);
                    return;
                }
                // 後ろがメッシュ外なら後退せず、下の通常処理（Drive）へ進む
            }
        }

        if (HandleEngagePhase(destination)) return;

        // 停止射撃：射線が通っていて射程内なら、強くブレーキをかけて止まる
        if (state == AIState.Engage && phase == EngagePhase.Hold && engageStyle == EngageStyle.StopAndShoot && Time.time >= chaseUntil && ShouldHold(destination))
        {
            driver.ResetPath();
            // 最後に見た位置のある方へ、車体を向ける（許容角度以内なら、そのまま）
            Vector3 facePos = (memory != null && memory.HasMemory) ? memory.LastKnownCenter : destination;
            Move(HullFacingInput(facePos), 0f, true);
            return;
        }

        lastDest = destination;    // 本来の目的地(中継点に置き換える前)
        hasLastDest = true;

        // 別経路: 中継点があれば、先にそちらを目指す
        if (viaActive)
        {
            viaTimer += Time.deltaTime;
            Vector3 dv = viaPoint - transform.position;
            dv.y = 0f;
            if (dv.magnitude <= detourViaArrive || viaTimer > detourViaMaxTime)
            {
                viaActive = false;
                driver.ResetPath();
            }
            else
            {
                destination = viaPoint;
                stopDist = 3f;
            }
        }

        if (HandleTrafficRecovery()) return;
        float avoidOffset = UpdateTrafficOffset();
        driver.Drive(vehicleData, currentSpeed, destination, stopDist, speedRatio, out float x, out float z,
                     decelerationOverride: EffectiveDeceleration(vehicleData.deceleration), lateralOffset: avoidOffset);
        dbgRawX = x; dbgRawZ = z;
        DriveWithTraffic(x, z);

    }

    bool AreVectorsApproximatelyEqual(Vector3 vector1, Vector3 vector2, float tolerance = 0.01f)
    {
        // ベクトルの要素ごとの差を2乗し、その結果がtoleranceの2乗以下であれば、2つのベクトルは近似とする
        // toleranceは許容される誤差の範囲を指定とりま0.01ぐらい？
        vector1.Normalize();
        vector2.Normalize();
        //Debug.Log("vector1 + " + vector1);
        //Debug.Log("vector2 + " + vector2);

        float sqrMagnitudeDifference = (vector1 - vector2).sqrMagnitude;
        return sqrMagnitudeDifference <= tolerance * tolerance;
    }

    // 弾によるダメージ
    public void OnProjectileHit(float damage, bool byPlayer = false)
    {
        if (isDead) return;    // 同じフレームに複数の弾が当たっても、撃破処理は1回だけ

        currentHitPoint -= damage; // ヒットポイントを減らす

        if (currentHitPoint <= 0)
        {
            // 破壊: 残骸にする(物理は残す)ことと、撃破を全システムに知らせることは別の処理
            Die();                                                  // 残骸化(AI・操作を止める。GameObject は壊さない)
            events?.RaiseDied();                                    // 通知: 演出など
            ActorIdentity id = GetComponent<ActorIdentity>();
            if (id != null) ActorIdentity.NotifyDestroyed(id);      // 通知: 標的・記憶・勝敗

            if (MissionObjective.Current != null)
            {
                MissionObjective.Current.ReportDestroyed(this, byPlayer);
            }
        }
    }

    // 撃破後の残骸化。GameObject・Rigidbody・Joint・Collider は壊さない(TrackedLocomotion のサスペンションも残る)。
    // 止めるのは、AI・視界・経路追従・操作・新しい行動だけ。Control は変えない(ReportDestroyed が参照し、復元時の元の値にもなる)
    private void Die()
    {
        isDead = true;
        deathSuspended.Clear();

        // 操作の入力と、押しっぱなしを捨てる
        moveInput = Vector2.zero;
        isTriggerButton = false;
        isBraking = false;
        lookDelta = Vector2.zero;

        // 駆動をやめる(惰性で止まる。押されれば動く)。砲塔・砲身は、今の角度で保持する
        if (loco != null)
        {
            loco.SetInput(0f, 0f, false);
            loco.SetWreck(true);
        }
        if (turret != null) turret.ClearAim();
        if (barrel != null) barrel.RotateManually(0f);

        // 視界・標的の記憶・経路追従を止める(止める前の enabled を覚える)
        foreach (VisionSensor s in GetComponentsInChildren<VisionSensor>())
        {
            s.SetTarget(null);
            Suspend(s);
        }
        foreach (SensorHead h in GetComponentsInChildren<SensorHead>()) Suspend(h);
        Suspend(memory);
        Suspend(driver);
        Suspend(navAgent);
        Suspend(this);    // 最後。以降、Update / FixedUpdate は呼ばれない(Gunner の更新もここから呼ばれているので止まる)
    }

    private void Suspend(Behaviour b)
    {
        if (b == null) return;
        deathSuspended.Add((b, b.enabled));
        b.enabled = false;
    }

    // Debug用: 撃破から復元する。止めた部品を元の enabled に戻し、HP・撃破フラグ・残骸モードを戻す
    // (MissionObjective の勝敗と、ほかの車両が忘れた標的の記憶は戻らない)
    [ContextMenu("Debug: Revive")]
    public void Revive()
    {
        if (!isDead) return;
        isDead = false;
        currentHitPoint = vehicleData.hitPoint;

        if (loco != null) loco.SetWreck(false);
        ActorIdentity id = GetComponent<ActorIdentity>();
        if (id != null) id.ClearDestroyed();

        for (int i = deathSuspended.Count - 1; i >= 0; i--)
        {
            if (deathSuspended[i].comp != null) deathSuspended[i].comp.enabled = deathSuspended[i].wasEnabled;
        }
        deathSuspended.Clear();

        // 撃破された元の操作車両は、別の車両に操作が移っていれば AI として復帰する
        PlayerController pc = PlayerController.Current;
        if (Control == ControlMode.Player && pc != null && pc.possessed != this)
        {
            SetControl(ControlMode.AI);
        }
        else
        {
            ChangeState(AIState.Idle);
            if (driver != null) driver.ResetPath();
        }
    }

    public ProjectileLauncher GetLauncher()
    {
        return launcher;
    }

    [Header("クリアランス判定")]
    public float checkRadius = 0.4f;    // 判定の太さ(m)、狙いのずれの余裕幅
    private readonly RaycastHit[] castHits = new RaycastHit[16];

    // 延長線上で、最初に接触する対象が同チームなら true(実行待機)。地形や壁、別チームが先なら false
    private bool CheckLineObstruction()
    {
        if (emitPoint == null || selfId == null) return false;

        Transform fp = emitPoint.transform;
        int n = Physics.SphereCastNonAlloc(fp.position, checkRadius, fp.forward, castHits,
                                           maxTriggerDistance, ~0, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        ActorIdentity nearestId = null;
        bool nearestIsOther = false;

        for (int i = 0; i < n; i++)
        {
            RaycastHit h = castHits[i];
            if (h.collider == null || h.distance <= 0f) continue;    // 距離0は、始点が最初から重なっているもの(自身)
            ActorIdentity id = h.collider.GetComponentInParent<ActorIdentity>();
            if (id == selfId) continue;                              // 自分自身は無視
            if (id != null && id.IsDestroyed) id = null;             // 残骸は、待っても動かないので、地形と同じ扱い
            if (h.distance < nearest)
            {
                nearest = h.distance;
                nearestId = id;
                nearestIsOther = true;
            }
        }

        if (!nearestIsOther || nearestId == null) return false;
        return ActorIdentity.GetRelation(selfId.teamId, nearestId.teamId) == Relation.Friendly;
    }

    // 狙う座標へ向けて砲身の目標を更新し、その向きに砲身が揃っているかを返す
    private bool AimBarrelAt(Vector3 aimPos)
    {
        Vector3 muzzle = emitPoint.transform.position;
        if (!Ballistics.TryGetLaunchDirection(muzzle, aimPos, launcher.GetProjectileSpeed(), out Vector3 aimDirection))
        {
            aimOutOfLimits = false;
            return false;
        }

        aimOutOfLimits = !barrel.IsDirectionWithinLimits(aimDirection, aimLimitMargin, out aimLocalAngle);
        barrel.SetAimPosition(muzzle + aimDirection * 1000f);

        // 現在の砲身の向きと近いか
        return AreVectorsApproximatelyEqual(aimDirection, barrel.transform.forward);
    }

    private void UpdateAIState()
    {
        if (vision == null || memory == null) return;
        bool seen = vision.canSee;

        switch (state)
        {
            case AIState.Idle:
            case AIState.Alert:
            case AIState.Search:
                {
                    float need = (state == AIState.Idle) ? reactionTimeIdle : reactionTimeSearch;
                    if (seen)
                    {
                        seenTimer += Time.deltaTime;
                        if (seenTimer >= need)
                        {
                            ChangeState(AIState.Engage);
                            break;
                        }
                    }
                    else
                    {
                        seenTimer = 0f;
                    }

                    if (state == AIState.Alert)
                    {
                        alertTimer += Time.deltaTime;
                        if (alertTimer >= alertDuration) ChangeState(AIState.Idle);
                    }
                    else if (state == AIState.Search)
                    {
                        // 目的地に着くまでは数えない（遠いと、着く前に諦めてしまうため）
                        bool arrived = true;
                        if (memory.TryGetAimPosition(out Vector3 sp))
                        {
                            Vector3 d = sp - transform.position;
                            d.y = 0f;
                            arrived = d.magnitude <= searchArriveDistance + 2f;
                        }

                        if (arrived) searchTimer += Time.deltaTime;
                        searchTotalTimer += Time.deltaTime;
                        if (searchTimer >= searchDuration || searchTotalTimer >= searchTotalMax) ChangeState(AIState.Idle);

                    }
                    break;
                }
            case AIState.Engage:
                if (seen || phase != EngagePhase.Hold)
                {
                    lostTimer = 0f;
                }
                else
                {
                    lostTimer += Time.deltaTime;
                    if (lostTimer >= lostSightDelay) ChangeState(AIState.Search);
                }
                break;
        }
    }

    private void ChangeState(AIState next)
    {
        if (state == next) return;

        //Debug.Log($"{name}: {state} → {next}");
        state = next;
        seenTimer = 0f;
        lostTimer = 0f;
        searchTimer = 0f;
        searchTotalTimer = 0f;
        alertTimer = 0f;
        alertTurretReacted = false;
        gunner?.ResetLock();    // Start より前に呼ばれても平気なように
        holding = false;
        noLineTimer = 0f;
        phase = EngagePhase.Hold;
        phaseTimer = 0f;
        aimFailCount = 0;
        aimOutTimer = 0f;
        aimChaseTried = false;
        chaseUntil = 0f;
        routineArrived = false;
        recoverState = Recover.None;
        yieldState = YieldState.None;
        stuckRefValid = false;
        viaActive = false;
        pivotBlockedTimer = 0f;

        if (next == AIState.Idle) impactSourceEstimator.Reset();    // 落ち着いたら、被弾の記憶はリセット

        if (driver != null) driver.ResetPath();    // 状態が変わったら、古い経路を捨てるため
    }

    // 被弾の通知を受ける：認識を更新してから、行動を判断する
    public void OnAttacked(Vector3 impactDirection)
    {
        if (isPlayer || isDead) return;

        if (!impactSourceEstimator.TryRegister(impactDirection, firstHitUncertainty, uncertaintyDecay, minHitUncertainty,
                                         out Vector3 estimated)) return;
        alertDirection = estimated;
        Debug.DrawRay(transform.position + Vector3.up * 2f, alertDirection * 20f, Color.magenta, 3f);

        ReactToAttack();
    }

    private void ReactToAttack()
    {
        if (state == AIState.Idle || state == AIState.Alert)
        {
            alertTimer = 0f;
            ChangeState(AIState.Alert);
        }

        // 撃たれたが、撃った相手を見つけられていないなら、位置を変える
        if (memory != null && !memory.AnySeeing
            && (phase == EngagePhase.Hold || phase == EngagePhase.Cover)
            && Time.time >= nextEvadeTime)
        {
            BeginEvade();
        }
    }
    // 平時の移動先を返す。移動先がない（待機、地点で待っている）ときはfalse
    private bool TryGetRoutineDestination(out Vector3 dest)
    {
        dest = Vector3.zero;
        if (routine != Routine.Patrol || waypoints == null || waypoints.Length == 0) return false;

        Transform wp = waypoints[waypointIndex];
        if (wp == null)
        {
            AdvanceWaypoint();
            routineArrived = false;
            return false;
        }

        Vector3 to = wp.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;

        // 到着: 地点までの直線距離が近い、または、(完全な)経路の終点の手前に着いた
        if (!routineArrived && (dist <= routineArriveDistance || (driver != null && driver.Arrived)))
        {
            routineArrived = true;
            waitTimer = 0f;
            partialTimer = 0f;
        }

        if (routineArrived)
        {
            // 待ってから、次の地点へ
            waitTimer += Time.deltaTime;
            if (waitTimer >= waitAtWaypoint)
            {
                waitTimer = 0f;
                routineArrived = false;
                departUntil = Time.time + 6f;    // 出発したばかりの間は、接近中の車両より優先する
                AdvanceWaypoint();
            }
            return false;
        }

        // 部分経路の終点まで来たが、地点には届かない(到達できない地点): しばらく待っても変わらなければ、諦めて次の地点へ
        if (driver != null && driver.ArrivedAtPartialEnd)
        {
            partialTimer += Time.deltaTime;
            if (partialTimer >= 3f)
            {
                Debug.LogWarning($"[巡回] {name} 地点{waypointIndex}に届かない(部分経路の終点まで来た、残り{dist:F1}m)。次の地点へ");
                partialTimer = 0f;
                AdvanceWaypoint();
                driver.ResetPath();
                return false;
            }
        }
        else
        {
            partialTimer = 0f;
        }

        waitTimer = 0f;
        dest = wp.position;
        return true;
    }

    private void AdvanceWaypoint()
    {
        switch (patrolMode)
        {
            case PatrolMode.Loop:
                waypointIndex = (waypointIndex + 1) % waypoints.Length;
                break;

            case PatrolMode.PingPong:
                if (waypoints.Length <= 1)
                {
                    break;
                }

                waypointIndex += patrolForward ? 1 : -1;

                if (waypointIndex >= waypoints.Length - 1)
                {
                    waypointIndex = waypoints.Length - 1;
                    patrolForward = false;
                }
                else if (waypointIndex <= 0)
                {
                    waypointIndex = 0;
                    patrolForward = true;
                }
                break;

            case PatrolMode.Once:
                if (waypointIndex >= waypoints.Length - 1) routine = Routine.Hold;
                else waypointIndex++;
                break;
        }
    }

    // TriggerZoneなどから呼ぶ（Inspectorで割り当て可能）
    public void BeginPatrol()
    {
        if (waypoints == null || waypoints.Length == 0) return;
        routine = Routine.Patrol;
        waitTimer = 0f;
        routineArrived = false;
    }

    public void StopPatrol()
    {
        routine = Routine.Hold;
    }

    // 地点の確認用：NPCを選択すると、シーンビューに巡回ルートが出る
    void OnDrawGizmosSelected()
    {
        if (waypoints == null) return;

        Gizmos.color = Color.cyan;

        for (int i = 0; i < waypoints.Length; i++)
        {
            if (waypoints[i] == null) continue;

            Gizmos.DrawWireSphere(waypoints[i].position, 1.5f);
            if (i + 1 < waypoints.Length && waypoints[i + 1] != null)
            {
                Gizmos.DrawLine(waypoints[i].position, waypoints[i + 1].position);
            }
        }
    }

    // 状態に応じて、車長がどこを見るかを決める
    private void UpdateCommander()
    {
        if (commander == null) return;

        switch (state)
        {
            case AIState.Idle:
                commander.SetScan();
                break;

            case AIState.Alert:
                // 被弾直後は撃たれた方向を見る。見つからなければ全周警戒
                if (alertTimer < alertLookTime)
                {
                    commander.SetLookDirection(alertDirection);
                }
                else
                {
                    commander.SetFullScan();
                }
                break;

            case AIState.Search:
                // 見失った位置を見る。見つからなければ全周警戒
                if (memory != null && searchTimer < alertLookTime && memory.TryGetAimPosition(out Vector3 p))
                {
                    commander.SetLookAt(p);
                }
                else
                {
                    commander.SetFullScan();
                }
                break;

            case AIState.Engage:
                // 交戦中は、目標から目を離さない
                if (memory != null && memory.TryGetAimPosition(out Vector3 q))
                {
                    commander.SetLookAt(q);
                }
                else
                {
                    commander.SetScan();
                }
                break;
        }
    }

    private bool ShouldHold(Vector3 targetPos)
    {
        float dist = Vector3.Distance(transform.position, targetPos);
        bool lineClear = gunner.CanSee;    // 射線は砲手自身の視認で判断する

        if (lineClear)
        {
            noLineTimer = 0f;
        }
        else
        {
            noLineTimer += Time.deltaTime;
        }

        if (!holding)
        {
            if (lineClear && dist <= maxTriggerDistance * holdRangeRatio) holding = true;
        }
        else
        {
            if (noLineTimer >= holdLostSightTime || dist > maxTriggerDistance * holdResumeRatio) holding = false;
        }
        return holding;
    }

    // 目標の方向に直角の横へ動く。到達できて、射程内で、近すぎない点を探す
    private bool TryPickRelocatePoint(Vector3 targetPos, out Vector3 point)
    {
        point = Vector3.zero;
        Vector3 toTarget = targetPos - transform.position;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1f) return false;

        Vector3 right = Vector3.Cross(Vector3.up, toTarget.normalized);
        float side = UnityEngine.Random.value < 0.5f ? -1f : 1f;

        for (int i = 0; i < 4; i++)
        {
            float s = (i % 2 == 0) ? side : -side;               // 両側を試す
            float dist = relocateDistance * (i < 2 ? 1f : 0.5f);  // だめなら、近い距離も試す
            Vector3 cand = transform.position + right * s * dist;

            if (!driver.ClampToMesh(cand, out Vector3 snapped, 8f)) continue;
            if (!driver.IsReachable(transform.position, snapped)) continue;

            float d = Vector3.Distance(snapped, targetPos);
            if (d > maxTriggerDistance * holdRangeRatio || d < safeDistance * 2f) continue;

            point = snapped;
            return true;
        }
        return false;
    }

    // 撃った直後に呼ぶ。装填の間に、横へ動き出す
    // 撃った直後に呼ぶ。遮蔽へ退避する。遮蔽がなければ、横へ動く
    private void BeginRetreat()
    {
        if (engageStyle != EngageStyle.StopAndShoot) return;
        if (memory == null || !memory.TryGetAimPosition(out Vector3 tp)) return;

        holding = false;

        if (TryFindSpot(SpotKind.Cover, tp, out Vector3 cover))
        {
            phaseDest = cover;
            phase = EngagePhase.Retreat;
        }
        else if (TryPickBackoffPoint(tp, out Vector3 p))
        {
            phaseDest = p;
            phase = EngagePhase.Relocate;
        }
        else
        {
            return;    // どちらも見つからない：その場で撃ち続ける
        }

        phaseTimer = 0f;
        driver.ResetPath();
    }

    // 隠れていた状態から、射撃位置へ出る。ハルダウンできる位置を優先する
    private void BeginAdvance(Vector3 targetPos)
    {
        advanceIsHullDown = false;
        Vector3 spot;

        if (TryFindSpot(SpotKind.HullDown, targetPos, out spot))
        {
            advanceIsHullDown = true;
        }
        else if (!TryFindSpot(SpotKind.Exposed, targetPos, out spot))
        {
            phase = EngagePhase.Hold;    // 位置が見つからない：普通の交戦（目標へ向かう）に戻る
            return;
        }

        phaseDest = spot;
        phase = EngagePhase.Advance;
        phaseTimer = 0f;
        driver.ResetPath();
    }

    // 遮蔽判定：fromからtoの間に、目標以外のものがあれば、遮られている
    private bool IsBlocked(Vector3 from, Vector3 to, Transform targetRoot)
    {
        if (Physics.Linecast(from, to, out RaycastHit hit, coverRayMask, QueryTriggerInteraction.Ignore))
        {
            return hit.collider.transform.root != targetRoot;
        }
        return false;
    }

    // 周囲のNavMesh上の候補点を調べて、条件に合う、近くて到達できる点を返す
    //  Cover    : 車体も砲塔も、目標から見えない
    //  HullDown : 砲塔は目標が見えるが、車体は隠れる（稜線の陰から砲塔だけ出す）
    //  Exposed  : 車体も砲塔も見える（普通の射撃位置）
    private bool TryFindSpot(SpotKind kind, Vector3 targetPos, out Vector3 spot, float[] radii = null)
    {
        spot = Vector3.zero;
        if (driver == null || vision == null || vision.Target == null) return false;

        Transform targetRoot = vision.Target.root;
        Vector3 origin = transform.position;
        spotBuffer.Clear();

        foreach (float radius in (radii ?? spotRadii))
        {
            for (int a = 0; a < 16; a++)
            {
                float ang = a * 22.5f * Mathf.Deg2Rad;
                Vector3 cand = origin + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * radius;
                if (!driver.ClampToMesh(cand, out Vector3 p, 6f)) continue;

                float dist = Vector3.Distance(p, targetPos);
                if (dist < safeDistance * 2f) continue;
                if (kind != SpotKind.Cover && dist > maxTriggerDistance * holdRangeRatio) continue;

                bool hullBlocked = IsBlocked(p + Vector3.up * hullHeight, targetPos, targetRoot);
                bool turretBlocked = IsBlocked(p + Vector3.up * turretHeight, targetPos, targetRoot);

                bool ok;
                switch (kind)
                {
                    case SpotKind.Cover: ok = hullBlocked && turretBlocked; break;
                    case SpotKind.HullDown: ok = hullBlocked && !turretBlocked; break;
                    default: ok = !hullBlocked && !turretBlocked; break;
                }
                if (!ok) continue;
                if (kind != SpotKind.Cover && !AimFeasibleAt(p, targetPos, aimSpotMargin)) continue;    // ハルダウン・射撃位置は、撃てる位置だけ

                spotBuffer.Add(new Spot { pos = p, cost = (p - origin).sqrMagnitude });
            }
        }

        if (spotBuffer.Count == 0) return false;
        spotBuffer.Sort((s1, s2) => s1.cost.CompareTo(s2.cost));    // 近い順

        // 近い方から数点だけ、実際に到達できるかを確認する
        int tries = Mathf.Min(3, spotBuffer.Count);
        for (int i = 0; i < tries; i++)
        {
            if (driver.IsReachable(origin, spotBuffer[i].pos))
            {
                spot = spotBuffer[i].pos;
                return true;
            }
        }
        return false;
    }

    private void DriveTo(Vector3 dest, float speedRatio, bool allowReverse = false)
    {
        float avoidOffset = UpdateTrafficOffset();
        driver.Drive(vehicleData, currentSpeed, dest, 2f, speedRatio, out float x, out float z, allowReverse,
                     EffectiveDeceleration(vehicleData.deceleration), avoidOffset);
        dbgRawX = x; dbgRawZ = z;
        DriveWithTraffic(x, z);
    }

    // 交戦中の、停止射撃以外の動き。動きを出したらtrue（呼び出し側はreturnする）
    private bool HandleEngagePhase(Vector3 targetPos)
    {
        if (phase == EngagePhase.Hold) return false;
        if (state != AIState.Engage && phase != EngagePhase.Evade) return false;

        phaseTimer += Time.deltaTime;
        bool canSee = vision != null && vision.canSee;
        bool reloading = launcher.IsReloading();

        Vector3 toDest = phaseDest - transform.position;
        toDest.y = 0f;
        bool arrived = toDest.magnitude <= relocateArriveDistance;

        Debug.DrawLine(transform.position + Vector3.up * 2f, phaseDest + Vector3.up * 2f, Color.cyan);

        switch (phase)
        {
            case EngagePhase.Relocate:
                if (arrived || (!reloading && canSee) || phaseTimer >= relocateMaxTime)
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                DriveTo(phaseDest, relocateSpeedRatio, true);    // Relocate
                return true;

            case EngagePhase.Retreat:
                if (arrived)
                {
                    phase = EngagePhase.Cover;
                    phaseTimer = 0f;
                    coverWait = UnityEngine.Random.Range(coverWaitMin, coverWaitMax);
                    return false;
                }
                if (phaseTimer >= retreatMaxTime)
                {
                    phase = EngagePhase.Hold;    // 間に合わなかった：その場で応戦
                    return false;
                }
                DriveTo(phaseDest, retreatSpeedRatio, true);     // Retreat
                return true;

            case EngagePhase.Cover:
                // 装填済みで、相手が見えたら、すぐ撃つ
                if (!reloading && canSee)
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                // 装填が終わって、少し待ったら、再進出
                if (!reloading && phaseTimer >= coverWait)
                {
                    BeginAdvance(targetPos);
                    return false;
                }
                driver.ResetPath();
                Move(0f, 0f, true);    // 隠れて待つ（強くブレーキ）
                return true;

            case EngagePhase.Advance:
                if (arrived || phaseTimer >= advanceMaxTime)
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                // ハルダウン位置を目指しているとき以外は、射線が通ったらその場で止まって撃つ
                if (!advanceIsHullDown && canSee
                    && Vector3.Distance(transform.position, targetPos) <= maxTriggerDistance * holdRangeRatio)
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                DriveTo(phaseDest, advanceSpeedRatio, true);     // Advance
                return true;

            case EngagePhase.Evade:
                if (arrived || phaseTimer >= evadeMaxTime)
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                DriveTo(phaseDest, evadeSpeedRatio, true);    // 近ければ後退も使う
                return true;

            case EngagePhase.Reaim:
                // 撃てる状態になった、着いた、時間切れのいずれかで終わる（0.5秒は、移動直後のぶれを避ける）
                if (arrived || phaseTimer >= reaimMaxTime || (phaseTimer > 0.5f && !aimOutOfLimits && canSee))
                {
                    phase = EngagePhase.Hold;
                    return false;
                }
                DriveTo(phaseDest, reaimSpeedRatio, true);
                return true;

            case EngagePhase.Rout:
                if (arrived || phaseTimer >= routMaxTime)
                {
                    phase = EngagePhase.Cover;     // 隠れて、長めに待つ
                    phaseTimer = 0f;
                    coverWait = routWaitTime;
                    aimFailCount = 0;              // 次の交戦では、また最初から試す
                    aimChaseTried = false;
                    return false;
                }
                DriveTo(phaseDest, routSpeedRatio, true);
                return true;
        }
        return false;
    }

    // 撃たれた方向（脅威の方向）からの射線を遮る位置を探す。
    // 撃った相手の位置は不明なので、方向だけで判定する
    private bool TryFindCoverFromDirection(Vector3 threatDir, out Vector3 spot)
    {
        spot = Vector3.zero;
        if (driver == null) return false;

        Vector3 origin = transform.position;
        spotBuffer.Clear();

        foreach (float radius in spotRadii)
        {
            for (int a = 0; a < 16; a++)
            {
                float ang = a * 22.5f * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                if (Vector3.Dot(dir, threatDir) > 0.3f) continue;    // 撃ってきた方へは動かない

                if (!driver.ClampToMesh(origin + dir * radius, out Vector3 p, 6f)) continue;

                Vector3 hullPt = p + Vector3.up * hullHeight;
                Vector3 turretPt = p + Vector3.up * turretHeight;
                bool hullBlocked = IsBlocked(hullPt, hullPt + threatDir * evadeAssumedRange, null);
                bool turretBlocked = IsBlocked(turretPt, turretPt + threatDir * evadeAssumedRange, null);
                if (!(hullBlocked && turretBlocked)) continue;

                spotBuffer.Add(new Spot { pos = p, cost = (p - origin).sqrMagnitude });
            }
        }

        if (spotBuffer.Count == 0) return false;
        spotBuffer.Sort((s1, s2) => s1.cost.CompareTo(s2.cost));

        int tries = Mathf.Min(3, spotBuffer.Count);
        for (int i = 0; i < tries; i++)
        {
            if (driver.IsReachable(origin, spotBuffer[i].pos))
            {
                spot = spotBuffer[i].pos;
                return true;
            }
        }
        return false;
    }

    // 撃たれた方向から外れる位置へ動き出す。遮蔽がなければ、斜めにずれる
    private void BeginEvade()
    {
        if (driver == null) return;

        Vector3 threat = alertDirection;    // 水平で、正規化済み

        if (!TryFindCoverFromDirection(threat, out Vector3 dest))
        {
            Vector3 assumedShooter = transform.position + threat * evadeAssumedRange;
            if (!TryPickRelocatePoint(assumedShooter, out dest)) return;    // どちらも見つからない：動かない
        }

        phaseDest = dest;
        phase = EngagePhase.Evade;
        phaseTimer = 0f;
        holding = false;
        nextEvadeTime = Time.time + evadeCooldown;
        driver.ResetPath();
    }

    // 目標の方向へ車体を向けるための旋回入力。許容角度以内なら0
    private float HullFacingInput(Vector3 worldPos)
    {
        Vector3 to = worldPos - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1f) return 0f;

        Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        float angle = Vector3.SignedAngle(fwd, to, Vector3.up);    // 右が+
        if (Mathf.Abs(angle) <= hullFacingTolerance) return 0f;
        return Mathf.Clamp(angle / 45f, -1f, 1f);
    }

    // 遮蔽がない時の退避点。標的と反対側（後ろ）へ、まっすぐ下がれる点を探す
    private bool TryPickBackoffPoint(Vector3 threatPos, out Vector3 point, bool requireAim = true)
    {
        point = Vector3.zero;
        Vector3 away = transform.position - threatPos;
        away.y = 0f;
        if (away.sqrMagnitude < 1f) return false;
        away.Normalize();

        float nowDist = Vector3.Distance(transform.position, threatPos);

        // 真後ろから試して、左右に振る（0, +15, -15, +30, -30 度）
        for (int i = 0; i < 5; i++)
        {
            float a = (i == 0) ? 0f : ((i + 1) / 2) * (backoffConeAngle * 0.5f) * (i % 2 == 1 ? 1f : -1f);
            Vector3 dir = Quaternion.AngleAxis(a, Vector3.up) * away;

            // 遠い点を先に、だめなら近い点
            for (int k = 0; k < 2; k++)
            {
                float d = backoffDistance * (k == 0 ? 1f : 0.5f);
                Vector3 cand = transform.position + dir * d;

                if (!driver.ClampToMesh(cand, out Vector3 snapped, 6f)) continue;

                Vector3 shift = snapped - cand;
                shift.y = 0f;
                if (shift.magnitude > 4f) continue;                                  // 補正で大きくずれる点は、後ろではない
                if (!driver.IsStraightWalkable(transform.position, snapped)) continue;    // まっすぐ行けない点は使わない

                float dist = Vector3.Distance(snapped, threatPos);
                if (dist < nowDist) continue;                                         // 標的に近づく点は使わない
                // 敗走では、射程と撃てるかを問わない
                if (requireAim)
                {
                    if (dist > maxTriggerDistance * holdRangeRatio) continue;                // 射程から外れる点は使わない

                    if (!AimFeasibleAt(snapped, threatPos, aimSpotMargin)) continue;    // ハルダウン・射撃位置は、撃てる位置だけ
                }
                point = snapped;
                return true;
            }
        }
        return false;
    }

    // pos から目標を撃つ場合に、砲身に必要な上下角（度、上向きが正）。出せなければ false
    private bool TryGetRequiredElevationAt(Vector3 pos, Vector3 targetPos, out float elevation)
    {
        elevation = 0f;
        Vector3 to = targetPos - pos;
        to.y = 0f;
        if (to.magnitude < 1f) return false;
        Vector3 bearing = to.normalized;

        // 砲身の付け根の高さと、付け根から砲口までの長さ
        float trunnionHeight = barrel.transform.position.y - transform.position.y;
        float barrelLength = Vector3.Distance(barrel.transform.position, emitPoint.transform.position);
        float speed = launcher.GetProjectileSpeed();

        // 砲口の位置は砲身の角度で変わり、角度は砲口の位置で変わる。数回繰り返して収束させる
        float world = 0f;    // 水平から見た上向きの角度(ラジアン)
        for (int i = 0; i < 3; i++)
        {
            Vector3 dir = bearing * Mathf.Cos(world) + Vector3.up * Mathf.Sin(world);
            Vector3 muzzle = pos + Vector3.up * trunnionHeight + dir * barrelLength;
            Vector3 toT = targetPos - muzzle;
            float dist = new Vector2(toT.x, toT.z).magnitude;
            if (dist < 0.5f) return false;

            float? theta = Ballistics.ElevationAngle(speed, toT.y, dist);
            if (!theta.HasValue) return false;
            world = theta.Value;
        }

        // その位置の地面の傾きから、車体の前後の傾き（鼻上がりが正）を推定する
        float pitch = 0f;
        if (Physics.Raycast(pos + Vector3.up * vehicleData.groundCheckOffset, Vector3.down, out RaycastHit hit,
                            vehicleData.groundCheckDistance, coverRayMask, QueryTriggerInteraction.Ignore))
        {
            Vector3 tangent = Vector3.ProjectOnPlane(bearing, hit.normal).normalized;
            pitch = Mathf.Asin(Mathf.Clamp(tangent.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        elevation = world * Mathf.Rad2Deg - pitch;
        return true;
    }

    private bool AimFeasibleAt(Vector3 pos, Vector3 targetPos, float margin)
    {
        if (!TryGetRequiredElevationAt(pos, targetPos, out float e)) return false;
        return e <= barrel.maxElevation - margin && e >= -(barrel.maxDepression - margin);
    }
    private void BeginReaim(Vector3 targetPos)
    {
        if (phase != EngagePhase.Hold || driver == null) return;

        if (aimFailCount >= maxReaimAttempts)
        {
            Debug.LogWarning($"[撃てる位置が見つからない] {name} 移動を{aimFailCount}回試した");
            EscalateAim(targetPos);
            return;
        }
        aimFailCount++;

        if (TryFindSpot(SpotKind.Exposed, targetPos, out Vector3 spot, reaimRadii)
            || TryFindSpot(SpotKind.HullDown, targetPos, out spot, reaimRadii))
        {
            phaseDest = spot;
            phase = EngagePhase.Reaim;
            phaseTimer = 0f;
            holding = false;
            driver.ResetPath();
        }
    }

    private void EscalateAim(Vector3 targetPos)
    {
        Vector3 d = targetPos - transform.position;
        d.y = 0f;

        if (d.magnitude >= aimChaseMinDistance && !aimChaseTried)
        {
            aimChaseTried = true;
            chaseUntil = Time.time + aimChaseTime;    // この間は、停止射撃をせず、目標へ近づく
            Debug.Log($"[詰める] {name} 距離={d.magnitude:F0}m");
            holding = false;
            driver.ResetPath();
            return;
        }
        BeginRout(targetPos);
    }

    private void BeginRout(Vector3 threatPos)
    {
        Vector3 dest;
        if (!TryFindSpot(SpotKind.Cover, threatPos, out dest, routRadii)
            && !TryPickBackoffPoint(threatPos, out dest, false))
        {
            Debug.LogWarning($"[敗走先なし] {name}");
            return;    // どこにも行けない：その場にとどまる
        }

        phaseDest = dest;
        phase = EngagePhase.Rout;
        phaseTimer = 0f;
        holding = false;
        chaseUntil = 0f;
        driver.ResetPath();
    }

    private float stuckTimer = 0f;
    private void LogStuck(float x, float z, bool hasDest, Vector3 dest)
    {
        if (!hasDest || Mathf.Abs(currentSpeed) > 0.5f) { stuckTimer = 0f; return; }
        stuckTimer += Time.fixedDeltaTime;
        if (stuckTimer < 3f) return;
        stuckTimer = 0f;   // 3秒ごとに出力
        Vector3 d = dest - transform.position; d.y = 0f;
        Debug.LogWarning($"[停止] {name} state={state} phase={phase} holding={holding} brake={isBraking} " +
                         $"命令 x={x:F2} z={z:F2} 速度={currentSpeed:F2} 目的地まで={d.magnitude:F1}m 部分経路={driver.isPartial}" +
                         $" | {driver.DebugInfo()}");
    }

    // 操作主体を切り替える
    public void SetControl(ControlMode mode)
    {
        if (Control == mode) return;
        Control = mode;

        if (mode == ControlMode.Player)
        {
            if (driver != null) driver.ResetPath();
        }
        else
        {
            moveInput = Vector2.zero;
            isTriggerButton = false;
            isBraking = false;
            if (driver == null) driver = gameObject.AddComponent<PathDriver>();
            ChangeState(AIState.Idle);
            driver.ResetPath();
        }
    }

    // PlayerController から、毎フレーム呼ばれる
    public void SetPlayerInput(Vector2 move, bool trigger, bool brake)
    {
        if (isDead) return;    // 残骸は操作を受け付けない(入力は Die で捨てている)
        moveInput = move;
        isTriggerButton = trigger;
        isBraking = brake;
    }

    // 物理(TrackedLocomotion)で動かす車両の移動。入力を渡すだけで、位置や向きは物理が決める
    private void MoveWithLocomotion(float x, float z, bool brake)
    {
        if (!isPlayer && driver != null)
        {
            bool onMesh = driver.IsWalkableXZ(transform.position);
            if (wasOnMesh && !onMesh)
            {
                offMeshSince = Time.time;
                driver.ClampToMesh(transform.position, out Vector3 near, 30f);
                Vector3 d = near - transform.position;
                d.y = 0f;
                Debug.LogWarning($"[メッシュ外に出た] {name} state={state} phase={phase} holding={holding} " +
                                 $"速度={currentSpeed:F1} 入力 z={z:F2} brake={brake} メッシュまで={d.magnitude:F1}m");
            }
            else if (!wasOnMesh && onMesh)
            {
                Debug.Log($"[メッシュに戻った] {name} {Time.time - offMeshSince:F1}秒");
            }
            wasOnMesh = onMesh;
        }

        dbgEdgeBraking = false;

        // 標的のみ: 進む先がNavMesh外なら、ブレーキをかけて止まる(安全装置)。慣性があるので、止まるまでの距離だけ先を調べる
        if (edgeProbe && !isPlayer && driver != null && Mathf.Abs(currentSpeed) > 0.01f)
        {
            float effectiveBrake = EffectiveDeceleration(vehicleData.brakeDeceleration);
            float brakeDistance = currentSpeed * currentSpeed / (2f * Mathf.Max(1f, effectiveBrake));
            Vector3 dir = currentSpeed > 0f ? transform.forward : -transform.forward;
            Vector3 probe = transform.position + dir * Mathf.Max(3f, brakeDistance * 1.5f + 3f);    // 制動距離に、余裕を持たせる

            if (driver.IsWalkableXZ(transform.position) && !driver.IsWalkableXZ(probe))
            {
                z = 0f;
                brake = true;
                dbgEdgeBraking = true;
            }
        }
        UpdateStuckWatch(x, z, brake);
        LogStall(x, z, brake);
        loco.SetInput(x, z, brake);
    }

    // 斜面と摩擦を考えた、実際に出せる減速度(m/s^2)。進行方向の斜度だけを見る近似
    private float EffectiveDeceleration(float baseDecel)
    {
        if (loco == null) return baseDecel;    // 物理で動かない車両は、従来のまま

        Vector3 dir = currentSpeed >= 0f ? transform.forward : -transform.forward;
        float downhill = Vector3.Dot(dir, Vector3.down);                         // 下り坂ならプラス(sin斜度)
        float cosSlope = Mathf.Sqrt(Mathf.Max(0f, 1f - downhill * downhill));    // cos斜度
        float gripLimit = loco.friction * 9.81f * cosSlope;                      // 摩擦で出せる上限
        float a = Mathf.Min(baseDecel, gripLimit) - 9.81f * Mathf.Max(0f, downhill);    // 下りだけ、重力の分を引く
        return Mathf.Max(1f, a);
    }

    // 前方の車両(止まっているものを含む)との間隔から、安全な速度の上限を出し、前後入力zを制限する
    private struct TrafficHit
    {
        public float side;      // 基準の線に対する、相手の中心の横の位置(右が+)
        public float dist;      // 自分の前端から、相手の手前の端までの距離(進行方向)。負なら、横に並んでいる
        public float allowed;   // 許される速さ(m/s)
        public bool oncoming;   // こちらへ向かってくるAI車両
        public ActorIdentity who;
    }

    // origin から dir の向きに見て、進路上(と、すぐ横)の車両のうち、速度の上限が一番低いものを返す。砲身を含む占有範囲で測る
    private bool ScanTraffic(Vector3 origin, Vector3 dir, float sideMargin, bool includePassBand, out TrafficHit best)
    {
        best = default;
        if (selfId == null) return false;

        Vector3 right = Vector3.Cross(Vector3.up, dir);
        float decel = EffectiveDeceleration(vehicleData.deceleration) * 0.8f;    // 余裕を見て、8割で計画する
        float selfFront = selfId.Support(dir);       // 進む向きの、一番前(砲身を含む)
        float selfRear = selfId.Support(-dir);
        float selfR = selfId.Support(right);
        float selfL = selfId.Support(-right);
        float bestAllowed = float.MaxValue;
        bool found = false;

        foreach (ActorIdentity other in ActorIdentity.All)
        {
            if (other == null || other == selfId) continue;

            Vector3 to = other.transform.position - origin;
            to.y = 0f;
            float along = Vector3.Dot(to, dir);
            float oNear = along - other.Support(-dir);    // 相手の、手前側の端
            float oFar = along + other.Support(dir);      // 相手の、奥側の端
            if (oFar < -selfRear) continue;               // 完全に通り過ぎた
            if (oNear > trafficLookRange) continue;       // 遠い

            float side = Vector3.Dot(to, right);
            float oMin = side - other.Support(-right);
            float oMax = side + other.Support(right);
            float latGap = Mathf.Max(oMin - selfR, -selfL - oMax);    // 横の隙間(負なら、進路が重なる)
            float dist = oNear - selfFront;                            // 自分の前端から、相手の手前の端まで
            float leadSpeed = Mathf.Max(0f, Vector3.Dot(other.Velocity, dir)) * trafficLeadTrust;

            float allowed;
            if (latGap < sideMargin)
            {
                if (dist > 0f) allowed = leadSpeed + SafeSpeed(decel, trafficReactionTime, dist - trafficStopGap);
                else if (along > 0f) allowed = 0f;                                  // 相手の中心が進行方向の前にあり、すでに重なっている: 進めない(下がる、または横へ避ける)
                else allowed = Mathf.Max(trafficPassSpeed * 0.5f, leadSpeed);       // 相手の中心が後ろ側にある: 離れる向きなので、低速で進める
            }
            else if (includePassBand && latGap < sideMargin + trafficPassBand && dist <= trafficPassRange)
            {
                allowed = Mathf.Max(trafficPassSpeed, leadSpeed);    // 進路の外でも、すぐ横を通る間(横に並んでいる間も)は、速度を抑える
            }
            else
            {
                continue;
            }

            if (allowed < bestAllowed)
            {
                ActorController ot = other.GetComponent<ActorController>();
                bool oncoming = ot != null && !ot.isDead && ot.Control == ControlMode.AI && Vector3.Dot(other.Velocity, dir) < -1.5f;
                bestAllowed = allowed;
                best = new TrafficHit { side = side, dist = dist, allowed = allowed, oncoming = oncoming, who = other };
                found = true;
            }
        }
        return found;
    }


    // 層1: 前方の車両との間隔から、安全な速度の上限を出し、前後入力zを制限する
    private float LimitSpeedByTraffic(float z)
    {
        trafficLimitRatio = 1f;
        dbgBlocker = null;
        if (selfId == null || Mathf.Abs(z) < 0.01f) return z;

        float sign = z > 0f ? 1f : -1f;
        Vector3 dir = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized * sign;
        if (!ScanTraffic(transform.position, dir, trafficLimitMargin, true, out TrafficHit hit)) return z;

        dbgBlocker = hit.who;
        dbgBlockerAlong = hit.dist;
        dbgBlockerSide = hit.side;
        dbgBlockerAllowed = hit.allowed;
        if (hit.allowed < 1f && hit.who != null)
            Debug.DrawLine(transform.position + Vector3.up * 3f, hit.who.transform.position + Vector3.up * 3f, Color.red);

        float zLimit = hit.allowed / vehicleData.maxSpeed;
        trafficLimitRatio = Mathf.Clamp01(zLimit);
        return sign * Mathf.Min(Mathf.Abs(z), zLimit);
    }

    // 進路の周辺で、避ける対象になる車両を集める。完全に後ろへ通り過ぎるまで、残す
    private void CollectObstacles(Vector3 origin, Vector3 dir, float maxOffset)
    {
        obstBuffer.Clear();
        if (selfId == null) return;

        Vector3 right = Vector3.Cross(Vector3.up, dir);
        SelfLateralExtents(right, out float selfL, out float selfR);
        float decel = EffectiveDeceleration(vehicleData.deceleration) * 0.8f;
        float followSpeed = 0.6f * Mathf.Max(Mathf.Abs(currentSpeed), 3f);
        float selfFront = selfId.Support(dir);
        float selfRear = selfId.Support(-dir);

        foreach (ActorIdentity other in ActorIdentity.All)
        {
            if (other == null || other == selfId) continue;

            Vector3 to = other.transform.position - origin;
            to.y = 0f;
            float along = Vector3.Dot(to, dir);
            float oNear = along - other.Support(-dir);
            float oFar = along + other.Support(dir);
            if (oFar < -selfRear - avoidPassedMargin) continue;    // 完全に通り過ぎた(中心が後ろでも、角が横にある間は残す)
            if (oNear > avoidScanRange) continue;

            // 同じ向きに、十分な速さで進んでいる車両は、追い越さず、後ろに付く(横に並んでいる間は残す)
            float leadAlong = Vector3.Dot(other.Velocity, dir);
            if (leadAlong > followSpeed && oNear > 0f) continue;

            float side = Vector3.Dot(to, right);
            float oMin = side - other.Support(-right);
            float oMax = side + other.Support(right);

            // ずらせる範囲(±maxOffset)の外にいる車両は、関係ない
            if (oMin - trafficSideMargin - selfR >= maxOffset || oMax + trafficSideMargin + selfL <= -maxOffset) continue;

            // 向かってくるAI車両が、実際に横へずれている分だけ、こちらの必要幅を減らす(ずれていなければ、全幅を確保する)
            ActorController ot = other.GetComponent<ActorController>();
            if (ot != null && !ot.isDead && ot.Control == ControlMode.AI && leadAlong < -1.5f)
            {
                Vector3 oRightT = Vector3.Cross(Vector3.up, ot.TravelDirection());
                float shift = Vector3.Dot(oRightT * ot.trafficOffset, right);    // 相手の横ずれを、こちらの右方向に直した値
                float away = shift * (side >= 0f ? 1f : -1f);                    // こちらの進路から離れる向きなら、プラス
                float credit = Mathf.Clamp(away, 0f, (oMax - oMin) * 0.3f);
                if (side >= 0f) oMin += credit; else oMax -= credit;
            }

            float dist = oNear - selfFront;
            float allowed;
            if (dist > 0f) allowed = Mathf.Max(0f, leadAlong) * trafficLeadTrust + SafeSpeed(decel, trafficReactionTime, dist - trafficStopGap);
            else if (along > 0f) allowed = 0f;
            else allowed = Mathf.Max(trafficPassSpeed * 0.5f, Mathf.Max(0f, leadAlong) * trafficLeadTrust);

            obstBuffer.Add(new Obst { oMin = oMin, oMax = oMax, dist = Mathf.Max(0f, dist), allowed = allowed, who = other });
        }
    }

    // 窓内の全障害物の外にある、ずらし量が最小の候補を選ぶ
    private bool PickAvoidOffset(Vector3 origin, Vector3 dir, Vector3 right, float maxOffset, float checkAlong,
                                 float distLimit, float selfL, float selfR, out float result)
    {
        result = 0f;

        offsetCandidates.Clear();
        offsetCandidates.Add(0f);
        int used = 0;
        foreach (Obst o in obstBuffer)
        {
            if (o.dist > distLimit) continue;    // 窓の外(奥)の障害物は、今は考えない
            used++;
            offsetCandidates.Add(o.oMin - trafficSideMargin - selfR - 0.05f);    // 相手の左側を通る
            offsetCandidates.Add(o.oMax + trafficSideMargin + selfL + 0.05f);    // 相手の右側を通る
        }

        bool preferHeld = avoidSide != 0 && Time.time < avoidSideUntil;    // 選んだ側は、少しの間、変えない
        float bestCost = float.MaxValue;
        bool found = false;
        int nOut = 0, nCovered = 0, nNoMesh = 0;

        foreach (float c in offsetCandidates)
        {
            if (Mathf.Abs(c) > maxOffset) { nOut++; continue; }

            bool clear = true;
            foreach (Obst o in obstBuffer)
            {
                if (o.dist > distLimit) continue;
                bool leftOk = c + selfR + trafficSideMargin <= o.oMin + 0.001f;
                bool rightOk = c - selfL - trafficSideMargin >= o.oMax - 0.001f;
                if (!leftOk && !rightOk) { clear = false; break; }
            }
            if (!clear) { nCovered++; continue; }

            float cost = Mathf.Abs(c);
            if (preferHeld && c != 0f && Mathf.Sign(c) != (float)avoidSide) cost += 100f;
            else if (c < 0f) cost += 0.01f;    // 同じ条件なら、右を選ぶ
            if (cost >= bestCost) continue;

            if (c != 0f && !IsLateralClear(origin, dir, right, checkAlong, c)) { nNoMesh++; continue; }

            bestCost = cost;
            result = c;
            found = true;
        }

        dbgPickInfo = $"候補{offsetCandidates.Count} 上限{maxOffset:F0}m超え{nOut} 他車と重なる{nCovered} メッシュ不可{nNoMesh} 障害物{used}/{obstBuffer.Count}台(窓内/全体)";
        return found;
    }


    // 層2・3: 前方の車両を避けるための、横ずらし量(右が+、経路が基準)を決める。AIの移動の前に、毎フレーム1回呼ぶ
    private float UpdateTrafficOffset()
    {
        if (selfId == null || driver == null) return 0f;

        bool hasPath = driver.HasPath;
        Vector3 origin = hasPath ? driver.PathPoint : transform.position;
        Vector3 dir = hasPath ? driver.PathDirection : Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        SelfLateralExtents(right, out float selfL, out float selfR);
        float maxOffset = blockedTimer > detourDelay ? detourMaxOffset : avoidMaxOffset;
        float target = 0f;
        corridorBlocker = null;

        CollectObstacles(origin, dir, detourMaxOffset);

        // 経路のまま(ずらし量0)で進むと、重なる障害物のうち、一番近いものと、一番低い速度の上限
        float nearest = float.MaxValue;
        float minAllowed = float.MaxValue;
        foreach (Obst o in obstBuffer)
        {
            if (o.oMin - trafficSideMargin >= selfR || o.oMax + trafficSideMargin <= -selfL) continue;
            if (o.dist < nearest) { nearest = o.dist; corridorBlocker = o.who; }
            minAllowed = Mathf.Min(minAllowed, o.allowed);
        }

        if (nearest != float.MaxValue)
        {
            // ほぼ止まっていて、許される速さも低い状態が続いたら、詰まっているとみなす
            if (minAllowed < 1f && Mathf.Abs(currentSpeed) < 1.5f) blockedTimer += Time.deltaTime;
            else blockedTimer = Mathf.Max(0f, blockedTimer - Time.deltaTime);

            if (PickAvoidOffset(origin, dir, right, maxOffset, Mathf.Max(nearest, 3f), nearest + avoidWindow, selfL, selfR, out float picked))
            {
                target = picked;
                int s = picked > 0f ? 1 : (picked < 0f ? -1 : 0);
                if (s != 0 && avoidSide != s) { avoidSide = s; avoidSideUntil = Time.time + 1.5f; }
            }

            // 相手が近いほど、先読みを短くして、大きく向きを変える
            driver.avoidLookahead = Mathf.Clamp(nearest * 0.4f, 3f, 10f);
        }
        else
        {
            blockedTimer = 0f;
            avoidSide = 0;
            driver.avoidLookahead = 10f;
        }

        // 増やすときは素早く、戻すときはゆっくり(すれ違った後に、車体の後ろが接触しないように)
        float speedAbs = Mathf.Abs(currentSpeed);
        bool growing = Mathf.Abs(target) >= Mathf.Abs(avoidOffsetCur);
        float rate = growing ? Mathf.Max(2f, speedAbs * avoidApproachSlope) : Mathf.Max(0.3f, speedAbs * avoidReturnSlope);
        avoidOffsetCur = Mathf.MoveTowards(avoidOffsetCur, target, rate * Time.deltaTime);

        trafficOffset = avoidOffsetCur;
        blockedTime = blockedTimer;
        return avoidOffsetCur;
    }

    // ずらした先が、メッシュ上にあり、そこまでまっすぐ行けるか
    private bool IsLateralClear(Vector3 origin, Vector3 dir, Vector3 right, float along, float lateral)
    {
        if (driver == null) return false;
        Vector3 p = origin + dir * Mathf.Min(along, 20f) + right * lateral;
        p.y = transform.position.y;    // 経路上の点は高さが0なので、車体の高さに合わせる
        if (!driver.ClampToMesh(p, out Vector3 snapped, 4f)) return false;

        Vector3 d = snapped - p;
        d.y = 0f;
        return d.magnitude < 1.5f && driver.IsStraightWalkable(transform.position, snapped);
    }

    // 止まったまま動かないNPCの診断。動くはずなのに、3秒以上ほぼ止まっていたら、状況を出力する
    private void LogStall(float x, float zFinal, bool brake)
    {
        if (isPlayer) return;
        bool shouldMove = state != AIState.Idle || routine == Routine.Patrol;
        if (!shouldMove || Mathf.Abs(currentSpeed) > 0.3f) { stallTimer = 0f; return; }

        stallTimer += Time.fixedDeltaTime;
        if (stallTimer < 3f) return;
        stallTimer = 0f;

        string wp = "なし";
        if (waypoints != null && waypoints.Length > 0 && waypoints[waypointIndex] != null && driver != null)
        {
            Vector3 w = waypoints[waypointIndex].position;
            Vector3 d = w - transform.position; d.y = 0f;

            string meshOff = "?";
            if (driver.ClampToMesh(w, out Vector3 sn, 60f))
            {
                Vector3 o = sn - w; o.y = 0f;
                meshOff = $"水平{o.magnitude:F1}m/高さ{sn.y - w.y:F1}m";
            }

            Vector3 e = driver.PathEnd - w; e.y = 0f;
            wp = $"{waypointIndex}/{waypoints.Length} 距離={d.magnitude:F1}m 到着済={routineArrived} 待機={waitTimer:F1}s " +
                 $"地点→最寄りメッシュ=({meshOff}) 経路の終点→地点={e.magnitude:F1}m 経路の残り={driver.RemainingDistance:F1}m 部分経路={driver.isPartial}";
        }

        string blk = "なし";
        if (dbgBlocker != null)
        {
            ActorController bt = dbgBlocker.GetComponent<ActorController>();
            blk = $"{dbgBlocker.name} 前方{dbgBlockerAlong:F1}m 横{dbgBlockerSide:F1}m 速度{dbgBlocker.Velocity.magnitude:F2} " +
                  (bt != null ? $"state={bt.state} 操作={bt.Control}" : "ActorControllerなし") +
                  $" 許容速度={dbgBlockerAllowed:F2}m/s" +
                  $" 占有範囲の隙間={selfId.DistanceTo(dbgBlocker):F1}m";
        }

        // 第2引数を渡すと、Consoleのログをクリックしたとき、止めている相手がHierarchyで選ばれる
        UnityEngine.Object ctx = dbgBlocker != null ? (UnityEngine.Object)dbgBlocker.gameObject : this;
        Debug.LogWarning($"[停止診断] {name} state={state} phase={phase} routine={routine} 地点={wp} " +
                         $"移動先={dbgHasDest} 経路={(driver != null && driver.HasPath)} " +
                         $"Drive出力 x={dbgRawX:F2} z={dbgRawZ:F2} / 最終 x={x:F2} z={zFinal:F2} brake={brake} " +
                         $"縁ブレーキ={dbgEdgeBraking} 車間制限={trafficLimitRatio:F2} 横ずらし={trafficOffset:F1} 詰まり={blockedTime:F1}s " +
                         $"| 止めている相手=[{blk}] 回避の探索=[{dbgPickInfo}] " +
                         $"復帰={recoverState} 試行={recoverAttempts} " +
                         $"寄り={yieldState} " +
                         $"中継点={viaActive} " +
                         $"旋回不可={dbgPivotBlocked} " +
                         $"| メッシュ上={(driver != null && driver.IsWalkableXZ(transform.position))} 速度={currentSpeed:F2}", ctx);
    }

    private static float SweptRadius(ActorIdentity v)
    {
        return Mathf.Sqrt(v.halfWidth * v.halfWidth + v.halfLength * v.halfLength);    // その場で旋回したときに、角が掃く半径
    }

    // 周りの車両の占有範囲が、自分の旋回の円(砲身の先端まで)の外にあるか。塞いでいる、一番近い車両も返す
    private bool CanPivotHere(out ActorIdentity blocker)
    {
        blocker = null;
        if (selfId == null) return true;
        float r = selfId.ReachRadius() + pivotPivotRegionMargin;
        Vector3 c = transform.position;
        float best = float.MaxValue;
        foreach (ActorIdentity other in ActorIdentity.All)
        {
            if (other == null || other == selfId) continue;
            Vector3 d = other.transform.position - c;
            d.y = 0f;
            if (d.sqrMagnitude > 900f) continue;    // 30m以上先は関係ない
            float gap = other.DistanceFromPoint(c);
            if (gap < r && gap < best) { best = gap; blocker = other; }
        }
        return blocker == null;
    }

    private bool CanPivotHere() => CanPivotHere(out _);

    // 前進を車間距離で止められていても、先読み点の向きへ、その場で旋回できるときは旋回する。
    // 経路追従がその場旋回を出していても、旋回の円に他の車両がいれば、旋回しない
    private void DriveWithTraffic(float x, float z)
    {
        float zl = LimitSpeedByTraffic(z);

        bool pivotingNow = driver != null && driver.IsPivoting && !isPlayer;
        bool wantsTurn = Mathf.Abs(x) > 0.3f;

        // 経路追従が、その場旋回を出している間は、旋回の円を確認する
        dbgPivotBlocked = false;
        if (pivotingNow && wantsTurn && Mathf.Abs(zl) < 0.05f)
        {
            if (!CanPivotHere(out ActorIdentity blocker))
            {
                dbgPivotBlocked = true;
                pivotBlocker = blocker;
                pivotBlockedTimer += Time.deltaTime;

                // 旋回する代わりに、相手から離れる向きへ動く(旋回の円が空けば、旋回できる)
                float escape = EscapeInput(blocker);
                if (Mathf.Abs(escape) > 0.01f)
                {
                    Move(0f, LimitSpeedByTraffic(escape));
                    return;
                }
                Move(0f, 0f, true);    // 離れられない(譲る側ではない)ときは、待つ
                return;
            }
        }
        pivotBlockedTimer = Mathf.Max(0f, pivotBlockedTimer - Time.deltaTime * 2f);

        // 前進を車間距離で止められている場合は、向きの調整だけ、旋回できるときに行う
        if (Mathf.Abs(zl) < 0.02f && z > 0.05f && driver != null && CanPivotHere())
        {
            Vector3 to = driver.LookPoint - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 1f)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
                float angle = Vector3.SignedAngle(fwd, to, Vector3.up);
                if (Mathf.Abs(angle) > 3f) x = Mathf.Clamp(angle / 20f, -1f, 1f);
            }
        }
        Move(x, zl);
    }

    private int TrafficPriority(ActorController t)
    {
        if (t == null) return 0;
        if (t.isDead) return -1;    // 残骸
        if (t.Control == ControlMode.Player) return 100;
        if (t.state == AIState.Engage || t.state == AIState.Alert) return 30;
        if (t.state == AIState.Search) return 20;
        if (t.routine != Routine.Patrol) return 0;    // 待機(動かない)

        // 巡回中: 地点に着いて、出発しようとしている(または出発したばかりの)車両は、接近中の車両より優先する
        bool leaving = t.routineArrived || Time.time < t.departUntil;
        return leaving ? 15 : 10;
    }

    // 譲る側か。優先順位が低い方。同順位は、固定の順序(インスタンスID)
    private bool IsYielder(ActorController other)
    {
        if (other != null && other.isDead) return true;    // 相手が残骸なら、頼まず自分が避ける
        int mine = TrafficPriority(this);
        int theirs = TrafficPriority(other);
        if (mine != theirs) return mine < theirs;
        return other == null || GetInstanceID() > other.GetInstanceID();
    }

    // 後ろへ、まっすぐ下がれる距離(want まで)。車両がいれば、その手前まで。NavMeshの外には出ない
    private float RearClearance(float want)
    {
        Vector3 back = -Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Vector3 right = Vector3.Cross(Vector3.up, back);
        float selfRear = selfId.Support(back);
        float selfR = selfId.Support(right) + 0.3f;
        float selfL = selfId.Support(-right) + 0.3f;
        float free = want;

        foreach (ActorIdentity other in ActorIdentity.All)
        {
            if (other == null || other == selfId) continue;

            Vector3 to = other.transform.position - transform.position;
            to.y = 0f;
            float along = Vector3.Dot(to, back);
            if (along + other.Support(back) < 0f) continue;    // 完全に、前方側
            float oNear = along - other.Support(-back);        // 相手の、こちらに近い端
            if (oNear > want + 15f) continue;

            float side = Vector3.Dot(to, right);
            float oMin = side - other.Support(-right);
            float oMax = side + other.Support(right);
            if (oMin >= selfR || oMax <= -selfL) continue;     // 後退の進路の外

            free = Mathf.Min(free, oNear - selfRear - trafficStopGap);
        }

        for (float d = free; d >= 2f; d -= 1.5f)
        {
            Vector3 p = transform.position + back * (d + selfRear);
            if (driver.IsWalkableXZ(p) && driver.IsStraightWalkable(transform.position, p)) return d;
        }
        return 0f;
    }


    // 巡回中なら、詰まっている地点を諦めて、次の地点へ進む(最後の手段)
    private void GiveUpDestination()
    {
        recoverAttempts = 0;
        if (state == AIState.Idle && routine == Routine.Patrol && waypoints != null && waypoints.Length > 1)
        {
            Debug.Log($"[渋滞] {name} 地点{waypointIndex}を諦めて、次の地点へ");
            routineArrived = false;
            waitTimer = 0f;
            AdvanceWaypoint();
            if (driver != null) driver.ResetPath();
        }
    }

    // 渋滞からの復帰: 詰まって動けないとき、後ろへ下がって間隔を空け、旋回の余裕を作ってから、やり直す
    private bool HandleTrafficRecovery()
    {
        if (selfId == null || driver == null || loco == null) return false;

        // 旋回できないまま続いたら、塞いでいる車両に脇へ寄ってもらう(優先が低い側が譲る)。だめなら、旋回の円が空くまで下がる
        if (recoverState == Recover.None && pivotBlockedTimer >= pivotBlockDelay && pivotBlocker != null && Time.time >= recoverCooldownUntil)
        {
            ActorIdentity pb = pivotBlocker;
            ActorController pbt = pb.GetComponent<ActorController>();
            bool pbYielder = IsYielder(pbt);

            if (pbt != null && !pbYielder && pbt.TryRequestYield(this))
            {
                Debug.Log($"[旋回] {name} → {pb.name} に、旋回の邪魔なので、脇へ寄るよう要求");
                recoverCooldownUntil = Time.time + yieldRequestWait;
                pivotBlockedTimer = 0f;
                return false;
            }

            float gapNow = pb.DistanceFromPoint(transform.position);
            float needBack = Mathf.Clamp(selfId.ReachRadius() + recoverBackMargin - gapNow, 3f, recoverBackMax);
            float freeBack = RearClearance(needBack);
            if (freeBack >= 2f)
            {
                recoverBlocker = pb;
                BeginBackoff(Mathf.Min(needBack, freeBack), "旋回の円が空かない");
                pivotBlockedTimer = 0f;
                return true;
            }

            // 下がれない: 少し待って、また試す。失敗を数える
            recoverAttempts++;
            recoverCooldownUntil = Time.time + 2f;
            pivotBlockedTimer = 0f;
            if (!TryStartDetour(pb) && recoverAttempts >= recoverMaxAttempts) GiveUpDestination();
        }

        if (recoverState == Recover.Back)
        {
            recoverTimer += Time.deltaTime;
            Vector3 moved = transform.position - recoverStartPos;
            moved.y = 0f;
            float timeout = recoverBackDist / Mathf.Max(0.5f, recoverReverseSpeed) * 2f + 2f;
            if (moved.magnitude >= recoverBackDist || recoverTimer > timeout)
            {
                recoverState = Recover.Hold;
                recoverTimer = 0f;
                recoverHoldTime = UnityEngine.Random.Range(recoverHoldMin, recoverHoldMax);
            }
            else
            {
                driver.ResetPath();
                Move(0f, LimitSpeedByTraffic(-recoverReverseSpeed / vehicleData.maxSpeed));    // 後ろの車両には、近づきすぎない
                return true;
            }
        }

        if (recoverState == Recover.Hold)
        {
            recoverTimer += Time.deltaTime;
            if (recoverTimer < recoverHoldTime)
            {
                Move(0f, 0f, true);
                return true;
            }
            // 待ち終わり: 通常の動きに戻す(やり直し)
            recoverState = Recover.None;
            recoverAttempts++;
            recoverCooldownUntil = Time.time + 1f;
            blockedTimer = 0f;
            recoverJitter = -1f;
            driver.ResetPath();

            if (!TryStartDetour(recoverBlocker) && recoverAttempts >= recoverMaxAttempts) GiveUpDestination();
            return false;
        }

        // 詰まっていない時間が続けば、失敗の回数を忘れる
        if (blockedTimer <= 0.01f) { unblockedTime += Time.deltaTime; if (unblockedTime > 6f) recoverAttempts = 0; }
        else unblockedTime = 0f;

        if (corridorBlocker == null || blockedTimer <= 0.01f) { recoverJitter = -1f; return false; }
        if (Time.time < recoverCooldownUntil) return false;
        if (recoverJitter < 0f) recoverJitter = UnityEngine.Random.Range(0f, 1.5f);

        ActorController bt = corridorBlocker.GetComponent<ActorController>();
        bool yielder = IsYielder(bt);

        // 止まっている味方が相手なら、まず脇へ寄ってもらう(それでも動かなければ、自分が下がる)
        if (bt != null && !yielder && blockedTimer >= recoverDelay && bt.TryRequestYield(this))
        {
            Debug.Log($"[渋滞] {name} → {bt.name} に、脇へ寄るよう要求");
            recoverCooldownUntil = Time.time + yieldRequestWait;
            return false;
        }

        float threshold = recoverDelay + (yielder ? 0f : recoverPatience) + recoverJitter;
        if (blockedTimer < threshold) return false;

        // 下がる距離: 自分の旋回の円(砲身の先端まで)が、相手の占有範囲から離れるまで。失敗が続くほど、長く下がる
        float distNow = corridorBlocker.DistanceFromPoint(transform.position);
        float need = selfId.ReachRadius() + recoverBackMargin - distNow;
        need = Mathf.Clamp(need * (1f + 0.5f * recoverAttempts), 3f, recoverBackMax);

        float free = RearClearance(need);

        if (free < 2f)
        {
            // 後ろが空いていない: 下がれない。少し待って、また試す
            recoverAttempts++;
            recoverCooldownUntil = Time.time + 2f;
            blockedTimer = 0f;
            recoverJitter = -1f;
            if (!TryStartDetour(corridorBlocker) && recoverAttempts >= recoverMaxAttempts) GiveUpDestination();
            return false;
        }

        recoverBackDist = Mathf.Min(need, free);
        recoverBlocker = corridorBlocker;
        recoverStartPos = transform.position;
        recoverTimer = 0f;
        recoverState = Recover.Back;
        driver.ResetPath();
        Debug.Log($"[渋滞] {name} 後退{recoverBackDist:F1}m 相手={corridorBlocker.name} 譲る側={yielder} 試行{recoverAttempts} 相手との隙間={selfId.DistanceTo(corridorBlocker):F1}m");
        Move(0f, 0f, true);
        return true;
    }

    // 進行方向(経路があれば、経路の向き)。他の車両が、進路を知るために使う
    public Vector3 TravelDirection()
    {
        if (driver != null && driver.HasPath) return driver.PathDirection;
        return Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
    }

    // 通れない車両から、脇へ寄るよう頼まれる。受けられるなら true
    public bool TryRequestYield(ActorController requester)
    {
        if (isPlayer || isDead || driver == null || loco == null || selfId == null || requester == null) return false;
        if (yieldState != YieldState.None || Time.time < yieldCooldownUntil) return false;
        if (state != AIState.Idle || recoverState != Recover.None) return false;

        ActorIdentity rid = requester.GetComponent<ActorIdentity>();
        if (rid == null || ActorIdentity.GetRelation(selfId.teamId, rid.teamId) != Relation.Friendly) return false;

        bool stationary = routine == Routine.Hold || (routine == Routine.Patrol && routineArrived);
        if (!stationary) return false;
        if (TrafficPriority(this) > TrafficPriority(requester)) return false;    // 優先の高い車両は、どかさない

        if (!TryPickPullOverSpot(requester, rid, out Vector3 spot)) return false;

        yieldFor = requester;
        yieldHome = transform.position;
        yieldDest = spot;
        yieldState = YieldState.Moving;
        yieldTimer = 0f;
        driver.ResetPath();
        Debug.Log($"[渋滞] {name} が、{requester.name} の要求で、脇へ寄る");
        return true;
    }

    // 要求した車両の進路から外れる、脇の位置を探す。到達でき、他の車両とぶつからない点だけ
    private bool TryPickPullOverSpot(ActorController requester, ActorIdentity rid, out Vector3 spot)
    {
        spot = Vector3.zero;
        Vector3 dirR = requester.TravelDirection();
        Vector3 rightR = Vector3.Cross(Vector3.up, dirR);
        Vector3 rel = transform.position - requester.transform.position;
        rel.y = 0f;

        float side = Vector3.Dot(rel, rightR);                                    // 要求した車両の進路に対する、自分の横の位置(右が+)
        float clearSide = selfId.halfWidth + rid.halfWidth + yieldMoveMargin;    // 進路の外へ出るのに必要な、横の位置
        int first = side >= 0f ? 1 : -1;                                          // 近い側から試す

        for (int k = 0; k < 2; k++)
        {
            float scale = k == 0 ? 1f : 1.5f;
            for (int s = 0; s < 2; s++)
            {
                int sign = s == 0 ? first : -first;
                float disp = sign * clearSide * scale - side;    // 横へ動く距離
                if (Mathf.Abs(disp) > 15f) continue;

                Vector3 cand = transform.position + rightR * disp;
                if (!driver.ClampToMesh(cand, out Vector3 snapped, 3f)) continue;
                Vector3 gap = snapped - cand;
                gap.y = 0f;
                if (gap.magnitude > 1.5f) continue;
                if (!driver.IsStraightWalkable(transform.position, snapped)) continue;
                if (!driver.IsReachable(transform.position, snapped)) continue;

                bool free = true;
                foreach (ActorIdentity other in ActorIdentity.All)
                {
                    if (other == null || other == selfId) continue;
                    Vector3 d = other.transform.position - snapped;
                    d.y = 0f;
                    if (d.magnitude < SweptRadius(selfId) + SweptRadius(other) - 1f) { free = false; break; }
                }
                if (!free) continue;

                spot = snapped;
                return true;
            }
        }
        return false;
    }

    private void CancelYield()
    {
        yieldState = YieldState.None;
        yieldFor = null;
        yieldCooldownUntil = Time.time + yieldCooldown;
        if (driver != null) driver.ResetPath();
    }

    // 押しのけ要求を受けているときの動き。動きを出したら true(呼び出し側は return する)
    private bool HandleYieldOrder()
    {
        if (yieldState == YieldState.None) return false;

        if (state != AIState.Idle || yieldFor == null || yieldFor.IsDead) { CancelYield(); return false; }

        yieldTimer += Time.deltaTime;

        switch (yieldState)
        {
            case YieldState.Moving:
                {
                    Vector3 to = yieldDest - transform.position;
                    to.y = 0f;
                    if (to.magnitude <= 2.5f)
                    {
                        yieldState = YieldState.Waiting;
                        yieldTimer = 0f;
                        return true;
                    }
                    if (yieldTimer > 8f)
                    {
                        // 寄れなかった: 寄れたことにして待つのではなく、要求を取り消す(要求した側は、自分で下がる)
                        Debug.LogWarning($"[渋滞] {name} 脇へ寄れなかった(時間切れ)。要求を取り消す");
                        CancelYield();
                        return false;
                    }
                    DriveTo(yieldDest, 0.5f, true);
                    return true;
                }

            case YieldState.Waiting:
                {
                    // 要求した車両が、自分より先へ進んだら(通過後)、戻る
                    Vector3 d = yieldFor.transform.position - transform.position;
                    d.y = 0f;
                    bool passed = Vector3.Dot(d, yieldFor.TravelDirection()) > yieldPassDistance;
                    if (passed || yieldTimer > yieldMaxHold || d.magnitude > 40f)
                    {
                        yieldState = YieldState.Returning;
                        yieldTimer = 0f;
                        driver.ResetPath();
                        return true;
                    }
                    driver.ResetPath();
                    Move(0f, 0f, true);
                    return true;
                }

            case YieldState.Returning:
                {
                    Vector3 to = yieldHome - transform.position;
                    to.y = 0f;
                    if (to.magnitude <= 2.5f || yieldTimer > 12f) { CancelYield(); return false; }
                    DriveTo(yieldHome, 0.5f, true);
                    return true;
                }
        }
        return false;
    }

    // 反応時間の間は、今の速さのまま進む前提で、gap の手前で止まれる速さの上限
    private static float SafeSpeed(float decel, float reactionTime, float gap)
    {
        float g = Mathf.Max(0f, gap);
        float k = decel * reactionTime;
        return -k + Mathf.Sqrt(k * k + 2f * decel * g);
    }

    // 動く指示を出しているのに、位置も向きもほとんど変わらない状態を検出して、段階的に対処する
    private void UpdateStuckWatch(float x, float z, bool brake)
    {
        if (isPlayer || driver == null) return;

        // 車間距離の制限で前進が止められていても、動こうとしているなら、動く指示を出しているとみなす(制限前の指示も見る)
        float cx = Mathf.Abs(dbgRawX) > Mathf.Abs(x) ? dbgRawX : x;
        float cz = Mathf.Abs(dbgRawZ) > Mathf.Abs(z) ? dbgRawZ : z;
        bool commanding = dbgHasDest && ((!brake && (Mathf.Abs(cz) > 0.15f || Mathf.Abs(cx) > 0.3f)) || dbgPivotBlocked);
        // 制限で止められている間は、列に並んで待つ場合もあるので、判定を長めにする
        float window = (Mathf.Abs(z) < 0.05f && Mathf.Abs(x) < 0.1f) ? stuckWindow * 2.5f : stuckWindow;

        bool busy = recoverState != Recover.None || yieldState != YieldState.None;    // 後退や押しのけの最中は、別の処理が動かしている
        if (!commanding || busy)
        {
            stuckRefValid = false;
            return;
        }

        if (!stuckRefValid)
        {
            stuckRefPos = transform.position;
            stuckRefYaw = transform.eulerAngles.y;
            stuckRefTime = Time.time;
            stuckRefValid = true;
            return;
        }
        if (Time.time - stuckRefTime < window) return;

        Vector3 moved = transform.position - stuckRefPos;
        moved.y = 0f;
        float turned = Mathf.Abs(Mathf.DeltaAngle(stuckRefYaw, transform.eulerAngles.y));
        stuckRefValid = false;    // 次の区間を、改めて測る

        if (moved.magnitude >= stuckMoveMin || turned >= stuckTurnMin) return;    // 動けている

        OnStuck(moved.magnitude, turned, x, z);
    }

    private void OnStuck(float moved, float turned, float x, float z)
    {
        if (Time.time - lastStuckTime > stuckForgetTime) stuckCount = 0;
        lastStuckTime = Time.time;
        stuckCount++;

        Debug.LogWarning($"[詰まり] {name} 動く指示(x={x:F2} z={z:F2})なのに、{stuckWindow:F0}秒で{moved:F2}m・{turned:F1}度しか動けない " +
                         $"state={state} phase={phase} 回数={stuckCount}", this);

        if (stuckCount == 1)
        {
            // 1回目: 経路を引き直す
            driver.ResetPath();
            avoidOffsetCur = 0f;
            blockedTimer = 0f;
        }
        else if (stuckCount == 2)
        {
            // 2回目: 交戦中の特別な動きなら取り消す。そうでなければ、後ろへ下がって、やり直す
            if (phase != EngagePhase.Hold)
            {
                phase = EngagePhase.Hold;
                driver.ResetPath();
            }
            else
            {
                float free = RearClearance(6f);
                if (free >= 2f) BeginBackoff(Mathf.Min(6f, free), "詰まり");
                else driver.ResetPath();
            }
        }
        else
        {
            // 3回目以降: 目的地を諦める
            stuckCount = 0;
            GiveUpStuckDestination();
        }
    }

    private void BeginBackoff(float dist, string reason)
    {
        recoverBackDist = dist;
        recoverStartPos = transform.position;
        recoverTimer = 0f;
        recoverState = Recover.Back;
        driver.ResetPath();
        Debug.Log($"[渋滞] {name} 後退{dist:F1}m 理由={reason}");
    }

    private void GiveUpStuckDestination()
    {
        driver.ResetPath();
        if (phase != EngagePhase.Hold) { phase = EngagePhase.Hold; return; }
        if (state == AIState.Search) { ChangeState(AIState.Idle); return; }
        if (state == AIState.Idle && routine == Routine.Patrol) GiveUpDestination();
    }

    // 塞いでいる車両の周囲に中継点の候補を置き、「自分 → 中継点 → 目的地」の経路が、どちらも引けて、相手の近くを通らないものを探す
    private bool TryPlanDetour(ActorIdentity blocker, Vector3 goal, out Vector3 via)
    {
        via = Vector3.zero;
        if (driver == null || selfId == null) return false;

        Vector3 bp = blocker.transform.position;
        Vector3 from = transform.position;
        float clearance = SweptRadius(blocker) + selfId.halfWidth + 0.5f;
        float radius = SweptRadius(blocker) + SweptRadius(selfId) + detourRadiusExtra;

        float bestLen = float.MaxValue;
        bool found = false;
        for (int i = 0; i < 8; i++)
        {
            float ang = i * 45f * Mathf.Deg2Rad;
            Vector3 cand = bp + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * radius;
            cand.y = from.y;
            if (!driver.ClampToMesh(cand, out Vector3 snapped, 4f)) continue;
            if (!driver.TryPlanAvoiding(from, snapped, bp, clearance, out float l1)) continue;
            if (!driver.TryPlanAvoiding(snapped, goal, bp, clearance, out float l2)) continue;

            if (l1 + l2 < bestLen)
            {
                bestLen = l1 + l2;
                via = snapped;
                found = true;
            }
        }
        if (found)
        {
            Debug.DrawLine(from + Vector3.up * 2f, via + Vector3.up * 2f, Color.yellow, 4f);
            Debug.DrawLine(via + Vector3.up * 2f, goal + Vector3.up * 2f, Color.yellow, 4f);
        }
        return found;
    }

    private bool TryStartDetour(ActorIdentity blocker)
    {
        if (recoverAttempts < detourAfterAttempts || !hasLastDest || viaActive) return false;
        if (blocker == null) return false;    // 相手がいなくなっていれば、何もしない
        if (!TryPlanDetour(blocker, lastDest, out Vector3 via)) return false;

        viaActive = true;
        viaPoint = via;
        viaTimer = 0f;
        driver.ResetPath();
        Debug.Log($"[渋滞] {name} 別経路: {blocker.name} の周りを回る中継点へ");
        return true;
    }

    private void SelfLateralExtents(Vector3 right, out float left, out float rightExt)
    {
        left = selfId.Support(-right) + trafficYawAllowance;
        rightExt = selfId.Support(right) + trafficYawAllowance;
    }

    // 旋回できないとき、相手から離れるための前後入力(前進が+)。0なら、動かずに待つ
    private float EscapeInput(ActorIdentity blocker)
    {
        if (blocker == null || selfId == null) return 0f;

        Vector3 to = blocker.transform.position - transform.position;
        to.y = 0f;
        Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        float along = Vector3.Dot(to, fwd);    // 相手が、前(+)か、後ろ(-)か

        float speed = 0.25f;                    // 離れるときは、ゆっくり動く
        if (Mathf.Abs(along) > selfId.halfLength * 0.5f)
        {
            // 前後にずれている: 相手と反対の向きへ
            float dir = along > 0f ? -1f : 1f;
            return dir > 0f ? CanMoveDir(fwd, 3f) * speed : -CanMoveDir(-fwd, 3f) * speed;
        }

        // ほぼ真横(横並び): 譲る側だけが、前進して抜ける。譲らない側は、待つ
        ActorController bt = blocker.GetComponent<ActorController>();
        if (!IsYielder(bt)) return 0f;
        return CanMoveDir(fwd, 3f) * speed;
    }

    // dir の向きに、distance(m)進めるか(NavMeshの内側で、車両がいなければ1、だめなら0)
    private float CanMoveDir(Vector3 dir, float distance)
    {
        if (driver == null) return 0f;
        Vector3 p = transform.position + dir * (selfId.Support(dir) + distance);
        if (!driver.IsWalkableXZ(p)) return 0f;
        foreach (ActorIdentity other in ActorIdentity.All)
        {
            if (other == null || other == selfId) continue;
            if (other.DistanceFromPoint(p) < 0.5f) return 0f;
        }
        return 1f;
    }
}

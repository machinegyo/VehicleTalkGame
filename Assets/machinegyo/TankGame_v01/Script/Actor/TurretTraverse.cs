// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 左右に旋回する機構。誰が操作しているかは知らず、指示されたとおりに動く
// 砲塔は車体とは別の Rigidbody にして、ジョイントの駆動で回す(Transform は直接書き換えない)
public class TurretTraverse : MonoBehaviour
{

    // 照準点を調べるときの設定(操作側が読む。Inspectorの設定値を保つため、ここに置いている)
    public float sphereCastRadius = 0.1f;
    public float maxDistance = 3000.0f;

    [Header("物理駆動")]
    public float acceleration = 120f;       // 旋回の加速・減速(度/秒^2)
    public float manualSensitivity = 0.02f; // 手動操作: マウス移動量1あたりの角度(度)
    public float manualMaxLead = 30f;       // 手動操作: 目標角が今の向きより先行できる上限(度)

    [Header("確認用(読み取り専用)")]
    public string dbgMode;
    public float dbgCurrent;    // 今の角度(度)
    public float dbgGoal;       // 目標の角度(度)
    public float dbgCommand;    // 基準角が動いている速度(度/秒)
    public float dbgSetpoint;   // 基準角(度)。実際の角度との差が、拘束で支えているずれ
    public bool dbgSlipped;     // 直前のステップで、安全弁が働いて滑ったか
    public float dbgLoad;       // 拘束に必要なトルク ÷ 上限。1以上なら上限に達している(保てていない)
    public float dbgPeakLoad;   // 直近2秒の dbgLoad の最大。この値 × 今の上限が、必要な保持トルクの目安
    public float dbgPeakError;  // 直近2秒の、基準角と実際の角度の差の最大(度)
    public float dbgActual;     // 実際の速度(度/秒)

    public bool dbgLog = false;    // ONなら、1秒ごとに状態を Console に出す
    private float dbgNextLog;

    private enum Mode { Hold, Aim, Manual }
    private Mode mode = Mode.Hold;
    private Vector3 aimPosition;
    private float targetYaw;       // 車体から見た目標角(度)。Hold と Manual で使う
    private float speed;           // 最高速度(度/秒)。VehicleData から読む
    private MountDriveData drive = new MountDriveData();    // VehicleData から読む
    private AngleServo servo;      // 角度を常に拘束する制御
    private float dbgPeakReset;
    private const float MinAimDistance = 2f;    // 照準点が、旋回軸からこれ(m)より近い間は、向きを決められないので、今の向きを保つ
    private float spinTotal, spinWindowEnd, spinPrevYaw;    // 回りすぎの検出用

    private Rigidbody body;
    private Rigidbody hull;
    private ConfigurableJoint joint;

    [System.NonSerialized] public string dbgContact = "";    // 直前の物理ステップで触れた相手
    [System.NonSerialized] public string dbgContactLast = "";

    void OnCollisionStay(Collision collision)
    {
        ContactPoint c = collision.GetContact(0);
        dbgContact = $"{c.thisCollider.name}→{c.otherCollider.transform.root.name}/{c.otherCollider.name}";
    }

    void Awake()
    {
        body = HingeDrive.GetOrAdd<Rigidbody>(gameObject);
    }

    // 重さと重心の設定(TrackedLocomotion の Awake)が済んでから、つなぐ
    void Start()
    {
        Rigidbody parentBody = transform.parent != null ? transform.parent.GetComponentInParent<Rigidbody>() : null;
        if (parentBody == null)
        {
            Debug.LogError($"{name}: 接続先(車体の Rigidbody)がありません", this);
            enabled = false;
            return;
        }
        hull = parentBody;
        joint = HingeDrive.Connect(body, hull, Vector3.up, Vector3.forward);

        ActorController actor = GetComponentInParent<ActorController>();
        VehicleData data = actor != null ? actor.vehicleData : null;
        speed = data != null ? data.turretTraverseSpeed : 0f;
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, speed * Mathf.Deg2Rad * 2f);
        targetYaw = CurrentYaw();
        string driveError = "VehicleData がありません";
        if (data != null && data.TryResolveDrive(true, acceleration, out MountDriveData resolved, out driveError)) drive = resolved;
        servo = new AngleServo(joint, drive, true, 0f, 0f, targetYaw);

        if (speed <= 0f || !drive.IsValid)
        {
            string dataName = data != null ? data.name : "VehicleData なし";
            Debug.LogError($"{name}: {dataName} の速度、または turretDrive を決められません: {driveError}", this);
            servo.Release();
            enabled = false;
            return;
        }
    }

    void OnDisable()
    {
        if (servo != null) servo.Release();    // 制御をやめても、安全弁のトルクで抵抗する
    }

    // 取り付け先に対する、今の回転速度(度/秒)
    private float ActualSpeed()
    {
        return Vector3.Dot(body.angularVelocity - hull.angularVelocity, hull.rotation * Vector3.up) * Mathf.Rad2Deg;
    }

    void FixedUpdate()
    {
        if (servo == null) return;

        float current = CurrentYaw();
        float goal = current;
        float bias = 0f;    // ワールドの点を狙うときは、車体が旋回する分を打ち消す
        if (mode == Mode.Aim && HorizontalDistanceTo(aimPosition) >= MinAimDistance)
        {
            goal = YawTo(aimPosition);
            bias = -Vector3.Dot(hull.angularVelocity, hull.rotation * Vector3.up) * Mathf.Rad2Deg;
        }
        else if (mode == Mode.Manual)
        {
            goal = targetYaw;
        }

        if (mode != Mode.Hold) body.WakeUp();
        servo.Step(current, mode != Mode.Hold, goal, speed, acceleration, bias, ActualSpeed());

        dbgMode = mode.ToString();
        dbgCurrent = current;
        dbgGoal = goal;
        dbgCommand = servo.SetpointSpeed;
        dbgSetpoint = servo.Setpoint;
        dbgSlipped = servo.Slipped;
        dbgLoad = servo.Load;
        if (Time.time >= dbgPeakReset)
        {
            dbgPeakReset = Time.time + 2f;
            dbgPeakLoad = 0f;
            dbgPeakError = 0f;
        }
        dbgPeakLoad = Mathf.Max(dbgPeakLoad, dbgLoad);
        dbgPeakError = Mathf.Max(dbgPeakError, Mathf.Abs(Mathf.DeltaAngle(current, servo.Setpoint)));
        dbgActual = ActualSpeed();

        dbgContactLast = dbgContact;
        dbgContact = "";

        CheckOverSpin(current);

        if (dbgLog && Time.time >= dbgNextLog)
        {
            dbgNextLog = Time.time + 1f;
            LogState();
        }
    }

    // 5秒間に、2回転(720度)以上回ったら、原因調べ用に状態を出す(目標がほとんど動いていないのに回っているときの手がかり)
    private void CheckOverSpin(float current)
    {
        spinTotal += Mathf.Abs(Mathf.DeltaAngle(spinPrevYaw, current));
        spinPrevYaw = current;
        if (Time.time < spinWindowEnd) return;

        if (spinWindowEnd > 0f && spinTotal >= 720f)
        {
            string aim = mode == Mode.Aim ? $"目標={YawTo(aimPosition):F0}度 距離={HorizontalDistanceTo(aimPosition):F1}m" : "目標なし";
            Debug.LogWarning($"[砲塔が回りすぎ] {transform.root.name}/{name} 5秒で{spinTotal:F0}度 mode={mode} {aim} "
                             + $"基準速度={dbgCommand:F0} 車体の旋回={hull.angularVelocity.y * Mathf.Rad2Deg:F0}度/秒 滑り={dbgSlipped}", this);
        }
        spinTotal = 0f;
        spinWindowEnd = Time.time + 5f;
    }

    // この座標へ向け続ける
    public void SetAimPosition(Vector3 pos)
    {
        aimPosition = pos;
        mode = Mode.Aim;
    }

    public void ClearAim()
    {
        if (mode == Mode.Hold || joint == null) return;
        mode = Mode.Hold;
    }

    // 手動で回す。input はマウスの移動量。目標角を動かすだけで、回すのはモーター
    public void RotateManually(float input)
    {
        if (joint == null) return;

        if (input == 0f)
        {
            if (mode == Mode.Aim) mode = Mode.Hold;    // 基準角は、今の位置で止まる
            return;
        }

        float current = CurrentYaw();
        if (mode != Mode.Manual)
        {
            targetYaw = current;
            mode = Mode.Manual;
        }

        float lead = Mathf.DeltaAngle(current, targetYaw + input * manualSensitivity);
        targetYaw = current + Mathf.Clamp(lead, -manualMaxLead, manualMaxLead);
    }

    // 車体から見た、今の砲塔の角度
    private float CurrentYaw()
    {
        Vector3 forward = Quaternion.Inverse(hull.rotation) * (body.rotation * Vector3.forward);
        return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }

    // 旋回軸から座標までの、水平の距離(m)
    private float HorizontalDistanceTo(Vector3 position)
    {
        Vector3 d = position - body.position;
        d.y = 0f;
        return d.magnitude;
    }

    // 車体から見た、座標の方向(左右角度)
    private float YawTo(Vector3 position)
    {
        Vector3 local = Quaternion.Inverse(hull.rotation) * (position - body.position);
        return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
    }

    // 原因調べ用。角度はすべて、車体の正面を0とした左右角(度)
    private void LogState()
    {
        string aim = mode == Mode.Aim ? YawTo(aimPosition).ToString("F0") : "なし";

        // 見た目の砲身がある方向: 砲身の描画範囲の中心が、旋回軸から見てどちらにあるか(軸の向きに依存しない)
        string visible = "不明";
        GunElevation gun = GetComponentInChildren<GunElevation>();
        Renderer[] renderers = gun != null ? gun.GetComponentsInChildren<Renderer>() : new Renderer[0];
        if (renderers.Length > 0)
        {
            Bounds bounds = renderers[0].bounds;
            foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
            visible = YawTo(bounds.center).ToString("F0");
        }

        Vector3 zAxis = hull.transform.InverseTransformDirection(transform.forward);
        float transformYaw = Mathf.Atan2(zAxis.x, zAxis.z) * Mathf.Rad2Deg;

        Debug.Log($"[砲塔] {transform.root.name}/{name} mode={mode} "
                  + $"目標={aim} 物理={CurrentYaw():F0} Transform={transformYaw:F0} 見た目の砲身={visible} "
                  + $"基準速度={dbgCommand:F0} 基準角={dbgSetpoint:F0} 滑り={dbgSlipped} 負荷={dbgLoad:F2}/最大{dbgPeakLoad:F2} ずれ最大={dbgPeakError:F2}度 実速度={dbgActual:F0} 接続先={hull.name} 親={transform.parent.name} "
                  + $"保持トルク={drive.holdTorque:F0} 砲塔の接触={dbgContactLast} "
                  + (gun != null ? $"砲身の接触={gun.dbgContactLast} 砲身の角度={gun.dbgCurrent:F0}/{gun.dbgGoal:F0}" : "砲身なし"), this);
    }
}

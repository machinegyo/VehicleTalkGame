// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.InputSystem;

// SphereCast式サスペンション+履帯駆動。Rigidbodyのある車体のルートに付ける。
// 入力は SetInput(x, z, brake) で受け取る(x: 旋回、右が+ / z: 前後)。性能は VehicleData から読む。
[RequireComponent(typeof(Rigidbody))]
public class TrackedLocomotion : MonoBehaviour
{
    [Header("車両データ(空なら、同じオブジェクトのActorControllerから取る)")]
    public VehicleData vehicleData;

    [Header("車体")]
    public float centerOfMassY = -0.3f;      // 重心の高さ(ローカル)。低いほどひっくり返りにくい

    [Header("接地点(自動で並べる)")]
    public int pointsPerSide = 4;            // 片側の接地点の数
    public float trackLength = 5.0f;         // 前後の端から端までの長さ
    public float trackHalfWidth = 1.5f;      // 車体の中心から、履帯の中心までの距離
    public float mountY = 0f;                // 球を撃ち出す高さ(ローカルY)
    public bool autoMountY = false;          // ONなら、mountY を自動で決める(モデルの原点が足元にあるプレハブ用)
    public float pivotHeightAtRest = 0f;     // autoMountY がONのとき、静止時に、モデルの原点が地面から浮く高さ(m)

    [Header("サスペンション")]
    public float restLength = 1.2f;          // バネが伸びきった時の、撃ち出し位置から地面までの距離
    public float compressionAtRest = 0.3f;   // 静止時にバネが縮んでいる量(m)
    public float dampingRatio = 0.5f;        // 減衰比(1で振動しない。0.3〜1の範囲で調整)
    public float extraRayLength = 0.3f;      // 伸びきった位置より先まで、伸ばす長さ
    public float sphereRadius = 0.4f;        // 球の半径。静止時の地上高(0.9m)より小さくする
    public LayerMask groundMask = ~0;

    [Header("駆動")]
    public float turnAcceleration = 8f;      // 旋回のための、左右の履帯の速度差を作る加速度
    public float driveResponse = 0.5f;       // 0〜1。大きいほど目標の速度へ素早く合わせる。振動するなら下げる
    public float yawControl = 4f;            // 回転を、目標の旋回速度へ近づける強さ(1/秒)

    [Header("外力への備え")]
    public float maxAngularSpeed = 3f;       // 車体が回る速さの上限(rad/s)
    public float maxDepenetration = 2f;      // めり込みを押し戻す速さの上限(m/s)

    [Header("摩擦")]
    public float frictionOverride = 0f;      // 0より大きければ、前後の摩擦係数をこの値にする(0なら tan(登坂限界角))
    public float lateralFriction = 1.5f;     // 横の摩擦係数(履帯は横に滑りにくいので、前後より大きくする)
    public float lateralGrip = 0.8f;         // 横滑りを打ち消す強さ(0〜1)
    public float minTractionRatio = 0.3f;    // 地面に触れている点は、静止時の荷重のこの割合までは荷重があるものとして扱う

    [Header("静止保持(止まっているとき、斜面で滑らない)")]
    public float holdSpeed = 0.5f;                       // この速さ以下で、保持を効かせる(m/s)
    [Range(0f, 1f)] public float wreckHoldRatio = 1f;    // 残骸の保持の強さ(1で完全に止まる、下げると押されやすく、ゆっくり滑る)

    [Header("デバッグ")]
    public bool debugKeyboard = false;       // ONなら、WASD/Space/Rで直接操作する(テストシーン用)
    public Transform followCamera;           // debugKeyboardがONのとき、後ろから追従する
    public bool debugDraw = true;            // 力・球の線を表示する
    public bool debugSphereFull = false;     // ONなら、球を3方向の円で表示する(OFFなら側面の円だけ)

    [Header("VehicleDataから決まる値(確認用。書き換えない)")]
    public float mass;
    public float maxSpeed;                   // m/s
    public float turnRate;                   // 度/秒
    public float acceleration;
    public float deceleration;
    public float brakeDeceleration;
    public float friction;                   // 前後の摩擦係数 = tan(登坂限界角)

    [Header("確認用(読み取り専用)")]
    public int groundedCount;
    public int loadedCount;
    public float speedKmh;
    public float yawRate;

    public float ForwardSpeed => rb != null ? Vector3.Dot(rb.linearVelocity, transform.forward) : 0f;    // m/s
    public bool HasGround => loadedCount > 0;

    private Rigidbody rb;
    private Vector3[] localPoints;
    private Vector3[] origins;
    private Vector3[] normals;
    private float[] loads;
    private bool[] isHit;
    private float massPerPoint;
    private float springStrength;
    private float springDamper;
    private int mask;

    [Header("残骸(駆動を止めて、惰性で止まる。押されれば動く)")]
    public float wreckLongDecel = 2f;        // 前後の減速の上限(m/s^2)。小さいほど長く滑り、押しやすい
    public float wreckTurnDecel = 1f;        // 旋回成分の上限(m/s^2)
    public float wreckSideDecel = 2f;        // 横滑りを打ち消す加速度の上限(m/s^2)
    [Range(0f, 1f)] public float wreckYawRatio = 0.3f;    // 旋回を止めるトルクに掛ける倍率
    public bool IsWreck { get; private set; }

    private float inputX, inputZ;
    private bool inputBrake;

    // 残骸にする(true)/元に戻す(false)。サスペンションはそのまま。駆動と摩擦の上限だけを弱める
    public void SetWreck(bool wreck)
    {
        IsWreck = wreck;
        if (wreck)
        {
            inputX = 0f;
            inputZ = 0f;
            inputBrake = false;
        }
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();

        if (vehicleData == null)
        {
            ActorController tc = GetComponent<ActorController>();
            if (tc != null) vehicleData = tc.vehicleData;
        }
        if (vehicleData == null)
        {
            Debug.LogError($"[{name}] TrackedLocomotion: VehicleData がありません。", this);
            enabled = false;
            return;
        }

        string missing = vehicleData.MissingFields();
        if (missing.Length > 0)
        {
            Debug.LogError($"[{name}] TrackedLocomotion: {vehicleData.name} の未設定の項目: {missing}", this);
            enabled = false;
            return;
        }

        // VehicleDataから決まる値
        mass = vehicleData.mass;
        maxSpeed = vehicleData.maxSpeed;
        turnRate = vehicleData.maxTurnSpeed;
        acceleration = vehicleData.acceleration;
        deceleration = vehicleData.deceleration;
        brakeDeceleration = vehicleData.brakeDeceleration;
        friction = frictionOverride > 0f ? frictionOverride : Mathf.Tan(vehicleData.maxClimbAngle * Mathf.Deg2Rad);

        rb.isKinematic = false;
        rb.useGravity = true;
        TurretTraverse turret = GetComponentInChildren<TurretTraverse>();
        GunElevation gun = GetComponentInChildren<GunElevation>();
        if (!vehicleData.TryGetMasses(turret != null, gun != null,
                                      out float hullMass, out float turretMass, out float gunMass, out string massError))
        {
            Debug.LogError($"[{name}] TrackedLocomotion: {vehicleData.name}: {massError}", this);
            enabled = false;
            return;
        }
        rb.mass = hullMass;    // mass(全備重量)は、バネと駆動力の計算に使う
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.centerOfMass = new Vector3(0f, centerOfMassY, 0f);
        ApplyInertia(rb, vehicleData.hullInertiaSize);
        rb.maxAngularVelocity = maxAngularSpeed;
        rb.maxDepenetrationVelocity = maxDepenetration;

        if (turret != null) SetupPart(turret.gameObject, turretMass, vehicleData.turretCenterOfMass, vehicleData.turretInertiaSize);
        if (gun != null) SetupPart(gun.gameObject, gunMass, vehicleData.gunCenterOfMass, vehicleData.gunInertiaSize);

        if (autoMountY) mountY = (restLength - compressionAtRest) - pivotHeightAtRest;
        BuildPoints();
        origins = new Vector3[localPoints.Length];
        normals = new Vector3[localPoints.Length];
        loads = new float[localPoints.Length];
        isHit = new bool[localPoints.Length];
        mask = groundMask & ~LayerMask.GetMask("Vehicle");    // 車両同士は、地面として扱わない

        // 質量から、バネの強さと減衰を決める(質量を変えても、調整し直さなくてよい)
        float g = Mathf.Abs(Physics.gravity.y);
        massPerPoint = mass / localPoints.Length;
        springStrength = massPerPoint * g / compressionAtRest;
        springDamper = dampingRatio * 2f * Mathf.Sqrt(springStrength * massPerPoint);
    }

    private void SetupPart(GameObject part, float partMass, Vector3 centerOfMass, Vector3 size)
    {
        Rigidbody body = HingeDrive.GetOrAdd<Rigidbody>(part);
        body.mass = partMass;
        body.centerOfMass = centerOfMass;
        ApplyInertia(body, size);
        body.maxDepenetrationVelocity = maxDepenetration;
    }

    // 直方体とみなして、慣性モーメントを設定する。寸法が0なら、Unityの自動計算のまま
    private static void ApplyInertia(Rigidbody body, Vector3 size)
    {
        if (size.x <= 0f || size.y <= 0f || size.z <= 0f) return;
        float k = body.mass / 12f;
        body.inertiaTensorRotation = Quaternion.identity;
        body.inertiaTensor = new Vector3(k * (size.y * size.y + size.z * size.z),
                                         k * (size.x * size.x + size.z * size.z),
                                         k * (size.x * size.x + size.y * size.y));
    }

    private void BuildPoints()
    {
        int n = Mathf.Max(1, pointsPerSide);
        localPoints = new Vector3[n * 2];
        int k = 0;
        for (int side = -1; side <= 1; side += 2)
        {
            for (int i = 0; i < n; i++)
            {
                float t = n == 1 ? 0.5f : (float)i / (n - 1);
                float z = Mathf.Lerp(-trackLength * 0.5f, trackLength * 0.5f, t);
                localPoints[k++] = new Vector3(side * trackHalfWidth, mountY, z);
            }
        }
    }

    // 入力を設定する。x: 旋回(右が+)、z: 前後(前が+)、brake: ブレーキ
    public void SetInput(float x, float z, bool brake)
    {
        if (IsWreck) return;    // 残骸は、入力を受け付けない
        inputX = Mathf.Clamp(x, -1f, 1f);
        inputZ = Mathf.Clamp(z, -1f, 1f);
        inputBrake = brake;
    }

    void Update()
    {
        if (!debugKeyboard) return;
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        float z = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
        float x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
        SetInput(x, z, kb.spaceKey.isPressed);
        if (kb.rKey.wasPressedThisFrame) ResetPose();
    }

    // ひっくり返った時に、Rで立て直す
    private void ResetPose()
    {
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.position = transform.position + Vector3.up * 3f;
        rb.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }

    void FixedUpdate()
    {
        groundedCount = 0;
        loadedCount = 0;
        float dt = Time.fixedDeltaTime;
        Vector3 up = transform.up;
        float rayLength = restLength + extraRayLength;
        float castLength = Mathf.Max(0.01f, rayLength - sphereRadius);    // 球の中心が進む距離(球の底が、rayLengthの位置まで届く)
        float floorLoad = massPerPoint * 9.81f * minTractionRatio;
        float totalLoad = 0f;
        float debugScale = 2f / (massPerPoint * 9.81f);    // 力の線の長さ(静止時の1点の荷重で2m)

        // 1周目: 各点の球とサスペンション。点ごとの荷重を求める
        for (int i = 0; i < localPoints.Length; i++)
        {
            Vector3 lp = localPoints[i];
            Vector3 origin = transform.position + transform.right * lp.x + up * lp.y + transform.forward * lp.z;
            origins[i] = origin;
            loads[i] = 0f;
            isHit[i] = false;

            if (!Physics.SphereCast(origin, sphereRadius, -up, out RaycastHit hit, castLength, mask, QueryTriggerInteraction.Ignore))
            {
                if (debugDraw)
                {
                    Debug.DrawRay(origin, -up * castLength, Color.yellow, dt);
                    DrawSphereDebug(origin - up * castLength, Color.yellow);
                }
                continue;
            }

            isHit[i] = true;
            groundedCount++;

            // 壁のように急な面(約60度以上)の法線は使わない(壁を登る力が出るため)
            normals[i] = Vector3.Dot(hit.normal, up) > 0.5f ? hit.normal : up;

            float groundDist = hit.distance + sphereRadius;    // 撃ち出し位置から、球の底までの距離
            float compression = restLength - groundDist;
            float vUp = Vector3.Dot(up, rb.GetPointVelocity(origin));
            float support = compression * springStrength - vUp * springDamper;    // この点が車体を支える力
            if (support < 0f) support = 0f;
            if (support > 0f) loadedCount++;

            rb.AddForceAtPosition(up * support, origin);
            if (debugDraw)
            {
                Debug.DrawLine(origin, origin - up * hit.distance, Color.gray, dt);
                DrawSphereDebug(origin - up * hit.distance, Color.cyan);
                Debug.DrawRay(origin, up * support * debugScale, Color.green, dt);
            }

            loads[i] = Mathf.Max(support, floorLoad);    // 駆動力の配分と、摩擦の上限に使う荷重
            totalLoad += loads[i];
        }

        speedKmh = Vector3.Dot(rb.linearVelocity, transform.forward) * 3.6f;
        yawRate = transform.InverseTransformDirection(rb.angularVelocity).y * Mathf.Rad2Deg;

        if (totalLoad <= 0f) return;    // どこも地面に触れていない

        // 目標(ブレーキ中は、すべて0)
        float fwdTarget = inputBrake ? 0f : inputZ * maxSpeed;
        float yawTarget = inputBrake ? 0f : inputX * turnRate * Mathf.Deg2Rad;    // 目標の旋回速度(rad/s、右回りが+)
        Vector3 vCenter = rb.linearVelocity;

        // 回転の制御: 入力の有無によらず、目標の旋回速度へ近づける(衝突後の回転も、これで収まる)
        float yawNow = Vector3.Dot(rb.angularVelocity, up);
        float contactRatio = (float)loadedCount / localPoints.Length;
        float yawGain = IsWreck ? yawControl * wreckYawRatio : yawControl;
        rb.AddTorque(up * ((yawTarget - yawNow) * yawGain * contactRatio), ForceMode.Acceleration);

        // 2周目: 駆動力と横方向の力。荷重に応じて、車体の質量を各点へ配分する
        for (int i = 0; i < localPoints.Length; i++)
        {
            if (!isHit[i] || loads[i] <= 0f) continue;

            Vector3 origin = origins[i];
            Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, normals[i]);
            if (fwd.sqrMagnitude < 0.0001f) continue;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(normals[i], fwd);

            // 前後の力は、2つの成分に分けて、それぞれの加速度の上限で動かす
            float vCenterFwd = Vector3.Dot(vCenter, fwd);                                      // 車体全体の前後の速度
            float vRotFwd = Vector3.Dot(rb.GetPointVelocity(origin) - vCenter, fwd);           // 旋回による、この点の前後の速度

            // (a) 共通成分: 前進・後退・減速・ブレーキ
            bool speedingUp = Mathf.Abs(fwdTarget) > Mathf.Abs(vCenterFwd)
                              && (Mathf.Approximately(vCenterFwd, 0f) || Mathf.Sign(fwdTarget) == Mathf.Sign(vCenterFwd));
            float limit = inputBrake ? brakeDeceleration : (speedingUp ? acceleration : deceleration);
            if (IsWreck) limit = wreckLongDecel;
            float aCommon = Mathf.Clamp((fwdTarget - vCenterFwd) * driveResponse / dt, -limit, limit);

            // (b) 旋回成分: 左右の速度差。前後の加減速が上限に張り付いていても、動く
            float rotTarget = -yawTarget * localPoints[i].x;    // 右旋回なら、左(x<0)が前、右が後ろ
            float turnLimit = IsWreck ? wreckTurnDecel : turnAcceleration;
            float aTurn = Mathf.Clamp((rotTarget - vRotFwd) * driveResponse / dt, -turnLimit, turnLimit);

            float aLong = aCommon + aTurn;

            // 横の力: 重心の横滑りだけを打ち消す(旋回そのものは、邪魔しない)
            float vSide = Vector3.Dot(vCenter, right);
            float aSide = -vSide * lateralGrip / dt;
            if (IsWreck) aSide = Mathf.Clamp(aSide, -wreckSideDecel, wreckSideDecel);

            // 静止保持: 止まる指示(入力なし/ブレーキ/残骸)で、ほぼ止まっているとき、斜面方向の重力を打ち消す
            bool wantStop = inputBrake || IsWreck || (Mathf.Abs(inputZ) < 0.01f && Mathf.Abs(inputX) < 0.01f);
            if (wantStop)
            {
                float speedNow = new Vector2(vCenter.x, vCenter.z).magnitude;
                float hold = Mathf.Clamp01(1f - speedNow / holdSpeed);    // 動いている間は効かせない(登りながら止まるとき、減速を邪魔しない)
                if (IsWreck) hold *= wreckHoldRatio;
                Vector3 cancel = -Vector3.ProjectOnPlane(Physics.gravity, normals[i]);    // 斜面に沿った重力成分を、打ち消す加速度
                aLong += Vector3.Dot(cancel, fwd) * hold;
                aSide += Vector3.Dot(cancel, right) * hold;
            }

            // この点が担当する質量(荷重の比率)
            float share = mass * loads[i] / totalLoad;
            float forceLong = aLong * share;
            float forceSide = aSide * share;

            // 摩擦の楕円(前後と横で、上限が違う)を超えない
            float maxLong = friction * loads[i];
            float maxSide = lateralFriction * loads[i];
            float ratio = Mathf.Sqrt((forceLong * forceLong) / (maxLong * maxLong)
                                     + (forceSide * forceSide) / (maxSide * maxSide));
            if (ratio > 1f)
            {
                forceLong /= ratio;
                forceSide /= ratio;
            }

            // 重心の高さに力を加える(前後の力で、車体の前が上がらないように)
            Vector3 pos = origin + up * (centerOfMassY - mountY);
            rb.AddForceAtPosition(fwd * forceLong + right * forceSide, pos);

            if (debugDraw)
            {
                Debug.DrawRay(pos, fwd * forceLong * debugScale, Color.blue, dt);     // 前後
                Debug.DrawRay(pos, right * forceSide * debugScale, Color.red, dt);    // 横
            }
        }
    }

    // 球を、円で表示する。通常は車体の側面から見た円(YZ平面)、debugSphereFull がONなら3方向
    private void DrawSphereDebug(Vector3 center, Color color)
    {
        DrawCircle(center, transform.forward, transform.up, sphereRadius, color);          // YZ平面(側面)
        if (!debugSphereFull) return;
        DrawCircle(center, transform.right, transform.up, sphereRadius, color);            // XY平面(正面)
        DrawCircle(center, transform.right, transform.forward, sphereRadius, color);       // XZ平面(上面)
    }

    private static void DrawCircle(Vector3 center, Vector3 axisA, Vector3 axisB, float radius, Color color)
    {
        const int segments = 24;
        Vector3 prev = center + axisA * radius;
        for (int s = 1; s <= segments; s++)
        {
            float a = s * Mathf.PI * 2f / segments;
            Vector3 p = center + (axisA * Mathf.Cos(a) + axisB * Mathf.Sin(a)) * radius;
            Debug.DrawLine(prev, p, color, Time.fixedDeltaTime);
            prev = p;
        }
    }

    void LateUpdate()
    {
        if (!debugKeyboard || followCamera == null) return;
        Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Vector3 wantPos = transform.position - flatForward * 14f + Vector3.up * 6f;
        followCamera.position = Vector3.Lerp(followCamera.position, wantPos, 5f * Time.deltaTime);
        followCamera.LookAt(transform.position + Vector3.up * 1.5f);
    }

    void OnGUI()
    {
        if (!debugKeyboard) return;
        GUI.Label(new Rect(10, 10, 600, 25),
            $"Speed {speedKmh:F1} km/h   Yaw {yawRate:F1} deg/s   Grounded {groundedCount}   Loaded {loadedCount}");
    }
}

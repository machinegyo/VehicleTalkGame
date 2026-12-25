// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 砲塔と砲身で共通の、1軸だけ回るジョイントの設定
public static class HingeDrive
{
    public static T GetOrAdd<T>(GameObject target) where T : Component
    {
        T found = target.GetComponent<T>();
        return found != null ? found : target.AddComponent<T>();
    }

    // localAxis の回りだけ回れるようにする。移動と、ほかの軸の回転は固定。回転の中心は、部品の原点
    public static ConfigurableJoint Connect(Rigidbody body, Rigidbody mount, Vector3 localAxis, Vector3 secondaryAxis)
    {
        ConfigurableJoint joint = GetOrAdd<ConfigurableJoint>(body.gameObject);
        // 部品の Rigidbody に、動きを止める設定が残っていたら解除する
        body.isKinematic = false;
        body.constraints = RigidbodyConstraints.None;
        body.angularDamping = 0f;    // 抵抗と拘束は、ジョイントの駆動だけで作る(二重にしない)

        joint.connectedBody = mount;
        joint.anchor = Vector3.zero;
        joint.autoConfigureConnectedAnchor = true;
        joint.axis = localAxis;
        joint.secondaryAxis = secondaryAxis;

        joint.xMotion = ConfigurableJointMotion.Locked;
        joint.yMotion = ConfigurableJointMotion.Locked;
        joint.zMotion = ConfigurableJointMotion.Locked;
        joint.angularXMotion = ConfigurableJointMotion.Free;
        joint.angularYMotion = ConfigurableJointMotion.Locked;
        joint.angularZMotion = ConfigurableJointMotion.Locked;

        // 強い外力でジョイントがずれたら、引き戻す
        joint.projectionMode = JointProjectionMode.PositionAndRotation;
        joint.projectionDistance = 0.01f;
        joint.projectionAngle = 1f;
        joint.enableCollision = false;
        joint.rotationDriveMode = RotationDriveMode.XYAndZ;

        body.solverIterations = mount.solverIterations = 20;
        body.solverVelocityIterations = mount.solverVelocityIterations = 10;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        foreach (MeshCollider mesh in body.GetComponentsInChildren<MeshCollider>())
        {
            if (!mesh.convex) Debug.LogError($"{mesh.name}: MeshCollider を Convex にしてください", mesh);
        }
        return joint;
    }
}

// 角度を、常に駆動系で拘束する制御(砲塔・砲身で共通)
//   基準角(Setpoint)を、速度と加速度の制限に沿って目標へ動かし、ジョイントの速度駆動で追従させる。
//   停止中は基準角を動かさないので、その角度を保つ。動かしているときも止めているときも、出せるトルクの上限は同じ(holdTorque)。
//   それを超える衝撃では滑る。
//   滑ってずれが大きくなったら、止まった位置を新しい基準角にする(元の角度へは戻らない)。
//   戻りバネ(positionSpring)は使わない。追従の強さは、速度指令(Kp)で作る。
public class AngleServo
{
    private const float Kp = 10f;            // 角度のずれ(度)を、速度(度/秒)に直す強さ(1/秒)
    private const float SlipSpeed = 0.05f;   // 速度のずれがこれ(rad/s)に達したら、上限のトルクを出す
    private const float SlipResistance = 3f; // 外力で最高速度まで回されたとき、上限に足される分(上限の何倍か)
    private const float FlipGuardAngle = 170f;    // 旋回で、目標がほぼ真後ろ(これ以上)のとき、回っている向きを変えない

    private readonly ConfigurableJoint joint;
    private readonly MountDriveData data;
    private readonly bool wrap;              // true: 角度が一周する(旋回) / false: 範囲がある(俯仰)
    private readonly float min, max;         // wrap が false のときの角度の範囲(度)

    public float Setpoint { get; private set; }         // 基準角(度)
    public float SetpointSpeed { get; private set; }    // 基準角が動く速さ(度/秒)
    public bool Slipped { get; private set; }           // 直前のステップで、滑って基準角を取り直したか
    public float Load { get; private set; }             // 拘束に必要なトルク ÷ 出せる上限。1を超えたら上限に達していて、保てない

    public AngleServo(ConfigurableJoint joint, MountDriveData data, bool wrap, float min, float max, float current)
    {
        this.joint = joint;
        this.data = data;
        this.wrap = wrap;
        this.min = min;
        this.max = max;
        Setpoint = current;
    }

    private float Delta(float from, float to)
    {
        return wrap ? Mathf.DeltaAngle(from, to) : to - from;
    }

    // FixedUpdate から毎回呼ぶ。
    // current: 今の角度 / tracking: 目標へ動かすか(false なら、基準角を止めて保つ) / goal: 目標の角度
    // maxSpeed: 最高速度(度/秒) / acceleration: 加減速(度/秒^2) / speedBias: 目標の動きに合わせる速度の補正(度/秒)
    // actualSpeed: 取り付け先に対する今の回転速度(度/秒)。負荷の計算にだけ使う
    public void Step(float current, bool tracking, float goal, float maxSpeed, float acceleration, float speedBias, float actualSpeed)
    {
        float dt = Time.fixedDeltaTime;

        // 安全弁が働いて大きく滑ったら、止まった位置を新しい基準角にする
        Slipped = Mathf.Abs(Delta(current, Setpoint)) > data.slipAngle;
        if (Slipped)
        {
            Setpoint = current;
            SetpointSpeed = 0f;
        }

        // 基準角を動かす。目標の手前で止まれる速度にする
        float wanted = 0f;
        if (tracking)
        {
            float g = Delta(Setpoint, goal);
            if (wrap && Mathf.Abs(g) > FlipGuardAngle && SetpointSpeed * g < 0f)
            {
                // 目標が真後ろ付近で、左右が揺れて入れ替わっても、回っている向きのまま回りきる(行ったり来たりしない)
                g = Mathf.Sign(SetpointSpeed) * (360f - Mathf.Abs(g));
            }
            wanted = Mathf.Sign(g) * Mathf.Min(Mathf.Sqrt(2f * acceleration * Mathf.Abs(g)), Mathf.Abs(g) / dt);
            wanted = Mathf.Clamp(wanted + speedBias, -maxSpeed, maxSpeed);
        }
        SetpointSpeed = Mathf.MoveTowards(SetpointSpeed, wanted, acceleration * dt);

        float next = Setpoint + SetpointSpeed * dt;
        if (wrap)
        {
            next = Mathf.DeltaAngle(0f, next);
        }
        else if (next < min || next > max)
        {
            next = Mathf.Clamp(next, min, max);
            SetpointSpeed = 0f;
        }
        Setpoint = next;

        // 基準角への追従。遊び(バックラッシュ)の内側では、角度を戻す力を出さない
        float error = Delta(current, Setpoint);
        float effective = Mathf.Sign(error) * Mathf.Max(Mathf.Abs(error) - data.backlash, 0f);
        float command = SetpointSpeed + Kp * effective;

        // 上限は、動かしている間も保っている間も同じ(holdTorque)。常に拘束していて、これを超える衝撃でだけ滑る。
        // 外力で押されて速く回るほど、上限が上がる(安全弁は、流量が増えると圧力が上がる)。速く大きく動くのを抑える
        float torque = data.holdTorque;
        float extra = torque * SlipResistance * Mathf.Abs(actualSpeed) / maxSpeed;
        Apply(command, torque, extra);

        // 駆動は「速度のずれ × 係数」のトルクを出す(係数 = 上限 ÷ SlipSpeed)ので、ずれが SlipSpeed に達すると上限になる
        Load = Mathf.Abs(command - actualSpeed) * Mathf.Deg2Rad / SlipSpeed;
    }

    // 制御をやめるとき。速度を0に保つだけにする(動かされると、安全弁のトルクで抵抗する)
    public void Release()
    {
        Apply(0f, data.holdTorque, 0f);
    }

    // speedDeg(度/秒)を保とうとする。出せるトルクは torque + extra まで。それを超える外力には、押し負ける
    // 符号は実機のログで確認済み(正の値で、軸の正の向きに回る)
    private void Apply(float speedDeg, float torque, float extra)
    {
        JointDrive drive = joint.angularXDrive;
        drive.positionSpring = 0f;
        drive.positionDamper = torque / SlipSpeed;
        drive.maximumForce = torque + extra;
        joint.angularXDrive = drive;
        joint.targetAngularVelocity = new Vector3(speedDeg * Mathf.Deg2Rad, 0f, 0f);
    }
}

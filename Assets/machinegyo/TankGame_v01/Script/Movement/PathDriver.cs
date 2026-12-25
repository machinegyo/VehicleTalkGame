// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.AI;

// NavMeshで経路を1回引き、先読み点(pure pursuit)を目指して走るための入力(旋回x、前後z)を出す。
// 「先に走るエージェントを追いかける」方式の代わりに使う。
public class PathDriver : MonoBehaviour
{
    [Header("経路")]
    public float repathInterval = 0.5f;       // 経路を引き直す最短間隔（秒）
    public float repathGoalDistance = 4f;     // 目的地がこれ以上動いたら、引き直す
    public float maxOffPathDistance = 15f;    // 経路からこれ以上外れたら、引き直す
    public bool Arrived { get; private set; }              // 経路の終点に、stopDistance以内まで着いたか
    public bool ArrivedAtPartialEnd { get; private set; }    // 部分経路の終点まで着いた(目的地には届かない)
    public float RemainingDistance { get; private set; }   // 経路の残り距離(水平)
    public Vector3 PathEnd => cornerCount >= 2 ? corners[cornerCount - 1] : transform.position;    // 経路の終点

    private NavMeshPath detourPath;

    [Header("先読み")]
    public float lookaheadTime = 1.0f;        // 速度 × この秒数だけ先を見る
    public float minLookahead = 6f;
    public float maxLookahead = 60f;

    public float avoidLookahead = 6f;                       // 車両を避けるときの、先読み距離(m)。ActorController が毎フレーム設定する
    public Vector3 PathPoint { get; private set; }          // 経路上で、車体に一番近い点(水平)
    public Vector3 PathDirection { get; private set; } = Vector3.forward;    // その先の、経路の向き(水平)
    public bool HasPath => cornerCount >= 2;
    public Vector3 LookPoint => lastLookPoint;    // 今の先読み点(横ずらしを含む)

    [Header("操舵")]
    public float steerRampAngle = 25f;        // この角度のずれで、旋回入力が最大になる
    public float steerRate = 4f;              // 旋回入力が変化できる速さ（1/秒）
    public float pivotEnterAngle = 60f;       // これ以上ずれたら、止まってその場で向きを変える
    public float pivotExitAngle = 20f;        // これ以下になったら、走り出す

    [Header("速度計画")]
    public float cornerSpeedRatio = 0.25f;    // 90度以上の曲がり角を通る速度（最高速度に対する割合）
    public float brakeMargin = 0.8f;          // 減速度の何割を使って、減速を計画するか

    private const int MaxCorners = 64;
    private readonly Vector3[] corners = new Vector3[MaxCorners];
    private int cornerCount = 0;
    private int segment = 0;                  // 今いる区間（corners[segment] → corners[segment+1]）
    private NavMeshPath path;
    private int agentTypeId = 0;    // 0 は NavMesh の既定エージェント（Humanoid）

    private Vector3 goal;
    private bool hasGoal = false;
    private float nextRepathTime = 0f;
    private bool pivoting = false;
    public bool IsPivoting => pivoting;    // 今、その場で向きを変えているか
    public bool isPartial;               // 部分経路かどうか
    private Vector3 lastValidPos;        // 最後にNavMesh上にいた位置
    private bool hasValidPos = false;
    private float steer = 0f;
    private Vector3 lastLookPoint;

    private Vector3[] cornerBuffer = new Vector3[64];

    private NavMeshPath probePath;    // 到達確認専用（通常の経路 path とは別に持つ）

    [Header("後退")]
    public float reverseMaxDistance = 40f;     // 残りがこれ以下なら、後退を検討する
    public float reverseEnterAngle = 100f;     // 目的地が、正面からこの角度以上ずれていたら、後退する
    public float reverseExitAngle = 80f;       // 後退中に、この角度より小さくなったら、前進に戻す
    public float reverseEnterSpeed = 6f;       // これ以下の速度でしか、後退に入らない
    public float reverseSpeedRatio = 0.35f;    // 後退の最高速度の割合（最高速度に対して）
    private bool reversing = false;

    void Awake()
    {
        path = new NavMeshPath();
        NavMeshAgent agent = GetComponent<NavMeshAgent>();
        if (agent != null) agentTypeId = agent.agentTypeID;
    }

    // 状態が変わったときなどに、経路を捨てる
    public void ResetPath()
    {
        Arrived = false;
        cornerCount = 0;
        hasGoal = false;
        pivoting = false;
        steer = 0f;
        reversing = false;
        ArrivedAtPartialEnd = false;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    // 目的地へ向かうための入力を出す。stopDistanceは、終点のどれだけ手前で止まるか
    public void Drive(VehicleData data, float currentSpeed, Vector3 destination,
              float stopDistance, float maxSpeedRatio, out float x, out float z,
              bool allowReverse = false, float decelerationOverride = 0f, float lateralOffset = 0f)
    {
        x = 0f;
        z = 0f;
        Arrived = false;
        ArrivedAtPartialEnd = false;
        Vector3 pos = transform.position;

        // 自分がNavMesh上か。外にいたら、最寄りのメッシュ点へ低速で戻る
        if (IsWalkableXZ(pos))
        {
            lastValidPos = pos;
            hasValidPos = true;
        }
        else
        {
            // メッシュ外：最寄りのメッシュ点へ低速で戻る
            Vector3 back = pos;
            if (ClampToMesh(pos, out Vector3 near, 80f)) back = near;
            else if (hasValidPos) back = lastValidPos;

            destination = back;
            stopDistance = 1f;
            maxSpeedRatio = 0.4f;
        }

        // 1. 経路：必要なときだけ、一定間隔で引き直す
        bool offPath = false;
        if (cornerCount >= 2)
        {
            Project(pos, out float distToPath);
            offPath = distToPath > maxOffPathDistance;
        }
        bool goalMoved = !hasGoal
            || Flat(destination - goal).sqrMagnitude > repathGoalDistance * repathGoalDistance;

        if ((cornerCount < 2 || goalMoved || offPath) && Time.time >= nextRepathTime)
        {
            nextRepathTime = Time.time + repathInterval;
            BuildPath(pos, destination);
        }
        if (cornerCount < 2) return;

        // 2. 経路上の現在地、先読み点、終点までの残り距離
        Vector3 proj = Project(pos, out _);
        float lookDist = Mathf.Clamp(Mathf.Abs(currentSpeed) * lookaheadTime, minLookahead, maxLookahead);
        Vector3 lookPoint = Lookahead(proj, lookDist, out float remaining);
        RemainingDistance = remaining;

        // 車両回避が使う、経路の基準(横ずらしの前の値)
        PathPoint = proj;
        Vector3 pathAhead = Flat(Lookahead(proj, Mathf.Min(lookDist, 12f), out _) - proj);
        PathDirection = pathAhead.sqrMagnitude > 0.01f ? pathAhead.normalized : Flat(transform.forward).normalized;

        // 先読み点までの直線がメッシュの縁を越えるなら、先読み距離を縮めて、角を切らないようにする
        NavMeshQueryFilter qf = MakeFilter();
        if (NavMesh.SamplePosition(pos, out NavMeshHit selfHit, 2f, qf))
        {
            for (int i = 0; i < 4 && lookDist > 1.5f; i++)
            {
                if (!NavMesh.SamplePosition(new Vector3(lookPoint.x, selfHit.position.y, lookPoint.z),
                                            out NavMeshHit lookHit, 6f, qf)) break;
                if (!NavMesh.Raycast(selfHit.position, lookHit.position, out _, qf)) break;    // 遮られていない：OK
                lookDist *= 0.5f;
                lookPoint = Lookahead(proj, lookDist, out remaining);
            }
        }

        // 横ずらし(車両回避): 経路上の点から、経路に直角にずらした点を目指す。メッシュの外へは出さない
        if (Mathf.Abs(lateralOffset) > 0.01f)
        {
            Vector3 nearPoint = Lookahead(proj, Mathf.Min(lookDist, Mathf.Max(2f, avoidLookahead)), out _);
            Vector3 ahead = Flat(nearPoint - proj);
            if (ahead.sqrMagnitude > 0.01f)
            {
                Vector3 sideDir = Vector3.Cross(Vector3.up, ahead.normalized);    // 右
                Vector3 shifted = nearPoint + sideDir * lateralOffset;
                shifted.y = pos.y;    // 経路上の点は高さが0なので、車体の高さに合わせてから、メッシュ上の点を探す
                if (ClampToMesh(shifted, out Vector3 snapped, 4f)) lookPoint = snapped;
            }
        }

        lastLookPoint = lookPoint;

        // 3. 到着：止まる
        if (remaining <= stopDistance)
        {
            if (isPartial) ArrivedAtPartialEnd = true;    // 部分経路の終点は、目的地への到着ではない
            else Arrived = true;
            pivoting = false;
            steer = Mathf.MoveTowards(steer, 0f, steerRate * Time.deltaTime);
            x = steer;
            return;
        }

        // 4. 向きのずれ（右が+）。大きくずれたら、止まってその場で向きを変える
        Vector3 toLook = Flat(lookPoint - pos);

        // 正面から見たずれ（後退を使うかの判断用）
        float fwdAngle = toLook.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(Flat(transform.forward), toLook, Vector3.up)
            : 0f;

        // 後退するかどうか：短い移動で、目的地が後ろ側にあるときだけ
        if (!allowReverse)
        {
            reversing = false;
        }
        else if (!reversing)
        {
            if (remaining <= reverseMaxDistance
                && Mathf.Abs(fwdAngle) > reverseEnterAngle
                && Mathf.Abs(currentSpeed) < reverseEnterSpeed)
            {
                reversing = true;
            }
        }
        else if (remaining > reverseMaxDistance * 1.2f || Mathf.Abs(fwdAngle) < reverseExitAngle)
        {
            reversing = false;
        }

        // 後退中は、後ろ向きを基準に、向きのずれを計算する
        Vector3 refDir = reversing ? -transform.forward : transform.forward;
        float angle = toLook.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(Flat(refDir), toLook, Vector3.up)
            : 0f;
        float absAngle = Mathf.Abs(angle);

        if (!pivoting && absAngle > pivotEnterAngle) pivoting = true;
        else if (pivoting && absAngle < pivotExitAngle) pivoting = false;

        // 5. 旋回：角度に比例させて、変化もなめらかに
        float xTarget = pivoting ? Mathf.Sign(angle) : Mathf.Clamp(angle / steerRampAngle, -1f, 1f);
        steer = Mathf.MoveTowards(steer, xTarget, steerRate * Time.deltaTime);
        x = steer;

        // 6. 速度計画：終点、曲がり角、向きのずれのうち、一番遅いものに合わせる
        float vMax = data.maxSpeed;
        float planDecel = decelerationOverride > 0f ? decelerationOverride : data.deceleration;
        float vPlan = PlanSpeed(proj, vMax, planDecel, stopDistance, remaining);
        float headingFactor = pivoting ? 0f : Mathf.Clamp01(1f - absAngle / pivotEnterAngle);
        float vDesired = Mathf.Min(vPlan, vMax * maxSpeedRatio) * headingFactor;

        z = Mathf.Clamp01(vDesired / vMax);
        if (reversing) z = -Mathf.Min(z, reverseSpeedRatio);    // 後退は、遅く
    }

    // 経路が作れたか。false なら Drive は停止を出力する
    private void BuildPath(Vector3 from, Vector3 to)
    {

        //bool sOk = NavMesh.SamplePosition(from, out var sHit, 30f, MakeFilter());
        //bool gOk = NavMesh.SamplePosition(to, out var gHit, 60f, MakeFilter());
        //Debug.Log($"始点: ok={sOk} 水平ずれ={(sOk ? Vector2.Distance(new Vector2(from.x, from.z), new Vector2(sHit.position.x, sHit.position.z)) : -1):F2} 高さずれ={(sOk ? from.y - sHit.position.y : 0):F2} / " +
        //          $"終点: ok={gOk} 水平ずれ={(gOk ? Vector2.Distance(new Vector2(to.x, to.z), new Vector2(gHit.position.x, gHit.position.z)) : -1):F2} 高さずれ={(gOk ? to.y - gHit.position.y : 0):F2}");
        //if (sOk && gOk)
        //{
        //    bool blocked = NavMesh.Raycast(sHit.position, gHit.position, out var rh, MakeFilter());
        //    Debug.Log($"直線: 遮られ={blocked} 位置={(blocked ? rh.position.ToString() : "-")}");
        //}
        //if (!sOk || !gOk)
        //{
        //    Debug.LogWarning($"[{name}] サンプル失敗 type={agentTypeId} from={from} to={to} 始点ok={sOk} 終点ok={gOk}");
        //}

        hasGoal = true;
        goal = to;
        segment = 0;
        cornerCount = 0;
        isPartial = false;

        NavMeshQueryFilter filter = MakeFilter();

        if (NavMesh.SamplePosition(from, out NavMeshHit h0, 30f, filter)
            && NavMesh.SamplePosition(to, out NavMeshHit h1, 60f, filter)
            && NavMesh.CalculatePath(h0.position, h1.position, filter, path)
            && path.status != NavMeshPathStatus.PathInvalid)
        {
          //  Debug.Log($"状態={path.status} 実際の角数={path.corners.Length} 保持した角数={cornerCount} " +
          //$"終点とゴールの距離={Vector3.Distance(path.corners[path.corners.Length - 1], to):F1}m");

            cornerCount = path.GetCornersNonAlloc(corners);
            isPartial = path.status == NavMeshPathStatus.PathPartial;
        }

        //bool ok0 = NavMesh.SamplePosition(from, out NavMeshHit h0, 30f, filter);
        //bool ok1 = NavMesh.SamplePosition(to, out NavMeshHit h1, 60f, filter);
        //float snap = ok1 ? Vector3.Distance(to, h1.position) : -1f;

        //if (ok0 && ok1 && NavMesh.CalculatePath(h0.position, h1.position, filter, path)
        //    && path.status != NavMeshPathStatus.PathInvalid)
        //{
        //    cornerCount = path.GetCornersNonAlloc(corners);
        //    isPartial = path.status == NavMeshPathStatus.PathPartial;
        //}

        //Debug.Log($"[{name}] 始点OK={ok0} 目的地OK={ok1} 目的地のずれ={snap:F1}m 状態={path.status} 角数={cornerCount}");

        if (cornerCount >= 2)
        {
            corners[0] = from;    // 始点は、実際の車体の位置にそろえる
        }
        else
        {
            cornerCount = 0;      // 経路なし：Drive は停止を出力する
        }
    }

    // 車体に一番近い経路上の点を返す。通り過ぎた区間は読み飛ばす
    private Vector3 Project(Vector3 pos, out float distanceToPath)
    {
        Vector3 p = Flat(pos);

        while (segment < cornerCount - 2)
        {
            Vector3 a = Flat(corners[segment]);
            Vector3 ab = Flat(corners[segment + 1]) - a;
            if (Vector3.Dot(p - a, ab) >= ab.sqrMagnitude) segment++;
            else break;
        }

        Vector3 a0 = Flat(corners[segment]);
        Vector3 ab0 = Flat(corners[segment + 1]) - a0;
        float t = ab0.sqrMagnitude > 0.0001f
            ? Mathf.Clamp01(Vector3.Dot(p - a0, ab0) / ab0.sqrMagnitude)
            : 0f;
        Vector3 proj = a0 + ab0 * t;
        distanceToPath = (p - proj).magnitude;
        return proj;
    }

    // 経路上を先読み距離だけ進んだ点と、終点までの残り距離を返す
    private Vector3 Lookahead(Vector3 proj, float lookDist, out float remainingToEnd)
    {
        Vector3 cur = proj;
        float left = lookDist;
        float total = 0f;
        Vector3 result = Flat(corners[cornerCount - 1]);
        bool found = false;

        for (int j = segment; j < cornerCount - 1; j++)
        {
            Vector3 end = Flat(corners[j + 1]);
            Vector3 d = end - cur;
            float len = d.magnitude;

            if (!found)
            {
                if (len >= left)
                {
                    result = len > 0.0001f ? cur + d / len * left : cur;
                    found = true;
                }
                else
                {
                    left -= len;
                }
            }
            total += len;
            cur = end;
        }

        remainingToEnd = total;
        return result;
    }

    // 今出してよい最高の速度。終点で止まれて、曲がり角を曲がれる速度まで
    private float PlanSpeed(Vector3 proj, float vMax, float decel, float stopDistance, float remaining)
    {
        float a = Mathf.Max(0.1f, decel * brakeMargin);

        // 終点：stopDistance手前で止まる
        float distToStop = Mathf.Max(0f, remaining - stopDistance);
        float v = Mathf.Sqrt(2f * a * distToStop);

        // 途中の曲がり角：角度が大きいほど、遅く通る
        float dist = (Flat(corners[segment + 1]) - proj).magnitude;    // 次の角までの距離
        for (int j = segment + 1; j < cornerCount - 1; j++)
        {
            Vector3 din = Flat(corners[j]) - Flat(corners[j - 1]);
            Vector3 dout = Flat(corners[j + 1]) - Flat(corners[j]);
            float angle = Vector3.Angle(din, dout);
            float vc = Mathf.Lerp(vMax, vMax * cornerSpeedRatio, Mathf.Clamp01(angle / 90f));

            v = Mathf.Min(v, Mathf.Sqrt(vc * vc + 2f * a * dist));

            dist += dout.magnitude;
            if (dist > 300f) break;
        }
        return v;
    }

    // 標的を選ぶと、シーンビューに経路（水色）と先読み点（マゼンタ）が出る
    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        for (int i = 0; i < cornerCount - 1; i++)
        {
            Gizmos.DrawLine(corners[i] + Vector3.up, corners[i + 1] + Vector3.up);
        }
        Gizmos.color = Color.magenta;
        Gizmos.DrawWireSphere(lastLookPoint + Vector3.up, 1.5f);
    }
    private NavMeshQueryFilter MakeFilter()
    {
        NavMeshQueryFilter f = new NavMeshQueryFilter();
        f.agentTypeID = agentTypeId;
        f.areaMask = NavMesh.AllAreas;
        return f;
    }

    public bool IsWalkable(Vector3 p, float tol = 1.5f)
    {
        return NavMesh.SamplePosition(p, out _, tol, MakeFilter());
    }

    // from から to まで、メッシュ上でつながっているか（部分経路は不可）
    public bool IsReachable(Vector3 from, Vector3 to)
    {
        NavMeshQueryFilter f = MakeFilter();
        if (!NavMesh.SamplePosition(from, out NavMeshHit a, 30f, f)) return false;
        if (!NavMesh.SamplePosition(to, out NavMeshHit b, 8f, f)) return false;

        if (probePath == null) probePath = new NavMeshPath();
        return NavMesh.CalculatePath(a.position, b.position, f, probePath)
               && probePath.status == NavMeshPathStatus.PathComplete;
    }

    public bool ClampToMesh(Vector3 p, out Vector3 result, float radius = 60f)
    {
        if (NavMesh.SamplePosition(p, out NavMeshHit hit, radius, MakeFilter()))
        {
            result = hit.position;
            return true;
        }
        result = p;
        return false;
    }

    // 水平方向だけで、メッシュ上かを判定する。高さは上下 vertRange まで許容する
    // （斜面や段差で、点の高さがずれても、誤判定しないため）
    public bool IsWalkableXZ(Vector3 p, float horizTol = 1.5f, float vertRange = 6f)
    {
        if (!NavMesh.SamplePosition(p, out NavMeshHit hit, vertRange, MakeFilter())) return false;
        float dx = hit.position.x - p.x;
        float dz = hit.position.z - p.z;
        return dx * dx + dz * dz <= horizTol * horizTol;
    }
    public string DebugInfo()
    {
        return $"角数={cornerCount} 区間={segment} 旋回中={pivoting} 後退中={reversing} steer={steer:F2} 先読み点={lastLookPoint}";
    }

    // from から to まで、メッシュ上をまっすぐ行けるか（迂回が要らないか）
    public bool IsStraightWalkable(Vector3 from, Vector3 to)
    {
        NavMeshQueryFilter f = MakeFilter();
        if (!NavMesh.SamplePosition(from, out NavMeshHit a, 4f, f)) return false;
        if (!NavMesh.SamplePosition(to, out NavMeshHit b, 4f, f)) return false;
        return !NavMesh.Raycast(a.position, b.position, out _, f);
    }

    // from から to への、完全な経路が引けて、avoidPos の近く(clearance 以内、水平)を通らなければ true。経路の長さも返す
    public bool TryPlanAvoiding(Vector3 from, Vector3 to, Vector3 avoidPos, float clearance, out float length)
    {
        length = 0f;
        NavMeshQueryFilter f = MakeFilter();
        if (!NavMesh.SamplePosition(from, out NavMeshHit a, 30f, f)) return false;
        if (!NavMesh.SamplePosition(to, out NavMeshHit b, 30f, f)) return false;

        if (detourPath == null) detourPath = new NavMeshPath();
        if (!NavMesh.CalculatePath(a.position, b.position, f, detourPath)
            || detourPath.status != NavMeshPathStatus.PathComplete) return false;

        int n = detourPath.GetCornersNonAlloc(cornerBuffer);
        Vector3 c = Flat(avoidPos);
        float minDist = float.MaxValue;
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 p = Flat(cornerBuffer[i]);
            Vector3 q = Flat(cornerBuffer[i + 1]);
            Vector3 pq = q - p;
            float t = pq.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(c - p, pq) / pq.sqrMagnitude) : 0f;
            minDist = Mathf.Min(minDist, (c - (p + pq * t)).magnitude);
            length += pq.magnitude;
        }
        if (n < 2) minDist = (c - Flat(a.position)).magnitude;
        return minDist >= clearance;
    }
}

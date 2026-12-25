// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections.Generic;
using UnityEngine;

public enum Relation { Friendly, Neutral, Hostile }

public class ActorIdentity : MonoBehaviour
{
    public int teamId = 0;        // プレイヤー側=0、別勢力=1 など
    public string actorId;      // 護衛対象などに付ける名前。不要なら空

    public static readonly List<ActorIdentity> All = new List<ActorIdentity>();
    public static event System.Action<ActorIdentity> Destroyed;
    public bool IsDestroyed { get; private set; }    // 撃破されたか

    [Header("大きさ(回避に使う。車体の半分の幅と半分の長さ)")]
    public float halfWidth = 1.9f;      // ティーガー1.9、シャーマン1.4が目安
    public float halfLength = 3.2f;     // ティーガー3.2、シャーマン3.0が目安
    public Vector3 Velocity { get; private set; }    // 実際の移動速度(位置の差から求める)
    private Vector3 lastPos;
    private bool hasLast;

    [Header("砲身(車両同士の間隔に使う。地面の判定には使わない)")]
    public Transform turret;             // 砲塔。空なら、子の TurretTraverse を自動で探す
    public bool autoGunLength = true;    // ONなら、砲塔の中心から emitPoint までの距離を、砲身の長さにする
    public float gunLength = 5.0f;       // 砲塔の中心から砲身の先端までの長さ(m)
    public float gunHalfWidth = 0.25f;   // 砲身の太さの半分(m)
    public bool drawFootprint = true;    // シーンビューに、占有範囲を描く(緑=車体、橙=砲身、水色=旋回で掃く円)

    private Transform turretCache;
    private bool turretSearched = false;
    private static readonly Vector3[] samplePts = new Vector3[10];
    private static readonly float[] sampleRad = new float[10];

    private Transform Turret
    {
        get
        {
            if (turret != null) return turret;
            if (!turretSearched)
            {
                turretSearched = true;
                TurretTraverse mt = GetComponentInChildren<TurretTraverse>();
                turretCache = mt != null ? mt.transform : null;
            }
            return turretCache;
        }
    }

    // 砲口の位置を持つ側が、開始時に呼ぶ。autoGunLength がONなら、砲身の長さを決める
    public void SetGunLengthFromMuzzle(Vector3 muzzlePosition)
    {
        Transform t = Turret;
        if (!autoGunLength || t == null) return;

        Vector3 d = muzzlePosition - t.position;
        d.y = 0f;
        if (d.magnitude > 0.5f) gunLength = d.magnitude;
    }

    public Vector3 HullForward
    {
        get
        {
            Vector3 f = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }
    }
    public Vector3 HullRight => Vector3.Cross(Vector3.up, HullForward);

    // 砲身を、水平の線分として返す(砲塔の中心 → 先端)
    public void GunSegment(out Vector3 a, out Vector3 b)
    {
        Vector3 c = transform.position;
        Transform t = Turret;
        if (t == null)
        {
            a = c;
            b = c + HullForward * gunLength;
            return;
        }
        a = t.position;
        a.y = c.y;
        Vector3 d = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        d = d.sqrMagnitude > 0.0001f ? d.normalized : HullForward;
        b = a + d * gunLength;
    }

    // 水平の単位ベクトル d の向きに、中心から一番遠い端までの距離(車体と砲身を含む)
    public float Support(Vector3 d)
    {
        float hull = halfLength * Mathf.Abs(Vector3.Dot(d, HullForward)) + halfWidth * Mathf.Abs(Vector3.Dot(d, HullRight));
        GunSegment(out Vector3 a, out Vector3 b);
        Vector3 c = transform.position;
        float gun = Mathf.Max(Vector3.Dot(a - c, d), Vector3.Dot(b - c, d)) + gunHalfWidth;
        return Mathf.Max(hull, gun);
    }

    // その場で旋回したときに、車体の角か砲身の先端が掃く円の半径
    public float ReachRadius()
    {
        float hull = Mathf.Sqrt(halfWidth * halfWidth + halfLength * halfLength);
        GunSegment(out Vector3 a, out Vector3 b);
        Vector3 c = transform.position;
        float gun = Mathf.Max(Flat(a - c).magnitude, Flat(b - c).magnitude) + gunHalfWidth;
        return Mathf.Max(hull, gun);
    }

    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    private static float DistPointSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = Flat(b - a);
        Vector3 ap = Flat(p - a);
        float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0f;
        return (ap - ab * t).magnitude;
    }

    // 点 p から、この車両の占有範囲(車体の矩形 + 砲身)までの距離。中にあれば負
    public float DistanceFromPoint(Vector3 p)
    {
        Vector3 q = Flat(p - transform.position);
        float lx = Mathf.Abs(Vector3.Dot(q, HullRight)) - halfWidth;
        float lz = Mathf.Abs(Vector3.Dot(q, HullForward)) - halfLength;
        float outside = Mathf.Sqrt(Mathf.Max(lx, 0f) * Mathf.Max(lx, 0f) + Mathf.Max(lz, 0f) * Mathf.Max(lz, 0f));
        float dHull = outside + Mathf.Min(Mathf.Max(lx, lz), 0f);

        GunSegment(out Vector3 a, out Vector3 b);
        float dGun = DistPointSegment(p, a, b) - gunHalfWidth;
        return Mathf.Min(dHull, dGun);
    }

    private int FillSamples()
    {
        Vector3 c = transform.position, f = HullForward, r = HullRight;
        int n = 0;
        for (int i = -1; i <= 1; i++)
        {
            for (int j = -1; j <= 1; j++)
            {
                if (i == 0 && j == 0) continue;
                samplePts[n] = c + r * (i * halfWidth) + f * (j * halfLength);
                sampleRad[n] = 0f;
                n++;
            }
        }
        GunSegment(out Vector3 a, out Vector3 b);
        samplePts[n] = b; sampleRad[n] = gunHalfWidth; n++;
        samplePts[n] = (a + b) * 0.5f; sampleRad[n] = gunHalfWidth; n++;
        return n;
    }

    // 他の車両の占有範囲までの、おおよその最短距離(角と砲身の点で測る近似)
    public float DistanceTo(ActorIdentity o)
    {
        float best = float.MaxValue;
        int n = FillSamples();
        for (int i = 0; i < n; i++) best = Mathf.Min(best, o.DistanceFromPoint(samplePts[i]) - sampleRad[i]);
        n = o.FillSamples();
        for (int i = 0; i < n; i++) best = Mathf.Min(best, DistanceFromPoint(samplePts[i]) - sampleRad[i]);
        return best;
    }

    void OnDrawGizmos()
    {
        if (!drawFootprint) return;
        Vector3 lift = Vector3.up * 0.3f;
        Vector3 c = transform.position + lift, f = HullForward, r = HullRight;

        Gizmos.color = Color.green;
        Vector3 p0 = c + f * halfLength + r * halfWidth;
        Vector3 p1 = c + f * halfLength - r * halfWidth;
        Vector3 p2 = c - f * halfLength - r * halfWidth;
        Vector3 p3 = c - f * halfLength + r * halfWidth;
        Gizmos.DrawLine(p0, p1); Gizmos.DrawLine(p1, p2); Gizmos.DrawLine(p2, p3); Gizmos.DrawLine(p3, p0);

        GunSegment(out Vector3 a, out Vector3 b);
        Gizmos.color = new Color(1f, 0.55f, 0f);
        Gizmos.DrawLine(a + lift, b + lift);
        Gizmos.DrawWireSphere(b + lift, gunHalfWidth);

        Gizmos.color = new Color(0f, 0.9f, 1f, 0.5f);
        float rr = ReachRadius();
        Vector3 prev = c + new Vector3(rr, 0f, 0f);
        for (int i = 1; i <= 32; i++)
        {
            float ang = i * Mathf.PI * 2f / 32f;
            Vector3 pt = c + new Vector3(Mathf.Cos(ang) * rr, 0f, Mathf.Sin(ang) * rr);
            Gizmos.DrawLine(prev, pt);
            prev = pt;
        }
    }

    // 撃破を、全システムに知らせる(標的の破棄・勝敗判定など)。物理障害物として残すかどうかとは別の話
    public static void NotifyDestroyed(ActorIdentity victim)
    {
        victim.IsDestroyed = true;
        Destroyed?.Invoke(victim);
    }

    // 撃破を取り消す(Debugの復元用)。All への登録は OnEnable/OnDisable で保たれている
    public void ClearDestroyed()
    {
        IsDestroyed = false;
        hasLast = false;
        Velocity = Vector3.zero;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { All.Clear(); }

    void FixedUpdate()
    {
        Vector3 p = transform.position;
        if (hasLast && Time.fixedDeltaTime > 0f) Velocity = (p - lastPos) / Time.fixedDeltaTime;
        lastPos = p;
        hasLast = true;
    }

    void OnEnable()
    {
        All.Add(this);

        hasLast = false;
        Velocity = Vector3.zero;
    }
    void OnDisable() { All.Remove(this); }

    public static Relation GetRelation(int a, int b)
    {
        return a == b ? Relation.Friendly : Relation.Hostile;
    }
}

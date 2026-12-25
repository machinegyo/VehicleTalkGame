// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// 標的の決定と、最後に見た位置の記憶。
// - 標的は、ここで1つに決めて、車長・砲手のVisionSensorへ配る
// - 標的を手放しても、最後に見た位置(LastKnown〜)は残る。捜索や待機はそれを使う
// 観測の出所
public enum ObservationSource
{
    CommanderEye,    // 車長による直接観測
    GunnerEye,       // 砲手による直接観測
    Message,         // 味方からの情報伝達
    Inferred         // 過去の観測からの推測
}

// 認識の段階(低い順に並べる。比較に使う)
public enum RecognitionLevel
{
    Something = 0,    // 何かいる
    Category = 1,      // 車両らしい
    Identified = 2    // 車種識別
}

// 1回分の観測記録
public struct Observation
{
    public Vector3 Position;
    public Vector3 Velocity;          // 水平方向のみ。不明なら zero
    public float ObservedAt;          // 観測時刻(Time.time)
    public ObservationSource Source;
    public RecognitionLevel Level;
}

// 1つの接触(同じ対象とみなした観測の集まり)。対象の本当のIDは持たない
public class Contact
{
    public int Id;
    public Observation Last;          // 最後に統合された観測
    public int ObservationCount;      // 統合された観測の数
    public RecognitionLevel BestLevel; // 統合された観測のうち、最も高い認識の段階
}

// 乗員間の伝達(口頭や無線)。受け手に伝わるのは内容の文字だけで、座標は含めない
public class CrewMessage
{
    public string Text;               // 例: 「2時方向、中距離」
    public int ClockHour;             // 1〜12(車体の前方が12時)
    public float ObservedAt;          // 観測された時刻(伝え始めた時刻ではない)
    public float DeliverAt;           // 受け手に届く時刻
    public ObservationSource From;    // 伝えた側の観測の出所
    public RecognitionLevel Level;    // 伝えた内容の認識の段階
    public Vector3 ReferenceForward;  // 伝えた時点の車体の向き(水平)。時計の方向はこれを基準にする
}

[RequireComponent(typeof(VisionSensor))]
public class TargetMemory : MonoBehaviour
{
    [Header("予測")]
    public float maxPredictionTime = 3f;     // 見失ってから、この秒数までは進行方向へ位置を進めて予測する
    public float velocitySmoothing = 0.2f;   // 速度の平滑化（0〜1、大きいほど新しい値を優先）

    [Header("標的の選択")]
    public float selectInterval = 1.5f;      // 標的を選び直す間隔(秒)。車両ごとに少しずらす
    public float lostReleaseTime = 4f;       // 標的がこの秒数見えなければ、標的を手放す(記憶は残る)
    [Range(0.1f, 1f)]
    public float switchDistanceRatio = 0.6f; // 今の標的が見えていても、見えている別の標的が、今の標的までの距離のこの割合より近ければ、乗り換える
    public int maxCandidates = 6;            // 選び直しのとき、視界を確認する標的の数(近い順)。多いほど重い
    public bool debugLog = false;

    public bool HasMemory { get; private set; }
    public Vector3 LastKnownCenter { get; private set; }    // 最後に見た「狙う点」(名前は中心のままだが、一部だけ見えていたときは、見えていた部分の重心)
    public Vector3 LastKnownVelocity { get; private set; }    // 水平方向のみ
    public float LastSeenTime { get; private set; } = -999f;
    public float TimeSinceSeen => Time.time - LastSeenTime;

    [Header("観測の履歴")]
    public int maxObservations = 8;          // 保持する観測記録の数。古いものから捨てる
    public float observationForgetTime = 20f; // この秒数たつと、信頼度が0になる

    // 観測の履歴(古い順)。既存の動作には使わず、後の段階の読み取り用
    public IReadOnlyList<Observation> Observations => observations;
    private readonly List<Observation> observations = new List<Observation>();
    private VisionSensor commanderSensor;    // 車長の目(自分自身に付いたセンサー)

    [Header("伝達")]
    public float reportInterval = 2f;         // 車長が直接観測を伝える最短の間隔(秒)

    private float commanderSeenSince = -999f;   // 車長が今の観測を始めた時刻
    private float lastCommanderObsTime = -999f; // 車長が最後に直接観測した時刻

    public float cueLifetime = 10f;           // 伝達の方向を、探す手がかりとして使える秒数

    private readonly List<CrewMessage> pendingMessages = new List<CrewMessage>();
    private readonly List<CrewMessage> deliveredMessages = new List<CrewMessage>();
    private float lastReportTime = -999f;

    public IReadOnlyList<CrewMessage> DeliveredMessages => deliveredMessages;
    public event System.Action<CrewMessage> MessageDelivered;

    [Header("観測の統合")]
    public float associateRadius = 8f;        // 同じ対象とみなす基本の距離(m)。信頼度が下がるほど広がる

    private readonly List<Contact> contacts = new List<Contact>();
    private int nextContactId = 1;
    public IReadOnlyList<Contact> Contacts => contacts;

    // 観測者ごとの直接観測の履歴。車両全体の履歴で押し出されないように、別々に持つ
    private readonly List<Observation> commanderObs = new List<Observation>();
    private readonly List<Observation> gunnerObs = new List<Observation>();

    // 今の標的。手放したあとは null(記憶は残る)
    public ActorIdentity CurrentTarget => currentTarget;

    // 自分と子のVisionSensorのうち、どれか1つでも目標が見えているか
    public bool AnySeeing => TryGetSeeingSensor(out _);

    private VisionSensor[] sensors;
    private ActorIdentity myIdentity;
    private ActorIdentity currentTarget;
    private bool targetAssigned;             // 標的を設定中か(標的がDestroyされて null になったことを見分けるため)
    private float targetLastSeen;           // 今の標的を、最後に見た時刻(被弾などの外部報告では更新しない)
    private float nextSelectTime;
    private Vector3 prevCenter;
    private bool hasPrev;
    private float heightAbovePivot = 1.5f;    // 車体の中心が、基準位置(底面)よりどれだけ上か

    // 選び直し用の作業領域
    private readonly List<ActorIdentity> candidates = new List<ActorIdentity>();
    private readonly List<float> candidateDist = new List<float>();

    void Awake()
    {
        // 自分自身と、子オブジェクト（車長・砲手の目など）のセンサーを全部集める
        sensors = GetComponentsInChildren<VisionSensor>();
        myIdentity = GetComponent<ActorIdentity>();
        commanderSensor = GetComponent<VisionSensor>();
        nextSelectTime = Time.time + Random.Range(0f, 0.5f);
    }

    // 目標が見えているセンサーを1つ返す（先に見つかったもの）
    private bool TryGetSeeingSensor(out VisionSensor seeing)
    {
        seeing = null;
        if (sensors == null) return false;
        foreach (VisionSensor s in sensors)
        {
            if (s != null && s.canSee)
            {
                seeing = s;
                return true;
            }
        }
        return false;
    }

    void Update()
    {
        if (TryGetSeeingSensor(out VisionSensor sensor) && sensor.TryGetTargetCenter(out Vector3 center))
        {
            if (hasPrev && Time.deltaTime > 0f)
            {
                Vector3 v = (center - prevCenter) / Time.deltaTime;
                v.y = 0f;
                LastKnownVelocity = Vector3.Lerp(LastKnownVelocity, v, velocitySmoothing);
            }
            prevCenter = center;
            hasPrev = true;

            // 記憶する位置は、狙う点(中心が見えていれば中心、一部だけなら見えている点の重心)。
            // 速度は、見える部位で跳ばない、箱の中心から出している
            Vector3 aim = sensor.TryGetAimPoint(out Vector3 ap) ? ap : center;
            LastKnownCenter = aim;
            LastSeenTime = Time.time;
            targetLastSeen = Time.time;
            bool isCommander = sensor == commanderSensor;
            RecognitionLevel level = RecognitionOf(sensor.exposure, Vector3.Distance(aim, transform.position),
                                                   isCommander ? commanderSkill : gunnerSkill);
            RecordObservation(aim, LastKnownVelocity, isCommander ? ObservationSource.CommanderEye : ObservationSource.GunnerEye, level);
            HasMemory = true;
            if (sensor.Target != null) heightAbovePivot = aim.y - sensor.Target.position.y;
        }
        else
        {
            hasPrev = false;    // 見失っている間は、次に見えたときに速度を計算し直す
        }

        DeliverMessages();

        UpdateTargeting();
    }

    // ---- 標的の選択 ----

    private void UpdateTargeting()
    {
        if (myIdentity == null) return;
        if (Time.time < nextSelectTime) return;
        nextSelectTime = Time.time + selectInterval * Random.Range(0.8f, 1.2f);

        // 標的が撃破された、または消えた(Destroyされた)なら、手放す
        if (targetAssigned && (currentTarget == null || currentTarget.IsDestroyed))
        {
            SetTarget(null);
        }

        bool seen = currentTarget != null && AnySeeing;

        // 見えない状態が続いたら、標的を手放す。最後に見た位置の記憶は残るので、捜索や待機は続けられる
        if (currentTarget != null && !seen && Time.time - targetLastSeen > lostReleaseTime)
        {
            if (debugLog) Debug.Log($"{name}: 標的を手放した(見失い)", this);
            SetTarget(null);
        }

        // 乗り換えの上限距離。今の標的が見えていれば、それより十分近い標的だけを候補にする
        float maxDist = float.MaxValue;
        if (seen)
        {
            float curDist = (currentTarget.transform.position - transform.position).magnitude;
            maxDist = curDist * switchDistanceRatio;
        }

        ActorIdentity chosen = FindNearestVisibleHostile(maxDist);
        if (chosen != null && chosen != currentTarget)
        {
            if (debugLog) Debug.Log($"{name}: 標的を {chosen.name} に変更", this);
            SetTarget(chosen);
        }
    }

    // 対象として選べるか(認識しているか、実際に選ぶかは、別に判断する)
    private bool IsTargetCandidate(ActorIdentity v)
    {
        return v != null && v != myIdentity && !v.IsDestroyed
               && ActorIdentity.GetRelation(myIdentity.teamId, v.teamId) == Relation.Hostile;
    }

    // チーム外車両のうち、近い順に maxCandidates 台まで視界を確認して、最初に見えたものを返す
    private ActorIdentity FindNearestVisibleHostile(float maxDist)
    {
        candidates.Clear();
        candidateDist.Clear();

        float range = 0f;
        foreach (VisionSensor s in sensors) if (s != null) range = Mathf.Max(range, s.maxDistance);
        float limit = Mathf.Min(maxDist, range);

        Vector3 me = transform.position;
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v == currentTarget || !IsTargetCandidate(v)) continue;

            float d = (v.transform.position - me).magnitude;
            if (d > limit) continue;

            // 近い順に、maxCandidates 台まで残す(挿入ソート)
            int pos = candidates.Count;
            while (pos > 0 && candidateDist[pos - 1] > d) pos--;
            if (pos >= maxCandidates) continue;
            candidates.Insert(pos, v);
            candidateDist.Insert(pos, d);
            if (candidates.Count > maxCandidates)
            {
                candidates.RemoveAt(candidates.Count - 1);
                candidateDist.RemoveAt(candidateDist.Count - 1);
            }
        }

        foreach (ActorIdentity v in candidates)
        {
            foreach (VisionSensor s in sensors)
            {
                if (s != null && s.TestVisible(v)) return v;
            }
        }
        return null;
    }

    private void SetTarget(ActorIdentity v)
    {
        targetAssigned = v != null;
        currentTarget = v;
        targetLastSeen = Time.time;    // 乗り換え直後は、見失い扱いにしない

        foreach (VisionSensor s in sensors)
        {
            if (s != null) s.SetTarget(v);
        }

        // 標的が変わると、位置の差から速度を出すと、別の車両との差になるので、速度の推定をやり直す
        hasPrev = false;
        LastKnownVelocity = Vector3.zero;
        // LastKnownCenter などは消さない(新しい標的が見えるまで、前の位置を捜索の手がかりとして残す)
    }

    // 観測を1件追加する。上限を超えたら、古いものから捨てる
    private void RecordObservation(Vector3 position, Vector3 velocity, ObservationSource source, RecognitionLevel level)
    {
        observations.Add(new Observation
        {
            Position = position,
            Velocity = velocity,
            ObservedAt = Time.time,
            Source = source,
            Level = level
        });
        while (observations.Count > maxObservations) observations.RemoveAt(0);

        // 直接観測は、観測者ごとの履歴にも入れる
        List<Observation> own = source == ObservationSource.CommanderEye ? commanderObs
                              : source == ObservationSource.GunnerEye ? gunnerObs : null;
        Integrate(observations[observations.Count - 1]);

        if (source == ObservationSource.CommanderEye)
        {
            // 観測が一定時間途切れたら、見始めの時刻を取り直す
            if (Time.time - lastCommanderObsTime > 0.5f) commanderSeenSince = Time.time;
            lastCommanderObsTime = Time.time;

            TryReport(observations[observations.Count - 1]);
        }

        if (own == null) return;
        own.Add(observations[observations.Count - 1]);
        while (own.Count > maxObservations) own.RemoveAt(0);
    }

    // 最新の観測を返す。観測がなければ false
    public bool TryGetLatestObservation(out Observation latest)
    {
        if (observations.Count == 0)
        {
            latest = default;
            return false;
        }
        latest = observations[observations.Count - 1];
        return true;
    }

    [Header("熟練度")]
    [Range(0f, 1f)] public float commanderSkill = 0.5f;    // 車長の熟練度。0: 未熟、1: 熟練。人間の反応や判断の範囲の中で、値を決める
    [Range(0f, 1f)] public float gunnerSkill = 0.5f;       // 砲手の熟練度。同じ見方

    public float GunnerSkill => gunnerSkill;

    // 熟練度から決まる値(乱数は使わない)。両端は、人間の反応や判断の幅を目安にした仮の値
    private float ReportDelay => Mathf.Lerp(0.8f, 0.3f, commanderSkill);      // 伝達にかかる時間(秒)
    private float DecisionDelay => Mathf.Lerp(1.5f, 0.5f, commanderSkill);    // 見始めてから伝えるまでの時間(秒)
    private static float CategoryExposureFor(float s) => Mathf.Lerp(0.4f, 0.15f, s);   // 「車両らしい」の閾値(見えている割合)
    private static float IdentifyExposureFor(float s) => Mathf.Lerp(0.8f, 0.45f, s);  // 「識別」の閾値(見えている割合)
    private static float IdentifyRangeFor(float s) => Mathf.Lerp(100f, 200f, s);      // 識別できる距離(m)

    // 見えている割合と距離から、認識の段階を決める
    private RecognitionLevel RecognitionOf(float exposure, float dist, float s)
    {
        if (exposure >= IdentifyExposureFor(s) && dist <= IdentifyRangeFor(s)) return RecognitionLevel.Identified;
        if (exposure >= CategoryExposureFor(s)) return RecognitionLevel.Category;
        return RecognitionLevel.Something;
    }

    private static string RecognitionWord(RecognitionLevel level)
    {
        switch (level)
        {
            case RecognitionLevel.Identified: return "車種識別";
            case RecognitionLevel.Category: return "車両らしい";
            default: return "何かいる";
        }
    }

    // 直接観測を、時計の方向と距離の帯にして伝える。連続して伝えないように、間隔を空ける
    private void TryReport(Observation o)
    {
        if (Time.time - lastReportTime < reportInterval) return;
        if (Time.time - commanderSeenSince < DecisionDelay) return;    // 見始めてから、まだ判断中
        lastReportTime = Time.time;

        Vector3 toTarget = o.Position - transform.position;
        int hour = ClockHourOf(toTarget);
        string band = DistanceBandOf(toTarget.magnitude);

        pendingMessages.Add(new CrewMessage
        {
            // 熟練度が低いと、距離の帯を言えない(方向と段階だけ)
            Text = commanderSkill >= 0.5f
                ? $"{hour}時方向、{band}、{RecognitionWord(o.Level)}"
                : $"{hour}時方向、{RecognitionWord(o.Level)}",
            ClockHour = hour,
            Level = o.Level,
            ObservedAt = o.ObservedAt,
            DeliverAt = Time.time + ReportDelay,
            From = o.Source,
            ReferenceForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized
        });
    }

    // 届く時刻を過ぎた伝達を、受け手に渡す(届く順は、送った順のまま)
    private void DeliverMessages()
    {
        while (pendingMessages.Count > 0 && Time.time >= pendingMessages[0].DeliverAt)
        {
            CrewMessage m = pendingMessages[0];
            pendingMessages.RemoveAt(0);

            deliveredMessages.Add(m);
            while (deliveredMessages.Count > maxObservations) deliveredMessages.RemoveAt(0);

            MessageDelivered?.Invoke(m);
        }
    }

    // 車体の前方を12時とした、時計の時刻(1〜12)
    private int ClockHourOf(Vector3 toTarget)
    {
        Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
        Vector3 fwd = new Vector3(transform.forward.x, 0f, transform.forward.z);
        if (flat.sqrMagnitude < 0.01f || fwd.sqrMagnitude < 0.01f) return 12;

        float ang = Vector3.SignedAngle(fwd, flat, Vector3.up);    // 右が正
        int h = Mathf.RoundToInt(ang / 30f);
        h = ((h % 12) + 12) % 12;
        return h == 0 ? 12 : h;
    }

    // 距離の帯。境界の値は仮の値(後で調整する)
    private static string DistanceBandOf(float d)
    {
        if (d < 50f) return "近距離";
        if (d < 150f) return "中距離";
        return "遠距離";
    }

    // 砲手が自分のセンサーで見えている標的から選ぶ(自由判断のとき)。車長の割り当ては使わない。近い順に、見えているものを返す
    public ActorIdentity PickSelfTarget(VisionSensor gunner)
    {
        if (gunner == null || myIdentity == null) return null;

        ActorIdentity best = null;
        float bestDist = float.MaxValue;

        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (!IsTargetCandidate(v)) continue;

            float d = (v.transform.position - transform.position).magnitude;
            if (d >= bestDist || d > gunner.maxDistance) continue;    // 今の候補より遠いものは調べない(視界の確認は重いため)
            if (!gunner.TestVisible(v)) continue;

            best = v;
            bestDist = d;
        }
        return best;
    }

    // 観測を既存の接触に統合する。予測位置に近く、信頼度が許す範囲にあれば同じ対象とみなす。なければ新しい接触を作る
    private void Integrate(Observation o)
    {
        contacts.RemoveAll(c => ConfidenceOf(c.Last) <= 0f);    // 忘れた接触は捨てる

        Contact best = null;
        float bestDist = float.MaxValue;
        Vector3 obsFlat = new Vector3(o.Position.x, 0f, o.Position.z);

        foreach (Contact c in contacts)
        {
            float dt = Mathf.Max(0f, o.ObservedAt - c.Last.ObservedAt);
            Vector3 predicted = c.Last.Position + c.Last.Velocity * dt;
            float dist = Vector3.Distance(new Vector3(predicted.x, 0f, predicted.z), obsFlat);

            // 信頼度が1なら基本の距離、0なら2倍まで許す
            float tolerance = associateRadius * (2f - ConfidenceOf(c.Last));
            if (dist <= tolerance && dist < bestDist)
            {
                best = c;
                bestDist = dist;
            }
        }

        if (best == null)
        {
            contacts.Add(new Contact { Id = nextContactId++, Last = o, ObservationCount = 1, BestLevel = o.Level });
            return;
        }

        best.Last = o;
        best.ObservationCount++;
        if (o.Level > best.BestLevel) best.BestLevel = o.Level;
    }

    // 指定した観測者(車長または砲手)の、最新の直接観測を返す。観測がなければ false
    public bool TryGetLatestDirect(ObservationSource source, out Observation o)
    {
        List<Observation> list = source == ObservationSource.CommanderEye ? commanderObs
                               : source == ObservationSource.GunnerEye ? gunnerObs : null;
        if (list == null || list.Count == 0)
        {
            o = default;
            return false;
        }
        o = list[list.Count - 1];
        return true;
    }

    // 最新の伝達を、水平方向の向きに直す。伝えた時点の車体の向きを基準にする。
    // 期限(cueLifetime)を過ぎた伝達や、伝達がなければ false。座標は返さない(方向だけ)
    public bool TryGetCueDirection(out Vector3 dir)
    {
        dir = Vector3.zero;
        if (deliveredMessages.Count == 0) return false;

        CrewMessage m = deliveredMessages[deliveredMessages.Count - 1];
        if (Time.time - m.DeliverAt > cueLifetime) return false;
        if (m.ReferenceForward.sqrMagnitude < 0.01f) return false;

        dir = Quaternion.AngleAxis((m.ClockHour % 12) * 30f, Vector3.up) * m.ReferenceForward;
        return true;
    }

    // 観測の信頼度(0〜1)。時間とともに下がり、観測時刻から observationForgetTime たつと0になる
    public float ConfidenceOf(Observation o)
    {
        float age = Time.time - o.ObservedAt;
        return Mathf.Clamp01(1f - age / Mathf.Max(0.01f, observationForgetTime));
    }

    // 今、狙うべき座標。見えていれば現在位置、見えなければ予測位置。記憶がなければfalse
    public bool TryGetAimPosition(out Vector3 pos)
    {
        pos = Vector3.zero;
        if (!HasMemory) return false;

        if (TryGetSeeingSensor(out VisionSensor s))
        {
            if (s.TryGetAimPoint(out Vector3 aim)) { pos = aim; return true; }
            if (s.TryGetTargetCenter(out Vector3 center)) { pos = center; return true; }
        }

        float t = Mathf.Min(TimeSinceSeen, maxPredictionTime);
        Vector3 predicted = LastKnownCenter + LastKnownVelocity * t;

        // 予測が地形の中や通れない場所にならないよう、NavMesh上に補正する
        if (NavMesh.SamplePosition(predicted, out NavMeshHit hit, 15f, NavMesh.AllAreas))
        {
            predicted = hit.position + Vector3.up * heightAbovePivot;
        }

        pos = predicted;
        return true;
    }

    void OnDrawGizmos()
    {
        if (!Application.isPlaying) return;

        if (TryGetAimPosition(out Vector3 p))
        {
            Gizmos.color = AnySeeing ? Color.green : Color.yellow;
            Gizmos.DrawWireSphere(p, 1f);
        }
    }

    // 外部からの情報（被弾、音、味方の報告など）で、相手の位置を教える
    public void ReportPosition(Vector3 pos)
    {
        LastKnownCenter = pos;
        LastKnownVelocity = Vector3.zero;
        LastSeenTime = Time.time;
        HasMemory = true;
        hasPrev = false;
    }
}

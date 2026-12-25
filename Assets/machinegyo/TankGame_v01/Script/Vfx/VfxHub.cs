// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 演出の入口。ゲームロジックは「何が起きたか」だけを通知し、見た目はここで決める。
///
/// 再生のしかたは2通り:
///   1) 種類で指定: VfxHub.Play(VfxKind.ContactSpark, pos, rot)
///        Inspectorに登録したプレハブを使う。標準の演出。
///   2) プレハブで直接指定: VfxHub.Play(weapon.muzzleFlashPrefab, pos, rot, null, scale)
///        武器の.assetなど、データ側が持っているプレハブを、そのままプール経由で再生する。
///        登録は要らない(初めて使われたときに、プールが自動で作られる)。
///
/// 車両が出るシーンに1つ置き(プレハブ化がおすすめ)、Inspectorで種類ごとのプレハブを登録する。
/// 登録するプレハブは、ルートが空のオブジェクトで、子にParticleSystemがある形でもよい。
/// ※ MonoBehaviour なので、ファイル名は必ず VfxHub.cs にする。
/// </summary>
public class VfxHub : MonoBehaviour
{
    [System.Serializable]
    public class Entry
    {
        public VfxKind kind;
        [Tooltip("ルートが空のオブジェクトで、子にParticleSystemがあるプレハブも使える")]
        public GameObject prefab;
        [Min(1)] public int prewarm = 8;
        [Tooltip("最大同時数。超えたら一番古いものを再利用")]
        [Min(1)] public int maxCount = 32;
        [Tooltip("ループ設定などで終わらない場合の安全弁(秒)。超えたら発生を止める")]
        [Min(0.5f)] public float maxLifetime = 10f;
        [Tooltip("オンにすると、ループする演出として扱う。maxLifetime では止めず、VfxHub.Stop で止めるまで続く。最大同時数を超えたら、一番古いものを止めて再利用する(最終の安全装置)")]
        public bool loop = false;
    }

    [SerializeField] private List<Entry> entries = new List<Entry>();

    [Header("プレハブを直接指定して再生するとき(武器の.assetなど)")]
    [Tooltip("プレハブごとの最大同時数")]
    [SerializeField, Min(1)] private int prefabPoolMaxCount = 16;
    [Tooltip("ループ設定などで終わらない場合の安全弁(秒)")]
    [SerializeField, Min(0.5f)] private float prefabPoolMaxLifetime = 10f;

    private static VfxHub instance;
    private readonly Dictionary<VfxKind, Pool> pools = new Dictionary<VfxKind, Pool>();
    private readonly Dictionary<GameObject, Pool> prefabPools = new Dictionary<GameObject, Pool>();
    private readonly HashSet<GameObject> warnedPrefabs = new HashSet<GameObject>();

    private class Item
    {
        public GameObject go;
        public ParticleSystem[] systems;    // ルートと子の、すべてのParticleSystem
        public int gen;                     // 再生のたびに増やす。再利用されたら、古い見張りを終わらせる
    }

    private class Pool
    {
        public readonly List<Item> items = new List<Item>();
        public int next;
        public Entry entry;
    }

    private void Awake()
    {
        if (instance != null && instance != this) { Destroy(gameObject); return; }
        instance = this;

        foreach (var e in entries)
        {
            if (e.prefab == null) continue;
            if (e.prefab.GetComponentInChildren<ParticleSystem>(true) == null)
            {
                Debug.LogWarning($"[VfxHub] {e.kind} のプレハブに ParticleSystem がありません: {e.prefab.name}", this);
                continue;
            }
            var pool = new Pool { entry = e };
            for (int i = 0; i < e.prewarm; i++) pool.items.Add(Create(e.prefab));
            pools[e.kind] = pool;
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private Item Create(GameObject prefab)
    {
        var go = Instantiate(prefab, transform);
        go.SetActive(false);
        return new Item { go = go, systems = go.GetComponentsInChildren<ParticleSystem>(true) };
    }

    /// <summary>種類で指定して、その場に1回再生する。親を渡すと追従する。未登録の種類は、何もしない。</summary>
    public static GameObject Play(VfxKind kind, Vector3 pos, Quaternion rot, Transform follow = null, float scale = 1f)
    {
        if (instance == null || !instance.pools.TryGetValue(kind, out var pool)) return null;
        return PlayFromPool(pool, pos, rot, follow, scale);
    }

    /// <summary>プレハブを直接指定して、その場に1回再生する。登録は要らない。prefab が null なら、何もしない。</summary>
    public static GameObject Play(GameObject prefab, Vector3 pos, Quaternion rot, Transform follow = null, float scale = 1f)
    {
        if (instance == null || prefab == null) return null;

        if (!instance.prefabPools.TryGetValue(prefab, out var pool))
        {
            if (prefab.GetComponentInChildren<ParticleSystem>(true) == null)
            {
                if (instance.warnedPrefabs.Add(prefab))
                    Debug.LogWarning($"[VfxHub] プレハブに ParticleSystem がありません: {prefab.name}", instance);
                return null;
            }
            pool = new Pool
            {
                entry = new Entry
                {
                    prefab = prefab,
                    prewarm = 0,
                    maxCount = instance.prefabPoolMaxCount,
                    maxLifetime = instance.prefabPoolMaxLifetime
                }
            };
            instance.prefabPools[prefab] = pool;
        }
        return PlayFromPool(pool, pos, rot, follow, scale);
    }

    private static GameObject PlayFromPool(Pool pool, Vector3 pos, Quaternion rot, Transform follow, float scale)
    {
        Item item = null;
        // 空いているものを探す
        for (int i = 0; i < pool.items.Count; i++)
        {
            var c = pool.items[i];
            // 追従先の車両が破壊されると、親ごと消えて null になる。作り直して穴を埋める
            if (c.go == null) { c = instance.Create(pool.entry.prefab); pool.items[i] = c; }
            if (!c.go.activeSelf) { item = c; break; }
        }
        // なければ増やす or 古いものを再利用
        if (item == null)
        {
            if (pool.items.Count < pool.entry.maxCount)
            {
                item = instance.Create(pool.entry.prefab);
                pool.items.Add(item);
            }
            else
            {
                int idx = pool.next;
                pool.next = (pool.next + 1) % pool.items.Count;
                item = pool.items[idx];
                if (item.go == null)
                {
                    item = instance.Create(pool.entry.prefab);
                    pool.items[idx] = item;
                }
                else
                {
                    foreach (var p in item.systems)
                        if (p != null) p.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        var t = item.go.transform;
        t.SetParent(follow != null ? follow : instance.transform, worldPositionStays: false);
        t.SetPositionAndRotation(pos, rot);
        t.localScale = Vector3.one * scale;
        item.go.SetActive(true);
        foreach (var p in item.systems)
            if (p != null) p.Play(false);    // 子も含めて、全系統を個別に再生する
        item.gen++;
        // ループの登録は、時間の安全弁を使わない(0以下 = 無制限。Stop で止める)
        float safety = pool.entry.loop ? 0f : pool.entry.maxLifetime;
        instance.StartCoroutine(instance.ReturnWhenDone(item, safety, item.gen));
        return item.go;
    }

    /// <summary>
    /// 再生中の演出の、新しい発生を止める。残った粒子が消えたら、自動でプールへ戻る。
    /// ループする演出を止めるときに使う。Play が返した GameObject を渡す。
    /// 呼ぶ側は、その演出が、まだ自分のものか(再利用されていないか)を確かめてから呼ぶこと。
    /// </summary>
    public static void Stop(GameObject effect, bool clear = false)
    {
        if (effect == null) return;
        var mode = clear ? ParticleSystemStopBehavior.StopEmittingAndClear : ParticleSystemStopBehavior.StopEmitting;
        foreach (var p in effect.GetComponentsInChildren<ParticleSystem>(true))
            if (p != null) p.Stop(false, mode);
    }

    private static bool AnyAlive(ParticleSystem[] systems)
    {
        foreach (var p in systems)
            if (p != null && p.IsAlive(false)) return true;
        return false;
    }

    private System.Collections.IEnumerator ReturnWhenDone(Item item, float maxLifetime, int gen)
    {
        // 全系統の再生が終わり、粒子が消えるまで待ってから、非アクティブへ戻す
        // maxLifetime が 0 以下なら、時間の安全弁は使わない(ループ用。Stop で止める)
        float elapsed = 0f;
        bool stopped = false;
        while (item.go != null && item.gen == gen && AnyAlive(item.systems))
        {
            elapsed += Time.deltaTime;
            if (!stopped && maxLifetime > 0f && elapsed >= maxLifetime)
            {
                stopped = true;    // ループ設定などで終わらないものは、新しい発生だけ止める
                foreach (var p in item.systems)
                    if (p != null) p.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
            yield return null;
        }
        if (item.go == null || item.gen != gen) yield break;    // 再利用された場合は、新しい見張りに任せる
        item.go.SetActive(false);
        item.go.transform.SetParent(transform, false);
    }
}

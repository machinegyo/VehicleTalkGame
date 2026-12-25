// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

/// <summary>
/// 生成したパーティクル(子を含む)が、すべて再生し終わったら、そのオブジェクトを破棄する。
/// コルーチンが使えない普通のクラス(ProjectileLauncherなど)から生成したエフェクトに、AddComponentして使う。
/// 時間の見積もりをせず、実際の再生状況(粒子が残っているか)で判断する。
/// </summary>
public class ParticleAutoDestroy : MonoBehaviour
{
    [Tooltip("ループ設定などで終わらない場合の安全弁(秒)。超えたら、発生を止めて、消えるのを待つ")]
    public float maxLifetime = 10f;

    private ParticleSystem[] systems;
    private float elapsed;
    private bool stopped;

    private void Awake()
    {
        systems = GetComponentsInChildren<ParticleSystem>(true);
        if (systems.Length == 0) Destroy(gameObject, 2f);    // パーティクルがないプレハブの保険
    }

    private void Update()
    {
        if (systems == null || systems.Length == 0) return;

        elapsed += Time.deltaTime;
        if (!stopped && elapsed >= maxLifetime)
        {
            stopped = true;
            foreach (var p in systems)
                if (p != null) p.Stop(false, ParticleSystemStopBehavior.StopEmitting);    // 新しい発生だけ止める。残りの粒子は寿命まで
        }

        // 子を含めて、再生中の系統も、生きている粒子もなければ、終わり
        foreach (var p in systems)
        {
            if (p != null && p.IsAlive(false)) return;
        }
        Destroy(gameObject);
    }
}

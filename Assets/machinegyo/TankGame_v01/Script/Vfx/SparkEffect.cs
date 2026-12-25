// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

/// <summary>
/// 火花のプレハブの、ルートに付ける。SparkModel の結果を受け取って、火花の粒を1回分だけ発生させる。
/// 粒ごとに、速度・大きさ・色を指定して発生させるので、プールで再利用しても、モジュールの設定が書き換わらない。
/// </summary>
public class SparkEffect : MonoBehaviour
{
    [Tooltip("火花の粒を出すParticleSystem。空なら、子から最初のものを使う")]
    [SerializeField] private ParticleSystem sparks;

    [Header("発光(HDR)")]
    [Tooltip("マテリアルの、発光の倍率の項目名(Shader Graph の Reference)。空なら、輝度は粒に反映しない")]
    [SerializeField] private string intensityProperty = "_Intensity";

    [Header("確認用")]
    [Tooltip("オンにすると、火花を出すたびに、計算結果(本数・初速・大きさ・温度・輝度)をConsoleに出す")]
    [SerializeField] private bool logParams = false;

    [Header("光源(任意)")]
    [SerializeField] private Light flashLight;
    [SerializeField, Min(0.01f)] private float lightDuration = 0.08f;

    [Header("粒のばらつき")]
    [SerializeField] private Vector2 speedJitter = new Vector2(0.6f, 1.2f);
    [SerializeField] private Vector2 sizeJitter = new Vector2(0.6f, 1.3f);

    private ParticleSystemRenderer sparkRenderer;
    private MaterialPropertyBlock block;
    private int intensityId;
    private bool hasIntensity;

    private float baseLightIntensity;
    private float lightPeak;
    private float lightTimer;

    private void Awake()
    {
        if (sparks == null) sparks = GetComponentInChildren<ParticleSystem>(true);
        if (flashLight != null) baseLightIntensity = flashLight.intensity;

        if (sparks != null) sparkRenderer = sparks.GetComponent<ParticleSystemRenderer>();
        hasIntensity = !string.IsNullOrEmpty(intensityProperty);
        if (hasIntensity) intensityId = Shader.PropertyToID(intensityProperty);
        block = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        lightTimer = 0f;
        if (flashLight != null) flashLight.enabled = false;
    }

    /// <summary>計算結果を反映して、火花を発生させる。VfxHub.Play の直後に呼ぶ。</summary>
    public void Apply(in SparkParams p)
    {
        // 大きさは、モデルが決める(VfxHub が設定した倍率は、戻す)
        transform.localScale = Vector3.one;

        ApplyIntensity(p.intensity);

        if (logParams)
        {
            Debug.Log($"[SparkEffect] r={p.energyRatio:F2} count={p.count} speed={p.speed:F1}m/s size={p.size:F3}m " +
                      $"angle={p.angle:F0}° T={p.temperature:F0}K intensity={p.intensity:F2} color={p.color}", this);
        }

        if (sparks != null)
        {
            var main = sparks.main;
            bool world = main.simulationSpace == ParticleSystemSimulationSpace.World;
            Transform st = sparks.transform;

            var ep = new ParticleSystem.EmitParams();
            ep.position = world ? st.position : Vector3.zero;
            ep.startColor = p.color;

            int n = Mathf.Max(1, p.count);
            for (int i = 0; i < n; i++)
            {
                Vector3 dir = RandomInCone(p.axis, p.angle);
                Vector3 vel = dir * (p.speed * Random.Range(speedJitter.x, speedJitter.y));
                ep.velocity = world ? vel : st.InverseTransformDirection(vel);
                ep.startSize = p.size * Random.Range(sizeJitter.x, sizeJitter.y);
                sparks.Emit(ep, 1);
            }

            // 自動の発生は止める。出した粒は、寿命まで残る(プールに戻るのは、粒が消えてから)
            sparks.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        if (flashLight != null)
        {
            flashLight.color = p.color;
            lightPeak = baseLightIntensity * p.intensity;
            flashLight.intensity = lightPeak;
            lightTimer = lightDuration;
            flashLight.enabled = true;
        }
    }

    // ---- 確認用: 再生中に、このプレハブをシーンに置いて、コンポーネントの「…」メニューから呼ぶ ----
    [ContextMenu("Test/弱い衝撃 (r=0.3)")] private void TestWeak() { TestAt(0.3f); }
    [ContextMenu("Test/中くらいの衝撃 (r=1)")] private void TestMid() { TestAt(1f); }
    [ContextMenu("Test/強い衝撃 (r=5)")] private void TestStrong() { TestAt(5f); }

    private void TestAt(float ratio)
    {
        if (!Application.isPlaying) { Debug.LogWarning("[SparkEffect] テストは、再生中に実行する。", this); return; }
        var profile = MaterialSparkProfile.Steel;
        Vector3 fwd = transform.forward;
        var p = SparkModel.Compute(new SparkInput
        {
            consumedEnergy = ratio * profile.referenceEnergy,
            impactSpeed = 700f,
            alignment = 0.5f,
            normal = fwd,
            outDirection = fwd,
            penetrated = false
        }, profile);
        if (sparks != null) sparks.Play(false);    // VfxHub が再生してから呼ぶのと、同じ状態にする
        Apply(p);
    }

    // 輝度(HDR)は、粒の色(Color32)に載せられないので、マテリアルの項目として、レンダラーごとに渡す。
    // 1回の被弾で温度は1つなので、粒ごとではなく、エフェクト単位でよい。
    private void ApplyIntensity(float intensity)
    {
        if (sparkRenderer == null || !hasIntensity) return;
        sparkRenderer.GetPropertyBlock(block);
        block.SetFloat(intensityId, intensity);
        sparkRenderer.SetPropertyBlock(block);
    }

    private void Update()
    {
        if (flashLight == null || !flashLight.enabled) return;

        lightTimer -= Time.deltaTime;
        if (lightTimer <= 0f)
        {
            flashLight.enabled = false;
            return;
        }
        flashLight.intensity = lightPeak * (lightTimer / lightDuration);
    }

    // axis を中心にした、半角 halfAngleDeg の円錐の中で、立体角が均等になる向きを返す
    private static Vector3 RandomInCone(Vector3 axis, float halfAngleDeg)
    {
        axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up;
        float cosMax = Mathf.Cos(Mathf.Clamp(halfAngleDeg, 0f, 179f) * Mathf.Deg2Rad);
        float cosT = Mathf.Lerp(1f, cosMax, Random.value);
        float sinT = Mathf.Sqrt(Mathf.Max(0f, 1f - cosT * cosT));
        float phi = Random.value * Mathf.PI * 2f;
        Vector3 local = new Vector3(sinT * Mathf.Cos(phi), sinT * Mathf.Sin(phi), cosT);
        return Quaternion.LookRotation(axis) * local;
    }
}

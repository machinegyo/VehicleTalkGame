// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

[CreateAssetMenu(fileName = "WeaponData", menuName = "TankGame/WeaponData")]
public class WeaponData : ScriptableObject
{
    [Header("武装")]
    public string weaponName;
    public float reloadTime = 12.0f;
    public ProjectileData[] compatibleProjectiles;  // 将来「1つの砲で複数弾種」に対応
    public int defaultProjectileIndex = 0;
    public GameObject muzzleFlashPrefab;
    public float muzzleEffectScale = 1.0f;

    // 反動・駐退の設定。砲ごとに必須で、初期値は持たせない(0=未設定。設定漏れに気づけるようにするため)
    [Header("反動・駐退")]
    public float recoilMomentumFactor;    // 反動の運動量 ÷ 弾の運動量(弾の質量 × 初速)。0なら、下の装薬量などから弾ごとに自動で計算する。1以上の値を入れると、それを優先
    public float recoilMass;              // 後退する部分(砲身・砲尾など)の質量(kg)
    public float recoilStroke;            // 最大後退量(m)
    public float recoilReturnTime;        // 後退が止まってから、元の位置に戻りきるまでの時間(秒)。短いほど速く戻る

    [Header("反動の自動計算に使う(recoilMomentumFactor を0にするなら必須。右クリックメニュー「反動の計算結果を確認」で値が見られる)")]
    public float propellantMass;          // 装薬の質量(kg)
    public float gasVelocityRatio;        // 火薬ガスの平均速度 ÷ 弾の初速。概算(下の説明を参照)
    public float muzzleBrakeEfficiency;   // 砲口制退機(マズルブレーキ)で反動が減る割合(0〜1)。なければ0

    // 未設定の反動の項目の名前を返す。すべて設定されていれば、空文字
    public string MissingRecoilFields()
    {
        var missing = new System.Collections.Generic.List<string>();
        if (recoilMass <= 0f) missing.Add(nameof(recoilMass));
        if (recoilStroke <= 0f) missing.Add(nameof(recoilStroke));
        if (recoilReturnTime <= 0f) missing.Add(nameof(recoilReturnTime));
        if (recoilMomentumFactor < 1f && (propellantMass <= 0f || gasVelocityRatio <= 0f))
        {
            missing.Add(nameof(recoilMomentumFactor) + "(1以上)、または " + nameof(propellantMass) + " と " + nameof(gasVelocityRatio));
        }
        if (muzzleBrakeEfficiency < 0f || muzzleBrakeEfficiency >= 1f) missing.Add(nameof(muzzleBrakeEfficiency) + "(0以上1未満)");
        return string.Join(", ", missing);
    }

    // 弾 projectile を撃ったときの、反動の運動量(N・s)。recoilMomentumFactor があればそれを、0なら装薬量などから計算した係数を使う
    public float RecoilMomentum(ProjectileData projectile)
    {
        return RecoilFactor(projectile) * projectile.mass * projectile.speed;
    }

    private float RecoilFactor(ProjectileData projectile)
    {
        if (recoilMomentumFactor >= 1f) return recoilMomentumFactor;
        return (1f + gasVelocityRatio * propellantMass / projectile.mass) * (1f - muzzleBrakeEfficiency);
    }

    // ---- 反動の自動計算(recoilMomentumFactor が0のとき。値を入れたら、その値を優先する) ----
    // 反動の運動量 = 弾の運動量 + 火薬ガスの運動量。ガスは、装薬と同じ質量が、弾の初速の gasVelocityRatio 倍の速さで前へ出るとみなす:
    //   J = (弾の質量 × 初速 + 装薬量 × 初速 × gasVelocityRatio) × (1 − 砲口制退機の効率)
    //   recoilMomentumFactor = J ÷ (弾の質量 × 初速) = (1 + gasVelocityRatio × 装薬量 ÷ 弾の質量) × (1 − 効率)
    // gasVelocityRatio の目安: Wikipedia「Free recoil」の計算例(小銃)では、弾823m/s に対して火薬ガス1585m/s で、比は約1.9。
    //   砲での値は未確認なので、1.5〜2 の範囲の仮の値として扱う。実際の反動の大きさは、実測の資料と合わせて決める。
    // 後退部の初速 v0 = J ÷ recoilMass。駐退機は一定の力で止めるとして(等減速)、ちょうど recoilStroke で止まるとき、
    //   後退の時間 T = 2 × recoilStroke ÷ v0 / 後退中の反力 = J ÷ T(一定)。復座中の反力は、小さいので扱わない
    [ContextMenu("反動の計算結果を確認")]
    private void LogRecoilReference()
    {
        if (compatibleProjectiles == null || compatibleProjectiles.Length == 0)
        {
            Debug.LogWarning($"{name}: compatibleProjectiles がありません", this);
            return;
        }
        string missing = MissingRecoilFields();
        if (missing.Length > 0)
        {
            Debug.LogWarning($"{name}: 未設定の項目があります: {missing}", this);
            return;
        }

        foreach (ProjectileData projectile in compatibleProjectiles)
        {
            if (projectile == null || projectile.mass <= 0f || projectile.speed <= 0f) continue;

            float projectileMomentum = projectile.mass * projectile.speed;
            float factor = RecoilFactor(projectile);
            float impulse = RecoilMomentum(projectile);

            string recoil = "";
            if (recoilMass > 0f && recoilStroke > 0f && recoilReturnTime > 0f)
            {
                float v0 = impulse / recoilMass;
                float backTime = 2f * recoilStroke / v0;
                recoil = $" 後退部の初速={v0:F1}m/s 後退の時間={backTime:F2}秒 後退中の反力={impulse / backTime:F0}N";
            }
            Debug.Log($"{name} / {projectile.name}: 弾の運動量={projectileMomentum:F0}N・s "
                      + $"recoilMomentumFactor={factor:F2} 反動の運動量={impulse:F0}N・s{recoil}", this);
        }
    }
}

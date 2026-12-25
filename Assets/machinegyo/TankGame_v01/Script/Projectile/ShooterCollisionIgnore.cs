// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

// 発射直後の弾が、撃った本人の車両に当たらないようにする。
// 除外するのは「撃った車両のコライダーとだけ」。弾が車両の外へ出たら除外をやめるので、跳ね返りなどで戻ってきたら当たる。
// 弾に付けるだけで動く(弾が消えれば、一緒に消える)。
public class ShooterCollisionIgnore : MonoBehaviour
{
    private const float MaxTime = 1f;    // 車両の外へ出たと判定できなくても、この秒数で除外をやめる

    private Collider[] shooterColliders;
    private Collider[] ownColliders;
    private float endTime;

    // projectile が、shooter(撃った車両。子のコライダーすべて)に当たらないようにする
    public static void Apply(GameObject projectile, GameObject shooter)
    {
        Collider[] shooterColliders = shooter.GetComponentsInChildren<Collider>();
        Collider[] ownColliders = projectile.GetComponentsInChildren<Collider>();
        if (shooterColliders.Length == 0 || ownColliders.Length == 0) return;

        ShooterCollisionIgnore ignore = projectile.AddComponent<ShooterCollisionIgnore>();
        ignore.shooterColliders = shooterColliders;
        ignore.ownColliders = ownColliders;
        ignore.endTime = Time.time + MaxTime;
        ignore.SetIgnore(true);
    }

    void FixedUpdate()
    {
        if (Time.time < endTime && IsTouchingShooter()) return;

        SetIgnore(false);
        Destroy(this);
    }

    // 弾の範囲が、撃った車両のコライダーの範囲と重なっているか
    private bool IsTouchingShooter()
    {
        foreach (Collider own in ownColliders)
        {
            if (own == null || !own.enabled) continue;
            foreach (Collider shooter in shooterColliders)
            {
                if (shooter == null || !shooter.enabled) continue;
                if (own.bounds.Intersects(shooter.bounds)) return true;
            }
        }
        return false;
    }

    private void SetIgnore(bool ignore)
    {
        foreach (Collider own in ownColliders)
        {
            if (own == null || !own.enabled || !own.gameObject.activeInHierarchy) continue;
            foreach (Collider shooter in shooterColliders)
            {
                if (shooter == null || !shooter.enabled || !shooter.gameObject.activeInHierarchy) continue;
                Physics.IgnoreCollision(own, shooter, ignore);
            }
        }
    }
}

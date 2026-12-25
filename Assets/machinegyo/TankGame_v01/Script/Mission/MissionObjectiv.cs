// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

public class MissionObjective : MonoBehaviour
{
    public static MissionObjective Current { get; private set; }

    [Header("勝利条件")]
    public bool winOnAllEnemiesDestroyed = true;    // 敵が全滅したら勝利
    public int playerTeamId = 0;                    // プレイヤー側のチーム番号

    private bool finished = false;

    void Awake()
    {
        Current = this;
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    // 車両が撃破されたときに呼ばれる
    public void ReportDestroyed(ActorController actor, bool byPlayer = false)
    {
        if (finished)
        {
            return;
        }

        if (actor.Control == ActorController.ControlMode.Player)
        {
            // 生存中の味方がいれば、操作が自動で移る。いなければ敗北
            if (PlayerController.Current != null && PlayerController.Current.TrySwitchOnDeath(actor)) return;
            Fail();
            return;
        }

        ActorIdentity victim = actor.GetComponent<ActorIdentity>();
        if (victim == null) return;
        if (ActorIdentity.GetRelation(PlayerTeam, victim.teamId) != Relation.Hostile) return;

        if (byPlayer && GameManager.instance != null) GameManager.instance.killCount++;

        if (winOnAllEnemiesDestroyed && CountHostileAlive(victim) == 0)
        {
            Complete();
        }
    }

    // 撃破された個体(except)は、Destroyが次のフレームまで反映されないため、除いて数える
    private int CountHostileAlive(ActorIdentity except)
    {
        int n = 0;
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v == null || v == except) continue;
            if (ActorIdentity.GetRelation(PlayerTeam, v.teamId) != Relation.Hostile) continue;

            if (v.IsDestroyed) continue;    // 同じフレームに撃破済みのものは、数えない

            n++;
        }
        return n;
    }

    // TriggerZoneなどからも呼べる
    public void Complete()
    {
        if (finished) return;

        // 味方側が全滅していれば、勝利にしない(同じフレームの撃破の処理順で、勝敗が逆転しないように)
        if (!AnyPlayerSideAlive())
        {
            Fail();
            return;
        }

        finished = true;
        if (GameManager.instance != null) GameManager.instance.Victory();
    }

    public void Fail()
    {
        if (finished) return;
        finished = true;
        if (GameManager.instance != null) GameManager.instance.Defeat();
    }

    // 操作側のチームに、生存している車両が1つでもあるか。撃破済み(IsDead)は数えない
    private bool AnyPlayerSideAlive()
    {
        int team = PlayerTeam;
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v == null) continue;
            if (ActorIdentity.GetRelation(team, v.teamId) != Relation.Friendly) continue;

            ActorController t = v.GetComponent<ActorController>();
            if (t != null && t.IsDead) continue;

            return true;
        }
        return false;
    }

    // 今操作している車両のチーム。まだ操作車両が決まっていなければ、Inspectorの値
    private int PlayerTeam
    {
        get
        {
            PlayerController pc = PlayerController.Current;
            if (pc != null && pc.possessed != null)
            {
                ActorIdentity id = pc.possessed.GetComponent<ActorIdentity>();
                if (id != null) return id.teamId;
            }
            return playerTeamId;
        }
    }
}

// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.Events;

public class TriggerZone : MonoBehaviour
{
    [Header("反応する対象")]
    public bool anyTeam = false;    // ONなら、どのチームの車両でも反応する
    public int teamId = 0;          // anyTeam がOFFのとき、このチームの車両だけ反応する

    [Header("個体で絞り込む（空なら、チームだけで判定）")]
    public string actorId;        // 指定すると、その actorId の車両だけが反応する。チーム設定は無視される

    [Header("一度だけ発動するか")]
    public bool triggerOnce = true;
    private bool hasTriggered = false;

    [Header("発動時に呼ぶ処理（Inspectorで自由に割り当て）")]
    public UnityEvent onTriggered;

    private void OnTriggerEnter(Collider other)
    {
        if (triggerOnce && hasTriggered) return;

        ActorIdentity v = other.GetComponentInParent<ActorIdentity>();
        if (v == null) return;

        if (!string.IsNullOrEmpty(actorId))
        {
            if (v.actorId != actorId) return;
        }
        else if (!anyTeam && v.teamId != teamId)
        {
            return;
        }

        hasTriggered = true;
        onTriggered?.Invoke();
    }
}

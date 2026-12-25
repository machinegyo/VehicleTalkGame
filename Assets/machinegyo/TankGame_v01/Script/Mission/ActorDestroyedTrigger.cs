// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.Events;

// 指定した actorId の車両が撃破されたら、onTriggered を呼ぶ
public class ActorDestroyedTrigger : MonoBehaviour
{
    public string actorId;

    public bool triggerOnce = true;
    public UnityEvent onTriggered;

    private bool hasTriggered = false;

    void OnEnable() { ActorIdentity.Destroyed += OnDestroyed; }
    void OnDisable() { ActorIdentity.Destroyed -= OnDestroyed; }

    private void OnDestroyed(ActorIdentity victim)
    {
        if (triggerOnce && hasTriggered) return;
        if (string.IsNullOrEmpty(actorId) || victim.actorId != actorId) return;

        hasTriggered = true;
        onTriggered?.Invoke();
    }
}

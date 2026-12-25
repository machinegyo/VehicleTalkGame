// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System;

// 発射体の発射と命中の通知。統計などは、ここを購読する(通知する側は、購読者を知らない)
public static class ProjectileEvents
{
    public static event Action<int, bool> Triggered;      // 発射した(teamId, triggeredByPlayer)
    public static event Action<int, bool> Hit;        // 対象に当たった(撃った側のteamId, triggeredByPlayer)

    public static void NotifyTriggered(int teamId, bool triggeredByPlayer) => Triggered?.Invoke(teamId, triggeredByPlayer);
    public static void NotifyHit(int teamId, bool triggeredByPlayer) => Hit?.Invoke(teamId, triggeredByPlayer);
}

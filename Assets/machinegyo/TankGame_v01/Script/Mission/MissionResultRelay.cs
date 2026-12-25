// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
/*
 * GameManagerはDontDestroyOnLoadで永続化されているため、Gameシーン上には実体として置かれていないことが多いはずです。
 * この場合、Editor上でInspectorのOn Triggered()に直接GameManagerをドラッグしようとしても、
 * シーンにオブジェクトが存在しないため選択できません。
 * これを解決するために、Gameシーン内に置ける仲介役
 */

public class MissionResultRelay : MonoBehaviour
{
    // 勝敗は必ず MissionObjective を通す(味方の生存確認などの判定を、外から飛ばさないため)
    public void ReportVictory()
    {
        if (MissionObjective.Current != null)
        {
            MissionObjective.Current.Complete();
            return;
        }
        if (GameManager.instance != null)
        {
            GameManager.instance.Victory();
        }
    }

    public void ReportDefeat()
    {
        if (MissionObjective.Current != null)
        {
            MissionObjective.Current.Fail();
            return;
        }
        if (GameManager.instance != null)
        {
            GameManager.instance.Defeat();
        }
    }
}

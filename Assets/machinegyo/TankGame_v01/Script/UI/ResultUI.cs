// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using TMPro;

public class ResultUI : MonoBehaviour
{
    public TextMeshProUGUI resultText;
    public TextMeshProUGUI missionNameText;
    public TextMeshProUGUI clearTimeText;
    public TextMeshProUGUI shotCountText;
    public TextMeshProUGUI hitCountText;
    public TextMeshProUGUI hitRateText;
    public TextMeshProUGUI killCountText;

    void Start()
    {
        if (GameManager.instance == null) return;

        if (GameManager.instance.isVictory)
        {
            resultText.color = new Color(29f / 255f, 255f / 255f, 38f / 255f, 1.0f);
        }
        else
        {
            resultText.color = new Color(255f / 255f, 20f / 255f, 20f / 255f, 1.0f);
        }
        
        if (missionNameText != null)
        {
            missionNameText.text = GameManager.instance.CurrentMissionName;
        }
        resultText.text = GameManager.instance.isVictory ? "VICTORY" : "DEFEAT";
        clearTimeText.text = "Time: " + FormatTime(GameManager.instance.clearTime);
        shotCountText.text = "Rounds: " + GameManager.instance.shotCount;
        hitCountText.text = "Rounds on target: " + GameManager.instance.hitCount;
        hitRateText.text = "Accuracy rate: " + GameManager.instance.HitRate.ToString("F1") + "%";
        killCountText.text = "Kill: " + GameManager.instance.killCount;
    }

    private string FormatTime(float time)
    {
        int minutes = (int)(time / 60);
        int seconds = (int)(time % 60);
        return string.Format("{0:00}:{1:00}", minutes, seconds);
    }
}
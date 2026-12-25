// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

public class SceneTransitionButton : MonoBehaviour
{
    public void LoadMissionSelect()
    {
        GameManager.instance.LoadMissionSelect();
    }

    public void LoadBriefing()
    {
        GameManager.instance.LoadBriefing();
    }
    public void LoadMission(string missionSceneName)
    {
        GameManager.instance.LoadGame(missionSceneName);
    }

    public void LoadResult()
    {
        GameManager.instance.LoadResult();
    }

    public void LoadTitle()
    {
        GameManager.instance.LoadTitle();
    }
    public void Retry()
    {
        GameManager.instance.Retry();
    }
}

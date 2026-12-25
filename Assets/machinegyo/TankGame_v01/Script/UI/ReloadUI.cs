// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.UI;

public class ReloadUI : MonoBehaviour
{
    public Image reloadImage;
    private ProjectileLauncher launcher;

    void Update()
    {
        if (reloadImage == null) return;

        // 今操作している車両のProjectileLauncherを使う（乗り換えにも追従する）
        if (PlayerController.Current != null && PlayerController.Current.possessed != null)
        {
            launcher = PlayerController.Current.possessed.GetLauncher();
        }
        if (launcher == null) return;

        reloadImage.fillAmount = launcher.IsReloading() ? launcher.GetReloadProgress() : 1f;
    }
}

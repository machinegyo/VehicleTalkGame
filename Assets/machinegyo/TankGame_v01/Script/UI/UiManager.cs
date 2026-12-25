// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class UiManager : MonoBehaviour
{
    public Image loadingImage;

    void Start()
    {
        HideLoadingUI();
    }

    void Update()
    {
        
    }

    public void ShowLoadingUI()
    {
        if (loadingImage != null)
        {
            Debug.Log("UI表示");
            loadingImage.enabled = true;
        }
    }

    public void HideLoadingUI()
    {
        if (loadingImage != null)
        {
            Debug.Log("UIOFF");
            loadingImage.enabled = false;
        }
    }
}

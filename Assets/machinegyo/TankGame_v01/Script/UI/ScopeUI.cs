// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.InputSystem;

public class ScopeUI : MonoBehaviour
{
    public GameObject scopeObject;      // ScopeUIのGameObject
    public Camera mainCamera;           // メインカメラ
    public float normalFov = 60f;       // 通常FOV
    public float scopeFov = 24f;        // スコープFOV（60÷2.5）
    public GameObject crosshair;        // 通常のレティクル

    private bool isScoping = false;

    public Transform normalCameraParent;   // 通常時のカメラ位置（今のtarget）
    public Transform scopeCameraPos;       // スコープ時のカメラ位置

    void Start()
    {
        scopeObject.SetActive(false);
    }

    void Update()
    {
        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            isScoping = !isScoping;
            SetScope(isScoping);
        }
    }

    private void SetScope(bool active)
    {
        scopeObject.SetActive(active);
        mainCamera.fieldOfView = active ? scopeFov : normalFov;

        if (crosshair != null)
        {
            crosshair.SetActive(!active);
        }

        TpsCamera.tpsCamera.SetScopeMode(active);
    }

    // 外部から、スコープを抜ける（操作車両の切り替え時など）
    public void ExitScope()
    {
        if (!isScoping) return;
        isScoping = false;
        SetScope(false);
    }
}

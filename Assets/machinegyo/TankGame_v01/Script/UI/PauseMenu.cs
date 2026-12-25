// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.InputSystem;

public class PauseMenu : MonoBehaviour
{
    public GameObject panel;    // 背景とボタンをまとめた子オブジェクト
    public InputAction pauseAction = new InputAction("Pause", InputActionType.Button, "<Keyboard>/escape");

    private bool isPaused = false;

    void OnEnable()
    {
        pauseAction.performed += OnPausePerformed;
        pauseAction.Enable();
    }

    void OnDisable()
    {
        pauseAction.performed -= OnPausePerformed;
        pauseAction.Disable();
    }

    void Start()
    {
        panel.SetActive(false);
    }

    private void OnPausePerformed(InputAction.CallbackContext context)
    {
        if (isPaused)
        {
            Resume();
        }
        else if (GameManager.instance != null && GameManager.instance.IsInGame)
        {
            Pause();
        }
    }

    public void Pause()
    {
        isPaused = true;
        panel.SetActive(true);
        Time.timeScale = 0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void Resume()
    {
        isPaused = false;
        panel.SetActive(false);
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public void Retry()
    {
        GameManager.instance.Retry();
    }

    public void BackToMissionSelect()
    {
        GameManager.instance.LoadMissionSelect();
    }
}

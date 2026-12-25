// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class BackOnEscape : MonoBehaviour
{
    [Header("Escが押されたときに呼ぶ処理（Inspectorで割り当て）")]
    public UnityEvent onBack;

    public InputAction backAction = new InputAction("Back", InputActionType.Button, "<Keyboard>/escape");

    void OnEnable()
    {
        backAction.performed += OnBackPerformed;
        backAction.Enable();
    }

    void OnDisable()
    {
        backAction.performed -= OnBackPerformed;
        backAction.Disable();
    }

    private void OnBackPerformed(InputAction.CallbackContext context)
    {
        onBack?.Invoke();
    }
}

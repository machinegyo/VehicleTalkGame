// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class DebugEventSystem : MonoBehaviour
{
    void Update()
    {
        //Debug.Log("EventSystem current: " + EventSystem.current);
        //Debug.Log("Mouse position: " + Mouse.current.position.ReadValue());

        //void Start()
        //{
        //    // Resultシーンに入った瞬間、強制的にロックを解除して表示する
        //    Unlock();
        //}

        //void Update()
        //{
        //    // 1フレーム遅れて上書きしてくる残党対策として、
        //    // カーソルがロックされている、または非表示なら強制的に解除し続ける
        //    if (Cursor.lockState != CursorLockMode.None || !Cursor.visible)
        //    {
        //        Unlock();
        //    }
        //}

        //void Unlock()
        //{
        //    Cursor.lockState = CursorLockMode.None;
        //    Cursor.visible = true;

        //    // エディタのフォーカスを強制的にリセットするUnityの裏技
        //    if (EventSystem.current != null)
        //    {
        //        EventSystem.current.SetSelectedGameObject(null);
        //    }
        //}
    }
}
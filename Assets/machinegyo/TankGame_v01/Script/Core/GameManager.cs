// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using System.Collections;

public class GameManager : MonoBehaviour
{
    public static GameManager instance;

    bool isInGame = false;
    public bool IsInGame => isInGame;   // 外部から読み取り専用で参照できるようにする

    // リザルトデータ
    public bool isVictory;
    public float clearTime;
    public int shotCount;
    public int hitCount;
    public int killCount;
    public float HitRate => shotCount > 0 ? (float)hitCount / shotCount * 100f : 0f;

    [Header("リザルト遷移演出")]
    public float resultDelay = 10.0f;      // 撃破/被撃破後、遷移まで待つ秒数
    public float fadeDuration = 3.0f;     // フェードアウトにかける秒数
    public CanvasGroup fadeCanvasGroup;    // 全画面黒画像のCanvasGroup(DontDestroyOnLoad配下)
    private Coroutine resultTransitionCoroutine;    // コルーチンの参照を保持しておき、次にミッションを開始するタイミングで、もし古い遷移がまだ残っていたらStopCoroutineで確実に止めてからリセットする

    [Header("入力")]
    public InputAction retryAction = new InputAction("Retry", InputActionType.Button, "<Keyboard>/F12");
    private string currentMissionName = "Game";    // 現在のミッション名を保持（リトライ用）
    public string CurrentMissionName => currentMissionName;    // リザルト用

    void Awake()
    {
        if (instance != null)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
    }
    void Update()
    {
        if (isInGame)
        {
            clearTime += Time.deltaTime;
        }
    }

    // リザルトデータをリセット
    private void ResetStats()
    {
        isVictory = false;
        clearTime = 0f;
        shotCount = 0;
        hitCount = 0;
        killCount = 0;
    }

    public void LoadTitle()
    {
        Time.timeScale = 1f;    // シーンを読み込む処理でリセット（Pause等からへの遷移を考慮）

        //Debug.Log("LoadTitle called from SceneTransitionButton");
        Debug.Log("GameManager.instance: " + GameManager.instance);
        SceneManager.LoadScene("Title");
    }

    public void LoadMissionSelect()
    {
        Time.timeScale = 1f;    // シーンを読み込む処理でリセット（Pause等からへの遷移を考慮）
        isInGame = false;    // ミッション選択に戻ったらゲーム中ではなくなる
        SceneManager.LoadScene("MissionSelect");
    }

    public void LoadBriefing()
    {
        SceneManager.LoadScene("Briefing");
    }

    public void LoadGame(string missionSceneName)
    {
        Time.timeScale = 1f;    // シーンを読み込む処理でリセット（Pause等からへの遷移を考慮）

        //// 前のミッションのリザルト遷移演出が残っていたら破棄する
        //if (resultTransitionCoroutine != null)
        //{
        //    StopCoroutine(resultTransitionCoroutine);
        //    resultTransitionCoroutine = null;
        //}

        // 進行中のリザルト遷移演出を、子コルーチン(FadeOutなど)も含めてすべて止める
        StopAllCoroutines();
        resultTransitionCoroutine = null;

        if (fadeCanvasGroup != null)
        {
            fadeCanvasGroup.alpha = 0f;
            fadeCanvasGroup.blocksRaycasts = false;
        }

        currentMissionName = missionSceneName;
        ResetStats();   // ミッション開始直前に必ずリセット
        SceneManager.LoadScene(missionSceneName, LoadSceneMode.Single);
        isInGame = true;
    }
    // 後方互換用（既存のGameシーンをそのまま使う場合はこちらも残せる）
    public void LoadGameDefault()
    {
        currentMissionName = "Game";
        ResetStats();   // ミッション開始直前に必ずリセット
        SceneManager.LoadScene("Game", LoadSceneMode.Single);
        isInGame = true;
    }

    public void LoadResult()
    {
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }

        SceneManager.LoadScene("Result");
        Debug.Log("LoadResult called");

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    public void Retry()
    {
        LoadGame(currentMissionName);
    }
    void OnEnable()
    {
        retryAction.performed += OnRetryPerformed;
        retryAction.Enable();

        ProjectileEvents.Triggered += OnTriggered;
        ProjectileEvents.Hit += OnHit;
    }

    void OnDisable()
    {
        retryAction.performed -= OnRetryPerformed;
        retryAction.Disable();

        ProjectileEvents.Triggered -= OnTriggered;
        ProjectileEvents.Hit -= OnHit;
    }

    // 統計は、プレイヤーが撃った弾だけ数える
    private void OnTriggered(int teamId, bool triggeredByPlayer)
    {
        if (triggeredByPlayer) shotCount++;
    }

    private void OnHit(int teamId, bool triggeredByPlayer)
    {
        if (triggeredByPlayer) hitCount++;
    }

    private void OnRetryPerformed(InputAction.CallbackContext context)
    {
        if (CanRetry()) Retry();
    }

    private bool CanRetry()
    {
        string scene = SceneManager.GetActiveScene().name;
        return scene == currentMissionName || scene == "Result";
    }

    public void Victory()
    {
        if (!isInGame) return;   // 勝敗が既に確定済みなら二重発火させない
        Debug.Log("勝利");

        isInGame = false;
        isVictory = true;
        resultTransitionCoroutine = StartCoroutine(TransitionToResult());
    }

    public void Defeat()
    {
        if (!isInGame) return;   // 勝敗が既に確定済みなら二重発火させない
        Debug.Log("敗北");

        isInGame = false;
        isVictory = false;
        resultTransitionCoroutine = StartCoroutine(TransitionToResult());
    }

    private IEnumerator TransitionToResult()
    {
        bool skipped = false;

        yield return StartCoroutine(WaitForDelayOrSkip(resultDelay, (result) => skipped = result));

        // クリックでスキップされていたら、フェードアウトも即座に終わらせる
        float actualFadeDuration = skipped ? 0f : fadeDuration;
        yield return StartCoroutine(FadeOut(actualFadeDuration));

        LoadResult();

        yield return null;

        yield return StartCoroutine(FadeIn(fadeDuration)); // フェードインは通常通りの速さで見せる

        // 次回の演出のためにフェードを元(透明)に戻しておく
        if (fadeCanvasGroup != null)
        {
            fadeCanvasGroup.alpha = 0f;
            fadeCanvasGroup.blocksRaycasts = false;
        }
    }

    // 指定秒数待つ。クリックされたら即座に抜け、スキップされたことをコールバックで通知
    private IEnumerator WaitForDelayOrSkip(float duration, System.Action<bool> onComplete)
    {
        float timer = 0f;
        while (timer < duration)
        {
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                onComplete(true); // スキップされた
                yield break;
            }
            timer += Time.deltaTime;
            yield return null;
        }
        onComplete(false); // 時間経過で正常終了
    }

    // 指定秒数かけてフェードアウト
    private IEnumerator FadeOut(float duration)
    {
        
        if (fadeCanvasGroup == null) yield break;
        
        fadeCanvasGroup.blocksRaycasts = true; // フェード中は下のUIへのクリックを防ぐ
        float timer = 0f;
        while (timer < duration)
        {
            timer += Time.deltaTime;
            fadeCanvasGroup.alpha = Mathf.Clamp01(timer / duration * timer / duration);    // フェードを強くするため二乗にしている
            yield return null;
        }
        fadeCanvasGroup.alpha = 1f;
    }

    private IEnumerator FadeIn(float duration)
    {
        if (fadeCanvasGroup == null) yield break;

        fadeCanvasGroup.blocksRaycasts = true;
        float timer = 0f;
        while (timer < duration)
        {
            timer += Time.deltaTime;
            fadeCanvasGroup.alpha = 1f - Mathf.Clamp01(timer / duration);
            yield return null;
        }
        fadeCanvasGroup.alpha = 0f;
        fadeCanvasGroup.blocksRaycasts = false;
    }
}

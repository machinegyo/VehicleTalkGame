// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// 簡易フィードバック表示(車両名: 台詞)。
// シーンに何も置かなくても、再生時に自動で生成され、ActorIdentity を持つ全車両に CrewReporter を付ける。
// 将来、乗員の役割別の台詞・音声・吹き出しに置き換えるときは、CrewReporter.Say の出口を差し替える。

public class CrewReportManager : MonoBehaviour
{
    public static CrewReportManager Instance { get; private set; }

    [Header("出力")]
    public bool logToConsole = true;
    public bool showOnScreen = true;
    [Tooltip("プレイヤーからこの距離より遠い車両は表示しない。0なら全車両")]
    public float maxDistance = 0f;

    [Header("画面表示")]
    public int maxLines = 10;
    public float lineLifetime = 9999f;
    public int fontSize = 16;

    private struct Line { public string vehicle; public bool ally; public string text; public float time; }
    private readonly List<Line> lines = new List<Line>();
    private ActorController player;
    private int playerTeamId = -1;
    private float nextScan = 0f;
    private GUIStyle style;

    private void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
    private void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;    // 追加ロードでは消さない
        lines.Clear();
        hasShot = false;
        player = null;
        playerTeamId = -1;
        nextScan = 0f;                               // 新しいシーンの車両を、すぐ拾い直す
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null) return;
        GameObject go = new GameObject("CrewReportManager");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<CrewReportManager>();
    }

    void Update()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 1f;

        player = null;
        foreach (ActorIdentity id in ActorIdentity.All)
        {
            if (id == null) continue;
            ActorController ac = id.GetComponent<ActorController>();
            if (ac == null) continue;
            if (ac.Control == ActorController.ControlMode.Player) { player = ac; playerTeamId = ac.TeamId; }
            if (id.GetComponent<CrewReporter>() == null) id.gameObject.AddComponent<CrewReporter>();
        }
    }

    public void Report(ActorController who, string text)
    {
        if (who == null) return;
        if (maxDistance > 0f && player != null && who != player
            && Vector3.Distance(player.transform.position, who.transform.position) > maxDistance) return;

        bool ally = who.TeamId == playerTeamId;    // プレイヤーと同じチームなら味方(青)、それ以外は赤
        string vname = who.name;

        if (logToConsole)
        {
            Debug.Log($"<color={(ally ? "#5aa0ff" : "#ff5050")}>{vname}</color>: {text}", who);
        }
        lines.Add(new Line { vehicle = vname, ally = ally, text = text, time = Time.unscaledTime });
        if (lines.Count > maxLines * 3) lines.RemoveRange(0, lines.Count - maxLines * 3);
    }

    void OnGUI()
    {
        if (!showOnScreen) return;
        if (style == null) style = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = false };
        style.fontSize = fontSize;
        style.alignment = TextAnchor.MiddleLeft;    // 行の中で、上下中央に描く
        DrawCrewLines();
        DrawShot();
    }

    // ---- 射撃結果(貫通・跳弾)の簡易表示。乗員報告の、さらに下(画面左下の最下部)に出す ----
    [Header("射撃結果")]
    public float shotLifetime = 9999f;    // 次の射撃までの間、この秒数だけ表示する

    private struct Shot { public bool penetrated; public float penetrationMm, armorMm, effectiveMm, angleDeg, distance, time; }
    private Shot shot;
    private bool hasShot = false;

    public static void ReportShot(bool penetrated, float penetrationMm, float armorMm, float effectiveMm, float angleDeg, float distance)
    {
        if (Instance == null) return;
        Instance.shot = new Shot
        {
            penetrated = penetrated,
            penetrationMm = penetrationMm,
            armorMm = armorMm,
            effectiveMm = effectiveMm,
            angleDeg = angleDeg,
            distance = distance,
            time = Time.unscaledTime
        };
        Instance.hasShot = true;
    }

    private void DrawShot()
    {
        if (!hasShot || Time.unscaledTime - shot.time > shotLifetime) return;

        string col = shot.penetrated ? "#40e060" : "#ff5050";
        string[] rows =
        {
            $"<color={col}><b>{(shot.penetrated ? "貫通" : "跳弾")}</b></color>",
            $"    <color=white>貫徹力: {shot.penetrationMm:F1} mm</color>",
            $"    <color=white>装甲厚: {shot.armorMm:F1} mm (実効 {shot.effectiveMm:F1} mm)</color>",
            $"    <color=white>入射角: {shot.angleDeg:F1}°</color>",
            $"    <color=white>射距離: {shot.distance:F1} m</color>",
        };

        float lineH = LineHeight();    // 元: fontSize + 6f
        float width = 0f;
        foreach (string r in rows) width = Mathf.Max(width, style.CalcSize(new GUIContent(r)).x);

        float x = 16f;
        float y = Mathf.Round(Screen.height - 10f - rows.Length * lineH);    // 乗員報告(下端が Screen.height - 140)より下
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(new Rect(x - 4f, y, width + 8f, rows.Length * lineH), Texture2D.whiteTexture);
        GUI.color = old;
        for (int i = 0; i < rows.Length; i++)
        {
            GUI.Label(new Rect(x, y + i * lineH, width + 8f, lineH), rows[i], style);
        }
    }

    private void DrawCrewLines()
    {
        if (lines.Count == 0) return;

        float now = Time.unscaledTime;
        float lineH = LineHeight();
        int shown = 0;
        for (int i = lines.Count - 1; i >= 0 && shown < maxLines; i--)
        {
            if (now - lines[i].time > lineLifetime) break;
            shown++;
        }
        if (shown == 0) return;

        float x = 16f;
        float y = Mathf.Round(Screen.height - 10f - ShotPanelHeight() - 10f - shown * lineH);
        int start = lines.Count - shown;
        for (int i = start; i < lines.Count; i++)
        {
            Line l = lines[i];
            string rich = $"<color={(l.ally ? "#5aa0ff" : "#ff5050")}>{l.vehicle}</color>: <color=white>{l.text}</color>";
            Vector2 size = style.CalcSize(new GUIContent(rich));
            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(x - 4f, y, size.x + 8f, lineH), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(new Rect(x, y, size.x + 8f, lineH), rich, style);
            y += lineH;
        }
    }

    // 日本語のフォールバックフォントは、行の高さがエディタと違うことがある。実測して使う
    private float LineHeight()
    {
        return Mathf.Ceil(Mathf.Max(fontSize + 6f, style.CalcSize(new GUIContent("貫通Ag|")).y + 2f));
    }

    // 画面の最下部に、射撃結果パネル(5行)の分を空けておく
    private float ShotPanelHeight() { return 5f * LineHeight(); }
}

public class CrewReporter : MonoBehaviour
{
    private ActorController actor;
    private VisionSensor cmdSensor;    // 車長用(車両本体に付いているもの)
    private VisionSensor gunSensor;    // 砲手用(子にあるもの)
    private TargetMemory mem;

    private bool init = false;
    private bool pReload, pCmd, pGun, pLock;
    private ActorController.AIState pState;
    private string pMode;
    private readonly Dictionary<string, float> lastSaid = new Dictionary<string, float>();
    private const float Debounce = 1f;    // 同じ種類の報告を、この秒数以内に繰り返さない(境界でのちらつき対策)

    void Start()
    {
        actor = GetComponent<ActorController>();
        cmdSensor = GetComponent<VisionSensor>();
        foreach (VisionSensor s in GetComponentsInChildren<VisionSensor>())
        {
            if (s != cmdSensor) { gunSensor = s; break; }
        }
        mem = GetComponent<TargetMemory>();
    }

    void Update()
    {
        if (actor == null || actor.IsDead) return;

        var launcher = actor.GetLauncher();
        bool reload = launcher != null && launcher.IsReloading();
        bool cmd = cmdSensor != null && cmdSensor.canSee;
        bool gun = gunSensor != null && gunSensor.canSee;
        bool gLock = actor.IsGunnerLocked;
        var state = actor.state;
        string mode = CurrentMode();

        if (!init)
        {
            pReload = reload; pCmd = cmd; pGun = gun; pLock = gLock; pState = state; pMode = mode;
            init = true;
            return;
        }

        // 発砲・装填
        if (reload != pReload) Say("reload", reload ? "発砲" : "装填完了");

        // 発見・見失い(センサー別)
        if (cmd != pCmd) Say("cmd", cmd ? "敵車両発見(車長センサー)" + TargetSuffix() : "敵車両を見失った(車長センサー)");
        if (gun != pGun) Say("gun", gun ? "目標視認(砲手センサー)" : "目標視界から消えた(砲手センサー)");
        if (gLock != pLock && gLock) Say("lock", "砲手 目標捕捉(射撃可能)");

        // 状態の変化
        if (state != pState)
        {
            string t = StateText(pState, state);
            if (t != null) Say("state", t);
        }

        // 操縦の変化
        if (mode != pMode && mode != null) Say("mode_" + mode, ModeText(mode));

        pReload = reload; pCmd = cmd; pGun = gun; pLock = gLock; pState = state; pMode = mode;
    }

    void OnDestroy()
    {
        // シーン終了ではなく、撃破で消えるときだけ
        if (actor != null && actor.IsDead && CrewReportManager.Instance != null)
            CrewReportManager.Instance.Report(actor, "撃破された");
    }

    private void Say(string key, string text)
    {
        if (CrewReportManager.Instance == null) return;
        if (lastSaid.TryGetValue(key, out float t) && Time.time - t < Debounce) return;
        lastSaid[key] = Time.time;
        CrewReportManager.Instance.Report(actor, text);
    }

    private string TargetSuffix()
    {
        return (cmdSensor != null && cmdSensor.Target != null) ? $" [{cmdSensor.Target.root.name}]" : "";
    }

    private static string StateText(ActorController.AIState from, ActorController.AIState to)
    {
        switch (to)
        {
            case ActorController.AIState.Alert:
                return from == ActorController.AIState.Idle ? "被弾 射手不明 警戒態勢へ" : "警戒態勢へ";
            case ActorController.AIState.Engage:
                return from == ActorController.AIState.Search ? "再発見 交戦に復帰" : "交戦開始";
            case ActorController.AIState.Search:
                return "目標を見失い 捜索に移行";
            case ActorController.AIState.Idle:
                return from == ActorController.AIState.Search ? "捜索終了 平時に戻る" : "警戒解除 平時に戻る";
        }
        return null;
    }

    // 操縦状態を1つの文字列で表す。交戦中の特別な動き(phase)を優先し、なければ停止射撃・追撃・接近
    private string CurrentMode()
    {
        var p = actor.Phase;
        if (p != ActorController.EngagePhase.Hold) return p.ToString();

        if (actor.state != ActorController.AIState.Engage) return null;
        if (actor.IsHolding) return NeedsHullTurn() ? "Turn" : "Stop";
        return actor.engageStyle == ActorController.EngageStyle.Chase ? "Chase" : "Approach";
    }

    // 停止射撃中に、最後に見た位置が車体の向きの許容角度から外れているか(ActorController.HullFacingInput と同じ判定)
    private bool NeedsHullTurn()
    {
        if (mem == null || !mem.HasMemory) return false;
        Vector3 to = mem.LastKnownCenter - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1f) return false;
        Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        return Mathf.Abs(Vector3.SignedAngle(fwd, to, Vector3.up)) > actor.hullFacingTolerance;
    }

    private static string ModeText(string mode)
    {
        switch (mode)
        {
            case "Stop": return "停止 射撃態勢";
            case "Turn": return "敵方向へ車体旋回";
            case "Chase": return "敵を追う";
            case "Approach": return "敵へ接近";
            case "Relocate": return "射撃後 位置を変える";
            case "Retreat": return "射撃後 遮蔽へ退避";
            case "Cover": return "遮蔽で待機 再装填";
            case "Advance": return "再進出";
            case "Evade": return "被弾 位置を変える";
            case "Reaim": return "砲が届かない 撃てる位置へ移動";
            case "Rout": return "撃てない 敗走";
        }
        return mode;
    }
}

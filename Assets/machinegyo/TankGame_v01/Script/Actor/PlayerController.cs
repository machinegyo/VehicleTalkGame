// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
    public static PlayerController Current { get; private set; }

    public UnityEngine.InputSystem.PlayerInput playerInput;
    public ActorController possessed;    // 今、操作している車両
    public bool autoSwitchOnDeath = true;    // 撃破されたら、最も近い味方へ自動で移る

    private InputAction move, fire, brake;
    private float searchTimer = 0f;

    void Awake()
    {
        Current = this;
        if (playerInput == null) playerInput = GetComponent<UnityEngine.InputSystem.PlayerInput>();
    }

    void OnDestroy()
    {
        if (Current == this) Current = null;
    }

    void OnEnable()
    {
        playerInput.actions.FindActionMap("Player").Enable();
        move = playerInput.actions["Move"];
        fire = playerInput.actions["Fire"];
        brake = playerInput.actions["Brake"];
    }

    void OnDisable()
    {
        playerInput.actions.FindActionMap("Player").Disable();
    }

    void Update()
    {
        if (possessed == null || possessed.Control != ActorController.ControlMode.Player)
        {
            possessed = null;
            searchTimer -= Time.unscaledDeltaTime;
            if (searchTimer <= 0f)
            {
                searchTimer = 0.5f;
                FindPlayerUnit();
            }
            return;
        }

        possessed.SetPlayerInput(move.ReadValue<Vector2>(), fire.IsPressed(), brake.IsPressed());

        // 【仮】動作確認用。Tabで、同じチームの次の車両へ乗り換える
        if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame)
        {
            PossessNextAlly();
        }
    }

    private void FindPlayerUnit()
    {
        foreach (ActorController t in FindObjectsByType<ActorController>(FindObjectsSortMode.None))
        {
            if (t.Control == ActorController.ControlMode.Player && !t.IsDead)
            {
                possessed = t;
                return;
            }
        }
    }

    // 指定チームの、生存中の車両
    private List<ActorController> GetAliveAllies(int teamId)
    {
        var list = new List<ActorController>();
        foreach (ActorIdentity v in ActorIdentity.All)
        {
            if (v == null || v.teamId != teamId) continue;
            ActorController t = v.GetComponent<ActorController>();
            if (t != null && !t.IsDead) list.Add(t);
        }
        return list;
    }

    // 操作する車両を切り替える。force=trueなら、スコープ中でも切り替える（撃破時用）
    public void Possess(ActorController next, bool force = false)
    {
        if (next == null || next == possessed) return;

        bool scoping = TpsCamera.tpsCamera != null && TpsCamera.tpsCamera.isScoping;
        if (scoping)
        {
            if (!force) return;
            ScopeUI scope = FindFirstObjectByType<ScopeUI>();
            if (scope != null) scope.ExitScope();    // 車両のscopeTargetを差し替える前に、スコープを抜ける
        }

        if (possessed != null && !possessed.IsDead) possessed.SetControl(ActorController.ControlMode.AI);
        next.SetControl(ActorController.ControlMode.Player);
        possessed = next;

        if (TpsCamera.tpsCamera != null)
        {
            TpsCamera.tpsCamera.SetFollowTarget(next.transform, next.scopeAnchor);
        }
    }

    private void PossessNextAlly()
    {
        ActorIdentity me = possessed.GetComponent<ActorIdentity>();
        if (me == null) return;

        List<ActorController> allies = GetAliveAllies(me.teamId);
        if (allies.Count < 2) return;

        int i = allies.IndexOf(possessed);
        Possess(allies[(i + 1) % allies.Count]);
    }

    // 操作中の車両が撃破されたときに呼ばれる。移れたらtrue、移れなければfalse（敗北）
    public bool TrySwitchOnDeath(ActorController dead)
    {
        if (!autoSwitchOnDeath || dead != possessed) return false;

        ActorIdentity me = dead.GetComponent<ActorIdentity>();
        if (me == null) return false;

        ActorController best = null;
        float bestDist = float.MaxValue;
        foreach (ActorController t in GetAliveAllies(me.teamId))
        {
            if (t == dead) continue;
            float d = (t.transform.position - dead.transform.position).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = t; }
        }
        if (best == null) return false;

        Possess(best, true);
        return true;
    }
}

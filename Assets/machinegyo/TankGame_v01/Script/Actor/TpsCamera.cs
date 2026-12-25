// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// 球面座標系TPSカメラ
public class TpsCamera : MonoBehaviour
{
    public static TpsCamera tpsCamera;
    public Transform target;    // 基準となるオブジェクト
    public Vector3 centerPosOffset = new Vector3(0.0f, 5.0f, 0.0f); // 基準となるオブジェクトから回転中心までのオフセット
    public float distance = 1.0f;  // 中心からの距離
    public float spinSpeed = 10.0f;  // 回転速度

    Vector3 nowPos;
    Vector3 pos = Vector3.zero;
    public Vector2 mouse = Vector2.zero;
    Vector3 lastPos;

    public bool isScoping = false;
    private Transform normalTarget;    // スコープへの切り替え用
    public Transform scopeTarget;    // スコープ時のtarget

    private void Awake()
    {
        tpsCamera = this;
    }

    // Start is called before the first frame update
    void Start()
    {
        // 初期位置の取得
        nowPos = transform.position;

        // ゲームプレイ中(ミッションシーン内)のときだけカーソルをロック
        if (GameManager.instance != null && GameManager.instance.IsInGame)
        {

            Cursor.visible = false;    // マウスカーソルを削除する
            Cursor.lockState = CursorLockMode.Locked;    // マウスカーソルを画面内にロックする
        }
        else
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            return;
        }

        // スコープへの切り替え用
        nowPos = transform.position;
        normalTarget = target;
    }

    // Update is called once per frame
    void LateUpdate()
    {
        if (!isActiveAndEnabled)
        {
            return;
        }

        if (isScoping && scopeTarget != null)
        {
            // 砲身の付け根に固定して砲身の向きに追従
            transform.position = scopeTarget.position;
            transform.rotation = scopeTarget.rotation;
            return;
        }

        // マウスの移動の取得
        mouse += new Vector2(Mouse.current.delta.x.ReadValue(), Mouse.current.delta.y.ReadValue()) * Time.deltaTime * spinSpeed;

        mouse.y = Mathf.Clamp(mouse.y, -0.3f + 0.5f, 0.3f + 0.5f);

        // 球面座標系変換
        pos.x = distance * Mathf.Sin(mouse.y * Mathf.PI) * Mathf.Cos(mouse.x * Mathf.PI);
        pos.y = -distance * Mathf.Cos(mouse.y * Mathf.PI);
        pos.z = -distance * Mathf.Sin(mouse.y * Mathf.PI) * Mathf.Sin(mouse.x * Mathf.PI);

        pos *= nowPos.z;

        pos.y += nowPos.y;

        // 目標が存在しない場合の座標
        if (target == null)
        {
            if (nowPos != Vector3.zero)
            {
                transform.position = pos + lastPos + centerPosOffset;
                transform.LookAt(lastPos + centerPosOffset);
            }
        }
        else
        {
            transform.position = pos + target.position + centerPosOffset;
            transform.LookAt(target.position + centerPosOffset);
            lastPos = target.position;
        }
    }

    // 視点の先にあるオブジェクトとの衝突位置を取得
    public Vector3 GetLookAtPos(float sphereCastRadius, float maxDistance)
    {
        Vector3 collisionPoint = Vector3.zero;

        RaycastHit[] hits = Physics.SphereCastAll(transform.position, sphereCastRadius, transform.forward, maxDistance);

        // 距離が近い順にソート
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (var hit in hits)
        {
            // 自分自身のヒットはスキップして次の候補を見る
            ActorController hitActor = hit.collider.GetComponentInParent<ActorController>();
            if (hitActor != null && hitActor.Control == ActorController.ControlMode.Player)
            {
                continue;
            }
            collisionPoint = hit.point;
            return collisionPoint;
        }

        // 衝突点が得られなかった場合、maxDistance分離れた座標を返す。
        collisionPoint = transform.position + transform.forward * maxDistance;
        return collisionPoint;
    }


    // スコープの注視点を切り替える
    public void SetScopeMode(bool active)
    {
        isScoping = active;
        if (active && scopeTarget != null)
        {
            isScoping = active;
            transform.position = scopeTarget.position;
            transform.rotation = scopeTarget.rotation;
        }
        else
        {
            // スコープを抜ける直前に見ていた向きへ、TPSの軌道角(mouse.x/y)を同期する
            if (scopeTarget != null)
            {
                SyncOrbitToDirection(scopeTarget.forward);
            }
            isScoping = active;
            target = normalTarget;
        }
    }

    // スコープを抜ける瞬間に、TPS側の軌道角を今の向きに合わせて逆算する
    // 指定した向き(viewForward)を見ている状態になるよう、mouse.x/yを逆算する
    private void SyncOrbitToDirection(Vector3 viewForward)
    {
        // カメラは常にtargetを注視するため、カメラ位置の方向は視線の逆向きになる
        //Vector3 offsetDir = -viewForward.normalized;
        Vector3 offsetDir = viewForward.normalized;

        float clampedY = Mathf.Clamp(-offsetDir.y, -1f, 1f);
        mouse.y = Mathf.Acos(clampedY) / Mathf.PI;
        mouse.y = Mathf.Clamp(mouse.y, -0.3f + 0.5f, 0.3f + 0.5f);

        float sinY = Mathf.Sqrt(Mathf.Max(0f, 1f - clampedY * clampedY));
        if (sinY > 0.0001f)
        {
            mouse.x = Mathf.Atan2(-offsetDir.z, offsetDir.x) / Mathf.PI;
        }
    }

    // 追従する車両を切り替える
    public void SetFollowTarget(Transform newTarget, Transform newScopeTarget)
    {
        target = newTarget;
        normalTarget = newTarget;
        if (newScopeTarget != null) scopeTarget = newScopeTarget;
    }

}

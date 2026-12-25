// [ゲーム開発 / Unity] 乗員の会話を重視したビークルゲームプロジェクト
// Copyright machinegyo

using UnityEngine;

public class TerrainAligner : MonoBehaviour
{
    public float halfLength = 2.5f;
    public float halfWidth = 1.5f;
    public float castStartHeight = 3.0f;
    public float castMaxDist = 8.0f;
    public float castRadius = 0.2f;
    public float alignSpeed = 5.0f;

    private Rigidbody _rb;

    void Start() => _rb = GetComponent<Rigidbody>();

    public Quaternion GetAlignedRotation(Quaternion baseTurn)
    {
        Vector3 fl = GetHighestPoint(transform.forward * halfLength - transform.right * halfWidth);
        Vector3 fr = GetHighestPoint(transform.forward * halfLength + transform.right * halfWidth);
        Vector3 bl = GetHighestPoint(-transform.forward * halfLength - transform.right * halfWidth);
        Vector3 br = GetHighestPoint(-transform.forward * halfLength + transform.right * halfWidth);

        Vector3 n0 = GetTriangleNormal(fl, fr, bl);
        Vector3 n1 = GetTriangleNormal(fr, br, bl);
        Vector3 avgNormal = ((n0 + n1) * 0.5f).normalized;

        Vector3 projFwd = Vector3.ProjectOnPlane(
            baseTurn * Vector3.forward, avgNormal).normalized;

        Quaternion aligned = Quaternion.LookRotation(projFwd, avgNormal);
        return Quaternion.Slerp(_rb.rotation, aligned, alignSpeed * Time.deltaTime);
    }

    private Vector3 GetHighestPoint(Vector3 localOffset)
    {
        Vector3 origin = transform.position + localOffset + Vector3.up * castStartHeight;
        RaycastHit[] hits = Physics.SphereCastAll(origin, castRadius, Vector3.down, castMaxDist);

        float highestY = float.MinValue;
        Vector3 result = origin - Vector3.up * castStartHeight;

        foreach (RaycastHit h in hits)
        {
            if (h.collider.gameObject == gameObject) continue;
            if (h.point.y > highestY) { highestY = h.point.y; result = h.point; }
        }
        return result;
    }

    private static Vector3 GetTriangleNormal(Vector3 a, Vector3 b, Vector3 c)
    {
        return Vector3.Cross(b - a, c - a).normalized;
    }
}

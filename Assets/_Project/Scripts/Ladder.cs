using UnityEngine;

public struct LadderRail
{
    public Vector3 outward;
    public Vector3 bottom;
    public Vector3 top;
    public float halfWidth;
    public float thickness;
}

[RequireComponent(typeof(Collider))]
public class Ladder : MonoBehaviour
{
    const string GrabName = "LadderGrab";

    [Tooltip("Локальное направление вверх по лестнице.")]
    [SerializeField] Vector3 localUp = Vector3.up;

    [Tooltip("Лицо, если игрок стоит ровно в центре. Обычно берётся та сторона, с которой подошли.")]
    [SerializeField] Vector3 localFace = Vector3.forward;

    public Vector3 ClimbUp => transform.TransformDirection(localUp).normalized;
    public Vector3 AttachDirection => transform.TransformDirection(localFace).normalized;
    public Vector3 ClimbRight => Vector3.Cross(ClimbUp, AttachDirection).normalized;

    void Reset()
    {
        var col = GetComponent<Collider>();
        if (col != null)
            col.isTrigger = false;
    }

    void Awake()
    {
        EnsureGrabVolume();
    }

    // Сторона, на которой стоит человек. preferred — уже выбранная сторона, чтобы не перескакивать.
    public bool TryGetRail(Vector3 approach, Vector3 preferred, out LadderRail rail)
    {
        rail = default;
        var box = GetComponent<BoxCollider>();
        if (box == null)
            return TryBounds(approach, preferred, out rail);

        Vector3 center = transform.TransformPoint(box.center);
        Vector3 up = ClimbUp;
        Vector3 outward = preferred.sqrMagnitude > 0.5f
            ? preferred.normalized
            : OutwardFrom(approach, center, box.center, up);
        if (outward.sqrMagnitude < 0.0001f)
            return false;

        float upExtent = Support(box, up);
        float outExtent = Support(box, outward);
        Vector3 side = Vector3.Cross(up, outward);
        if (side.sqrMagnitude < 0.0001f)
            return false;
        side.Normalize();

        Vector3 face = center + outward * outExtent;
        rail.outward = outward;
        rail.bottom = face - up * upExtent;
        rail.top = face + up * upExtent;
        rail.halfWidth = Support(box, side);
        rail.thickness = Support(box, outward) * 2f;
        return true;
    }

    void EnsureGrabVolume()
    {
        var box = GetComponent<BoxCollider>();
        if (box == null)
            return;

        // Сам куб твёрдый: на него можно встать, сквозь него не провалиться.
        box.isTrigger = false;

        Transform child = transform.Find(GrabName);
        GameObject go;
        if (child == null)
        {
            go = new GameObject(GrabName);
            go.transform.SetParent(transform, false);
            go.layer = gameObject.layer;
        }
        else
        {
            go = child.gameObject;
        }

        var grab = go.GetComponent<BoxCollider>();
        if (grab == null)
            grab = go.AddComponent<BoxCollider>();
        grab.isTrigger = true;

        Vector3 up = localUp.sqrMagnitude > 0.0001f ? localUp.normalized : Vector3.up;
        Vector3 upAbs = Abs(up);
        // С какой стороны ни подойти, впереди куба есть зона хвата.
        Vector3 around = Vector3.one - upAbs;
        const float front = 0.4f;
        const float above = 0.5f;
        grab.size = box.size + around * (front * 2f) + upAbs * above;
        grab.center = box.center + up * (above * 0.5f);
    }

    Vector3 OutwardFrom(Vector3 approach, Vector3 worldCenter, Vector3 localCenter, Vector3 up)
    {
        Vector3 local = transform.InverseTransformPoint(approach) - localCenter;
        Vector3 localUpDir = transform.InverseTransformDirection(up);
        if (localUpDir.sqrMagnitude > 0.0001f)
            local -= localUpDir.normalized * Vector3.Dot(local, localUpDir.normalized);

        float ax = Mathf.Abs(local.x);
        float ay = Mathf.Abs(local.y);
        float az = Mathf.Abs(local.z);
        Vector3 normal;
        if (ax >= ay && ax >= az && ax > 0.0001f)
            normal = new Vector3(Mathf.Sign(local.x), 0f, 0f);
        else if (az >= ay && az > 0.0001f)
            normal = new Vector3(0f, 0f, Mathf.Sign(local.z));
        else if (ay > 0.0001f)
            normal = new Vector3(0f, Mathf.Sign(local.y), 0f);
        else
            normal = localFace.sqrMagnitude > 0.0001f ? -localFace.normalized : Vector3.back;

        Vector3 world = transform.TransformDirection(normal);
        world -= up * Vector3.Dot(world, up);
        if (world.sqrMagnitude < 0.0001f)
            world = Vector3.ProjectOnPlane(approach - worldCenter, up);
        return world.sqrMagnitude > 0.0001f ? world.normalized : Vector3.zero;
    }

    bool TryBounds(Vector3 approach, Vector3 preferred, out LadderRail rail)
    {
        rail = default;
        var col = GetComponent<Collider>();
        if (col == null)
            return false;

        Bounds bounds = col.bounds;
        Vector3 up = ClimbUp;
        Vector3 outward = preferred.sqrMagnitude > 0.5f ? preferred.normalized : Vector3.ProjectOnPlane(approach - bounds.center, up);
        if (outward.sqrMagnitude < 0.0001f)
            outward = -AttachDirection;
        outward.Normalize();

        float upExtent = Mathf.Abs(Vector3.Dot(bounds.extents, up));
        float outExtent = Mathf.Abs(Vector3.Dot(bounds.extents, outward));
        Vector3 side = Vector3.Cross(up, outward).normalized;
        Vector3 face = bounds.center + outward * outExtent;
        rail.outward = outward;
        rail.bottom = face - up * upExtent;
        rail.top = face + up * upExtent;
        rail.halfWidth = Mathf.Abs(Vector3.Dot(bounds.extents, side));
        rail.thickness = outExtent * 2f;
        return true;
    }

    static float Support(BoxCollider box, Vector3 worldDir)
    {
        if (worldDir.sqrMagnitude < 0.0001f)
            return 0f;

        worldDir.Normalize();
        Transform t = box.transform;
        Vector3 hx = t.right * (box.size.x * 0.5f * Mathf.Abs(t.lossyScale.x));
        Vector3 hy = t.up * (box.size.y * 0.5f * Mathf.Abs(t.lossyScale.y));
        Vector3 hz = t.forward * (box.size.z * 0.5f * Mathf.Abs(t.lossyScale.z));
        return Mathf.Abs(Vector3.Dot(worldDir, hx))
            + Mathf.Abs(Vector3.Dot(worldDir, hy))
            + Mathf.Abs(Vector3.Dot(worldDir, hz));
    }

    static Vector3 Abs(Vector3 value)
    {
        return new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
    }

    void OnDrawGizmosSelected()
    {
        if (!TryGetRail(transform.position - AttachDirection, Vector3.zero, out LadderRail rail))
            return;

        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(rail.bottom, rail.top);
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine((rail.bottom + rail.top) * 0.5f, (rail.bottom + rail.top) * 0.5f + rail.outward);
    }
}

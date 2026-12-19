using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class GrabbableObject : MonoBehaviour
{
    [SerializeField] Rigidbody body;

    [Header("Вес")]
    [Tooltip("Масса, кг. Пишется в Rigidbody. Тяжесть при захвате не отключается.")]
    [SerializeField] float mass = 8f;
    [Tooltip("Линейное сопротивление после отпускания.")]
    [SerializeField] float drag = 0.4f;
    [Tooltip("Сопротивление вращению. Ниже — ящик заметнее крутится об стену.")]
    [SerializeField] float angularDrag = 1.5f;

    const int MaxGrips = 2;
    readonly ConfigurableJoint[] _joints = new ConfigurableJoint[MaxGrips];
    readonly Vector3[] _locals = new Vector3[MaxGrips];
    readonly Rigidbody[] _gripAnchors = new Rigidbody[MaxGrips];
    int _grips;
    Quaternion _steadyLocal;
    bool _steady;

    public bool IsHeld => _grips > 0;
    public Rigidbody Body => body;
    public Vector3 Position => body != null ? body.worldCenterOfMass : transform.position;
    public Vector3 Velocity => body != null ? body.linearVelocity : Vector3.zero;

    public bool TryGetGrip(Rigidbody anchor, out Vector3 world)
    {
        world = default;
        if (body == null)
            return false;

        for (int i = 0; i < _grips; i++)
        {
            if (_gripAnchors[i] != anchor)
                continue;

            world = body.transform.TransformPoint(_locals[i]);
            return true;
        }

        return false;
    }

    void Awake()
    {
        if (body == null)
            body = GetComponent<Rigidbody>();

        ApplyBody();
    }

    void OnValidate()
    {
        if (body == null)
            body = GetComponent<Rigidbody>();

        ApplyBody();
    }

    public bool Grab(Rigidbody anchor, Vector3 worldPoint, float spring, float handForce)
    {
        if (body == null || anchor == null || _grips >= MaxGrips)
            return false;

        ApplyBody();
        body.isKinematic = false;
        body.useGravity = true;
        body.WakeUp();

        Vector3 local = body.transform.InverseTransformPoint(worldPoint);
        float mass = Mathf.Max(body.mass, 0.1f);
        // Одно гашение на любую массу: чуть выше критического, чтобы не звенело.
        float damper = 1.3f * 2f * Mathf.Sqrt(spring * mass);

        var joint = gameObject.AddComponent<ConfigurableJoint>();
        joint.autoConfigureConnectedAnchor = false;
        joint.anchor = local;
        joint.connectedBody = anchor;
        joint.connectedAnchor = Vector3.zero;
        joint.xMotion = ConfigurableJointMotion.Free;
        joint.yMotion = ConfigurableJointMotion.Free;
        joint.zMotion = ConfigurableJointMotion.Free;
        joint.angularXMotion = ConfigurableJointMotion.Free;
        joint.angularYMotion = ConfigurableJointMotion.Free;
        joint.angularZMotion = ConfigurableJointMotion.Free;
        joint.enableCollision = false;

        var drive = new JointDrive
        {
            positionSpring = spring,
            positionDamper = damper,
            maximumForce = handForce
        };
        joint.xDrive = drive;
        joint.yDrive = drive;
        joint.zDrive = drive;

        _joints[_grips] = joint;
        _locals[_grips] = local;
        _gripAnchors[_grips] = anchor;
        _grips++;
        return true;
    }

    public void SetGripForce(Rigidbody anchor, float force)
    {
        for (int i = 0; i < _grips; i++)
        {
            if (_gripAnchors[i] != anchor || _joints[i] == null)
                continue;

            JointDrive drive = _joints[i].xDrive;
            drive.maximumForce = force;
            _joints[i].xDrive = drive;
            _joints[i].yDrive = drive;
            _joints[i].zDrive = drive;
            return;
        }
    }

    public void Release(Rigidbody anchor)
    {
        for (int i = 0; i < _grips; i++)
        {
            if (_gripAnchors[i] != anchor)
                continue;

            if (_joints[i] != null)
                Destroy(_joints[i]);

            for (int j = i + 1; j < _grips; j++)
            {
                _joints[j - 1] = _joints[j];
                _locals[j - 1] = _locals[j];
                _gripAnchors[j - 1] = _gripAnchors[j];
            }

            _grips--;
            _joints[_grips] = null;
            _gripAnchors[_grips] = null;
            break;
        }

        if (_grips < 2)
            EndSteady();

        if (body != null)
            body.WakeUp();
    }

    public void Release()
    {
        for (int i = 0; i < _grips; i++)
        {
            if (_joints[i] != null)
                Destroy(_joints[i]);

            _joints[i] = null;
            _gripAnchors[i] = null;
        }

        _grips = 0;
        EndSteady();
        if (body != null)
            body.WakeUp();
    }

    public void BeginSteady(Quaternion cameraRotation)
    {
        if (body == null)
            return;

        // Две руки держат взятый наклон относительно камеры, коробка не качается.
        _steadyLocal = Quaternion.Inverse(cameraRotation) * body.rotation;
        _steady = true;
        body.angularDamping = 8f;
    }

    public void EndSteady()
    {
        _steady = false;
        if (body != null)
            body.angularDamping = Mathf.Max(0f, angularDrag);
    }

    public void Steady(Quaternion cameraRotation)
    {
        if (!_steady || body == null || _grips < 2)
            return;

        Quaternion target = cameraRotation * _steadyLocal;
        Quaternion delta = target * Quaternion.Inverse(body.rotation);
        delta.ToAngleAxis(out float angle, out Vector3 axis);
        if (angle > 180f)
            angle -= 360f;
        if (axis.sqrMagnitude < 0.0001f)
            return;

        float rad = angle * Mathf.Deg2Rad;
        Vector3 torque = axis.normalized * (rad * 28f) - body.angularVelocity * 10f;
        body.AddTorque(torque, ForceMode.Acceleration);
    }

    void ApplyBody()
    {
        if (body == null)
            return;

        body.mass = Mathf.Max(0.1f, mass);
        body.linearDamping = Mathf.Max(0f, drag);
        body.angularDamping = Mathf.Max(0f, angularDrag);
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }
}

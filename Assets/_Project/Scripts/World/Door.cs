using UnityEngine;

public class Door : MonoBehaviour
{
    [SerializeField] float doorMass = 12f;
    [SerializeField] float openAngle = 95f;
    [SerializeField] float openSpeed = 45f;
    [SerializeField] float mouseTorque = 0.22f;
    [SerializeField] float angularDamping = 1.1f;
    [SerializeField] float swingSign = 1f;

    Rigidbody _body;
    HingeJoint _drive;
    float _pendingTorque;
    float _target;
    bool _driven;

    public void Toggle()
    {
        _driven = true;
        _pendingTorque = 0f;
        _target = Mathf.Abs(Angle()) < 12f ? Limit() : 0f;
    }

    public void Drag(float mouseY, Vector3 playerPosition)
    {
        if (_body == null)
            return;

        _driven = false;
        Transform space = transform.parent != null ? transform.parent : transform;
        float onOpenSide = Vector3.Dot(playerPosition - transform.position, -space.forward);
        // мышь на себя открывает створку к игроку. с другой стороны проёма знак переворачивается
        float pullTowardSelf = -mouseY;
        float side = onOpenSide >= 0f ? 1f : -1f;
        _pendingTorque += pullTowardSelf * side * Mathf.Sign(swingSign) * mouseTorque;
    }

    void Awake()
    {
        _body = GetComponent<Rigidbody>();
        if (_body == null)
            _body = gameObject.AddComponent<Rigidbody>();

        _body.mass = Mathf.Max(0.5f, doorMass);
        _body.linearDamping = 0.2f;
        _body.angularDamping = angularDamping;
        _body.interpolation = RigidbodyInterpolation.Interpolate;
        _body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        _body.solverIterations = 12;
        _body.solverVelocityIterations = 4;
        _body.maxAngularVelocity = 4f;
        _body.centerOfMass = new Vector3(0.45f * Mathf.Sign(swingSign), 1.05f, 0f);

        // полотно впритык к полу и косяку. динамическое тело там зажимает шарнир, и дверь не едет
        ClearSweep();

        Rigidbody frame = FrameBody();
        HingeJoint[] joints = GetComponents<HingeJoint>();
        if (joints.Length >= 2)
            _drive = joints[0];
        else
        {
            _drive = AddHinge(frame, 0.25f);
            AddHinge(frame, 1.85f);
        }

        ApplyLimits();
        IgnoreFrame();
    }

    Rigidbody FrameBody()
    {
        if (transform.parent == null)
            return null;

        var frame = transform.parent.GetComponent<Rigidbody>();
        if (frame != null)
            return frame;

        frame = transform.parent.gameObject.AddComponent<Rigidbody>();
        frame.isKinematic = true;
        frame.useGravity = false;
        return frame;
    }

    HingeJoint AddHinge(Rigidbody frame, float height)
    {
        var joint = gameObject.AddComponent<HingeJoint>();
        joint.anchor = new Vector3(0f, height, 0f);
        joint.axis = Vector3.up;
        joint.connectedBody = frame;
        joint.autoConfigureConnectedAnchor = false;
        joint.connectedAnchor = frame != null
            ? frame.transform.InverseTransformPoint(transform.TransformPoint(joint.anchor))
            : transform.TransformPoint(joint.anchor);
        joint.enablePreprocessing = false;
        joint.useMotor = false;
        joint.useSpring = false;
        return joint;
    }

    void ClearSweep()
    {
        const float gap = 0.03f;
        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            Vector3 scale = child.localScale;
            if (scale.y < 1.5f)
                continue;

            Vector3 position = child.localPosition;
            float height = scale.y - gap * 2f;
            child.localScale = new Vector3(Mathf.Max(0.2f, scale.x - gap), height, scale.z);
            child.localPosition = new Vector3(position.x, gap + height * 0.5f, position.z);
        }
    }

    void ApplyLimits()
    {
        float limit = Limit();
        var limits = new JointLimits
        {
            min = Mathf.Min(0f, limit),
            max = Mathf.Max(0f, limit),
            bounciness = 0f,
            bounceMinVelocity = 0.2f,
            contactDistance = 0.2f
        };

        HingeJoint[] joints = GetComponents<HingeJoint>();
        for (int i = 0; i < joints.Length; i++)
        {
            joints[i].useLimits = true;
            joints[i].limits = limits;
        }
    }

    void IgnoreFrame()
    {
        if (transform.parent == null)
            return;

        Collider[] mine = GetComponentsInChildren<Collider>();
        for (int c = 0; c < transform.parent.childCount; c++)
        {
            Transform sibling = transform.parent.GetChild(c);
            if (sibling == transform || sibling.GetComponent<Door>() != null)
                continue;

            Collider[] others = sibling.GetComponentsInChildren<Collider>();
            for (int i = 0; i < mine.Length; i++)
            {
                for (int j = 0; j < others.Length; j++)
                {
                    if (mine[i] != null && others[j] != null)
                        Physics.IgnoreCollision(mine[i], others[j]);
                }
            }
        }
    }

    void FixedUpdate()
    {
        if (_body == null)
            return;

        KeepOnHinge();

        if (Mathf.Abs(_pendingTorque) > 0.0001f)
        {
            _body.AddTorque(transform.up * _pendingTorque, ForceMode.Force);
            _pendingTorque = 0f;
        }

        if (!_driven || _drive == null)
        {
            SetMotor(false, 0f);
            return;
        }

        float error = Mathf.DeltaAngle(Angle(), _target);
        if (Mathf.Abs(error) < 1.2f)
        {
            _driven = false;
            SetMotor(false, 0f);
            return;
        }

        SetMotor(true, Mathf.Clamp(error, -openSpeed, openSpeed));
    }

    void SetMotor(bool enabled, float velocity)
    {
        if (_drive == null)
            return;

        _drive.useMotor = enabled;
        if (!enabled)
            return;

        _drive.motor = new JointMotor
        {
            targetVelocity = velocity,
            force = 25f,
            freeSpin = false
        };
    }

    void KeepOnHinge()
    {
        Vector3 axis = transform.up;
        Vector3 spin = _body.angularVelocity;
        float along = Vector3.Dot(spin, axis);
        // удар капсулы крутит створку мимо оси. шарнир это не всегда успевает снять
        _body.angularVelocity = axis * along;

        float angle = Angle();
        if (float.IsNaN(angle))
            return;

        float limit = Limit();
        float min = Mathf.Min(0f, limit);
        float max = Mathf.Max(0f, limit);
        if (angle >= min && angle <= max)
            return;

        float clamped = Mathf.Clamp(angle, min, max);
        _body.rotation = Quaternion.AngleAxis(clamped - angle, axis) * _body.rotation;
        _body.angularVelocity = Vector3.zero;
    }

    float Angle()
    {
        return _drive != null ? _drive.angle : 0f;
    }

    float Limit()
    {
        return Mathf.Sign(swingSign) * openAngle;
    }
}

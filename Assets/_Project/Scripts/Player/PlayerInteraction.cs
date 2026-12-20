using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DefaultExecutionOrder(210)]
public class PlayerInteraction : PlayerAbility
{
    [SerializeField] float reach = 2.4f;
    [SerializeField] float minHoldDistance = 0.85f;
    [SerializeField] float maxHoldDistance = 2.2f;
    [Tooltip("Дальше этого зазора от камеры хват отпускает предмет, м.")]
    [SerializeField] float breakDistance = 3.2f;
    [Tooltip("Ближе этого вторая рука не берёт ту же коробку, м.")]
    [SerializeField] float minGripSeparation = 0.12f;
    [Tooltip("Жёсткость руки, Н/м. Одна на все предметы.")]
    [SerializeField] float handSpring = 500f;
    [Tooltip("Сколько кг поднимает одна рука.")]
    [SerializeField] float oneHandLift = 30f;
    [Tooltip("Сколько кг поднимают две руки вместе.")]
    [SerializeField] float twoHandLift = 70f;
    [Tooltip("Сколько кг одна рука несёт без замедления.")]
    [SerializeField] float easyLoad = 20f;

    Camera _camera;
    InputAction _grab;
    InputAction _interact;
    Door _door;
    Vector3 _doorLocal;
    Door _doorHover;
    Vector3 _doorHoverPoint;
    GrabbableObject _looking;
    Vector3 _lookPoint;
    GrabbableObject _held;
    float _holdDistance;
    int _rayMask;
    Rigidbody _anchor;
    Rigidbody _anchorTarget;
    ConfigurableJoint _anchorJoint;
    GrabbableObject _second;
    Rigidbody _secondAnchor;
    Rigidbody _secondTarget;
    ConfigurableJoint _secondJoint;
    float _secondDistance;
    bool _pairLocked;
    Vector3 _firstLocal;
    Vector3 _secondLocal;
    GrabbableObject _secondLook;
    Vector3 _secondPoint;
    bool _secondNear;
    Image _hand;
    Image _otherHand;
    Sprite _openLeft;
    Sprite _closedLeft;
    Sprite _openRight;
    Sprite _closedRight;
    RectTransform _handRect;
    RectTransform _otherRect;

    void Awake()
    {
        _rayMask = ~LayerMask.GetMask("Ignore Raycast", "PlayerHead", "UI");
        CreateAnchor();
        CreateCursor();
    }

    void OnDestroy()
    {
        if (_anchor != null)
            Destroy(_anchor.gameObject);
        if (_anchorTarget != null)
            Destroy(_anchorTarget.gameObject);
        if (_secondAnchor != null)
            Destroy(_secondAnchor.gameObject);
        if (_secondTarget != null)
            Destroy(_secondTarget.gameObject);
    }

    void OnEnable()
    {
        PlayerActions.Ensure();
        _grab = PlayerActions.Grab;
        _grab?.Enable();
        _interact = PlayerActions.Interact;
        _interact?.Enable();
    }

    void OnDisable()
    {
        ReleaseSecond();
        ReleaseLeft();
        EndDoor();
        Player?.SetBurden(1f, 1f);
    }

    void LateUpdate()
    {
        if (!TryGetCamera())
        {
            ShowIcon(_hand, _handRect, false, false, false);
            ShowIcon(_otherHand, _otherRect, false, false, true);
            return;
        }

        bool left = ButtonHeld();
        bool right = RightHeld();

        if (_door != null)
        {
            if (!left)
                EndDoor();
            else
                DragDoor();
        }
        else if (_held == null && left && TryBeginDoor())
        {
        }
        else
        {
            if (_held == null)
                _looking = Look();

            if (_held == null && _looking != null && left)
                Begin(_looking, _lookPoint);
        }

        TryDoor();
        RefreshDoorHover(left);

        if (_held != null && !left)
            ReleaseLeft();

        if (_second != null && !right)
            ReleaseSecond();

        if (_held != null && _second == null)
            AimSecond();
        else if (_second == null)
            _secondLook = null;

        if (_held != null && _second == null && _secondLook != null && !_secondNear && right)
            BeginSecond(_secondLook, _secondPoint);

        ShowHands();
        ApplyBurden();
    }

    void FixedUpdate()
    {
        if (_camera == null)
            return;

        if (_held != null)
            Follow(_anchor, _anchorTarget, _holdDistance, true);

        if (_second != null)
            Follow(_secondAnchor, _secondTarget, _secondDistance, false);

        if (_pairLocked && _held != null && _second != null && _held.Body == _second.Body)
            _held.Steady(_camera.transform.rotation);
    }

    void ShowHands()
    {
        if (_door != null)
        {
            Vector3 grabbed = _door.transform.TransformPoint(_doorLocal);
            ShowIcon(_hand, _handRect, true, true, false);
            PlaceHand(_hand, _handRect, grabbed);
        }
        else if (_held != null && _held.TryGetGrip(_anchor, out Vector3 heldPoint))
        {
            ShowIcon(_hand, _handRect, true, true, false);
            PlaceHand(_hand, _handRect, heldPoint);
        }
        else if (_looking != null)
        {
            ShowIcon(_hand, _handRect, true, false, false);
            PlaceHand(_hand, _handRect, _lookPoint);
        }
        else if (_doorHover != null)
        {
            ShowIcon(_hand, _handRect, true, false, false);
            PlaceHand(_hand, _handRect, _doorHoverPoint);
        }
        else
        {
            ShowIcon(_hand, _handRect, false, false, false);
        }

        if (_second != null && _second.TryGetGrip(_secondAnchor, out Vector3 other))
        {
            ShowIcon(_otherHand, _otherRect, true, true, true);
            PlaceHand(_otherHand, _otherRect, other);
        }
        else if (_held != null && _secondLook != null)
        {
            ShowIcon(_otherHand, _otherRect, true, false, true);
            PlaceHand(_otherHand, _otherRect, _secondPoint);
        }
        else
        {
            ShowIcon(_otherHand, _otherRect, false, false, true);
        }
    }

    void ApplyBurden()
    {
        if (Player == null)
            return;

        float load = HeldMass();
        int hands = (_held != null ? 1 : 0) + (_second != null ? 1 : 0);
        if (load <= 0.01f || hands == 0)
        {
            Player.SetBurden(1f, 1f);
            return;
        }

        float strain = load / (easyLoad * hands);
        float move = 1f / (1f + strain * strain);
        float look = 1f / (1f + strain * strain * 0.45f);
        Player.SetBurden(move, look);
    }

    float HeldMass()
    {
        float mass = 0f;
        if (_held != null && _held.Body != null)
            mass += _held.Body.mass;
        if (_second != null && _second != _held && _second.Body != null)
            mass += _second.Body.mass;
        return mass;
    }

    void Follow(Rigidbody hand, Rigidbody goal, float distance, bool primary)
    {
        Transform view = _camera.transform;
        Vector3 target = view.position + view.forward * distance;
        if (_pairLocked)
            target = view.TransformPoint(primary ? _firstLocal : _secondLocal);

        GrabbableObject held = primary ? _held : _second;
        if (held == null || held.Body == null || hand == null || goal == null)
            return;

        // цель — желаемая точка кисти. саму кисть и предмет двигает решатель, сила сустава ограничена
        goal.MovePosition(target);

        Vector3 fromCamera = held.Position - view.position;
        if (fromCamera.sqrMagnitude <= breakDistance * breakDistance)
            return;

        if (primary)
            ReleaseLeft();
        else
            ReleaseSecond();
    }

    bool ButtonHeld()
    {
        if (_grab != null && _grab.IsPressed())
            return true;

        Mouse mouse = Mouse.current;
        return mouse != null && mouse.leftButton.isPressed;
    }

    bool RightHeld()
    {
        Mouse mouse = Mouse.current;
        return mouse != null && mouse.rightButton.isPressed;
    }

    bool TryBeginDoor()
    {
        if (!TryDoorHit(out Door door, out Vector3 point))
            return false;

        _door = door;
        _doorLocal = door.transform.InverseTransformPoint(point);
        _doorHover = null;
        Player?.SetControlLocked(true);
        return true;
    }

    void DragDoor()
    {
        if (_door == null || Player == null)
            return;

        Vector2 look = PlayerActions.Look != null ? PlayerActions.Look.ReadValue<Vector2>() : Vector2.zero;
        _door.Drag(look.y, transform.position);
    }

    void EndDoor()
    {
        if (_door == null)
            return;

        _door = null;
        Player?.SetControlLocked(false);
    }

    bool TryDoorHit(out Door door, out Vector3 point)
    {
        door = null;
        point = default;
        if (_camera == null)
            return false;

        Transform view = _camera.transform;
        if (!Physics.Raycast(view.position, view.forward, out RaycastHit hit, reach, _rayMask, QueryTriggerInteraction.Ignore))
            return false;

        door = hit.collider.GetComponentInParent<Door>();
        if (door == null)
            return false;

        point = hit.point;
        return true;
    }

    void TryDoor()
    {
        if (_door != null || _interact == null || !_interact.WasPressedThisFrame() || _camera == null)
            return;

        Transform view = _camera.transform;
        if (!Physics.Raycast(view.position, view.forward, out RaycastHit hit, reach, _rayMask, QueryTriggerInteraction.Ignore))
            return;

        Door door = hit.collider.GetComponentInParent<Door>();
        if (door != null)
            door.Toggle();
    }

    void RefreshDoorHover(bool left)
    {
        if (_door != null || _held != null || left)
        {
            _doorHover = null;
            return;
        }

        if (TryDoorHit(out Door hover, out Vector3 point))
        {
            _doorHover = hover;
            _doorHoverPoint = point;
        }
        else
        {
            _doorHover = null;
        }
    }

    bool TryGetCamera()
    {
        if (_camera != null)
            return true;

        if (Player == null || Player.CameraPivot == null)
            return false;

        _camera = Player.CameraPivot.GetComponent<Camera>();
        return _camera != null;
    }

    GrabbableObject Look()
    {
        return LookAt(out _lookPoint);
    }

    GrabbableObject LookAt(out Vector3 point)
    {
        point = default;
        Transform view = _camera.transform;
        if (!Physics.Raycast(view.position, view.forward, out RaycastHit hit, reach, _rayMask, QueryTriggerInteraction.Ignore))
            return null;

        GrabbableObject grabbable = hit.collider.GetComponentInParent<GrabbableObject>();
        if (grabbable != null)
            point = hit.point;

        return grabbable;
    }

    void Begin(GrabbableObject target, Vector3 hitPoint)
    {
        Transform view = _camera.transform;
        float depth = Vector3.Dot(hitPoint - view.position, view.forward);
        _holdDistance = Mathf.Clamp(depth, minHoldDistance, maxHoldDistance);
        PlaceHand(_anchor, _anchorTarget, hitPoint);
        bool same = _second != null && _second.Body == target.Body;
        if (same && _second.TryGetGrip(_secondAnchor, out Vector3 other) &&
            (other - hitPoint).sqrMagnitude < minGripSeparation * minGripSeparation)
            return;

        float force = same ? twoHandLift * 9.81f * 0.5f : oneHandLift * 9.81f;
        if (!target.Grab(_anchor, hitPoint, handSpring, force))
            return;

        if (same)
        {
            _second.SetGripForce(_secondAnchor, force);
            SetHandForce(_anchorJoint, force);
            SetHandForce(_secondJoint, force);
            _second.SetWrist(false);
            target.SetWrist(false);
            _firstLocal = view.InverseTransformPoint(_anchor.position);
            _secondLocal = view.InverseTransformPoint(_secondAnchor.position);
            _pairLocked = true;
            target.BeginSteady(view.rotation);
        }

        _held = target;
        _looking = null;
    }

    void AimSecond()
    {
        _secondLook = LookAt(out _secondPoint);
        _secondNear = false;
        if (_secondLook == null || _held == null || !_held.TryGetGrip(_anchor, out Vector3 first))
            return;

        if (_secondLook.Body != _held.Body)
            return;

        _secondNear = (first - _secondPoint).sqrMagnitude < minGripSeparation * minGripSeparation;
    }

    void BeginSecond(GrabbableObject target, Vector3 hitPoint)
    {
        Transform view = _camera.transform;
        float depth = Vector3.Dot(hitPoint - view.position, view.forward);
        _secondDistance = Mathf.Clamp(depth, minHoldDistance, maxHoldDistance);
        PlaceHand(_secondAnchor, _secondTarget, hitPoint);
        float share = target.Body == _held.Body ? twoHandLift * 9.81f * 0.5f : oneHandLift * 9.81f;
        if (!target.Grab(_secondAnchor, hitPoint, handSpring, share))
            return;

        if (target.Body == _held.Body)
        {
            _held.SetGripForce(_anchor, share);
            SetHandForce(_anchorJoint, share);
            SetHandForce(_secondJoint, share);
            _held.SetWrist(false);
            target.SetWrist(false);
        }

        _second = target;
        _secondLook = null;
        if (_held != null && target.Body == _held.Body)
        {
            _firstLocal = view.InverseTransformPoint(_anchor.position);
            _secondLocal = view.InverseTransformPoint(hitPoint);
            _pairLocked = true;
            target.BeginSteady(view.rotation);
        }
    }

    void ReleaseLeft()
    {
        if (_held == null)
            return;

        bool same = _second != null && _held.Body == _second.Body;
        _held.Release(_anchor);
        if (same)
        {
            _second.SetGripForce(_secondAnchor, oneHandLift * 9.81f);
            SetHandForce(_secondJoint, oneHandLift * 9.81f);
            _second.SetWrist(true);
        }

        _pairLocked = false;
        _held = null;
    }

    void ReleaseSecond()
    {
        if (_held != null)
        {
            _held.SetGripForce(_anchor, oneHandLift * 9.81f);
            SetHandForce(_anchorJoint, oneHandLift * 9.81f);
            _held.SetWrist(true);
        }

        if (_second != null)
            _second.Release(_secondAnchor);

        if (_pairLocked && _held != null)
            _held.EndSteady();

        _pairLocked = false;
        _second = null;
        _secondLook = null;
        _secondNear = false;
    }

    void CreateAnchor()
    {
        _anchor = CreateHand("HoldAnchor", out _anchorTarget, out _anchorJoint);
        _secondAnchor = CreateHand("HoldAnchorOther", out _secondTarget, out _secondJoint);
    }

    Rigidbody CreateHand(string name, out Rigidbody goal, out ConfigurableJoint joint)
    {
        int layer = LayerMask.NameToLayer("Ignore Raycast");
        var goalObject = new GameObject(name + "Goal");
        goalObject.layer = layer;
        goal = goalObject.AddComponent<Rigidbody>();
        goal.isKinematic = true;
        goal.useGravity = false;

        var handObject = new GameObject(name);
        handObject.layer = layer;
        var hand = handObject.AddComponent<Rigidbody>();
        hand.mass = 3f;
        hand.useGravity = false;
        hand.linearDamping = 2.5f;
        hand.angularDamping = 4f;
        hand.constraints = RigidbodyConstraints.FreezeRotation;
        hand.interpolation = RigidbodyInterpolation.Interpolate;
        hand.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        joint = handObject.AddComponent<ConfigurableJoint>();
        joint.connectedBody = goal;
        joint.autoConfigureConnectedAnchor = false;
        joint.anchor = Vector3.zero;
        joint.connectedAnchor = Vector3.zero;
        joint.xMotion = ConfigurableJointMotion.Free;
        joint.yMotion = ConfigurableJointMotion.Free;
        joint.zMotion = ConfigurableJointMotion.Free;
        joint.angularXMotion = ConfigurableJointMotion.Locked;
        joint.angularYMotion = ConfigurableJointMotion.Locked;
        joint.angularZMotion = ConfigurableJointMotion.Locked;
        SetHandForce(joint, oneHandLift * 9.81f);
        return hand;
    }

    static void PlaceHand(Rigidbody hand, Rigidbody goal, Vector3 point)
    {
        hand.position = point;
        hand.linearVelocity = Vector3.zero;
        hand.angularVelocity = Vector3.zero;
        goal.position = point;
    }

    static void SetHandForce(ConfigurableJoint joint, float force)
    {
        if (joint == null)
            return;

        float mass = joint.GetComponent<Rigidbody>().mass;
        float spring = 700f;
        float damper = 1.2f * 2f * Mathf.Sqrt(spring * mass);
        var drive = new JointDrive
        {
            positionSpring = spring,
            positionDamper = damper,
            maximumForce = force
        };
        joint.xDrive = drive;
        joint.yDrive = drive;
        joint.zDrive = drive;
    }

    void CreateCursor()
    {
        _openLeft = Resources.Load<Sprite>("Hands/OpenLeft");
        _closedLeft = Resources.Load<Sprite>("Hands/ClosedLeft");
        _openRight = Resources.Load<Sprite>("Hands/OpenRight");
        _closedRight = Resources.Load<Sprite>("Hands/ClosedRight");

        var canvasObject = new GameObject("GrabCursor");
        canvasObject.transform.SetParent(transform, false);
        var canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;
        var scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);

        _hand = MakeHand(canvasObject.transform, "Hand", out _handRect);
        _otherHand = MakeHand(canvasObject.transform, "OtherHand", out _otherRect);
    }

    Image MakeHand(Transform parent, string name, out RectTransform rect)
    {
        var icon = new GameObject(name);
        icon.transform.SetParent(parent, false);
        rect = icon.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(68f, 68f);
        rect.anchoredPosition = Vector2.zero;
        var image = icon.AddComponent<Image>();
        image.raycastTarget = false;
        image.enabled = false;
        return image;
    }

    void ShowIcon(Image hand, RectTransform rect, bool visible, bool closed, bool right)
    {
        if (hand == null)
            return;

        hand.enabled = visible;
        if (!visible)
            return;

        if (right)
            hand.sprite = closed ? _closedRight : _openRight;
        else
            hand.sprite = closed ? _closedLeft : _openLeft;

        float size = 40f;
        rect.sizeDelta = new Vector2(size, size);
    }

    void PlaceHand(Image hand, RectTransform rect, Vector3 world)
    {
        Vector3 screen = _camera.WorldToScreenPoint(world);
        if (screen.z <= 0f)
        {
            hand.enabled = false;
            return;
        }

        var canvas = (RectTransform)rect.parent;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, screen, null, out Vector2 local))
            return;

        rect.anchoredPosition = local;
    }
}

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Луч из центра камеры. Предмет висит на пружине и сохраняет вес.
[DefaultExecutionOrder(210)]
public class PlayerInteraction : PlayerAbility
{
    [SerializeField] float reach = 2.4f;
    [SerializeField] float minHoldDistance = 0.85f;
    [SerializeField] float maxHoldDistance = 2.2f;
    [Tooltip("За сколько секунд точка догоняет взгляд.")]
    [SerializeField] float anchorSmooth = 0.16f;
    [Tooltip("Дальше этого зазора от камеры хват отпускает предмет, м.")]
    [SerializeField] float breakDistance = 3.2f;
    [Tooltip("Ближе этого вторая рука не берёт ту же коробку, м.")]
    [SerializeField] float minGripSeparation = 0.12f;
    [Tooltip("Жёсткость руки, Н/м. Одна на все предметы.")]
    [SerializeField] float handSpring = 700f;
    [Tooltip("Сколько кг поднимает одна рука.")]
    [SerializeField] float oneHandLift = 30f;
    [Tooltip("Сколько кг поднимают две руки вместе.")]
    [SerializeField] float twoHandLift = 70f;
    [Tooltip("Сколько кг одна рука несёт без замедления.")]
    [SerializeField] float easyLoad = 20f;

    Camera _camera;
    InputAction _grab;
    GrabbableObject _looking;
    Vector3 _lookPoint;
    GrabbableObject _held;
    float _holdDistance;
    int _rayMask;
    Rigidbody _anchor;
    Vector3 _anchorPos;
    Vector3 _anchorVelocity;
    GrabbableObject _second;
    Rigidbody _secondAnchor;
    Vector3 _secondPos;
    Vector3 _secondVelocity;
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
        if (_secondAnchor != null)
            Destroy(_secondAnchor.gameObject);
    }

    void OnEnable()
    {
        PlayerActions.Ensure();
        _grab = PlayerActions.Grab;
        _grab?.Enable();
    }

    void OnDisable()
    {
        ReleaseSecond();
        Release();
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

        if (_held == null)
            _looking = Look();

        if (_held == null && _looking != null && left)
            Begin(_looking, _lookPoint);

        // Левая рука главная: отпустил её — отпускается и правая.
        if (_held != null && !left)
        {
            ReleaseSecond();
            Release();
        }
        else if (_second != null && !right)
        {
            ReleaseSecond();
        }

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
            Follow(_anchor, ref _anchorPos, ref _anchorVelocity, _holdDistance, true);

        if (_second != null)
            Follow(_secondAnchor, ref _secondPos, ref _secondVelocity, _secondDistance, false);

        if (_pairLocked && _held != null && _second != null && _held.Body == _second.Body)
            _held.Steady(_camera.transform.rotation);
    }

    void ShowHands()
    {
        if (_held != null && _held.TryGetGrip(_anchor, out Vector3 grabbed))
        {
            ShowIcon(_hand, _handRect, true, true, false);
            PlaceHand(_hand, _handRect, grabbed);
        }
        else if (_looking != null)
        {
            ShowIcon(_hand, _handRect, true, false, false);
            PlaceHand(_hand, _handRect, _lookPoint);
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

        // Выше комфортных 20 кг на руку шаг и взгляд тяжелеют. Две руки делят тот же вес.
        float strain = load / (easyLoad * hands);
        float move = 1f / (1f + strain);
        float look = 1f / (1f + strain * 0.45f);
        Player.SetBurden(move, look);
    }

    float BurdenMove()
    {
        float load = HeldMass();
        int hands = (_held != null ? 1 : 0) + (_second != null ? 1 : 0);
        if (load <= 0.01f || hands == 0)
            return 1f;

        return 1f / (1f + load / (easyLoad * hands));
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

    void Follow(Rigidbody anchor, ref Vector3 pos, ref Vector3 velocity, float distance, bool primary)
    {
        Transform view = _camera.transform;
        Vector3 target = view.position + view.forward * distance;
        if (_pairLocked)
            target = view.TransformPoint(primary ? _firstLocal : _secondLocal);

        float follow = Mathf.Lerp(1.2f, 3.5f, BurdenMove());
        pos = Vector3.SmoothDamp(pos, target, ref velocity, anchorSmooth, follow, Time.fixedDeltaTime);
        anchor.MovePosition(pos);

        GrabbableObject held = primary ? _held : _second;
        Vector3 fromCamera = held.Position - view.position;
        if (fromCamera.sqrMagnitude <= breakDistance * breakDistance)
            return;

        if (primary)
        {
            ReleaseSecond();
            Release();
        }
        else
        {
            ReleaseSecond();
        }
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
        _anchorPos = hitPoint;
        _anchorVelocity = Vector3.zero;
        _anchor.position = _anchorPos;
        if (!target.Grab(_anchor, hitPoint, handSpring, oneHandLift * 9.81f))
            return;

        _held = target;
        _looking = null;
        Debug.Log("Захват: " + target.name, target);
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
        _secondPos = hitPoint;
        _secondVelocity = Vector3.zero;
        _secondAnchor.position = _secondPos;
        float share = target.Body == _held.Body ? twoHandLift * 9.81f * 0.5f : oneHandLift * 9.81f;
        if (!target.Grab(_secondAnchor, hitPoint, handSpring, share))
            return;

        if (target.Body == _held.Body)
            _held.SetGripForce(_anchor, share);

        _second = target;
        _secondLook = null;
        if (_held != null && target.Body == _held.Body)
        {
            // Обе точки запоминаются относительно камеры и едут вместе с ней, не схлопываясь в один луч.
            _firstLocal = view.InverseTransformPoint(_anchor.position);
            _secondLocal = view.InverseTransformPoint(hitPoint);
            _pairLocked = true;
            target.BeginSteady(view.rotation);
        }

        Debug.Log("Вторая рука: " + target.name, target);
    }

    void ReleaseSecond()
    {
        if (_held != null)
            _held.SetGripForce(_anchor, oneHandLift * 9.81f);

        if (_second != null)
            _second.Release(_secondAnchor);

        if (_pairLocked && _held != null)
            _held.EndSteady();

        _pairLocked = false;
        _second = null;
        _secondLook = null;
        _secondNear = false;
    }

    void Release()
    {
        if (_held != null)
            _held.Release();

        _held = null;
    }

    void CreateAnchor()
    {
        var anchorObject = new GameObject("HoldAnchor");
        anchorObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        _anchor = anchorObject.AddComponent<Rigidbody>();
        _anchor.isKinematic = true;
        _anchor.useGravity = false;

        var other = new GameObject("HoldAnchorOther");
        other.layer = anchorObject.layer;
        _secondAnchor = other.AddComponent<Rigidbody>();
        _secondAnchor.isKinematic = true;
        _secondAnchor.useGravity = false;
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

using System;
using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerGait
{
    Walk,
    Sprint,
    Crouch
}

[Serializable]
public class PlayerLookSettings
{
    public Transform cameraPivot;
    public float mouseSensitivity = 0.12f;
    public float minPitch = -85f;
    public float maxPitch = 85f;
    public bool lockCursorOnStart = true;
}

[Serializable]
public class PlayerMoveSettings
{
    [Tooltip("Обычный шаг, м/с.")]
    public float walkSpeed = 1.5f;
    [Tooltip("Бег, м/с.")]
    public float sprintSpeed = 4.5f;
    [Tooltip("Шаг в приседе, м/с.")]
    public float crouchSpeed = 0.75f;
    [Tooltip("Разгон, м/с².")]
    public float acceleration = 16f;
    [Tooltip("Торможение на земле, м/с².")]
    public float deceleration = 40f;
    [Tooltip("Доля управления в воздухе, 0–1.")]
    public float airControl = 0.15f;
}

[Serializable]
public class PlayerJumpSettings
{
    [Tooltip("Высота прыжка, м.")]
    public float height = 0.5f;
    [Tooltip("Ускорение свободного падения, м/с².")]
    public float gravity = -9.81f;
    public float groundedStick = -8f;
    public float coyoteTime = 0.08f;
    public float bufferTime = 0.08f;
    public LayerMask groundMask = ~0;
}

[Serializable]
public class PlayerCrouchSettings
{
    public bool toggle;
    [Tooltip("Рост стоя, м.")]
    public float standingHeight = 1.8f;
    [Tooltip("Высота капсулы в приседе, м.")]
    public float height = 1.1f;
    [Tooltip("Доля роста до глаз.")]
    public float eyeHeightRatio = 0.97f;
    [Tooltip("Высота камеры от ног в полный рост, м.")]
    public float standingCameraY = 1.75f;
    [Tooltip("Высота камеры от ног в приседе, м.")]
    public float cameraY = 1.07f;
    public float lerpSpeed = 12f;
}

[DefaultExecutionOrder(200)]
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    [SerializeField] PlayerLookSettings look = new();
    [SerializeField] PlayerMoveSettings move = new();
    [SerializeField] PlayerJumpSettings jump = new();
    [SerializeField] PlayerCrouchSettings crouch = new();
    [SerializeField] Transform bodyVisual;

    CharacterController _controller;
    PlayerLean _lean;
    PlayerBody _body;
    PlayerAbility[] _abilities = System.Array.Empty<PlayerAbility>();
    InputAction _moveAction;
    InputAction _lookAction;
    InputAction _jumpAction;
    InputAction _sprintAction;
    InputAction _crouchAction;

    const float StandStillSpeed = 0.05f;
    const float BodyPush = 90f;

    readonly RaycastHit[] _wallHits = new RaycastHit[8];
    readonly Collider[] _nearby = new Collider[16];
    readonly Rigidbody[] _sampledBodies = new Rigidbody[8];
    readonly Vector3[] _sampledVelocity = new Vector3[8];
    readonly Vector3[] _sampledSpin = new Vector3[8];
    int _sampleCount;
    Rigidbody _leanBody;
    Vector3 _leanNormal;
    Vector3 _leanPoint;
    Vector3 _wishPlanar;

    Vector3 _velocity;
    Vector3 _horizontalVelocity;
    Vector3 _wallNormal;
    Vector3 _planarMotion;
    bool _againstWall;
    float _stepOffset;
    Vector3 _planarForward = Vector3.forward;
    Vector3 _planarRight = Vector3.right;
    float _pitch;
    float _coyoteTimer;
    float _jumpBufferTimer;
    float _targetHeight;
    bool _grounded;
    bool _isCrouching;
    bool _wantCrouch;
    bool _isSprinting;
    Vector3 _cameraRestLocalPos;
    float _cameraHeightY;
    float _landingImpactSpeed;
    float _burdenMove = 1f;
    float _burdenLook = 1f;
    bool _burdenAllowsSprint = true;
    Vector3 _bobOffset;
    Vector3 _bobEuler;
    Vector3 _leanOffset;
    Vector3 _leanEuler;

    public bool HasCamera => look.cameraPivot != null && look.cameraPivot != transform;
    public bool IsGrounded => _grounded;
    public bool IsCrouching => _isCrouching;
    public bool IsSprinting => _isSprinting;
    public Vector3 Velocity => _velocity;
    // пройденный за кадр сдвиг, не та скорость, которую хотели набрать. ниже порога считаем, что стоим: упор в стену не должен крутить шаг
    public Vector3 PlanarMotion => _planarMotion;
    public float PlanarSpeed => _planarMotion.magnitude;
    public float Pitch => _pitch;
    public float CameraHeightY => _cameraHeightY;
    public Vector3 CameraRestLocalPos => _cameraRestLocalPos;

    public void SetBurden(float moveScale, float lookScale)
    {
        _burdenMove = Mathf.Clamp01(moveScale);
        _burdenLook = Mathf.Clamp01(lookScale);
        // 0.5 это ровно комфортная нагрузка: strain = 1, дальше бег и прыжок выключены
        _burdenAllowsSprint = moveScale > 0.5f;
    }

    bool _controlLocked;

    public void SetControlLocked(bool locked)
    {
        _controlLocked = locked;
        if (!locked)
            return;

        _horizontalVelocity = Vector3.zero;
        _velocity.x = 0f;
        _velocity.z = 0f;
    }

    public PlayerGait CurrentGait
    {
        get
        {
            if (_isCrouching)
                return PlayerGait.Crouch;
            if (_isSprinting)
                return PlayerGait.Sprint;
            return PlayerGait.Walk;
        }
    }

    public float CurrentGaitSpeed
    {
        get
        {
            return CurrentGait switch
            {
                PlayerGait.Crouch => move.crouchSpeed,
                PlayerGait.Sprint => move.sprintSpeed,
                _ => move.walkSpeed
            };
        }
    }

    public event Action<float> Landed;

    public event Action Jumped;

    public float ConsumeLandingImpact()
    {
        // шаги слушают Landed сами. если съесть значение здесь, один удар пропадёт
        float impact = _landingImpactSpeed;
        _landingImpactSpeed = 0f;
        return impact;
    }

    public Transform CameraPivot => look.cameraPivot;

    public void SetCameraBob(Vector3 offset, Vector3 euler)
    {
        _bobOffset = offset;
        _bobEuler = euler;
    }

    public void SetCameraLean(Vector3 offset, Vector3 euler)
    {
        _leanOffset = offset;
        _leanEuler = euler;
    }

    public Vector3 LeanOffset => _leanOffset;
    public Vector3 LeanEuler => _leanEuler;

    void Awake()
    {
        _controller = GetComponent<CharacterController>();
        _stepOffset = _controller.stepOffset;
        int ignoreRay = LayerMask.NameToLayer("Ignore Raycast");
        if (ignoreRay >= 0)
            jump.groundMask &= ~(1 << ignoreRay);
        TryGetComponent(out _lean);
        TryGetComponent(out _body);
        CacheActions();
        BindAbilities();

        if (TryGetComponent(out CapsuleCollider capsuleCollider))
            capsuleCollider.enabled = false; // второй коллайдер на той же капсуле выталкивает из пола

        if (look.cameraPivot == null)
        {
            var cam = GetComponentInChildren<Camera>();
            if (cam != null)
                look.cameraPivot = cam.transform;
        }

        if (bodyVisual == null)
        {
            Transform found = transform.Find("Body");
            if (found != null)
                bodyVisual = found;
        }

        crouch.standingHeight = Mathf.Max(_controller.height, _controller.radius * 2f + 0.05f);
        _targetHeight = crouch.standingHeight;
        ApplyCapsuleHeight(crouch.standingHeight);
        SnapBottomToGround();
        _grounded = true;

        if (HasCamera)
        {
            _cameraRestLocalPos = look.cameraPivot.localPosition;
            _cameraHeightY = EyeHeight(crouch.standingHeight);
        }
    }

    void OnValidate()
    {
        var cc = GetComponent<CharacterController>();
        if (cc == null)
            return;

        float h = Mathf.Max(crouch.standingHeight, cc.radius * 2f + 0.05f);
        crouch.standingHeight = h;
        cc.height = h;
        cc.center = new Vector3(0f, h * 0.5f, 0f);
        crouch.standingCameraY = EyeHeight(h);
        crouch.cameraY = EyeHeight(crouch.height);
        SyncBodyVisual(cc, h);
    }

    void OnEnable()
    {
        _moveAction?.Enable();
        _lookAction?.Enable();
        _jumpAction?.Enable();
        _sprintAction?.Enable();
        _crouchAction?.Enable();

        if (look.lockCursorOnStart)
            SetCursorLocked(true);
    }

    void OnDisable()
    {
        _moveAction?.Disable();
        _lookAction?.Disable();
        _jumpAction?.Disable();
        _sprintAction?.Disable();
        _crouchAction?.Disable();
        SetCursorLocked(false);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Vector2 moveInput = _moveAction != null ? _moveAction.ReadValue<Vector2>() : Vector2.zero;
        Vector2 lookInput = _lookAction != null ? _lookAction.ReadValue<Vector2>() : Vector2.zero;

        Vector3 euler = transform.eulerAngles;
        transform.rotation = Quaternion.Euler(0f, euler.y, 0f);

        if (!_controlLocked)
            HandleLook(lookInput);
        CachePlanarAxes();
        HandleCrouchInput();
        UpdateJumpBuffer();
        TickAbilities(dt);

        if (_controlLocked)
        {
            moveInput = Vector2.zero;
            _jumpBufferTimer = 0f;
        }

        Vector3 positionBefore = transform.position;
        if (!TryAbilityMovement(moveInput, dt))
            TickWalking(moveInput, dt);
        RecordPlanarMotion(positionBefore, dt);

        _isSprinting = _burdenAllowsSprint && _sprintAction != null && _sprintAction.IsPressed() && !_isCrouching;
        UpdateCrouchVisuals(dt);
    }

    void LateUpdate()
    {
        if (!HasCamera)
            return;

        Vector3 pos = _cameraRestLocalPos;
        if (_body != null && _body.TryGetEyeLocal(out Vector3 eye))
            pos = eye;
        else
            pos.y = _cameraHeightY;
        look.cameraPivot.localPosition = pos + _bobOffset + _leanOffset;
        look.cameraPivot.localRotation = Quaternion.Euler(
            _pitch + _bobEuler.x + _leanEuler.x,
            _bobEuler.y + _leanEuler.y,
            _bobEuler.z + _leanEuler.z);

        _lean?.KeepCameraInsideWalls();
    }

    void BindAbilities()
    {
        _abilities = GetComponents<PlayerAbility>();
        for (int i = 0; i < _abilities.Length; i++)
            _abilities[i].Bind(this);
    }

    void TickAbilities(float dt)
    {
        for (int i = 0; i < _abilities.Length; i++)
        {
            PlayerAbility ability = _abilities[i];
            if (ability != null && ability.isActiveAndEnabled)
                ability.Tick(dt);
        }
    }

    bool TryAbilityMovement(Vector2 moveInput, float dt)
    {
        for (int i = 0; i < _abilities.Length; i++)
        {
            PlayerAbility ability = _abilities[i];
            if (ability != null && ability.isActiveAndEnabled && ability.TryOverrideMovement(moveInput, dt))
                return true;
        }

        return false;
    }

    void CacheActions()
    {
        PlayerActions.Ensure();
        _moveAction = PlayerActions.Move;
        _lookAction = PlayerActions.Look;
        _jumpAction = PlayerActions.Jump;
        _sprintAction = PlayerActions.Sprint;
        _crouchAction = PlayerActions.Crouch;
    }

    void CachePlanarAxes()
    {
        Vector3 forward = transform.forward;
        forward.y = 0f;
        _planarForward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;

        Vector3 right = transform.right;
        right.y = 0f;
        _planarRight = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;
    }

    void HandleLook(Vector2 lookInput)
    {
        if (!HasCamera)
            return;

        float sens = look.mouseSensitivity * _burdenLook;
        transform.Rotate(0f, lookInput.x * sens, 0f, Space.World);
        _pitch = Mathf.Clamp(_pitch - lookInput.y * sens, look.minPitch, look.maxPitch);
    }

    void HandleCrouchInput()
    {
        if (_crouchAction == null)
            return;

        if (crouch.toggle)
        {
            if (_crouchAction.WasPressedThisFrame())
                _wantCrouch = !_wantCrouch;
        }
        else
        {
            _wantCrouch = _crouchAction.IsPressed();
        }
    }

    void UpdateJumpBuffer()
    {
        if (_jumpAction != null && _jumpAction.WasPressedThisFrame())
            _jumpBufferTimer = jump.bufferTime;
        else
            _jumpBufferTimer -= Time.deltaTime;
    }

    void TickWalking(Vector2 moveInput, float dt)
    {
        bool wasGrounded = _grounded;
        float fallSpeed = _velocity.y; // после Move приземление уже обнуляет вертикаль
        _coyoteTimer = _grounded ? jump.coyoteTime : _coyoteTimer - dt;

        UpdateCrouchState();

        float targetSpeed = GetTargetSpeed(moveInput) * (_body != null ? _body.MoveScale : 1f) * _burdenMove;
        Vector3 wishDir = GetWorldMoveDirection(moveInput);
        float control = _grounded ? 1f : move.airControl;
        Vector3 targetHorizontal = wishDir * targetSpeed;
        _wishPlanar = targetHorizontal;

        if (_againstWall && wishDir.sqrMagnitude > 0.0001f && Vector3.Dot(wishDir, _wallNormal) < -0.15f)
        {
            targetHorizontal = Vector3.ProjectOnPlane(targetHorizontal, _wallNormal);
            float intoWall = Vector3.Dot(_horizontalVelocity, _wallNormal);
            if (intoWall < 0f)
                _horizontalVelocity -= _wallNormal * intoWall;
        }

        Vector3 delta = _horizontalVelocity - targetHorizontal;
        bool slowing = Vector3.Dot(delta, _horizontalVelocity) > 0f;
        float scale = _body != null ? _body.MoveScale : 1f;
        float rate = scale < 0.99f || slowing ? move.deceleration : move.acceleration;
        _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHorizontal, rate * control * dt);

        if (_jumpBufferTimer > 0f && _coyoteTimer > 0f && !_isCrouching && _burdenAllowsSprint)
        {
            PerformJump();
        }
        else if (_grounded)
        {
            _velocity.y = jump.groundedStick;
        }
        else
        {
            _velocity.y += jump.gravity * dt;
        }

        _velocity.x = _horizontalVelocity.x;
        _velocity.z = _horizontalVelocity.z;

        _againstWall = false;
        Vector3 rayNormal = Vector3.zero;
        bool solidWall = wishDir.sqrMagnitude > 0.0001f && TryWallAboveStep(wishDir, out rayNormal);
        if (solidWall)
            StripIntoWall(rayNormal);
        _controller.stepOffset = solidWall ? 0f : _stepOffset;
        RememberDynamic();
        CollisionFlags flags = _controller.Move(_velocity * dt);
        _controller.stepOffset = _stepOffset;
        if (_againstWall)
            StopIntoWall();
        bool rising = _velocity.y > 0.1f;
        _grounded = !rising && ((flags & CollisionFlags.Below) != 0 || ProbeGround());

        if (!wasGrounded && _grounded)
        {
            _landingImpactSpeed = fallSpeed;
            Landed?.Invoke(fallSpeed);
        }

        // groundedStick отрицательный. если оставить его как падение, короткая ступенька звучит как удар
        if (wasGrounded && !_grounded && _velocity.y < 0f)
            _velocity.y = 0f;

        if ((flags & CollisionFlags.Above) != 0 && _velocity.y > 0f)
            _velocity.y = 0f;
    }

    void FixedUpdate()
    {
        if (_leanBody == null)
            return;

        if (_wishPlanar.sqrMagnitude < 0.04f || Vector3.Dot(_wishPlanar, _leanNormal) >= -0.15f || !Touching(_leanBody))
        {
            _leanBody = null;
            return;
        }

        // одна и та же сила веса. дверь, коробка и бочка дальше сами решают контакт
        _leanBody.AddForceAtPosition(-_leanNormal * BodyPush, _leanPoint, ForceMode.Force);
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        Rigidbody body = hit.collider.attachedRigidbody;
        bool dynamic = body != null && !body.isKinematic;
        if (hit.normal.y > 0.45f)
        {
            // сверху коробка — пол. удар контроллера в неё не пишем, иначе её выбивает из-под ног
            if (dynamic)
                RestoreDynamic(body);
            return;
        }

        Vector3 normal = hit.normal;
        normal.y = 0f;
        if (normal.sqrMagnitude < 0.0001f)
            return;

        normal.Normalize();
        if (dynamic && Vector3.Dot(_wishPlanar, normal) < -0.15f)
        {
            RestoreDynamic(body);
            _leanBody = body;
            _leanNormal = normal;
            _leanPoint = hit.point;
        }

        if (!_againstWall || Vector3.Dot(_horizontalVelocity, normal) < Vector3.Dot(_horizontalVelocity, _wallNormal))
        {
            _wallNormal = normal;
            _againstWall = true;
        }
    }

    void StopIntoWall()
    {
        StripIntoWall(_wallNormal);
    }

    void StripIntoWall(Vector3 normal)
    {
        float intoWall = Vector3.Dot(_horizontalVelocity, normal);
        if (intoWall >= 0f)
            return;

        _horizontalVelocity -= normal * intoWall;
        _velocity.x = _horizontalVelocity.x;
        _velocity.z = _horizontalVelocity.z;
    }

    bool TryWallAboveStep(Vector3 direction, out Vector3 normal)
    {
        normal = default;
        float length = direction.magnitude;
        if (length < 0.0001f)
            return false;

        Vector3 origin = transform.position + Vector3.up * (_stepOffset + _controller.skinWidth + 0.05f);
        int count = Physics.RaycastNonAlloc(origin, direction / length, _wallHits, _controller.radius + 0.12f, jump.groundMask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = _wallHits[i];
            Transform obstacle = hit.transform;
            if (obstacle == transform || obstacle.IsChildOf(transform))
                continue;

            if (hit.collider.GetComponentInParent<Door>() != null)
                continue;

            if (hit.collider.GetComponentInParent<GrabbableObject>() != null)
                continue;

            if (hit.distance >= nearest)
                continue;

            Vector3 flat = hit.normal;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f)
                continue;

            nearest = hit.distance;
            normal = flat.normalized;
            found = true;
        }

        return found;
    }

    void RememberDynamic()
    {
        _sampleCount = 0;
        Vector3 center = transform.position + _controller.center;
        float half = Mathf.Max(0.01f, _controller.height * 0.5f - _controller.radius);
        int count = Physics.OverlapCapsuleNonAlloc(
            center + Vector3.up * half,
            center - Vector3.up * half,
            _controller.radius + 0.35f,
            _nearby,
            jump.groundMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Rigidbody prop = _nearby[i].attachedRigidbody;
            if (prop == null || prop.isKinematic || _sampleCount >= _sampledBodies.Length)
                continue;

            bool seen = false;
            for (int s = 0; s < _sampleCount; s++)
            {
                if (_sampledBodies[s] != prop)
                    continue;

                seen = true;
                break;
            }

            if (seen)
                continue;

            _sampledBodies[_sampleCount] = prop;
            _sampledVelocity[_sampleCount] = prop.linearVelocity;
            _sampledSpin[_sampleCount] = prop.angularVelocity;
            _sampleCount++;
        }
    }

    void RestoreDynamic(Rigidbody prop)
    {
        for (int i = 0; i < _sampleCount; i++)
        {
            if (_sampledBodies[i] != prop)
                continue;

            prop.linearVelocity = _sampledVelocity[i];
            prop.angularVelocity = _sampledSpin[i];
            return;
        }
    }

    bool Touching(Rigidbody prop)
    {
        Vector3 center = transform.position + _controller.center;
        float half = Mathf.Max(0.01f, _controller.height * 0.5f - _controller.radius);
        int count = Physics.OverlapCapsuleNonAlloc(
            center + Vector3.up * half,
            center - Vector3.up * half,
            _controller.radius + _controller.skinWidth + 0.06f,
            _nearby,
            jump.groundMask,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            if (_nearby[i] != null && _nearby[i].attachedRigidbody == prop)
                return true;
        }

        return false;
    }

    void RecordPlanarMotion(Vector3 positionBefore, float dt)
    {
        Vector3 moved = transform.position - positionBefore;
        moved.y = 0f;
        float movedSpeed = dt > 0.0001f ? moved.magnitude / dt : 0f;
        float wished = Mathf.Sqrt(_velocity.x * _velocity.x + _velocity.z * _velocity.z);
        float speed = Mathf.Min(wished, movedSpeed);
        if (speed < StandStillSpeed || moved.sqrMagnitude < 0.0000001f)
        {
            _planarMotion = Vector3.zero;
            return;
        }

        _planarMotion = moved * (speed / moved.magnitude);
    }

    void UpdateCrouchState()
    {
        if (_wantCrouch)
        {
            _isCrouching = true;
            _targetHeight = crouch.height;
            return;
        }

        if (_isCrouching && CanStandUp())
        {
            _isCrouching = false;
            _targetHeight = crouch.standingHeight;
        }
    }

    void UpdateCrouchVisuals(float dt)
    {
        float blend = 1f - Mathf.Exp(-crouch.lerpSpeed * dt);
        float nextHeight = Mathf.Lerp(_controller.height, _targetHeight, blend);
        if (!Mathf.Approximately(nextHeight, _controller.height))
            ApplyCapsuleHeight(nextHeight);

        float targetY = EyeHeight(_isCrouching ? crouch.height : crouch.standingHeight);
        _cameraHeightY = Mathf.Lerp(_cameraHeightY, targetY, blend);
    }

    float GetTargetSpeed(Vector2 moveInput)
    {
        if (moveInput.sqrMagnitude < 0.0001f)
            return 0f;

        bool sprinting = _burdenAllowsSprint && _sprintAction != null && _sprintAction.IsPressed() && !_isCrouching && moveInput.y > 0.1f;
        if (_isCrouching)
            return move.crouchSpeed;
        return sprinting ? move.sprintSpeed : move.walkSpeed;
    }

    Vector3 GetWorldMoveDirection(Vector2 moveInput)
    {
        Vector3 dir = GetPlanarRight() * moveInput.x + GetPlanarForward() * moveInput.y;
        dir.y = 0f;
        if (dir.sqrMagnitude > 1f)
            dir.Normalize();
        return dir;
    }

    Vector3 GetPlanarForward()
    {
        return _planarForward;
    }

    Vector3 GetPlanarRight()
    {
        return _planarRight;
    }

    Vector3 GetCapsuleBottom()
    {
        return transform.position + _controller.center + Vector3.down * (_controller.height * 0.5f);
    }

    bool ProbeGround()
    {
        float radius = _controller.radius * 0.9f;
        Vector3 origin = GetCapsuleBottom() + Vector3.up * (radius + _controller.skinWidth);
        float distance = _controller.skinWidth + 0.12f;
        return Physics.SphereCast(
            origin,
            radius,
            Vector3.down,
            out _,
            distance,
            jump.groundMask,
            QueryTriggerInteraction.Ignore);
    }

    void SnapBottomToGround()
    {
        Vector3 bottom = GetCapsuleBottom();
        Vector3 origin = bottom + Vector3.up * 3f;
        var hits = Physics.RaycastAll(origin, Vector3.down, 8f, jump.groundMask, QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        float groundY = 0f;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Transform hit = hits[i].transform;
            if (hit == transform || hit.IsChildOf(transform))
                continue;
            if (hits[i].distance >= nearest)
                continue;

            nearest = hits[i].distance;
            groundY = hits[i].point.y;
            found = true;
        }

        if (!found)
            return;

        // без фильтра луч попадает в свою капсулу, и игрока подбрасывает на её высоту. skinWidth потом приподнимает, поэтому сажаем ниже на этот зазор
        float delta = groundY - _controller.skinWidth - bottom.y;
        if (Mathf.Abs(delta) > 0.001f)
            transform.position += Vector3.up * delta;
    }

    void PerformJump()
    {
        _jumpBufferTimer = 0f;
        _coyoteTimer = 0f;
        _grounded = false;
        float height = jump.height * _burdenMove;
        _velocity.y = Mathf.Sqrt(height * -2f * jump.gravity);
        Jumped?.Invoke();
    }

    bool CanStandUp()
    {
        float extraHeight = crouch.standingHeight - _controller.height;
        if (extraHeight <= 0.01f)
            return true;

        Vector3 origin = transform.position + _controller.center + Vector3.up * (_controller.height * 0.5f);
        return !Physics.SphereCast(
            origin,
            _controller.radius * 0.9f,
            Vector3.up,
            out _,
            extraHeight + 0.05f,
            jump.groundMask,
            QueryTriggerInteraction.Ignore);
    }

    float EyeHeight(float bodyHeight)
    {
        float ratio = crouch.eyeHeightRatio > 0.1f ? crouch.eyeHeightRatio : 0.91f;
        return bodyHeight * ratio;
    }

    void ApplyCapsuleHeight(float height)
    {
        float clamped = Mathf.Max(height, _controller.radius * 2f + 0.05f);
        _controller.height = clamped;
        _controller.center = new Vector3(0f, clamped * 0.5f, 0f);
        SyncBodyVisual(_controller, clamped);
    }

    void SyncBodyVisual(CharacterController cc, float height)
    {
        if (bodyVisual == null || bodyVisual == transform)
            return;

        Vector3 pos = bodyVisual.localPosition;
        pos.y = height * 0.5f;
        bodyVisual.localPosition = pos;

        float diameter = cc.radius * 2f;
        bodyVisual.localScale = new Vector3(diameter, height * 0.5f, diameter);
    }

    static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
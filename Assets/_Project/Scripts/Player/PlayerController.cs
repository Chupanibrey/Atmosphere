using System;
using UnityEngine;
using UnityEngine.InputSystem;

public enum PlayerGait
{
    Walk,
    Sprint,
    Crouch,
    Climb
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

[Serializable]
public class PlayerClimbSettings
{
    [Tooltip("Скорость по лестнице, м/с.")]
    public float speed = 1.2f;
    [Tooltip("Смещение вбок на лестнице, м/с.")]
    public float strafeSpeed = 0.6f;
    public float attachDot = 0.25f;
}

[DefaultExecutionOrder(200)]
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    enum MoveState
    {
        Walking,
        Climbing
    }

    [SerializeField] PlayerLookSettings look = new();
    [SerializeField] PlayerMoveSettings move = new();
    [SerializeField] PlayerJumpSettings jump = new();
    [SerializeField] PlayerCrouchSettings crouch = new();
    [SerializeField] PlayerClimbSettings climb = new();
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

    MoveState _state = MoveState.Walking;
    Vector3 _velocity;
    Vector3 _horizontalVelocity;
    Vector3 _wallBlockDir;
    bool _blockedByWall;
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
    Ladder _nearbyLadder;
    Ladder _activeLadder;
    Ladder _suppressLadder;
    Vector3 _cameraRestLocalPos;
    float _cameraHeightY;
    float _landingImpactSpeed;
    Vector3 _bobOffset;
    Vector3 _bobEuler;
    Vector3 _leanOffset;
    Vector3 _leanEuler;

    public bool HasCamera => look.cameraPivot != null && look.cameraPivot != transform;
    public bool IsGrounded => _grounded;
    public bool IsCrouching => _isCrouching;
    public bool IsClimbing => _state == MoveState.Climbing;
    public bool IsSprinting => _isSprinting;
    public Vector3 Velocity => _velocity;
    public float PlanarSpeed
    {
        get
        {
            float x = _velocity.x;
            float z = _velocity.z;
            return Mathf.Sqrt(x * x + z * z);
        }
    }
    public float Pitch => _pitch;
    public float CameraHeightY => _cameraHeightY;
    public Vector3 CameraRestLocalPos => _cameraRestLocalPos;

    public PlayerGait CurrentGait
    {
        get
        {
            if (IsClimbing)
                return PlayerGait.Climb;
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
                PlayerGait.Climb => climb.speed,
                PlayerGait.Crouch => move.crouchSpeed,
                PlayerGait.Sprint => move.sprintSpeed,
                _ => move.walkSpeed
            };
        }
    }

    // Отрицательная: это скорость падения в момент касания пола.
    public event Action<float> Landed;

    public event Action Jumped;

    public float ConsumeLandingImpact()
    {
        // Шаги этот вызов не делают, им хватает Landed. Иначе один удар съедается дважды.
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

        HandleLook(lookInput);
        CachePlanarAxes();
        HandleCrouchInput();
        UpdateJumpBuffer();
        TickAbilities(dt);

        if (!TryAbilityMovement(moveInput, dt))
        {
            if (_state == MoveState.Climbing)
                TickClimbing(moveInput, dt);
            else
                TickWalking(moveInput, dt);
        }

        _isSprinting = _sprintAction != null && _sprintAction.IsPressed() && !_isCrouching && !IsClimbing;
        UpdateCrouchVisuals(dt);
    }

    void LateUpdate()
    {
        if (!HasCamera)
            return;

        Vector3 pos = _cameraRestLocalPos;
        // В приседе формула капсулы сажает камеру слишком низко, берём глаза модели.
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

    void OnTriggerEnter(Collider other)
    {
        Ladder ladder = ResolveLadder(other);
        if (ladder != null)
            _nearbyLadder = ladder;
    }

    void OnTriggerStay(Collider other)
    {
        Ladder ladder = ResolveLadder(other);
        if (ladder != null)
            _nearbyLadder = ladder;
    }

    void OnTriggerExit(Collider other)
    {
        Ladder ladder = ResolveLadder(other);
        if (ladder == null)
            return;

        if (_nearbyLadder == ladder)
            _nearbyLadder = null;

        if (_suppressLadder == ladder)
            _suppressLadder = null;

        // Пока лезем, выход из зоны отпускает. После прыжка лестницу уже отпустили, скорость не трогаем.
        if (_activeLadder == ladder)
            ExitLadder();
    }

    static Ladder ResolveLadder(Collider other)
    {
        return other != null ? other.GetComponentInParent<Ladder>() : null;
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

        transform.Rotate(0f, lookInput.x * look.mouseSensitivity, 0f, Space.World);
        _pitch = Mathf.Clamp(_pitch - lookInput.y * look.mouseSensitivity, look.minPitch, look.maxPitch);
    }

    void HandleCrouchInput()
    {
        if (_crouchAction == null || _state == MoveState.Climbing)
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
        float fallSpeed = _velocity.y; // до Move: после приземления вертикаль уже обнулена
        _coyoteTimer = _grounded ? jump.coyoteTime : _coyoteTimer - dt;

        TryAttachToLadder(moveInput);
        if (_state == MoveState.Climbing)
            return;

        UpdateCrouchState();

        float targetSpeed = GetTargetSpeed(moveInput) * (_body != null ? _body.MoveScale : 1f);
        Vector3 wishDir = GetWorldMoveDirection(moveInput);
        float control = _grounded ? 1f : move.airControl;
        Vector3 targetHorizontal = wishDir * targetSpeed;
        if (_blockedByWall)
        {
            if (wishDir.sqrMagnitude < 0.0001f || Vector3.Dot(wishDir.normalized, _wallBlockDir) <= 0.35f)
                _blockedByWall = false;
            else
                targetHorizontal = Vector3.ProjectOnPlane(targetHorizontal, _wallBlockDir);
        }

        Vector3 delta = _horizontalVelocity - targetHorizontal;
        bool slowing = Vector3.Dot(delta, _horizontalVelocity) > 0f;
        float scale = _body != null ? _body.MoveScale : 1f;
        float rate = scale < 0.99f || slowing ? move.deceleration : move.acceleration;
        _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, targetHorizontal, rate * control * dt);

        if (_jumpBufferTimer > 0f && _coyoteTimer > 0f && !_isCrouching)
        {
            PerformJump();
        }
        else if (_grounded)
        {
            _velocity.y = jump.groundedStick; // лёгкое вдавливание, чтобы не дребезжать на плоскости
        }
        else
        {
            _velocity.y += jump.gravity * dt;
        }

        _velocity.x = _horizontalVelocity.x;
        _velocity.z = _horizontalVelocity.z;

        Vector3 positionBeforeMove = transform.position;
        CollisionFlags flags = _controller.Move(_velocity * dt);
        StopAgainstWall(flags, positionBeforeMove, dt);
        bool rising = _velocity.y > 0.1f;
        _grounded = !rising && ((flags & CollisionFlags.Below) != 0 || ProbeGround());

        if (!wasGrounded && _grounded)
        {
            _landingImpactSpeed = fallSpeed;
            Landed?.Invoke(fallSpeed);
        }

        // groundedStick тут −8. Если унести его в падение, короткая ступенька звучит как удар.
        if (wasGrounded && !_grounded && _velocity.y < 0f)
            _velocity.y = 0f;

        if ((flags & CollisionFlags.Above) != 0 && _velocity.y > 0f)
            _velocity.y = 0f;
    }

    void StopAgainstWall(CollisionFlags flags, Vector3 positionBeforeMove, float dt)
    {
        if (dt < 0.0001f || (flags & CollisionFlags.Sides) == 0)
        {
            if (_blockedByWall && dt >= 0.0001f)
            {
                Vector3 movedClear = transform.position - positionBeforeMove;
                movedClear.y = 0f;
                if (movedClear.magnitude / dt > 0.2f)
                    _blockedByWall = false;
            }

            return;
        }

        float intended = _horizontalVelocity.magnitude;
        if (intended < 0.2f)
            return;

        Vector3 moved = transform.position - positionBeforeMove;
        moved.y = 0f;
        float actual = moved.magnitude / dt;
        if (actual >= intended * 0.7f)
        {
            _blockedByWall = false;
            return;
        }

        // Иначе бег в стену оставляет скорость, и шаг крутится на месте.
        Vector3 pushDir = _horizontalVelocity / intended;
        _horizontalVelocity = moved / dt;
        _velocity.x = _horizontalVelocity.x;
        _velocity.z = _horizontalVelocity.z;
        if (actual < 0.25f)
        {
            _blockedByWall = true;
            _wallBlockDir = pushDir;
        }
    }

    void TickClimbing(Vector2 moveInput, float dt)
    {
        if (_activeLadder == null)
        {
            ExitLadder();
            return;
        }

        Vector3 up = _activeLadder.ClimbUp;
        Vector3 right = _activeLadder.ClimbRight;
        if (_jumpAction != null && _jumpAction.WasPressedThisFrame())
        {
            LeaveLadder(-_activeLadder.AttachDirection, true);
            return;
        }

        if (moveInput.y > 0.2f && NearLadderTop())
        {
            if (_activeLadder.TryGetRail(transform.position, Vector3.zero, out LadderRail rail))
                MountLadderTop(rail);
            return;
        }

        // Свободный ход: вверх и вбок, без притягивания к оси.
        Vector3 climbVelocity = up * moveInput.y * climb.speed + right * moveInput.x * climb.strafeSpeed;
        _horizontalVelocity = Vector3.ProjectOnPlane(climbVelocity, Vector3.up);
        _velocity = climbVelocity;
        _controller.Move(_velocity * dt);
        _grounded = false;
    }

    bool NearLadderTop()
    {
        if (_activeLadder == null || !_activeLadder.TryGetRail(transform.position, Vector3.zero, out LadderRail rail))
            return false;

        Vector3 span = rail.top - rail.bottom;
        float length = span.magnitude;
        if (length < 0.05f)
            return false;

        float along = Vector3.Dot(transform.position - rail.bottom, span / length);
        return along >= length - _controller.height * 0.45f;
    }

    void TryAttachToLadder(Vector2 moveInput)
    {
        if (_nearbyLadder == null || _suppressLadder == _nearbyLadder || moveInput.sqrMagnitude < 0.01f)
            return;

        Vector3 wishDir = GetWorldMoveDirection(moveInput);
        float towardsLadder = Vector3.Dot(wishDir, _nearbyLadder.AttachDirection);
        float lookingAtLadder = Vector3.Dot(GetPlanarForward(), _nearbyLadder.AttachDirection);
        // Мимо боком не цепляемся.
        if (towardsLadder < climb.attachDot && lookingAtLadder < climb.attachDot && moveInput.y <= 0.1f)
            return;

        _activeLadder = _nearbyLadder;
        _suppressLadder = null;
        _state = MoveState.Climbing;
        _wantCrouch = false;
        _isCrouching = false;
        _jumpBufferTimer = 0f;
        _velocity = Vector3.zero;
        _horizontalVelocity = Vector3.zero;
        _targetHeight = crouch.standingHeight;
    }

    void MountLadderTop(LadderRail rail)
    {
        Vector3 span = rail.top - rail.bottom;
        Vector3 up = span.sqrMagnitude > 0.0001f ? span.normalized : Vector3.up;
        Vector3 inward = Vector3.ProjectOnPlane(-rail.outward, Vector3.up);
        if (inward.sqrMagnitude < 0.0001f)
            inward = -rail.outward;
        inward.Normalize();

        float inset = Mathf.Clamp(rail.thickness * 0.5f, 0.05f, Mathf.Max(0.05f, rail.thickness - 0.05f));
        Vector3 feet = rail.top + inward * inset + up * (_controller.skinWidth + 0.04f);
        Vector3 probe = feet + up * (_controller.height + 0.3f);
        if (Physics.Raycast(probe, -up, out RaycastHit hit, _controller.height + 1.4f, jump.groundMask, QueryTriggerInteraction.Ignore))
        {
            if (Vector3.Dot(hit.point - rail.top, up) > -0.35f)
                feet = hit.point + up * (_controller.skinWidth + 0.03f);
        }

        _suppressLadder = _activeLadder;
        _controller.enabled = false;
        transform.position = feet;
        _controller.enabled = true;
        ExitLadder();
        _velocity = Vector3.zero;
        _horizontalVelocity = Vector3.zero;
        _grounded = true;
    }

    void LeaveLadder(Vector3 outward, bool jump)
    {
        _suppressLadder = _activeLadder;
        _velocity = Vector3.zero;
        _horizontalVelocity = Vector3.zero;
        ExitLadder();
        if (!jump)
            return;

        PerformJump();
        Vector3 away = Vector3.ProjectOnPlane(outward, Vector3.up);
        if (away.sqrMagnitude > 0.0001f)
        {
            away.Normalize();
            _velocity += away * 1.4f;
            _horizontalVelocity = new Vector3(_velocity.x, 0f, _velocity.z);
        }
    }

    void ExitLadder()
    {
        _activeLadder = null;
        _state = MoveState.Walking;
        if (_suppressLadder == null)
        {
            _velocity = Vector3.zero;
            _horizontalVelocity = Vector3.zero;
        }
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

        bool sprinting = _sprintAction != null && _sprintAction.IsPressed() && !_isCrouching && moveInput.y > 0.1f;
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

        // Свой коллайдер ближе пола, без фильтра игрок улетает на высоту капсулы.
        // skinWidth потом всё равно приподнимает, поэтому сажаем ниже на этот зазор.
        float delta = groundY - _controller.skinWidth - bottom.y;
        if (Mathf.Abs(delta) > 0.001f)
            transform.position += Vector3.up * delta;
    }

    void PerformJump()
    {
        _jumpBufferTimer = 0f;
        _coyoteTimer = 0f;
        _grounded = false;
        _velocity.y = Mathf.Sqrt(jump.height * -2f * jump.gravity); // из высоты, не «сила прыжка»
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
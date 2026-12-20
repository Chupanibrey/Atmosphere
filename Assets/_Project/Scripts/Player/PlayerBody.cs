using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class PlayerBodyFit
{
    [Tooltip("Масштаб модели.")]
    public float modelScale = 0.887f;

    [Tooltip("Подъём модели над капсулой, м.")]
    public float feetLift;

    [Tooltip("Насколько камера выносится вперёд от глаз, м.")]
    public float eyeForward = 0.12f;

    [Tooltip("Наклон подошвы, градусы. У этой модели носок смотрит вдоль up кости.")]
    public float solePitch = -20f;

    [Tooltip("Наклон пальцев, градусы.")]
    public float toePitch = 20f;

    [Tooltip("Доля наклона взгляда, которую берёт шея.")]
    [Range(0f, 1f)]
    public float neckPitchShare = 0.25f;

    [Tooltip("Доля наклона взгляда, которую берёт голова.")]
    [Range(0f, 1f)]
    public float headPitchShare = 0.45f;
}

[DefaultExecutionOrder(150)]
[RequireComponent(typeof(PlayerController))]
public class PlayerBody : MonoBehaviour
{
    const float FallDelay = 0.18f;
    const float FallDropSpeed = 3f;
    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int ClipDistanceId = Shader.PropertyToID("_ClipDistance");

    const float HideNearCamera = 0.03f;
    const float AnkleClearanceFallback = 0.07f;
    const string HeadLayer = "PlayerHead";

    [SerializeField] GameObject model;
    [SerializeField] RuntimeAnimatorController controller;
    [SerializeField] PlayerBodyFit fit = new();

    PlayerController _player;
    Animator _animator;
    Transform _character;
    bool _crouchSent;
    bool _backSent;
    bool _groundedSent;
    bool _fallSent;
    bool _hasPlant;
    bool _leftGround;
    float _rateSent = -1f;
    float _airRateSent = -1f;
    Vector3 _plantPosition;
    Transform _neck;
    Transform _head;
    Transform _hips;
    Transform _spine;
    Transform _chest;
    Transform _upperChest;
    Transform _leftUpper;
    Transform _leftLower;
    Transform _leftFoot;
    Transform _rightUpper;
    Transform _rightLower;
    Transform _rightFoot;
    Transform _leftToes;
    Transform _rightToes;
    float _moveYaw;
    float _moveYawVelocity;
    int _yawParts = 1;
    bool _inTransition;
    AnimatorStateInfo _currentState;
    AnimatorStateInfo _nextState;
    float _ankleClearance = AnkleClearanceFallback;
    bool _ankleCalibrated;
    Transform _leftEye;
    Transform _rightEye;
    Material[] _bodyMaterials;
    Vector3 _eyeLocal;
    bool _hasEye;
    float _airTime;
    bool _airGraph;
    static Shader _bodyShader;

    void Awake()
    {
        fit ??= new PlayerBodyFit();
        _player = GetComponent<PlayerController>();
        Spawn();
    }

    void OnEnable()
    {
        _player.Jumped += OnJumped;
    }

    void OnDisable()
    {
        _player.Jumped -= OnJumped;
        if (_animator != null)
            _animator.speed = 1f;
    }

    void OnDestroy()
    {
        if (_animator != null)
            _animator.speed = 1f;

        if (_bodyMaterials == null)
            return;

        for (int i = 0; i < _bodyMaterials.Length; i++)
        {
            if (_bodyMaterials[i] != null)
                Destroy(_bodyMaterials[i]);
        }
    }

    public bool TryGetEyeLocal(out Vector3 local)
    {
        local = _eyeLocal;
        return _hasEye;
    }

    public bool TryGetFeet(out Transform left, out Transform right)
    {
        left = _leftFoot;
        right = _rightFoot;
        return left != null || right != null;
    }

    public float MoveScale { get; private set; } = 1f;

    void Update()
    {
        if (_animator == null)
            return;

        ReadLayer();
        bool crouching = _player.IsCrouching;
        float planar = _player.PlanarSpeed;

        _animator.SetFloat(PlayerAnim.SpeedHash, crouching ? 0f : planar, 0.12f, Time.deltaTime);
        if (crouching != _crouchSent)
        {
            _crouchSent = crouching;
            _animator.SetBool(PlayerAnim.CrouchHash, crouching);
        }

        float rate = crouching ? planar : 1f;
        if (crouching)
            _animator.SetFloat(PlayerAnim.RateHash, rate, 0.12f, Time.deltaTime);
        else if (_rateSent != 1f)
            _animator.SetFloat(PlayerAnim.RateHash, 1f);
        _rateSent = rate;

        // иначе медленный шаг либо молчит, либо клип крутится как обычная ходьба и шаг звучит втрое чаще
        float pace = 1f;
        if (_player.IsGrounded && planar > 0.05f)
        {
            float gait = Mathf.Max(0.2f, _player.CurrentGaitSpeed);
            pace = Mathf.Clamp(planar / gait, 0.08f, 1.15f);
        }
        _animator.speed = pace;

        bool back = WantsBack(crouching);
        if (back != _backSent)
        {
            _backSent = back;
            _animator.SetBool(PlayerAnim.BackHash, back);
        }

        UpdateAir();
        MoveScale = LandingMoveScale();
    }

    bool WantsBack(bool crouching)
    {
        if (crouching || !_player.IsGrounded)
            return false;

        Vector3 motion = _player.PlanarMotion;
        float speed = motion.magnitude;
        if (speed < 0.2f)
            return false;

        // Назад отдельный клип, корпус туда не крутим.
        return Vector3.Dot(motion / speed, transform.forward) < -0.2f;
    }

    void OnJumped()
    {
        if (_animator == null)
            return;

        _airGraph = true;
        _leftGround = false;
        _hasPlant = false;
        _groundedSent = false;
        _airRateSent = 1f;
        _airTime = 0f;
        _animator.SetBool(PlayerAnim.GroundedHash, false);
        _animator.SetFloat(PlayerAnim.AirRateHash, 1f);
        _animator.ResetTrigger(PlayerAnim.JumpHash);
        _animator.SetTrigger(PlayerAnim.JumpHash);
    }

    void UpdateAir()
    {
        bool grounded = _player.IsGrounded;
        if (grounded)
            _airTime = 0f;
        else
            _airTime += Time.deltaTime;
        // мелкая ступенька не падение
        // Мелкая ступенька не падение.
        bool falling = _airTime > FallDelay && _player.Velocity.y < -FallDropSpeed;
        if (falling)
            _airGraph = true;

        if (grounded != _groundedSent)
        {
            _groundedSent = grounded;
            _animator.SetBool(PlayerAnim.GroundedHash, grounded);
        }

        if (falling != _fallSent)
        {
            _fallSent = falling;
            _animator.SetBool(PlayerAnim.FallHash, falling);
        }
    }

    void SetAirRate(float rate)
    {
        if (rate == _airRateSent)
            return;

        _airRateSent = rate;
        _animator.SetFloat(PlayerAnim.AirRateHash, rate);
    }

    void LateUpdate()
    {
        if (_animator != null)
            ReadLayer();

        FollowJump();
        PlantSoles();
        SettleCrouchFeet();
        TurnLegsToMove();
        CacheEyes();

        float pitch = Mathf.Clamp(_player.Pitch, -75f, 65f);
        if (Mathf.Abs(pitch) >= 0.01f)
        {
            Vector3 right = transform.right;
            if (_neck != null)
                _neck.rotation = Quaternion.AngleAxis(pitch * fit.neckPitchShare, right) * _neck.rotation;
            if (_head != null)
                _head.rotation = Quaternion.AngleAxis(pitch * fit.headPitchShare, right) * _head.rotation;
        }

        ApplyPeekLean();
    }

    void ReadLayer()
    {
        _inTransition = _animator.IsInTransition(0);
        _currentState = _animator.GetCurrentAnimatorStateInfo(0);
        if (_inTransition)
            _nextState = _animator.GetNextAnimatorStateInfo(0);
    }

    void FollowJump()
    {
        if (!_airGraph || _animator == null)
            return;
        // контроллер к этому кадру уже обновил землю, в Update она ещё прошлая
        // В Update земля ещё прошлая, контроллер уже обновился.
        bool grounded = _player.IsGrounded;
        if (!grounded)
            _leftGround = true;

        if (_inTransition)
        {
            // касание пола важнее того, что клип ещё смешивается в полёт
            if (_leftGround && grounded && _nextState.shortNameHash != PlayerAnim.LandState)
            {
                _airGraph = false;
                _animator.CrossFadeInFixedTime(PlayerAnim.LandState, 0.08f);
            }

            return;
        }

        int hash = _currentState.shortNameHash;
        if (hash != PlayerAnim.JumpHash && hash != PlayerAnim.FallState && hash != PlayerAnim.FallingIdleState)
            return;

        if (_leftGround && grounded)
        {
            _airGraph = false;
            _animator.CrossFadeInFixedTime(PlayerAnim.LandState, 0.08f);
            return;
        }
        // отрыв не режем. в падение только если к концу клипа всё ещё в воздухе
        // Отрыв не обрываем. В падение только если к концу клипа всё ещё в воздухе.
        if (hash == PlayerAnim.JumpHash && _currentState.normalizedTime >= 0.98f)
            _animator.CrossFadeInFixedTime(PlayerAnim.FallState, 0.1f);
    }

    float LandingMoveScale()
    {
        if (_animator == null)
            return 1f;

        if (_inTransition)
        {
            if (_nextState.shortNameHash == PlayerAnim.LandState)
                return Recover(_nextState.normalizedTime);
            if (_currentState.shortNameHash == PlayerAnim.LandState)
                return Recover(_currentState.normalizedTime);
            return 1f;
        }

        if (_currentState.shortNameHash != PlayerAnim.LandState)
            return 1f;

        return Recover(_currentState.normalizedTime);
    }

    static float Recover(float norm)
    {
        // Шаг только когда уже встал, не посередине удара.
        float t = Mathf.InverseLerp(0.82f, 1f, norm);
        return t * t * (3f - 2f * t);
    }

    void PlantSoles()
    {
        if (_character == null || _player == null)
            return;

        if (!_player.IsGrounded || AirPose())
        {
            _hasPlant = false;
            return;
        }

        Vector3 position = transform.position;
        if (!_ankleCalibrated && !_player.IsCrouching && !InCrouchState())
            RememberAnkleClearance(position.y + _character.localPosition.y);
        // На месте пол тот же.
        if (_hasPlant && (position - _plantPosition).sqrMagnitude < 0.000001f)
            return;

        Vector3 origin = position + Vector3.up * 0.35f;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2f, ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore))
            return;

        _hasPlant = true;
        _plantPosition = position;

        float gap = position.y + _character.localPosition.y - hit.point.y;
        if (Mathf.Abs(gap) < 0.001f)
            return;

        var pos = _character.localPosition;
        pos.y -= gap;
        _character.localPosition = pos;
    }

    void RememberAnkleClearance(float modelY)
    {
        if (_ankleCalibrated)
            return;

        float lowest = LowestAnkleY();
        if (lowest > 10000f)
            return;

        float clearance = lowest - modelY;
        if (clearance < 0.02f || clearance > 0.2f)
            return;

        _ankleClearance = clearance;
        _ankleCalibrated = true;
    }

    float LowestAnkleY()
    {
        float lowest = float.MaxValue;
        if (_leftFoot != null)
            lowest = _leftFoot.position.y;
        if (_rightFoot != null && _rightFoot.position.y < lowest)
            lowest = _rightFoot.position.y;
        return lowest;
    }

    bool InCrouchState()
    {
        if (_animator == null)
            return false;

        if (_inTransition)
        {
            if (_currentState.shortNameHash == PlayerAnim.CrouchState || _nextState.shortNameHash == PlayerAnim.CrouchState)
                return true;
            return false;
        }

        return _currentState.shortNameHash == PlayerAnim.CrouchState;
    }

    void SettleCrouchFeet()
    {
        if (_player == null || !_player.IsGrounded || AirPose())
            return;
        if (!_player.IsCrouching && !InCrouchState())
            return;

        SettleLeg(_leftUpper, _leftLower, _leftFoot, true);
        SettleLeg(_rightUpper, _rightLower, _rightFoot, false);
    }

    void SettleLeg(Transform hip, Transform knee, Transform foot, bool left)
    {
        if (hip == null || knee == null || foot == null)
            return;

        Vector3 ankle = foot.position;
        Vector3 origin = new Vector3(ankle.x, transform.position.y + 0.35f, ankle.z);
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2f, ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore))
            return;

        Vector3 ground = hit.normal.y > 0.65f ? hit.normal : Vector3.up;
        float floor = hit.point.y + _ankleClearance;
        bool near = ankle.y < floor + 0.2f;
        bool folded = Vector3.Dot(foot.up, Vector3.up) < -0.45f;
        if (!near && !folded && !FootFacesBack(foot))
            return;

        if (near && Mathf.Abs(ankle.y - floor) > 0.004f)
        {
            ankle.y = floor;
            BendKnee(hip, knee, foot, ankle);
        }

        LayFoot(foot, FootAim(left, ground), ground, left);
    }

    void TurnLegsToMove()
    {
        if (_hips == null || _spine == null || _player == null)
            return;

        float target = 0f;
        Vector3 motion = _player.PlanarMotion;
        float speed = motion.magnitude;
        bool steer = !_player.IsCrouching && _player.IsGrounded && !AirPose();
        if (steer && speed > 0.2f)
        {
            Vector3 direction = motion / speed;
            // Шаг назад уже смотрит в -forward, доворачиваем его, а не разворачиваем корпус.
            Vector3 facing = Vector3.Dot(direction, transform.forward) < -0.2f
                ? -transform.forward
                : transform.forward;
            // 90° на одном суставе ломает поясницу.
            target = Vector3.SignedAngle(facing, direction, Vector3.up);
            target = Mathf.Clamp(target, -35f, 35f);
        }

        _moveYaw = Mathf.SmoothDampAngle(_moveYaw, target, ref _moveYawVelocity, 0.1f);
        if (Mathf.Abs(_moveYaw) < 0.05f)
            return;
        // грудь компенсирует поворот ног, иначе камера уезжает вместе с тазом
        // Грудь компенсирует поворот ног, иначе камера уезжает вместе с тазом.
        Vector3 pivot = transform.position;
        _hips.RotateAround(pivot, Vector3.up, _moveYaw);
        float step = -_moveYaw / _yawParts;
        _spine.RotateAround(pivot, Vector3.up, step);
        if (_chest != null)
            _chest.RotateAround(pivot, Vector3.up, step);
        if (_upperChest != null)
            _upperChest.RotateAround(pivot, Vector3.up, step);
    }

    void ApplyPeekLean()
    {
        if (_player == null)
            return;

        if (_character != null)
            _character.localRotation = Quaternion.identity;

        if (_hips == null)
            return;

        float side = _player.LeanOffset.x;
        if (Mathf.Abs(side) < 0.0001f)
            return;

        float bend = Mathf.Atan2(side, 1.6f) * Mathf.Rad2Deg;
        Vector3 leftPos = default;
        Vector3 rightPos = default;
        Quaternion leftRot = default;
        Quaternion rightRot = default;
        if (_leftFoot != null)
        {
            leftPos = _leftFoot.position;
            leftRot = _leftFoot.rotation;
        }

        if (_rightFoot != null)
        {
            rightPos = _rightFoot.position;
            rightRot = _rightFoot.rotation;
        }

        _hips.RotateAround(transform.position, transform.forward, bend);
        // таз уже сдвинут, стопы оставляем на месте, иначе подошва уходит в пол
        // Таз уехал, стопы оставляем где стояли, иначе подошва уходит в пол.
        if (_leftFoot != null)
            _leftFoot.SetPositionAndRotation(leftPos, leftRot);
        if (_rightFoot != null)
            _rightFoot.SetPositionAndRotation(rightPos, rightRot);
    }

    Vector3 FootAim(bool left, Vector3 groundNormal)
    {
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, groundNormal);
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f)
            return transform.forward;

        float yaw = left ? 16f : -16f;
        return Quaternion.AngleAxis(yaw, groundNormal) * forward.normalized;
    }

    bool FootFacesBack(Transform foot)
    {
        Vector3 toes = Vector3.ProjectOnPlane(foot.up, Vector3.up);
        if (toes.sqrMagnitude < 0.01f)
            return true;

        return Vector3.Dot(toes.normalized, transform.forward) < 0.2f;
    }

    static void BendKnee(Transform hip, Transform knee, Transform foot, Vector3 target)
    {
        Vector3 hipPos = hip.position;
        Vector3 kneePos = knee.position;
        float upper = Vector3.Distance(hipPos, kneePos);
        float lower = Vector3.Distance(kneePos, foot.position);
        if (upper < 0.001f || lower < 0.001f)
            return;

        Vector3 toTarget = target - hipPos;
        float reach = toTarget.magnitude;
        float max = upper + lower - 0.001f;
        float min = Mathf.Abs(upper - lower) + 0.001f;
        reach = Mathf.Clamp(reach, min, max);
        if (toTarget.sqrMagnitude < 0.0001f)
            toTarget = Vector3.down;
        toTarget = toTarget.normalized * reach;

        Vector3 bend = Vector3.ProjectOnPlane(kneePos - hipPos, toTarget);
        if (bend.sqrMagnitude < 0.0001f)
            bend = Vector3.Cross(toTarget, hip.right);
        if (bend.sqrMagnitude < 0.0001f)
            return;

        float adjacent = (upper * upper - lower * lower + reach * reach) / (2f * reach);
        float height = Mathf.Sqrt(Mathf.Max(upper * upper - adjacent * adjacent, 0f));
        Vector3 kneeTarget = hipPos + toTarget.normalized * adjacent + bend.normalized * height;

        hip.rotation = Quaternion.FromToRotation(kneePos - hipPos, kneeTarget - hipPos) * hip.rotation;
        knee.rotation = Quaternion.FromToRotation(foot.position - knee.position, target - knee.position) * knee.rotation;
    }

    void LayFoot(Transform foot, Vector3 toes, Vector3 groundNormal, bool left)
    {
        if (toes.sqrMagnitude < 0.0001f)
            return;

        if (groundNormal.sqrMagnitude < 0.0001f)
            groundNormal = Vector3.up;
        // у этой модели носок смотрит вдоль up кости, не вдоль forward
        // У этой модели носок смотрит вдоль up кости. Так пятка и носок на одной высоте.
        var solePitch = Quaternion.Euler(fit.solePitch, 0f, 0f);
        foot.rotation = Quaternion.LookRotation(groundNormal.normalized, toes.normalized) * solePitch;
        Transform toe = left ? _leftToes : _rightToes;
        if (toe != null)
            toe.localRotation = Quaternion.Euler(fit.toePitch, 0f, 0f);
    }

    bool AirPose()
    {
        if (_animator == null)
            return false;

        if (_inTransition)
            return IsAir(_nextState);

        return IsAir(_currentState);
    }

    static bool IsAir(AnimatorStateInfo state)
    {
        int hash = state.shortNameHash;
        return hash == PlayerAnim.JumpHash || hash == PlayerAnim.FallState || hash == PlayerAnim.FallingIdleState || hash == PlayerAnim.LandState;
    }

    void CacheEyes()
    {
        _hasEye = false;
        if (_leftEye == null && _rightEye == null)
            return;

        Vector3 world = _leftEye != null && _rightEye != null
            ? (_leftEye.position + _rightEye.position) * 0.5f
            : (_leftEye != null ? _leftEye.position : _rightEye.position);
        _eyeLocal = transform.InverseTransformPoint(world);
        _eyeLocal.z += fit.eyeForward;
        _hasEye = true;
    }

    void Spawn()
    {
        if (model == null)
            return;

        var instance = Instantiate(model, transform);
        instance.name = "Character";
        _character = instance.transform;
        _character.localPosition = new Vector3(0f, fit.feetLift, 0f);
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one * fit.modelScale;

        _bodyShader ??= Shader.Find("Atmosphere/FirstPersonBody");
        var created = new List<Material>(8);
        BindHierarchy(instance.transform, created);
        _bodyMaterials = created.ToArray();

        IgnoreHeadLayer();

        _animator = instance.GetComponentInChildren<Animator>();
        if (_animator != null)
        {
            if (controller != null)
                _animator.runtimeAnimatorController = controller;
            _animator.applyRootMotion = false;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _animator.SetFloat(PlayerAnim.RateHash, 1f);
            BindHumanoid();
        }
        // Глаз в аватаре нет — сажаем камеру в голову.
        if (_leftEye == null && _rightEye == null)
            _leftEye = _head;
    }
    // Humanoid сначала. Имена из BindHierarchy остаются, только если аватар кость не разметил.
    void BindHumanoid()
        // имена из BindHierarchy остаются, если аватар эту кость не отдал
    {
        if (_animator == null || !_animator.isHuman)
            return;

        _neck = Bone(HumanBodyBones.Neck) ?? _neck;
        _head = Bone(HumanBodyBones.Head) ?? _head;
        _leftEye = Bone(HumanBodyBones.LeftEye) ?? _leftEye;
        _rightEye = Bone(HumanBodyBones.RightEye) ?? _rightEye;
        _leftUpper = Bone(HumanBodyBones.LeftUpperLeg);
        _leftLower = Bone(HumanBodyBones.LeftLowerLeg);
        _leftFoot = Bone(HumanBodyBones.LeftFoot);
        _rightUpper = Bone(HumanBodyBones.RightUpperLeg);
        _rightLower = Bone(HumanBodyBones.RightLowerLeg);
        _rightFoot = Bone(HumanBodyBones.RightFoot);
        _leftToes = Bone(HumanBodyBones.LeftToes);
        _rightToes = Bone(HumanBodyBones.RightToes);
        _hips = Bone(HumanBodyBones.Hips);
        _spine = Bone(HumanBodyBones.Spine);
        _chest = Bone(HumanBodyBones.Chest);
        _upperChest = Bone(HumanBodyBones.UpperChest);
        _yawParts = 1;
        if (_chest != null)
            _yawParts++;
        if (_upperChest != null)
            _yawParts++;
    }

    Transform Bone(HumanBodyBones bone)
    {
        return _animator.GetBoneTransform(bone);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        var source = controller;
        if (source is AnimatorOverrideController over)
            source = over.runtimeAnimatorController;

        if (source is not UnityEditor.Animations.AnimatorController animator)
            return;

        var have = new HashSet<string>();
        var parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
            have.Add(parameters[i].name);

        for (int i = 0; i < PlayerAnim.Parameters.Length; i++)
        {
            string name = PlayerAnim.Parameters[i];
            if (!have.Contains(name))
                Debug.LogWarning($"PlayerBody: в контроллере нет параметра {name}.", this);
        }
    }
#endif
    // В игре голову не рисуем, чтобы не лезла в камеру. В сцене и в тенях она есть.
    void IgnoreHeadLayer()
        // голову не рисует только игровая камера. в сцене и в тенях она остаётся
    {
        int layer = LayerMask.NameToLayer(HeadLayer);
        if (layer < 0)
            return;

        var cameras = GetComponentsInChildren<Camera>(true);
        int mask = ~(1 << layer);
        for (int i = 0; i < cameras.Length; i++)
            cameras[i].cullingMask &= mask;
    }

    void BindHierarchy(Transform node, List<Material> created)
    {
        // Запасной путь: аватар мог не разметить шею, голову или глаза.
        switch (node.name)
        {
            case "Neck1":
                _neck = node;
                break;
            case "Neck":
                _neck ??= node;
                break;
            case "Head":
                _head = node;
                break;
            case "LeftEye":
                _leftEye = node;
                break;
            case "RightEye":
                _rightEye = node;
                break;
        }

        if (node.TryGetComponent(out Renderer renderer))
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (renderer is SkinnedMeshRenderer skin)
                skin.updateWhenOffscreen = true;

            if (IsHidden(node.name))
                ConcealFromPlayer(renderer);
            else if (_bodyShader != null)
                renderer.materials = HideInterior(renderer.sharedMaterials, created);
        }

        for (int i = 0; i < node.childCount; i++)
            BindHierarchy(node.GetChild(i), created);
    }

    static Material[] HideInterior(Material[] source, List<Material> created)
    {
        var next = new Material[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            var material = new Material(_bodyShader);
            CopySurface(source[i], material);
            material.SetFloat(ClipDistanceId, HideNearCamera);
            created.Add(material);
            next[i] = material;
        }

        return next;
    }

    static void CopySurface(Material source, Material destination)
    {
        if (source == null)
            return;

        if (source.HasProperty(BaseMapId))
            destination.SetTexture(BaseMapId, source.GetTexture(BaseMapId));
        else if (source.HasProperty(MainTexId))
            destination.SetTexture(BaseMapId, source.GetTexture(MainTexId));

        if (source.HasProperty(BaseColorId))
            destination.SetColor(BaseColorId, source.GetColor(BaseColorId));
        else if (source.HasProperty(ColorId))
            destination.SetColor(BaseColorId, source.GetColor(ColorId));

        if (!source.HasProperty(BumpMapId))
            return;

        var bump = source.GetTexture(BumpMapId);
        if (bump == null)
            return;

        destination.SetTexture(BumpMapId, bump);
        destination.EnableKeyword("_NORMALMAP");
    }

    static void ConcealFromPlayer(Renderer renderer)
    {
        int layer = LayerMask.NameToLayer(HeadLayer);
        if (layer < 0)
        {
            renderer.enabled = false;
            return;
        }

        renderer.gameObject.layer = layer;
    }

    static bool IsHidden(string name)
    {
        return name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("hair", System.StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("eyeball", System.StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("teeth", System.StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("lash", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

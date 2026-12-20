using UnityEngine;

[RequireComponent(typeof(PlayerController))]
[RequireComponent(typeof(PlayerBody))]
[DefaultExecutionOrder(220)]
public class PlayerFootsteps : MonoBehaviour
{
    [SerializeField] FootstepClips defaultClips;
    [SerializeField] FootstepClips[] surfaces;
    [Range(0f, 1f)] [SerializeField] float walkVolume = 0.6f;
    [SerializeField] float sprintVolumeMul = 1.35f;
    [SerializeField] float crouchVolumeMul = 0.45f;
    [SerializeField] float volumeJitter = 0.12f;
    [SerializeField] Vector2 pitchRange = new(0.94f, 1.06f);
    [SerializeField] LayerMask groundMask = ~0;

    const int Voices = 4;

    PlayerController _player;
    PlayerBody _body;
    PlayerHeadBob _bob;
    AudioSource[] _voices;
    int _voice;
    int _lastStep = -1;
    int _lastLand = -1;
    float _lastY;
    float _airStartY;
    bool _wasGrounded = true;
    float _blockBobStep;
    float _stepPhase;
    bool _hasStepPhase;
    Animator _animator;
    readonly RaycastHit[] _hits = new RaycastHit[8];

    void Awake()
    {
        int ignoreRay = LayerMask.NameToLayer("Ignore Raycast");
        if (ignoreRay >= 0)
            groundMask &= ~(1 << ignoreRay);
        _player = GetComponent<PlayerController>();
        _body = GetComponent<PlayerBody>();
        _bob = GetComponent<PlayerHeadBob>();
        var root = new GameObject("Footstep Voices");
        root.transform.SetParent(transform, false);
        root.hideFlags = HideFlags.HideInHierarchy;

        _voices = new AudioSource[Voices];
        for (int i = 0; i < Voices; i++)
        {
            var source = root.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            source.priority = 128;
            _voices[i] = source;
        }

        _lastY = transform.position.y;
        _airStartY = _lastY;
    }

    void LateUpdate()
    {
        float y = transform.position.y;
        float rise = y - _lastY;
        bool grounded = _player.IsGrounded;

        if (_wasGrounded && !grounded)
            _airStartY = _lastY;

        // вверх за кадр — ступенька. вниз в этом же диапазоне уже приземление, не второй шаг
        if (grounded && rise >= 0.1f && rise <= 0.45f)
            PlayStair();

        _wasGrounded = grounded;
        _lastY = y;
        TrackClip();
    }

    // 0.02 и 0.52 — постановка стоп в этом клипе. темп задаёт animator.speed
    void TrackClip()
    {
        if (_animator == null)
            _animator = GetComponentInChildren<Animator>();
        if (_animator == null || !_player.IsGrounded || _player.PlanarSpeed <= 0.05f || Time.time < _blockBobStep)
        {
            _hasStepPhase = false;
            return;
        }

        AnimatorStateInfo state = _animator.IsInTransition(0)
            ? _animator.GetNextAnimatorStateInfo(0)
            : _animator.GetCurrentAnimatorStateInfo(0);
        int hash = state.shortNameHash;
        bool stepping = hash == PlayerAnim.LocomotionState || hash == PlayerAnim.CrouchState || hash == PlayerAnim.WalkBackState;
        if (!stepping)
        {
            _hasStepPhase = false;
            return;
        }

        float phase = state.normalizedTime;
        if (!_hasStepPhase)
        {
            _stepPhase = phase;
            _hasStepPhase = true;
            return;
        }

        float from = Repeat01(_stepPhase);
        float to = Repeat01(phase);
        float span = to - from;
        if (span < 0f)
            span += 1f;
        _stepPhase = phase;
        if (span <= 0f || span > 0.35f)
            return;

        float end = from + span;
        if (Crossed(from, end, 0.02f) || Crossed(from, end, 0.52f))
            PlayStep();
    }

    static float Repeat01(float value)
    {
        float fraction = value % 1f;
        return fraction < 0f ? fraction + 1f : fraction;
    }

    static bool Crossed(float from, float to, float mark)
    {
        return from < mark && to >= mark;
    }

    void OnEnable()
    {
        if (_player != null)
            _player.Landed += OnLanded;
    }

    void OnDisable()
    {
        if (_player != null)
            _player.Landed -= OnLanded;
    }

    void PlayStep()
    {
        float gaitMul = _player.CurrentGait switch
        {
            PlayerGait.Sprint => sprintVolumeMul,
            PlayerGait.Crouch => crouchVolumeMul,
            _ => 1f
        };

        Play(Resolve().Steps, ref _lastStep, walkVolume * gaitMul);
    }

    void PlayStair()
    {
        _blockBobStep = Time.time + 0.22f;
        PlayStep();
    }

    void OnLanded(float fallSpeed)
    {
        float drop = _airStartY - transform.position.y;
        if (drop >= 0.1f && drop <= 0.5f)
        {
            PlayStair();
            return;
        }

        var settings = _bob != null ? _bob.Settings : null;
        float min = settings != null ? settings.landingMinVelocity : 2.5f;
        float max = settings != null ? settings.landingMaxVelocity : 7f;
        if (-fallSpeed < min)
            return;

        float impact = Mathf.InverseLerp(min, max, -fallSpeed);
        var clips = Resolve();
        AudioClip[] land = clips.Lands.Length > 0 ? clips.Lands : clips.Steps;
        Play(land, ref _lastLand, Mathf.Lerp(walkVolume, 1f, impact));
    }

    FootstepClips Resolve()
    {
        if (!TryHitGround(out RaycastHit hit))
            return defaultClips;

        var overrideSurface = hit.collider.GetComponentInParent<FootstepSurface>();
        if (overrideSurface != null && overrideSurface.HasClips)
            return overrideSurface.Clips;

        string material = hit.collider.sharedMaterial != null ? hit.collider.sharedMaterial.name : string.Empty;
        string tag = hit.collider.tag;
        string name = hit.collider.name;

        if (surfaces != null)
        {
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (surfaces[i].Matches(material, tag, name))
                    return surfaces[i];
            }
        }

        return defaultClips;
    }

    bool TryHitGround(out RaycastHit hit)
    {
        hit = default;
        float radius = 0.12f;
        Vector3 origin = transform.position + Vector3.up * (radius + 0.05f);
        int count = Physics.SphereCastNonAlloc(
            origin,
            radius,
            Vector3.down,
            _hits,
            0.4f,
            groundMask,
            QueryTriggerInteraction.Ignore);

        float nearest = float.PositiveInfinity;
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            Transform other = _hits[i].transform;
            if (other == null || other == transform || other.IsChildOf(transform))
                continue;

            if (_hits[i].distance >= nearest)
                continue;

            nearest = _hits[i].distance;
            hit = _hits[i];
            found = true;
        }

        return found;
    }

    void Play(AudioClip[] clips, ref int last, float volume)
    {
        if (clips == null || clips.Length == 0)
            return;

        int index = Random.Range(0, clips.Length);
        if (clips.Length > 1 && index == last)
            index = (index + 1 + Random.Range(0, clips.Length - 1)) % clips.Length;
        last = index;

        AudioSource source = _voices[_voice];
        _voice = (_voice + 1) % _voices.Length;
        source.pitch = Random.Range(pitchRange.x, pitchRange.y);
        source.clip = clips[index];
        source.volume = Mathf.Clamp01(volume * (1f + Random.Range(-volumeJitter, volumeJitter)));
        source.Play();
    }
}

[System.Serializable]
public class FootstepClips
{
    [Tooltip("Имена Physic Material, тега или объекта. Пусто — не участвует в подборе.")]
    public string[] names;
    public AudioClip[] steps;
    public AudioClip[] lands;

    public AudioClip[] Steps => steps ?? System.Array.Empty<AudioClip>();
    public AudioClip[] Lands => lands ?? System.Array.Empty<AudioClip>();

    public bool Matches(string material, string tag, string objectName)
    {
        if (names == null)
            return false;

        for (int i = 0; i < names.Length; i++)
        {
            string key = names[i];
            if (string.IsNullOrEmpty(key))
                continue;

            if (Contains(material, key) || Contains(tag, key) || Contains(objectName, key))
                return true;
        }

        return false;
    }

    static bool Contains(string value, string key)
    {
        return !string.IsNullOrEmpty(value)
            && value.IndexOf(key, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

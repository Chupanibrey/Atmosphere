using UnityEngine;
using UnityEngine.InputSystem;

// Пульт поста управляет только въездом. Питание здания от него не зависит.
[RequireComponent(typeof(BoxCollider))]
[DefaultExecutionOrder(220)]
public sealed class CheckpointGate : MonoBehaviour
{
    [SerializeField] Camera view;
    [SerializeField] Rigidbody gate;
    [SerializeField] Transform openPosition;
    [SerializeField, Min(0.1f)] float speed = 1.65f;
    [SerializeField, Min(0.1f)] float reach = 2.4f;

    [SerializeField] AudioSource relay;
    [SerializeField] AudioSource drive;

    BoxCollider button;
    int mask;
    bool opening;

    void Awake()
    {
        button = GetComponent<BoxCollider>();
        mask = ~LayerMask.GetMask("Ignore Raycast", "PlayerHead", "UI");
        PlayerActions.Ensure();
    }

    void LateUpdate()
    {
        if (opening || !view || !gate || !openPosition || Time.timeScale <= 0f)
            return;

        var grab = PlayerActions.Grab;
        if (!(grab?.WasPressedThisFrame() ?? Mouse.current?.leftButton.wasPressedThisFrame ?? false))
            return;

        // Только первое попадание. Удержание захвата при переносе коробки не нажимает кнопку.
        var eye = view.transform;
        if (!Physics.Raycast(eye.position, eye.forward, out var hit, reach, mask,
                QueryTriggerInteraction.Ignore) || hit.collider != button)
            return;

        opening = true;
        if (relay) relay.Play();
        if (drive) drive.Play();
        transform.localPosition += Vector3.down * 0.014f;
    }

    void FixedUpdate()
    {
        if (!opening)
            return;

        var next = Vector3.MoveTowards(gate.position, openPosition.position, speed * Time.fixedDeltaTime);
        gate.MovePosition(next);
        if (next == openPosition.position)
            enabled = false;
    }
}

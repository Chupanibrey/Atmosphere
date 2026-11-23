using UnityEngine;

// Новые штуки игрока сюда, а не новыми if в контроллере.
// TryOverrideMovement = true, если этот кадр ходить уже не надо (карабканье и похожее).
public abstract class PlayerAbility : MonoBehaviour
{
    public PlayerController Player { get; private set; }

    public void Bind(PlayerController player)
    {
        Player = player;
    }

    public virtual void Tick(float dt) { }

    public virtual bool TryOverrideMovement(Vector2 moveInput, float dt)
    {
        return false;
    }
}

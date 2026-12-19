using UnityEngine;

public class FootstepSurface : MonoBehaviour
{
    [SerializeField] FootstepClips clips;

    public FootstepClips Clips => clips;
    public bool HasClips => clips != null && clips.Steps.Length > 0;
}

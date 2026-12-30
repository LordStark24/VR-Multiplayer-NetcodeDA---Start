using UnityEngine;

// Update occurs before Animator evaluation; LateUpdate occurs afterwards.
// Owns the disabled VRIK solver's update, so it cannot run twice in a frame.
[DefaultExecutionOrder(10000), DisallowMultipleComponent]
public sealed class TTArchetypeIKLoop : MonoBehaviour
{
    public TTArchetypeLocalPlayer Owner { get; set; }
    private void Update() { if (Owner != null && Owner.isActiveAndEnabled) Owner.FixFrame(); }
    private void LateUpdate() { if (Owner != null && Owner.isActiveAndEnabled) Owner.SolveFrame(); }
}

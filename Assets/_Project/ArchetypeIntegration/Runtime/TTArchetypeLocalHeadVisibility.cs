using UnityEngine;

// LOCAL generated avatar only. This is not attached to any network prefab.
// Head/face/hair can share a renderer with clothing at reduced LODs; disabling
// that renderer would hide body geometry. Collapse only the mapped head subtree
// AFTER all animation and IK, and restore before the next animation update.
[DefaultExecutionOrder(11000), DisallowMultipleComponent]
public sealed class TTArchetypeLocalHeadVisibility : MonoBehaviour
{
    public TTArchetypeLocalPlayer Owner { get; set; }
    private Transform head;
    private Vector3 authoredScale;
    private bool hidden;

    public void Bind(Animator animator)
    {
        ClearTarget();
        if (animator == null || !animator.isHuman) return;
        head = animator.GetBoneTransform(HumanBodyBones.Head);
        if (head != null) authoredScale = head.localScale;
    }

    public void RestoreForAnimation()
    {
        if (!hidden) return;
        if (head != null) head.localScale = authoredScale;
        hidden = false;
    }

    public void ClearTarget()
    {
        RestoreForAnimation();
        head = null;
    }

    private void LateUpdate()
    {
        if (Owner == null || !Owner.isActiveAndEnabled || !Owner.IsReady ||
            Owner.IsApplying || !Owner.hideLocalHead || head == null)
        {
            RestoreForAnimation();
            return;
        }
        // Read the actual authored/animated scale each frame, preserving the
        // creator's head-size setting rather than resetting it to (1,1,1).
        authoredScale = head.localScale;
        head.localScale = Vector3.zero;
        hidden = true;
    }

    private void OnDisable() => RestoreForAnimation();
    private void OnDestroy() => ClearTarget();
}

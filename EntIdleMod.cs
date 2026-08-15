using Godot;

// EntIdleMod.cs — holds a standing ent's LOWER BODY still while its arms keep swinging.
//
// The ent's only baked clip is the chibi SKIP, and playing it slower for an idle does not make it an idle: the legs
// still stride and the hips still bounce (this clip carries 11u of vertical hip travel, 5.4x a normal walk), so a
// stationary ent appeared to skip on the spot. Zeroing the animation instead would drop it into a T-pose and throw
// away the arm swing, which is the one part of the clip an idle actually wants.
//
// So the clip keeps playing and this pins the parts that must not move. A SkeletonModifier3D runs AFTER the
// AnimationPlayer has posed the skeleton, so writing the legs and hips back toward their REST transform overrides the
// stride while leaving every bone it does not touch — the arms, the shoulders, the head — animating normally.
//
// It is driven by a 0..1 scalar rather than a switch so a stopping ent settles instead of snapping, and at Idle 0 it
// returns immediately: a walking ent pays nothing for this beyond the null check.
public partial class EntIdleMod : SkeletonModifier3D
{
    public float Idle = 0f;                                  // 0 = moving (clip untouched), 1 = standing (lower body pinned)
    public int[] Still = System.Array.Empty<int>();          // hips + both legs/feet/toes

    public override void _ProcessModificationWithDelta(double delta)
    {
        var sk = GetSkeleton();
        if (sk == null || Idle <= 0.001f || Still.Length == 0) return;
        float k = Mathf.Clamp(Idle, 0f, 1f);
        for (int i = 0; i < Still.Length; i++)
        {
            int b = Still[i];
            if (b < 0) continue;
            var rest = sk.GetBoneRest(b);
            sk.SetBonePoseRotation(b, sk.GetBonePoseRotation(b).Slerp(rest.Basis.GetRotationQuaternion(), k));
            // Position matters as much as rotation here: the hip bounce is TRANSLATION, so pinning only the rotation
            // would leave a standing ent bobbing up and down on the spot.
            sk.SetBonePosePosition(b, sk.GetBonePosePosition(b).Lerp(rest.Origin, k));
        }
    }
}

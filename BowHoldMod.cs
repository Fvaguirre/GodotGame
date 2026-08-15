using Godot;

// Keeps the marksman's bow in his LEFT hand.
//
// The obvious way — a BoneAttachment3D plus a hand-tuned rotation offset — needs somebody to know the hand bone's
// local axis convention, and nothing in this project ever established it (BossGestureMod sidesteps the same problem by
// deriving the palm direction from forearm→hand POSITIONS rather than the bone's rotation). So the bow's orientation is
// built from bone positions too, which are unambiguous:
//
//   +Z (riser, the side away from the archer) = forearm → hand, i.e. straight out along the extended bow arm
//   +Y (limbs)                                = world up, with the arm component removed, so the bow stands upright
//                                               but still tilts as the arm does
//   +X                                        = the remaining lateral axis
//
// That matches the frame the GLB was authored into (limbs +Y, string −Z), so the string ends up facing back toward him
// and the riser he's gripping faces the target — with no magic numbers to re-tune if the rig is ever re-exported.
//
// A SkeletonModifier3D runs AFTER the AnimationMixer, so the poses read here are the frame's final ones — the same
// reason the boss's hand orbs live in a modifier instead of Creature's tick.
public partial class BowHoldMod : SkeletonModifier3D
{
    public Node3D Bow;
    public int Hand = -1, Fore = -1;
    public float GripOffset = 0f;   // slide along the arm axis so the grip sits in the palm, not on the wrist bone
    public float Size = 1f;         // world height of the bow (the GLB is authored 1.0 tall)

    public override void _ProcessModificationWithDelta(double delta)
    {
        var sk = GetSkeleton();
        if (sk == null || Bow == null || !GodotObject.IsInstanceValid(Bow) || Hand < 0) return;

        var g = sk.GlobalTransform;
        Vector3 h = g * sk.GetBoneGlobalPose(Hand).Origin;
        Vector3 fwd = Vector3.Forward;
        if (Fore >= 0)
        {
            Vector3 f = g * sk.GetBoneGlobalPose(Fore).Origin;
            var d = h - f;
            if (d.LengthSquared() > 0.000001f) fwd = d.Normalized();
        }

        // upright, minus whatever component runs along the arm (Gram-Schmidt)
        Vector3 up = Vector3.Up - fwd * Vector3.Up.Dot(fwd);
        if (up.LengthSquared() < 0.0001f) up = Vector3.Forward - fwd * Vector3.Forward.Dot(fwd);   // arm straight up/down
        if (up.LengthSquared() < 0.0001f) return;
        up = up.Normalized();
        Vector3 right = up.Cross(fwd);
        if (right.LengthSquared() < 0.0001f) return;
        right = right.Normalized();

        // Basis columns are the local axes: X → right, Y → limbs, Z → riser/out along the arm.
        // Written as a GLOBAL transform, so the size has to be carried explicitly — reading it back off Bow.Scale would
        // fold in whatever scale the parent chain happens to have.
        var basis = new Basis(right, up, fwd);
        Bow.GlobalTransform = new Transform3D(basis.Scaled(new Vector3(Size, Size, Size)), h + fwd * GripOffset);
    }
}

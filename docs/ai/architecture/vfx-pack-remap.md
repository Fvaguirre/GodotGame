# Remapping an authored VFX pack asset onto a new shape

How to take an effect from a bought VFX pack (`assets/vfx/`) and reuse it on geometry it was never
authored for — e.g. the cursed-violet **tornado** became Cortège's **sphere** (`DoomOrb.cs`).

The point is to reuse the pack's *technique and materials*, not to instance its scene. Instancing an
authored effect drags its authored SHAPE along with it: the tornado is a ground-anchored funnel, so
dropping it inside an orb left its base ring hanging underneath as a detached disc.

## The procedure

**1. Read the `.tscn`, don't instance it.** The scene file is the recipe. For each `MeshInstance3D`
note its mesh, its `ShaderMaterial`, and every `shader_parameter/*`. The layer *stack* is the effect —
typically 3 sheets with independent speeds/scales so they shear past each other.

**2. Read the shader the materials point at.** Pack shaders are usually `VisualShader` `.tres` files;
the generated GLSL is stored in a `code = "..."` block inside, so you can read it directly. Two things
decide whether a remap is even possible:

- **Does the fragment stage use `UV`, or object/world position?** UV-space effects remap to any mesh
  with sane UVs. A sphere's UVs are lat/long, so a funnel's "around" axis becomes the equator and its
  "up" axis becomes pole-to-pole — the churn transfers unchanged.
- **What's the `render_mode`?** It tells you what the look structurally depends on. `blend_mix` +
  `ALPHA_SCISSOR_THRESHOLD` + `depth_draw_opaque` is an *opaque mass punched full of holes* — you see
  inner layers through gaps in the outer one. That cannot be reproduced additively at all.

**3. Copy the parameter sets verbatim first, then tune.** Take the pack's actual gradients and
speed/scale pairs before inventing your own. Get it on screen looking like the pack, *then* diverge.

**4. Re-shape only what the new geometry needs.** Drop what existed to shape the old form, and add
what the new form needs. Sphere-specific fixes used here:
- **Offset each layer's poles.** Sphere UVs pinch at the poles; roll each layer onto a different axis
  (`Rotation` of 90° about X / Z) so the pinches never coincide and no single knot survives.
- **Drop the UV shaping masks** (see the trap below).

## Traps that cost real time here

- **UV-space masks are the #1 remap killer.** `Texture_substract` / `Texture_add` fade to *black* at
  the ends to stop a funnel terminating in a hard cap. Alpha is `noise * substract + add`, so if UV
  doesn't read as expected on the new mesh, alpha is **exactly zero** and the scissor discards every
  fragment. Result: a valid material, **no shader error**, `status: passed`, and nothing on screen.
  A ball has no extremities to mask — use flat constant textures and the effect stops depending on the
  mesh's UV layout entirely.
- **Alpha is the trim, not the effect.** The churn you see is the **colour ramp indexed by the noise**
  (`Gradient_Color_1D`), not alpha flickering. Feed `Texture_add` a real baseline so the body stays
  solid; let the scissor only fray the fringe. Using the scissor to carve the body leaves "a couple of
  swirls on an invisible sphere".
- **Never stack `blend_add` layers.** They sum before the tonemap and clip to white, and additive can
  never draw a dark fringe — so the silhouette always dissolves into pale haze instead of reading as
  mass. See `[[emissive-light-colors-clip-white]]`; keep the hot ramp stop a *saturated* colour with a
  low green channel, never near-white.
- **A `ShaderMaterial` with a null `Shader` renders nothing and logs nothing.** Indistinguishable from
  "tuned wrong". `GD.PushError` on a failed `GD.Load` so it can't masquerade as an art problem.
- **Alpha-blended layers sharing an origin don't distance-sort.** Set an explicit ascending
  `RenderPriority` per layer so they resolve outside-in (and high enough to sort over pond water).

## Validating a remap

The scenario world reseeds every run, so a mechanical capture lands behind a rock or inside fog at
random — three separate "it's invisible" readings here were the *backdrop*, not the effect. Give the
scenario a dedicated **beauty leg**: lift the caster well above the terrain and shoot the effect
against open sky, where a silhouette either reads or it doesn't. See
`AiTestRunner.DoomOrbScenario` leg (4), and `architecture/ai-test-harness.md`.

Capture the effect at both ends of any state it drives (full vs. nearly-spent), since "it visibly
empties" is a claim about the shader that no mechanical assertion can check.

## Worked example

`DoomOrb.cs` — tornado → sphere. Shader
`assets/vfx/shaders/tornado/s_master_fire2_treshold_ds.tres`, scene read for the recipe:
`assets/vfx/scenes/tornado/VFX_Tornado_cursed_violet.tscn`.

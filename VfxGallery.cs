using Godot;
using System.Collections.Generic;

// VFX GALLERY — every authored effect laid out on a clean flat stage, playing on loop, grouped by what it IS.
//
// Judging 127 effects by adding each to a stack and muting the rest is unworkable. This borrows the collider
// editor's trick instead: hide the live world, build a flat platform far above it, and stand the whole category
// out in a grid so they can be compared side by side while they play.
//
// Grouping is by inferred CATEGORY, not by pack — every ring from every pack belongs next to every other ring.
public class VfxGallery
{
    public class Cat { public string Name; public readonly List<VfxScenes.Entry> Items = new(); }

    private static List<Cat> _cats;

    // keyword -> category. First match wins, so the specific rules have to come before the loose ones.
    private static readonly (string key, string cat)[] Rules =
    {
        ("tornado", "Tornado / vortex"), ("vortex", "Tornado / vortex"), ("whirl", "Tornado / vortex"),
        ("portal", "Portal / gate"), ("gate", "Portal / gate"),
        ("shield", "Shield / ward"), ("hex", "Shield / ward"), ("barrier", "Shield / ward"),
        ("lightning", "Lightning"), ("thunder", "Lightning"), ("electric", "Lightning"), ("ray", "Lightning"),
        ("explosion", "Explosion"), ("_exp", "Explosion"), ("blast", "Explosion"),
        ("hit", "Impact / hit"), ("impact", "Impact / hit"), ("spark", "Impact / hit"),
        ("trail", "Trail"),
        ("level", "Level-up / buff"), ("aura", "Level-up / buff"), ("buff", "Level-up / buff"),
        ("fire", "Fire"), ("flame", "Fire"), ("ember", "Fire"), ("lava", "Fire"),
        ("puff", "Smoke / puff"), ("smoke", "Smoke / puff"), ("cloud", "Smoke / puff"),
        ("gas", "Smoke / puff"), ("dust", "Smoke / puff"), ("steam", "Smoke / puff"),
        ("ring", "Ring / shockwave"), ("shock", "Ring / shockwave"), ("wave", "Ring / shockwave"),
        ("ball", "Projectile"), ("hadouken", "Projectile"), ("bolt", "Projectile"),
        ("missile", "Projectile"), ("magic", "Projectile"), ("proj", "Projectile"),
    };

    public static List<Cat> Cats
    {
        get
        {
            if (_cats != null) return _cats;
            var map = new Dictionary<string, Cat>();
            foreach (var e in VfxScenes.All)
            {
                string low = (e.Pack + " " + e.Label).ToLower();
                string cat = "Other";
                foreach (var (k, c) in Rules)
                    if (low.Contains(k)) { cat = c; break; }
                if (!map.TryGetValue(cat, out var g)) { g = new Cat { Name = cat }; map[cat] = g; }
                g.Items.Add(e);
            }
            _cats = new List<Cat>(map.Values);
            _cats.Sort((a, b) => b.Items.Count.CompareTo(a.Items.Count));   // fullest categories first
            return _cats;
        }
    }
}

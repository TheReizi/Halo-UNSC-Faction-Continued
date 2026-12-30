using RimWorld;
using UnityEngine;
using Verse;

namespace HaloUNSC.Emplacements
{
    public sealed class Muzzle : DefModExtension
    {
        // Tiles from the middle of the turret to the end of the barrel.
        public float distance = 1f;
        // Replaces the verb's muzzleFlashScale, which always draws the flash in the middle of the turret.
        public float flashScale;
    }

    // The game launches a turret's bullets from the middle of the turret. This one starts at the end of the barrel.
    public sealed class MuzzleBullet : Bullet
    {
        public override void Launch(Thing launcher, Vector3 origin, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget,
            ProjectileHitFlags hitFlags, bool preventFriendlyFire = false, Thing equipment = null, ThingDef targetCoverDef = null)
        {
            var muzzle = def.GetModExtension<Muzzle>();
            if (muzzle != null)
            {
                // The gun is drawn pointing at the target's cell, also when the shot goes wide.
                Vector3 aim = (intendedTarget.Cell.ToVector3Shifted() - origin).Yto0();
                // Never start past a target right in front of the gun.
                float room = (usedTarget.Cell.ToVector3Shifted() - origin).MagnitudeHorizontal() - 0.5f;
                origin += aim.normalized * Mathf.Clamp(room, 0f, muzzle.distance);
                if (muzzle.flashScale > 0f) FleckMaker.Static(origin, Map, FleckDefOf.ShotFlash, muzzle.flashScale);
            }
            base.Launch(launcher, origin, usedTarget, intendedTarget, hitFlags, preventFriendlyFire, equipment, targetCoverDef);
        }
    }
}
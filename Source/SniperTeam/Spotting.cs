using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace HaloUNSC.SniperTeam
{
    // One step of the bonus: at this distance or farther, add this much to the chance to hit.
    public sealed class SpottingStep
    {
        public float distance;
        public float bonus;
    }

    public sealed class CompProperties_Spotting : CompProperties
    {
        public JobDef job;
        public float shooterRadius = 5f;
        public float viewRange = 65f;
        public float enemyTooClose = 12f;
        public int ticksToSpot = 90;
        // Extra chance to hit on the next shot after a miss.
        public float correction = 0f;
        // From near to far.
        public List<SpottingStep> steps = new List<SpottingStep>();

        public CompProperties_Spotting()
        {
            compClass = typeof(Comp_Spotting);
        }

        public float BonusAt(float distance)
        {
            float bonus = 0f;
            for (int i = 0; i < steps.Count && distance >= steps[i].distance; i++) bonus = steps[i].bonus;
            return bonus;
        }
    }

    // On the binoculars: while worn in a fight, looks for a nearby shooter to help.
    public sealed class Comp_Spotting : ThingComp
    {
        // Combat Extended uses its own hit calculation, so spotting would only cost the spotter's shots.
        private static readonly bool Supported = !ModsConfig.IsActive("CETeam.CombatExtended") && !ModsConfig.IsActive("CETeam.CombatExtended_copy");

        public CompProperties_Spotting Props => (CompProperties_Spotting)props;

        public override void CompTick()
        {
            if (!Supported || !parent.IsHashIntervalTick(30)) return;
            var pawn = (parent as Apparel)?.Wearer;
            if (pawn == null || !pawn.Spawned || !Free(pawn)) return;
            if (!FindShooter(pawn, out var shooter, out var target)) return;
            var job = JobMaker.MakeJob(Props.job, target, shooter);
            pawn.jobs.StartJob(job, JobCondition.InterruptForced);
        }

        private static bool Free(Pawn pawn)
        {
            var job = pawn.CurJob;
            if (job == null || pawn.Downed || pawn.InMentalState || pawn.Faction == null) return false;
            if (pawn.IsColonistPlayerControlled)
            {
                // Only a drafted pawn that is standing by, so spotting never replaces a player's order.
                if (!pawn.Drafted || job.def != JobDefOf.Wait_Combat) return false;
            }
            else if (job.def != JobDefOf.Wait_Combat && job.def != JobDefOf.AttackStatic && (job.def != JobDefOf.Goto || job.exitMapOnArrival)) return false;
            var verb = (pawn.stances.curStance as Stance_Busy)?.verb;
            return (verb == null || verb.state != VerbState.Bursting) && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Sight);
        }

        // The partner first, then whoever has the longest range.
        private bool FindShooter(Pawn pawn, out Pawn shooter, out Thing target)
        {
            shooter = null;
            target = null;
            var partner = HediffComp_TeamBond.On(pawn)?.partner;
            float best = 0f;
            int cells = GenRadial.NumCellsInRadius(Props.shooterRadius);
            for (int i = 1; i < cells; i++)
            {
                var cell = pawn.Position + GenRadial.RadialPattern[i];
                if (!cell.InBounds(pawn.Map)) continue;
                var things = cell.GetThingList(pawn.Map);
                for (int j = 0; j < things.Count; j++)
                {
                    if (!(things[j] is Pawn other) || other.Faction != pawn.Faction || Spotting.HasSpotter(other)) continue;
                    var aim = Spotting.TargetOf(other, out var verb);
                    if (aim == null) continue;
                    float score = other == partner ? float.MaxValue : verb.EffectiveRange;
                    if (score <= best || !CanWatch(pawn, other, aim)) continue;
                    best = score;
                    shooter = other;
                    target = aim;
                }
            }
            return shooter != null && !ShouldFight(pawn);
        }

        public bool CanWatch(Pawn pawn, Pawn shooter, Thing target)
        {
            return target.Spawned && target.Map == pawn.Map && target.HostileTo(pawn)
                && Props.BonusAt(shooter.Position.DistanceTo(target.Position)) > 0f
                && pawn.Position.InHorDistOf(target.Position, Props.viewRange)
                && GenSight.LineOfSight(pawn.Position, target.Position, pawn.Map, true);
        }

        // Shooting does far more than spotting, so only spot when there is nobody the spotter could shoot.
        public bool ShouldFight(Pawn pawn)
        {
            var verb = pawn.equipment?.PrimaryEq?.PrimaryVerb;
            float range = verb == null || verb.IsMeleeAttack ? 0f : verb.EffectiveRange;
            var enemies = pawn.Map.attackTargetsCache.GetPotentialTargetsFor(pawn);
            for (int i = 0; i < enemies.Count; i++)
            {
                var position = enemies[i].Thing.Position;
                bool close = position.InHorDistOf(pawn.Position, Props.enemyTooClose);
                if (!close && !position.InHorDistOf(pawn.Position, range) || enemies[i].ThreatDisabled(pawn)) continue;
                if (close || GenSight.LineOfSight(pawn.Position, position, pawn.Map, true)) return true;
            }
            return false;
        }
    }

    // The spotter stands still and doesn't shoot. Target A is the enemy, target B the shooter.
    public sealed class JobDriver_Spot : JobDriver
    {
        private const int LostAfter = 180;

        private int watched;
        private int idle;
        private bool missed;
        private Comp_Spotting comp;

        public Thing Target => job.targetA.Thing;
        public Pawn Shooter => job.targetB.Thing as Pawn;
        public Comp_Spotting Comp => comp ?? (comp = FindComp());
        public bool Ready => Comp != null && watched >= Comp.Props.ticksToSpot;
        // The last shot at this target missed, so the spotter calls out a correction for the next one.
        public bool Missed => missed;

        public void SawShot(bool miss)
        {
            missed = miss;
        }

        private Comp_Spotting FindComp()
        {
            var worn = pawn.apparel?.WornApparel;
            for (int i = 0; worn != null && i < worn.Count; i++)
            {
                var found = worn[i].TryGetComp<Comp_Spotting>();
                if (found != null) return found;
            }
            return null;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return true;
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            AddFinishAction(delegate
            {
                Spotting.Remove(this);
                pawn.Drawer.renderer.SetAllGraphicsDirty();
            });
            var watch = ToilMaker.MakeToil("Spot");
            watch.handlingFacing = true;
            watch.defaultCompleteMode = ToilCompleteMode.Never;
            watch.initAction = delegate
            {
                pawn.pather.StopDead();
                pawn.Drawer.renderer.SetAllGraphicsDirty();
                Spotting.Add(this);
            };
            watch.tickIntervalAction = Watch;
            yield return watch;
        }

        private void Watch(int delta)
        {
            watched += delta;
            if (Target != null) pawn.rotationTracker.FaceTarget(Target);
            if (!pawn.IsHashIntervalTick(15, delta)) return;
            // After loading a game the list below is empty.
            Spotting.Add(this);
            if (!StillGood()) EndJobWith(JobCondition.Incompletable);
        }

        private bool StillGood()
        {
            var shooter = Shooter;
            if (Comp == null || comp.parent.ParentHolder != pawn.apparel) return false;
            if (shooter == null || !shooter.Spawned || shooter.Downed || shooter.Map != pawn.Map || shooter.Faction != pawn.Faction) return false;
            if (!shooter.Position.InHorDistOf(pawn.Position, comp.Props.shooterRadius)) return false;
            // Someone else already helps this shooter, or the shooter put the gun away to spot.
            if (!Spotting.IsSpotterOf(shooter, this) || shooter.jobs?.curDriver is JobDriver_Spot) return false;

            var aim = Spotting.TargetOf(shooter, out _);
            if (aim == null) idle += 15;
            else
            {
                idle = 0;
                if (aim != Target)
                {
                    job.targetA = aim;
                    watched = 0;
                    missed = false;
                }
            }
            return idle < LostAfter && Target != null && comp.CanWatch(pawn, shooter, Target)
                && !(Target is Pawn enemy && (enemy.Dead || enemy.Downed)) && !comp.ShouldFight(pawn);
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref watched, "watched");
            Scribe_Values.Look(ref idle, "idle");
            Scribe_Values.Look(ref missed, "missed");
        }
    }

    // Who is being helped right now. Only one spotter per shooter, so bonuses never add up.
    public static class Spotting
    {
        private static readonly Dictionary<Pawn, JobDriver_Spot> Active = new Dictionary<Pawn, JobDriver_Spot>();
        private static Game game;

        private static bool Working(JobDriver_Spot driver)
        {
            return driver.pawn.Spawned && driver.pawn.jobs?.curDriver == driver;
        }

        public static bool HasSpotter(Pawn shooter)
        {
            return game == Current.Game && Active.TryGetValue(shooter, out var driver) && Working(driver);
        }

        public static bool IsSpotterOf(Pawn shooter, JobDriver_Spot driver)
        {
            return Active.TryGetValue(shooter, out var current) && current == driver;
        }

        public static void Add(JobDriver_Spot driver)
        {
            if (game != Current.Game)
            {
                // Another save was loaded.
                Active.Clear();
                game = Current.Game;
            }
            var shooter = driver.Shooter;
            if (shooter != null && !HasSpotter(shooter)) Active[shooter] = driver;
        }

        public static void Remove(JobDriver_Spot driver)
        {
            var shooter = driver.Shooter;
            if (shooter != null && Active.TryGetValue(shooter, out var current) && current == driver) Active.Remove(shooter);
        }

        // The enemy a pawn is shooting at with a weapon that spotting can help.
        public static Thing TargetOf(Pawn pawn, out Verb verb)
        {
            verb = null;
            if (pawn.Downed || !(pawn.stances?.curStance is Stance_Busy stance) || !stance.focusTarg.HasThing) return null;
            verb = stance.verb;
            if (verb == null || verb.IsMeleeAttack || verb.verbProps.ForcedMissRadius > 0.5f || !verb.verbProps.canGoWild) return null;
            return stance.focusTarg.Thing;
        }

        private static JobDriver_Spot Watching(Thing shooter, Thing target)
        {
            if (Active.Count == 0 || !(shooter is Pawn pawn) || !Active.TryGetValue(pawn, out var driver)) return null;
            return Working(driver) && driver.Ready && driver.Target == target ? driver : null;
        }

        public static float BonusFor(Thing shooter, LocalTargetInfo target, float distance)
        {
            var driver = Watching(shooter, target.Thing);
            if (driver == null) return 0f;
            float bonus = driver.Comp.Props.BonusAt(distance);
            return bonus > 0f && driver.Missed ? bonus + driver.Comp.Props.correction : bonus;
        }

        // A shot that misses is launched at something other than its intended target.
        public static void Shot(Thing shooter, LocalTargetInfo used, LocalTargetInfo intended)
        {
            Watching(shooter, intended.Thing)?.SawShot(used.Thing != intended.Thing);
        }
    }

    [HarmonyPatch(typeof(ShotReport), nameof(ShotReport.HitReportFor))]
    internal static class SpottedShot
    {
        private static readonly AccessTools.StructFieldRef<ShotReport, float> Shooter = AccessTools.StructFieldRefAccess<ShotReport, float>("factorFromShooterAndDist");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> Equipment = AccessTools.StructFieldRefAccess<ShotReport, float>("factorFromEquipment");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> Weather = AccessTools.StructFieldRefAccess<ShotReport, float>("factorFromWeather");
        private static readonly AccessTools.StructFieldRef<ShotReport, float> Gas = AccessTools.StructFieldRefAccess<ShotReport, float>("factorFromCoveringGas");

        private static void Postfix(ref ShotReport __result, Thing caster, LocalTargetInfo target)
        {
            float bonus = Spotting.BonusFor(caster, target, (target.Cell - caster.Position).LengthHorizontal);
            if (bonus <= 0f) return;
            // The game multiplies these, so raise the shooter's own factor by what adds up to the bonus.
            float others = Equipment(ref __result) * Weather(ref __result) * Gas(ref __result);
            if (others > 0f) Shooter(ref __result) += bonus / others;
        }
    }

    [HarmonyPatch(typeof(Projectile), nameof(Projectile.Launch), typeof(Thing), typeof(Vector3), typeof(LocalTargetInfo), typeof(LocalTargetInfo), typeof(ProjectileHitFlags), typeof(bool), typeof(Thing), typeof(ThingDef))]
    internal static class SpottedMiss
    {
        private static void Postfix(Thing launcher, LocalTargetInfo usedTarget, LocalTargetInfo intendedTarget)
        {
            Spotting.Shot(launcher, usedTarget, intendedTarget);
        }
    }

    // Draws the raised binoculars only while spotting.
    public sealed class RenderNodeWorker_Binoculars : PawnRenderNodeWorker
    {
        public override bool CanDrawNow(PawnRenderNode node, PawnDrawParms parms)
        {
            return !parms.Portrait && parms.pawn.jobs?.curDriver is JobDriver_Spot && base.CanDrawNow(node, parms);
        }
    }
}

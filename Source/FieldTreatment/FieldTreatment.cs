using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace HaloUNSC.FieldTreatment
{
    [DefOf]
    public static class TreatmentDefOf
    {
        public static ThingDef HALO_UNSC_BiofoamCanister;
        public static HediffDef HALO_UNSC_Hediff_Biofoam;
        public static HediffDef HALO_UNSC_Hediff_BiofoamSelfApplied;
        public static JobDef HALO_UNSC_Job_ApplyBiofoam;
        public static ReservationLayerDef HALO_UNSC_Biofoam;

        static TreatmentDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(TreatmentDefOf));
        }
    }

    // Marks the pawn kinds that treat others.
    public sealed class FieldMedic : DefModExtension
    {
    }

    internal static class Biofoam
    {
        // Soldiers the game controls. Prisoners and guests of the player never decide for themselves.
        public static bool MayDecide(Pawn pawn)
        {
            return pawn.Faction != null && pawn.Faction != Faction.OfPlayer && pawn.HostFaction == null
                && pawn.inventory != null && pawn.carryTracker?.CarriedThing == null;
        }

        // The player's own people, unless they are carrying out an order, fighting hand to hand or running away.
        public static bool ColonistMayDecide(Pawn pawn)
        {
            return pawn.IsColonistPlayerControlled && !pawn.InBed() && pawn.Awake() && !pawn.IsBurning()
                && pawn.inventory != null && pawn.carryTracker?.CarriedThing == null
                && !PawnUtility.PlayerForcedJobNowOrSoon(pawn) && !pawn.mindState.MeleeThreatStillThreat
                && pawn.CurJobDef != JobDefOf.FleeAndCower && pawn.CurJobDef != JobDefOf.Flee;
        }

        public static Thing CarriedBy(Pawn pawn)
        {
            var items = pawn.inventory.innerContainer;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].def == TreatmentDefOf.HALO_UNSC_BiofoamCanister) return items[i];
            }
            return null;
        }

        public static bool HasFull(Pawn pawn)
        {
            return pawn.health.hediffSet.HasHediff(TreatmentDefOf.HALO_UNSC_Hediff_Biofoam);
        }

        public static bool HasSelfApplied(Pawn pawn)
        {
            return pawn.health.hediffSet.HasHediff(TreatmentDefOf.HALO_UNSC_Hediff_BiofoamSelfApplied);
        }

        // A medic would interrupt someone who is about to inject their own, or is busy treating someone else.
        public static bool CanTreatSelf(Pawn pawn)
        {
            return pawn.CurJobDef == TreatmentDefOf.HALO_UNSC_Job_ApplyBiofoam
                || !pawn.Downed && (MayDecide(pawn) || ColonistMayDecide(pawn)) && CarriedBy(pawn) != null && !HasSelfApplied(pawn)
                && pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation);
        }

        // Treating a standing colonist makes them wait, which would cancel the player's order.
        public static bool FollowingOrder(Pawn pawn)
        {
            return !pawn.Downed && pawn.Faction == Faction.OfPlayer && PawnUtility.PlayerForcedJobNowOrSoon(pawn);
        }

        public static Job Job(Pawn patient, Thing canister)
        {
            var job = JobMaker.MakeJob(TreatmentDefOf.HALO_UNSC_Job_ApplyBiofoam, patient, canister);
            job.count = 1;
            return job;
        }
    }

    public sealed class JobGiver_BiofoamSelf : ThinkNode_JobGiver
    {
        public int ticksToDeath = 30000;

        public override ThinkNode DeepCopy(bool resolve = true)
        {
            var copy = (JobGiver_BiofoamSelf)base.DeepCopy(resolve);
            copy.ticksToDeath = ticksToDeath;
            return copy;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!Biofoam.MayDecide(pawn)) return null;
            var canister = Biofoam.CarriedBy(pawn);
            if (canister == null || HealthUtility.TicksUntilDeathDueToBloodLoss(pawn) > ticksToDeath) return null;
            if (Biofoam.HasFull(pawn) || Biofoam.HasSelfApplied(pawn)) return null;
            if (!pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            return Biofoam.Job(pawn, canister);
        }
    }

    // In the constant think tree, because a drafted colonist standing guard never asks the main one for a new job.
    public sealed class JobGiver_BiofoamColonist : ThinkNode_JobGiver
    {
        public int ticksToDeath = 30000;

        public override ThinkNode DeepCopy(bool resolve = true)
        {
            var copy = (JobGiver_BiofoamColonist)base.DeepCopy(resolve);
            copy.ticksToDeath = ticksToDeath;
            return copy;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (pawn.Faction != Faction.OfPlayer || pawn.Downed) return null;
            if (HealthUtility.TicksUntilDeathDueToBloodLoss(pawn) > ticksToDeath) return null;
            if (Biofoam.HasFull(pawn) || Biofoam.HasSelfApplied(pawn) || !Biofoam.ColonistMayDecide(pawn)) return null;
            if (pawn.CurJobDef == TreatmentDefOf.HALO_UNSC_Job_ApplyBiofoam && pawn.CurJob.targetA.Pawn == pawn) return null;
            var canister = Biofoam.CarriedBy(pawn);
            if (canister == null || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;
            return Biofoam.Job(pawn, canister);
        }
    }

    // Colonists who do Doctor work and carry biofoam. Follows the player's work priorities, so drafted doctors stay put.
    public sealed class WorkGiver_ApplyBiofoam : WorkGiver_Scanner
    {
        private const float EnemyRadius = 6f;
        private const int TicksToDeath = 30000;
        private const int TicksToDeathDowned = 45000;

        public override PathEndMode PathEndMode => PathEndMode.Touch;

        public override bool Prioritized => true;

        public override Danger MaxPathDanger(Pawn pawn) => Danger.Deadly;

        public override ThingRequest PotentialWorkThingRequest => ThingRequest.ForGroup(ThingRequestGroup.Pawn);

        public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)
        {
            return pawn.Map.mapPawns.SpawnedPawnsInFaction(pawn.Faction);
        }

        public override bool ShouldSkip(Pawn pawn, bool forced = false)
        {
            return pawn.inventory == null || Biofoam.CarriedBy(pawn) == null;
        }

        // Downed colonists first, then whoever would bleed out soonest.
        public override float GetPriority(Pawn pawn, TargetInfo t)
        {
            var patient = (Pawn)t.Thing;
            return (patient.Downed ? 200000f : 100000f) - System.Math.Min(HealthUtility.TicksUntilDeathDueToBloodLoss(patient), 100000);
        }

        public override bool HasJobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            var patient = t as Pawn;
            if (patient == null || patient == pawn || !patient.RaceProps.Humanlike || patient.Faction != pawn.Faction) return false;
            if (HealthUtility.TicksUntilDeathDueToBloodLoss(patient) > (patient.Downed ? TicksToDeathDowned : TicksToDeath)) return false;
            // Someone in bed is waiting for real treatment.
            if (patient.InBed() || Biofoam.HasFull(patient) || patient.InAggroMentalState) return false;
            if (Biofoam.FollowingOrder(patient) || Biofoam.CanTreatSelf(patient)) return false;
            if (!forced && GenAI.EnemyIsNear(patient, EnemyRadius)) return false;
            return pawn.CanReserve(patient, 1, -1, TreatmentDefOf.HALO_UNSC_Biofoam, forced);
        }

        public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
        {
            return Biofoam.Job((Pawn)t, Biofoam.CarriedBy(pawn));
        }
    }

    public sealed class JobGiver_BiofoamMedic : ThinkNode_JobGiver
    {
        public float searchRadius = 30f;
        public float enemyRadius = 6f;
        public int ticksToDeath = 30000;
        public int ticksToDeathDowned = 45000;

        public override ThinkNode DeepCopy(bool resolve = true)
        {
            var copy = (JobGiver_BiofoamMedic)base.DeepCopy(resolve);
            copy.searchRadius = searchRadius;
            copy.enemyRadius = enemyRadius;
            copy.ticksToDeath = ticksToDeath;
            copy.ticksToDeathDowned = ticksToDeathDowned;
            return copy;
        }

        protected override Job TryGiveJob(Pawn pawn)
        {
            if (!Biofoam.MayDecide(pawn) || !pawn.kindDef.HasModExtension<FieldMedic>()) return null;
            var canister = Biofoam.CarriedBy(pawn);
            if (canister == null || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return null;

            Pawn best = null;
            int bestTicks = int.MaxValue;
            List<Pawn> team = pawn.Map.mapPawns.SpawnedPawnsInFaction(pawn.Faction);
            for (int i = 0; i < team.Count; i++)
            {
                var other = team[i];
                if (other == pawn || !other.RaceProps.Humanlike || !other.Position.InHorDistOf(pawn.Position, searchRadius)) continue;
                int ticks = HealthUtility.TicksUntilDeathDueToBloodLoss(other);
                if (ticks > (other.Downed ? ticksToDeathDowned : ticksToDeath)) continue;
                // Downed soldiers first, then whoever would bleed out soonest.
                if (best != null && (best.Downed != other.Downed ? best.Downed : ticks >= bestTicks)) continue;
                if (Biofoam.CanTreatSelf(other)) continue;
                if (Biofoam.HasFull(other) || other.InAggroMentalState || other.HostFaction != null) continue;
                if (GenAI.EnemyIsNear(other, enemyRadius) || !pawn.CanReserveAndReach(other, PathEndMode.Touch, Danger.Deadly, 1, -1, TreatmentDefOf.HALO_UNSC_Biofoam)) continue;
                best = other;
                bestTicks = ticks;
            }
            return best == null ? null : Biofoam.Job(best, canister);
        }
    }

    // Target A is the patient (possibly the actor), target B the canister in the actor's inventory.
    public sealed class JobDriver_ApplyBiofoam : JobDriver
    {
        private const int SelfTicks = 240;
        private const int MedicTicks = 180;

        private Pawn Patient => job.targetA.Pawn;

        // Its own layer keeps other medics away without blocking the patient from tending themself.
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return Patient == pawn || pawn.Reserve(Patient, job, 1, -1, TreatmentDefOf.HALO_UNSC_Biofoam, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            bool self = Patient == pawn;
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => Biofoam.HasFull(Patient) || !pawn.inventory.Contains(job.targetB.Thing));
            if (!self)
            {
                this.FailOnAggroMentalState(TargetIndex.A);
                this.FailOn(() => Biofoam.CanTreatSelf(Patient) || Biofoam.FollowingOrder(Patient));
                yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            }

            var apply = ToilMaker.MakeToil("ApplyBiofoam");
            apply.initAction = () =>
            {
                pawn.pather.StopDead();
                if (!self && !Patient.Downed) PawnUtility.ForceWait(Patient, MedicTicks, pawn);
            };
            apply.defaultCompleteMode = ToilCompleteMode.Delay;
            apply.defaultDuration = self ? SelfTicks : MedicTicks;
            apply.WithProgressBarToilDelay(TargetIndex.A);
            if (!self)
            {
                apply.handlingFacing = true;
                apply.tickAction = () => pawn.rotationTracker.FaceTarget(Patient);
                apply.FailOn(() => !pawn.CanReachImmediate(Patient, PathEndMode.Touch));
            }
            yield return apply;
            yield return Toils_General.Do(Finish);
        }

        private void Finish()
        {
            var patient = Patient;
            var canister = job.targetB.Thing;
            canister.def.ingestible.ingestSound?.PlayOneShot(new TargetInfo(patient.Position, patient.Map));
            canister.SplitOff(1).Destroy();

            var selfApplied = patient.health.hediffSet.GetFirstHediffOfDef(TreatmentDefOf.HALO_UNSC_Hediff_BiofoamSelfApplied);
            if (selfApplied != null) patient.health.RemoveHediff(selfApplied);
            if (patient != pawn)
            {
                patient.health.AddHediff(TreatmentDefOf.HALO_UNSC_Hediff_Biofoam);
                return;
            }
            // The severity picks the stage, so the def decides how much each skill level slows the bleeding.
            var hediff = HediffMaker.MakeHediff(TreatmentDefOf.HALO_UNSC_Hediff_BiofoamSelfApplied, patient);
            hediff.Severity = 0.01f + (patient.skills?.GetSkill(SkillDefOf.Medicine).Level ?? 0) / 20f;
            patient.health.AddHediff(hediff);
        }
    }
}

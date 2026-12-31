using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace HaloUNSC.SniperTeam
{
    public enum Role { None, Sniper, Spotter, Replaceable }

    // Marks the pawn kinds that form a team, and the ordinary marines a missing partner may replace.
    public sealed class TeamRole : DefModExtension
    {
        public Role role;
        public HediffDef bond;

        public static Role Of(PawnKindDef kind)
        {
            return kind.GetModExtension<TeamRole>()?.role ?? Role.None;
        }
    }

    public sealed class HediffCompProperties_TeamBond : HediffCompProperties
    {
        public HediffDef lostPartner;

        public HediffCompProperties_TeamBond()
        {
            compClass = typeof(HediffComp_TeamBond);
        }
    }

    public sealed class HediffComp_TeamBond : HediffComp
    {
        public Pawn partner;
        private bool sameMap;

        private HediffCompProperties_TeamBond Props => (HediffCompProperties_TeamBond)props;

        public override bool CompShouldRemove => partner == null || partner.Dead || partner.Discarded;

        public override string CompTipStringExtra =>
            partner == null ? null : "HALO_UNSC_SniperTeam_Partner".Translate(partner.LabelShort).Resolve();

        public static HediffComp_TeamBond On(Pawn pawn)
        {
            var hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count; i++)
            {
                var comp = hediffs[i].TryGetComp<HediffComp_TeamBond>();
                if (comp != null) return comp;
            }
            return null;
        }

        public static void Link(Pawn a, Pawn b)
        {
            Add(a, b);
            Add(b, a);
        }

        private static void Add(Pawn pawn, Pawn partner)
        {
            var old = On(pawn);
            if (old != null) pawn.health.RemoveHediff(old.parent);
            var hediff = HediffMaker.MakeHediff(pawn.kindDef.GetModExtension<TeamRole>().bond, pawn);
            // Set the partner first, or the hediff counts as finished.
            hediff.TryGetComp<HediffComp_TeamBond>().partner = partner;
            pawn.health.AddHediff(hediff);
        }

        public override void CompPostTickInterval(ref float severityAdjustment, int delta)
        {
            if (!Pawn.IsHashIntervalTick(60, delta) || partner == null) return;
            sameMap = Pawn.Spawned && partner.Spawned && Pawn.Map == partner.Map;
        }

        public override void Notify_PawnDied(DamageInfo? dinfo, Hediff culprit = null)
        {
            var survivor = partner;
            partner = null;
            if (survivor == null || survivor.Dead || survivor.Discarded) return;
            var bond = On(survivor);
            if (bond == null || bond.partner != Pawn) return;
            bool saw = bond.sameMap;
            survivor.health.RemoveHediff(bond.parent);
            // No shock over someone who died far away, such as a former partner after the survivor was recruited.
            if (saw && Props.lostPartner != null) survivor.health.AddHediff(Props.lostPartner);
        }

        public override void CompExposeData()
        {
            Scribe_References.Look(ref partner, "partner");
            Scribe_Values.Look(ref sameMap, "sameMap");
        }
    }

    [StaticConstructorOnStartup]
    internal static class Startup
    {
        static Startup()
        {
            new Harmony("Harkon.HALO.UNSCFaction.SniperTeam").PatchAll(typeof(Startup).Assembly);
        }
    }

    // The game picks each raider separately. Give every sniper a spotter, and turn spare spotters into gunners.
    [HarmonyPatch(typeof(PawnGroupMakerUtility), nameof(PawnGroupMakerUtility.ChoosePawnGenOptionsByPoints))]
    internal static class ChooseInPairs
    {
        private static void Postfix(ref IEnumerable<PawnGenOptionWithXenotype> __result, float pointsTotal, List<PawnGenOption> options, PawnGroupMakerParms groupParms)
        {
            bool hasTeam = false;
            for (int i = 0; i < options.Count && !hasTeam; i++) hasTeam = TeamRole.Of(options[i].kind) == Role.Sniper;
            if (!hasTeam) return;

            var chosen = new List<PawnGenOptionWithXenotype>(__result);
            __result = chosen;
            int excess = Count(chosen, Role.Sniper) - Count(chosen, Role.Spotter);
            if (excess == 0) return;

            if (groupParms.seed.HasValue) Rand.PushState(groupParms.seed.Value);
            try
            {
                var usable = PawnGroupMakerUtility.GetOptions(groupParms, groupParms.faction.def, options, pointsTotal, pointsTotal, null, chosen);
                while (excess != 0)
                {
                    // Snipers decide how many teams there are, so pairing doesn't make them more common.
                    if (excess > 0 && Replace(chosen, usable, Role.Replaceable, Role.Spotter)) excess--;
                    else if (Replace(chosen, usable, excess > 0 ? Role.Sniper : Role.Spotter, Role.Replaceable)) excess -= Math.Sign(excess);
                    else break;
                }
            }
            finally
            {
                if (groupParms.seed.HasValue) Rand.PopState();
            }
        }

        private static int Count(List<PawnGenOptionWithXenotype> chosen, Role role)
        {
            int count = 0;
            foreach (var option in chosen) if (TeamRole.Of(option.Option.kind) == role) count++;
            return count;
        }

        private static bool Replace(List<PawnGenOptionWithXenotype> chosen, List<PawnGenOptionWithXenotype> usable, Role from, Role to)
        {
            int index = chosen.FindLastIndex(o => TeamRole.Of(o.Option.kind) == from);
            if (index < 0) return false;
            if (!usable.TryRandomElementByWeight(o => TeamRole.Of(o.Option.kind) == to ? o.SelectionWeight : 0f, out var picked)) return false;
            chosen[index] = picked;
            return true;
        }
    }

    [HarmonyPatch(typeof(PawnGroupKindWorker), nameof(PawnGroupKindWorker.GeneratePawns), typeof(PawnGroupMakerParms), typeof(PawnGroupMaker), typeof(bool))]
    internal static class LinkPairs
    {
        private static void Postfix(List<Pawn> __result)
        {
            int spotter = 0;
            for (int i = 0; i < __result.Count; i++)
            {
                if (TeamRole.Of(__result[i].kindDef) != Role.Sniper) continue;
                while (spotter < __result.Count && TeamRole.Of(__result[spotter].kindDef) != Role.Spotter) spotter++;
                if (spotter == __result.Count) return;
                HediffComp_TeamBond.Link(__result[i], __result[spotter++]);
            }
        }
    }
}

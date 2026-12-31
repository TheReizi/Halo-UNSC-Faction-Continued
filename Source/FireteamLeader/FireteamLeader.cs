using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace HaloUNSC.FireteamLeader
{
    // Marks the pawn kinds that count as marines when a group is put together.
    public sealed class Marine : DefModExtension
    {
    }

    // Marks the pawn kinds that lead a fireteam. The limit is shared by all of them.
    public sealed class Leader : DefModExtension
    {
        public int marinesPerLeader = 4;
    }

    // The game's own limit, PawnKindDef.maxPerGroup, is a fixed number per pawn kind, so it can't follow the
    // size of the group and would count the leaders with and without a death acidifier separately.
    [StaticConstructorOnStartup]
    public static class LeaderLimit
    {
        static LeaderLimit()
        {
            new Harmony("HaloUNSC.FireteamLeader").Patch(
                AccessTools.Method(typeof(PawnGroupMakerUtility), nameof(PawnGroupMakerUtility.PawnGenOptionValid)),
                postfix: new HarmonyMethod(typeof(LeaderLimit), nameof(Postfix)));
        }

        // Any group may have one leader. With four marines per leader, the second needs eight other marines
        // in the group, the third twelve, and so on.
        public static void Postfix(PawnGenOption o, List<PawnGenOptionWithXenotype> chosenOptions, ref bool __result)
        {
            if (!__result || chosenOptions == null || chosenOptions.Count == 0) return;
            var limit = o.kind.GetModExtension<Leader>();
            if (limit == null) return;

            int leaders = 0, marines = 0;
            for (int i = 0; i < chosenOptions.Count; i++)
            {
                var kind = chosenOptions[i].Option.kind;
                if (kind.HasModExtension<Leader>()) leaders++;
                else if (kind.HasModExtension<Marine>()) marines++;
            }
            if (leaders > 0 && marines < limit.marinesPerLeader * (leaders + 1)) __result = false;
        }
    }
}

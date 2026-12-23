using System.Collections.Generic;
using KBEngine;

namespace ProjectRebuild
{
    internal sealed class AvatarState
    {
        public TempWeapon Temp;    // the single battle-only spirit sword
    }

    internal sealed class TempWeapon
    {
        public ITEM_INFO Item;
        public GUIPackage.Skill Skill;
        public int Slot = -1;
        public string Uuid;
    }

    internal static class RuntimeState
    {
        public static readonly Dictionary<Avatar, AvatarState> States = new Dictionary<Avatar, AvatarState>();
        public static Avatar PendingEndEnemy;
        public static Avatar SkipNextEndRound;
        public static int EndRoundDepth;
        public static int ReplayDepth;
        public static bool ArmedRevisit;

        public static AvatarState For(Avatar a)
        {
            if (a == null) return null;
            AvatarState st;
            if (!States.TryGetValue(a, out st))
            {
                st = new AvatarState();
                States[a] = st;
            }
            return st;
        }

        public static void ClearBattle()
        {
            States.Clear();
            PendingEndEnemy = null;
            SkipNextEndRound = null;
            EndRoundDepth = 0;
            ReplayDepth = 0;
        }
    }
}

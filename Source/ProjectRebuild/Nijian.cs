using System;
using System.Collections.Generic;
using JSONClass;
using KBEngine;

namespace ProjectRebuild
{
    internal sealed class NijianContext
    {
        public int Row;
        public int Layers; // previous 拟剑 uses after the chosen non-拟剑 sword-intent
    }

    internal static class NijianService
    {
        public static bool IsNijianRow(int row)
        {
            if (row >= 7036 && row <= 7040) return true;
            _skillJsonData jd;
            return _skillJsonData.DataDict.TryGetValue(row, out jd) && jd.Skill_ID == 708;
        }

        private static bool IsSwordIntent(int row)
        {
            _skillJsonData jd;
            return _skillJsonData.DataDict.TryGetValue(row, out jd)
                   && !IsNijianRow(row)
                   && jd.Affix2 != null && jd.Affix2.Contains(69);
        }

        public static int GetQi(Avatar a)
        {
            try
            {
                if (a == null || a.buffmag == null || !a.buffmag.HasBuff(27)) return 0;
                var list = a.buffmag.getBuffByID(27);
                if (list != null && list.Count > 0 && list[0].Count > 1) return list[0][1];
            }
            catch { }
            return 0;
        }

        /// <summary>
        /// DEC-05: find the most recent non-拟剑 sword-intent in UsedSkills. Old 拟剑 uses after it are
        /// counted as layers; each layer will cost 3 extra 剑气 for the current cast. No recursion.
        /// </summary>
        public static NijianContext FindContext(Avatar a)
        {
            if (a == null) return null;
            var used = a.UsedSkills;
            if (used == null || used.Count == 0) return null;
            int idx = -1;
            for (int i = used.Count - 1; i >= 0; i--)
            {
                if (IsSwordIntent(used[i])) { idx = i; break; }
            }
            if (idx < 0) return null;
            int layers = 0;
            for (int i = idx + 1; i < used.Count; i++)
            {
                if (IsNijianRow(used[i])) layers++;
            }
            return new NijianContext { Row = used[idx], Layers = layers };
        }

        public static int GetExtraCost(NijianContext ctx)
        {
            return ctx == null ? 0 : ctx.Layers * 3;
        }

        public static void ConsumeQi(Avatar a, int amount)
        {
            if (a == null || amount <= 0) return;
            try
            {
                if (!a.buffmag.HasBuff(27)) return;
                var list = a.buffmag.getBuffByID(27);
                if (list == null || list.Count == 0 || list[0].Count < 2) return;
                int cur = list[0][1];
                int take = Math.Min(amount, Math.Max(0, cur));
                if (take > 0) list[0][1] = cur - take;
            }
            catch (Exception e)
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 拟剑扣除额外剑气失败: " + e);
            }
        }

        /// <summary>
        /// Called from the 拟剑 PutingSkill postfix (base +1/-4 already applied).
        /// Replays the chosen non-拟剑 sword-intent exactly once, then charges 3 per old 拟剑 layer.
        /// </summary>
        public static void OnPuting(Avatar a, int currentRow)
        {
            if (a == null) return;
            var ctx = FindContext(a);
            if (ctx == null)
            {
                ProjectRebuildPlugin.Log.LogWarning("[ProjectRebuild] 拟剑：找不到可模仿的非拟剑剑意");
                return;
            }

            int targetRow = ctx.Row;
            try
            {
                var data = _skillJsonData.DataDict[targetRow];
                var copy = new GUIPackage.Skill(targetRow, a.level, 5);
                string script = data.script;
                Avatar target = a;
                if (script == "SkillAttack") target = a.OtherAvatar;
                else if (script != "SkillSelf") target = a.OtherAvatar;
                if (target == null)
                {
                    ProjectRebuildPlugin.Log.LogWarning("[ProjectRebuild] 拟剑：重放目标为空 row=" + targetRow);
                    return;
                }

                var rm = RoundManager.instance;
                GUIPackage.Skill oldCur = rm != null ? rm.CurSkill : null;
                RuntimeState.ReplayDepth++;
                try
                {
                    // Direct PutingSkill: does NOT call CanUse/useCrystal, does not add to UsedSkills,
                    // and does not trigger our own postfix (ReplayDepth > 0). This also naturally
                    // ignores the copied skill's 后继无力 (seid6 only touches this temporary copy).
                    copy.PutingSkill(a, target, 0);
                }
                finally
                {
                    RuntimeState.ReplayDepth--;
                    if (rm != null) rm.CurSkill = oldCur;
                }
                ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 拟剑：重放 row=" + targetRow
                    + " layers=" + ctx.Layers + " extraQi=" + (ctx.Layers * 3));
            }
            catch (Exception e)
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 拟剑重放失败 row=" + targetRow + ": " + e);
            }

            // Allow unlimited chains, but pay the historical layers' net cost without replaying them.
            ConsumeQi(a, ctx.Layers * 3);
        }
    }
}

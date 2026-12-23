using System;
using System.Collections.Generic;
using BehaviorDesigner.Runtime.Tasks.Basic.UnityAnimation;
using Fight;
using GUIPackage;
using HarmonyLib;
using KBEngine;
using YSGame.Fight;

namespace ProjectRebuild
{
    internal static class CombatPatches
    {
        internal static void Err(string msg, Exception e)
        {
            try { ProjectRebuildPlugin.Log.LogError(msg + ": " + e); } catch { }
        }

        // 奇门触发后挂上的“免疫”Buff（BuffSeid84：阈值免疫全部正伤害；removeTrigger6 于玩家下个 startRound 移除）。
        internal const int QimenImmuneBuff = 65536002;
        // 遁去触发后的免疫 Buff：removeTrigger4，玩家本次回合结束时移除（覆盖玩家回合开始/回合中的延迟伤害）。
        internal const int DunquImmuneBuff = 65536004;
        // 遁去的一：BuffSeid31（受到致死伤害→HP=1）；removeTrigger6 到期移除。
        internal const int DunquBuff = 65536003;

        internal static bool HasActiveBuff(Avatar a, int buffId)
        {
            if (a == null) return false;
            try
            {
                var list = a.buffmag.getBuffByID(buffId);
                if (list == null) return false;
                for (int i = 0; i < list.Count; i++)
                {
                    var b = list[i];
                    if (b != null && b.Count > 1 && b[1] > 0) return true;
                }
            }
            catch { }
            return false;
        }

        internal static void EnsureBuff(Avatar a, int buffId)
        {
            try
            {
                if (!HasActiveBuff(a, buffId)) a.spell.addBuff(buffId, 1);
            }
            catch (Exception e) { Err("EnsureBuff", e); }
        }

        internal static void EnsureImmunity(Avatar a)
        {
            EnsureBuff(a, QimenImmuneBuff);
        }

        internal static void EnsureDunquImmunity(Avatar a)
        {
            EnsureBuff(a, DunquImmuneBuff);
        }

        internal static bool IsEnemyTurn(Avatar player)
        {
            var enemy = player != null ? player.OtherAvatar : null;
            return enemy != null && !enemy.isPlayer() && enemy.state == 3;
        }
    }

    // ---------------------------------------------------------------------
    // 1. Avatar.recvDamage: exact-lethal edge (damage == HP) needs damage > HP
    //    so native PlayerTempHp / BuffSeid31 both reach their hp < 0 branch.
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(Avatar), "recvDamage", new Type[] { typeof(Entity), typeof(Entity), typeof(int), typeof(int), typeof(int) })]
    internal static class ExactLethalDamagePatch
    {
        private static void Prefix(Entity _receiver, ref int damage, int type)
        {
            try
            {
                if (type != 0) return;
                if (damage <= 0) return;
                var rm = RoundManager.instance;
                if (rm == null || rm.IsVirtual) return;
                if (FightResultMag.inst != null && FightResultMag.inst.IsComplete) return;
                var receiver = _receiver as Avatar;
                if (receiver == null || !receiver.isPlayer()) return;
                if (receiver.HP - damage != 0) return;
                if (!CombatPatches.HasActiveBuff(receiver, 71)
                    && !CombatPatches.HasActiveBuff(receiver, CombatPatches.DunquBuff)) return;

                // setHP 只有 hp < 0 才会使用 PlayerTempHp (seid31 / 奇门保命)。恰好等于 HP 时
                // hp==0 会直接死亡；把伤害 +1 让 hp=-1，保命结果不变（奇门=原HP，遁去=1）。
                damage++;
            }
            catch (Exception e) { CombatPatches.Err("recvDamage prefix", e); }
        }
    }

    // ---------------------------------------------------------------------
    // 2. Spell.onBuffTickByType(28): buff-based 奇门/遁去 lethal handling
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(Spell), "onBuffTickByType", new Type[] { typeof(int), typeof(List<int>) })]
    internal static class LethalBuffPatch
    {
        private static bool Prefix(Spell __instance, int type, List<int> flag)
        {
            try
            {
                if (type != 28) return true;
                var rm = RoundManager.instance;
                if (rm == null || rm.IsVirtual) return true;
                if (FightResultMag.inst != null && FightResultMag.inst.IsComplete) return true;
                var target = __instance.entity as Avatar;
                if (target == null || !target.isPlayer()) return true;
                if (flag == null || flag.Count == 0) return true;
                int dmg = flag[0];
                if (dmg <= 0 || target.HP - dmg > 0) return true;

                bool qimen = CombatPatches.HasActiveBuff(target, 71);
                bool dunqu = CombatPatches.HasActiveBuff(target, CombatPatches.DunquBuff);
                if (!qimen && !dunqu) return true;

                if (qimen)
                {
                    // 奇门只保 HP + 免疫，不结束敌方回合（结束回合是遁去专属）。
                    // Buff65536002 removeTrigger=6，到玩家下一次 startRound 移除。
                    CombatPatches.EnsureImmunity(target);
                    // 奇门：HP 保持不变。借助原版 PlayerTempHp（与 BuffSeid31 相同的结算字段）：
                    // 假设触发前 HP=H、本次伤害=D，则 PlayerTempHp=D-1+H；setHP(H-D) 后
                    // hp = PlayerTempHp + (H-D) - H + 1 = H。
                    rm.PlayerTempHp = dmg - 1 + target.HP;
                    return false; // 奇门优先，跳过原生 trigger28 其他免死
                }

                // 遁去的一：Buff65536003 自带 BuffSeid31；让原版 trigger28 执行 seid31，
                // 它会把 PlayerTempHp 设为本次伤害，setHP 后 HP=1；Buff removeTrigger=6 到期移除。
                // 遁去专属：结束敌方回合，并挂 Buff65536004（removeTrigger4，玩家本次回合结束才移除），
                // 用于挡住玩家回合开始/回合中的延迟伤害（否则 HP=1 会立刻被 6 点开局伤害打死）。
                CombatPatches.EnsureDunquImmunity(target);
                var enemy = target.OtherAvatar;
                bool enemyTurn = CombatPatches.IsEnemyTurn(target);
                if (enemyTurn && RuntimeState.EndRoundDepth == 0)
                    RuntimeState.PendingEndEnemy = enemy;
                return true;
            }
            catch (Exception e) { CombatPatches.Err("onBuffTickByType(28) prefix", e); }
            return true;
        }
    }

    // ---------------------------------------------------------------------
    // 4. Skill.CanUse: custom requirements for 碎剑诀 / 拟剑
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(GUIPackage.Skill), "CanUse")]
    internal static class CanUsePatch
    {
        private static void Postfix(GUIPackage.Skill __instance, Entity _attaker, Entity _receiver, bool showError,
            string uuid, ref SkillCanUseType __result)
        {
            try
            {
                if (__result != SkillCanUseType.可以使用) return;
                if (RuntimeState.ReplayDepth > 0) return;
                var a = _attaker as Avatar;
                if (a == null || !a.isPlayer()) return;
                int row = __instance.skill_ID;

                if (row >= 7031 && row <= 7035)
                {
                    if (WeaponService.PickShatterTarget(a) == null)
                    {
                        if (showError) UiPop("没有可摧毁的武器");
                        __result = SkillCanUseType.Buff种类不足无法使用;
                    }
                }
                else if (row >= 7036 && row <= 7040)
                {
                    var ctx = NijianService.FindContext(a);
                    if (ctx == null)
                    {
                        if (showError) UiPop("没有可模拟的【剑意】技能");
                        __result = SkillCanUseType.Buff层数不足无法使用;
                        return;
                    }
                    int need = 4 + ctx.Layers * 3;
                    if (NijianService.GetQi(a) < need)
                    {
                        if (showError) UiPop("剑气不足（本次需要" + need + "点）");
                        __result = SkillCanUseType.灵气不足无法使用;
                    }
                }
            }
            catch (Exception e) { CombatPatches.Err("CanUse postfix", e); }
        }

        private static void UiPop(string text)
        {
            try
            {
                if (UIPopTip.Inst != null) UIPopTip.Inst.Pop(text);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------
    // 5. Skill.PutingSkill postfix: 凝剑/碎剑/拟剑/奇门（驱阵）
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(GUIPackage.Skill), "PutingSkill")]
    internal static class PutingSkillPatch
    {
        private static void Postfix(GUIPackage.Skill __instance, Entity _attaker, Entity _receiver)
        {
            try
            {
                if (RuntimeState.ReplayDepth > 0) return;
                var rm = RoundManager.instance;
                if (rm == null || rm.IsVirtual) return;
                var a = _attaker as Avatar;
                if (a == null || !a.isPlayer()) return;
                int row = __instance.skill_ID;

                if (row >= 5141 && row <= 5145) // 凝剑诀
                {
                    if (WeaponService.IsWeaponLocked())
                    {
                        // Whole-battle lock: always just gain 3 sword qi, even without a weapon.
                        a.spell.addBuff(27, 3);
                    }
                    else if (WeaponService.HasAnyWeapon(a))
                    {
                        a.spell.addBuff(27, 3);
                    }
                    else
                    {
                        WeaponService.EquipTempSpiritSword(a);
                    }
                }
                else if (row >= 7031 && row <= 7035) // 碎剑诀
                {
                    var target = WeaponService.PickShatterTarget(a);
                    if (target != null) WeaponService.DestroyTarget(a, target);
                }
                else if (row >= 7036 && row <= 7040) // 拟剑
                {
                    NijianService.OnPuting(a, row);
                }
                else if (row >= 8106 && row <= 8110) // 奇门化劫阵：确保 Buff71 一定在身
                {
                    if (!a.buffmag.HasBuff(71)) a.spell.addBuff(71, 1);
                }
                else if (row >= 8606 && row <= 8610) // 奇门化劫阵-驱: immediate one-turn immunity
                {
                    if (CombatPatches.HasActiveBuff(a, 71)) CombatPatches.EnsureImmunity(a);
                }
            }
            catch (Exception e) { CombatPatches.Err("PutingSkill postfix", e); }
        }
    }

    // ---------------------------------------------------------------------
    // 6. Ending the enemy turn after 遁去 triggered (B2: explicit endRound
    //    after the BD UseSkill returns, then skip the duplicate BD endRound).
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(UseSkill), "OnUpdate")]
    internal static class UseSkillEndTurnPatch
    {
        private static readonly System.Reflection.FieldInfo FAvatar =
            AccessTools.Field(typeof(UseSkill), "avatar");

        private static void Postfix(UseSkill __instance)
        {
            try
            {
                var pending = RuntimeState.PendingEndEnemy;
                if (pending == null) return;
                var enemy = FAvatar != null ? FAvatar.GetValue(__instance) as Avatar : null;
                if (enemy == null || !ReferenceEquals(enemy, pending)) return;
                RuntimeState.PendingEndEnemy = null;

                var rm = RoundManager.instance;
                if (rm == null || rm.IsVirtual) return;

                // End the enemy turn once, explicitly. The BD EndRound task that follows will call
                // RoundManager.endRound(enemy) again; the prefix below swallows exactly that one call,
                // while still letting the BD EndRound task run its normal autoRemoveCard cleanup.
                rm.endRound(enemy);
                RuntimeState.SkipNextEndRound = enemy;
            }
            catch (Exception e) { CombatPatches.Err("UseSkill end-turn postfix", e); }
        }
    }

    [HarmonyPatch(typeof(RoundManager), "endRound")]
    internal static class EndRoundPatch
    {
        private static bool Prefix(Entity _avater, out bool __state)
        {
            __state = false;
            try
            {
                if (RuntimeState.SkipNextEndRound != null && ReferenceEquals(_avater, RuntimeState.SkipNextEndRound))
                {
                    RuntimeState.SkipNextEndRound = null;
                    return false;
                }
                RuntimeState.EndRoundDepth++;
                __state = true;
            }
            catch { }
            return true;
        }

        private static void Postfix(bool __state)
        {
            if (__state && RuntimeState.EndRoundDepth > 0) RuntimeState.EndRoundDepth--;
        }
    }

    // ---------------------------------------------------------------------
    // 7. Lifecycle: startRound expiry, battle cleanup
    // ---------------------------------------------------------------------
    [HarmonyPatch(typeof(RoundManager), "startRound")]
    internal static class StartRoundPatch
    {
        private static void Prefix(Entity _avater)
        {
            try
            {
                var a = _avater as Avatar;
                if (a == null) return;
                if (a.isPlayer())
                {
                    // 奇门免疫 Buff / 遁去 Buff 的到期由原版 removeTrigger6 在 startRound
                    // 的 onRemoveBuffByType(6) 内处理；这里只清“是否要立即结束敌方回合”的协调字段。
                    RuntimeState.PendingEndEnemy = null;
                }
                else if (RuntimeState.SkipNextEndRound != null && ReferenceEquals(RuntimeState.SkipNextEndRound, a))
                {
                    // Fallback: if the BD EndRound task never consumed the skip, do not swallow a later turn.
                    RuntimeState.SkipNextEndRound = null;
                }
            }
            catch (Exception e) { CombatPatches.Err("startRound prefix", e); }
        }
    }

    [HarmonyPatch(typeof(RoundManager), "gameStart")]
    internal static class GameStartPatch
    {
        private static void Prefix()
        {
            try
            {
                WeaponService.CleanupAllTemps(false);
                RuntimeState.ClearBattle();
                WeaponService.ClearCache();
            }
            catch (Exception e) { CombatPatches.Err("gameStart prefix", e); }
        }
    }

    [HarmonyPatch(typeof(RoundManager), "OnDestroy")]
    internal static class RoundManagerDestroyPatch
    {
        private static void Postfix()
        {
            try
            {
                WeaponService.CleanupAllTemps(false);
                RuntimeState.ClearBattle();
                RuntimeState.PendingEndEnemy = null;
                WeaponService.ClearCache();
            }
            catch (Exception e) { CombatPatches.Err("RoundManager.OnDestroy postfix", e); }
        }
    }
}

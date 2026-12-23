using System;
using Fight;
using Fungus;
using HarmonyLib;
using KBEngine;

namespace ProjectRebuild
{
    /// <summary>
    /// DEC-09 / 诛仙剑阵 (Skill_ID 821, item 3821):
    /// default: at 海底古树 (Talk7360) after 魏老 says “不用阴阳颠倒炼，岂无水火淬锋芒？诛仙剑，起！”;
    /// F1 setting on: delay to the first victory in 重返海底遗迹 (StartFight 4128 / FightType 7 / BG 35).
    /// </summary>
    internal static class StoryPatches
    {
        private static readonly System.Reflection.FieldInfo FStoryText =
            AccessTools.Field(typeof(Fungus.Say), "storyText");
        private static readonly System.Reflection.FieldInfo FAvatarID =
            AccessTools.Field(typeof(Fungus.Say), "AvatarIntID");

        private static void LearnZhuxian(string source)
        {
            try
            {
                bool already = false;
                try { already = PlayerEx.HasSkill(821); } catch { }
                if (already) return;
                Fungus.LearningSkill.Study(821);
                ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 学会诛仙剑阵 (Skill_ID 821), source=" + source);
                try
                {
                    if (UIPopTip.Inst != null) UIPopTip.Inst.Pop("领悟了【诛仙剑阵】");
                }
                catch { }
            }
            catch (Exception e)
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 学习诛仙剑阵失败(" + source + "): " + e);
            }
        }

        [HarmonyPatch(typeof(Fungus.Say), "OnEnter")]
        internal static class SayOnEnterPatch
        {
            private static void Postfix(Fungus.Say __instance)
            {
                try
                {
                    if (ProjectRebuildPlugin.RevisitSeaRuins.Value) return; // delayed path
                    string text = FStoryText != null ? (FStoryText.GetValue(__instance) as string ?? "") : "";
                    int avatarId = 0;
                    try { avatarId = FAvatarID != null ? (int)FAvatarID.GetValue(__instance) : 0; } catch { }
                    if (avatarId != 2) return;
                    if (!text.Contains("不用阴阳颠倒炼") && !text.Contains("岂无水火淬锋芒") && !text.Contains("诛仙剑，起"))
                        return;
                    LearnZhuxian("Talk7360/魏老台词");
                }
                catch (Exception e)
                {
                    ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] Say.OnEnter patch: " + e);
                }
            }
        }

        [HarmonyPatch(typeof(Fungus.StartFight), nameof(Fungus.StartFight.Do))]
        internal static class StartFightPatch
        {
            private static void Prefix(int MonstarID, Fungus.StartFight.FightEnumType FightType, int BackgroundID)
            {
                try
                {
                    // Reset every battle. The revisit first battle is Talk7603: MonstarID 4128,
                    // FightType 7 (DiFangTaoLi), BackgroundID 35.
                    RuntimeState.ArmedRevisit = ProjectRebuildPlugin.RevisitSeaRuins.Value
                        && MonstarID == 4128
                        && (int)FightType == 7
                        && BackgroundID == 35;
                    if (RuntimeState.ArmedRevisit)
                        ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 已进入重返海底遗迹首战，武装胜利后学习 821");
                }
                catch (Exception e)
                {
                    ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] StartFight.Do prefix: " + e);
                }
            }
        }

        [HarmonyPatch(typeof(Fight.FightResultMag), nameof(Fight.FightResultMag.ShowVictory))]
        internal static class ShowVictoryPatch
        {
            private static void Postfix()
            {
                try
                {
                    if (!RuntimeState.ArmedRevisit) return;
                    RuntimeState.ArmedRevisit = false;
                    LearnZhuxian("重返海底遗迹首战胜利");
                }
                catch (Exception e)
                {
                    ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] ShowVictory postfix: " + e);
                }
            }
        }

        /// <summary>
        /// Mark newly crafted equipment in its Seid. Existing saves are still recognized by the
        /// Desc "的手法" fallback in WeaponService.IsPlayerCrafted.
        /// </summary>
        [HarmonyPatch(typeof(LianQiResultManager), "createEquip")]
        internal static class CreateEquipPatch
        {
            private static void Postfix()
            {
                try
                {
                    var player = Tools.instance != null ? Tools.instance.getPlayer() : null;
                    if (player == null) return;
                    foreach (ITEM_INFO it in player.itemList.values)
                    {
                        if (it == null || it.Seid == null) continue;
                        if (it.Seid.HasField("Desc"))
                        {
                            string d = it.Seid["Desc"].str ?? "";
                            if (d.Contains("的手法") && !it.Seid.HasField("PlayerMade"))
                            {
                                it.Seid.SetField("PlayerMade", 1);
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] createEquip marker: " + e);
                }
            }
        }
    }
}

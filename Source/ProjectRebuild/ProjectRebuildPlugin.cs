using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ProjectRebuild
{
    [BepInPlugin(Guid, "重制计划", "0.3.0.0")]
    public sealed class ProjectRebuildPlugin : BaseUnityPlugin
    {
        public const string Guid = "Astriclypeus.ProjectRebuild";

        public static ProjectRebuildPlugin Instance;
        public static ManualLogSource Log;

        public static ConfigEntry<bool> ProtectSpecialWeapon;
        public static ConfigEntry<int> ProtectGrade;
        public static ConfigEntry<bool> ProtectOffhand;
        public static ConfigEntry<bool> RevisitSeaRuins;

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            // F1 = BepInEx ConfigurationManager. The section is the category header.
            ProtectSpecialWeapon = Config.Bind(
                "自定义选项：碎剑诀", "保护特殊武器", false,
                "开启后，所有非玩家炼制的武器不参与碎剑诀判定，也不会被碎剑诀摧毁。");
            ProtectGrade = Config.Bind(
                "自定义选项：碎剑诀", "保护品阶", 6,
                new ConfigDescription(
                    "品阶大于等于此值的武器不参与碎剑诀判定，也不会被摧毁。1=符器，5=通天灵宝，6=不保护任何武器（默认）。",
                    new AcceptableValueRange<int>(1, 6)));
            ProtectOffhand = Config.Bind(
                "自定义选项：碎剑诀", "保护副武器", false,
                "开启后，“控器”悟道添加的第二把武器（副手）不参与碎剑诀判定，也不会被摧毁。");
            RevisitSeaRuins = Config.Bind(
                "自定义选项：诛仙剑阵", "重返海底遗迹时获取", false,
                "关闭（默认）：在海底古树剧情中，魏老说完台词后自动学会诛仙剑阵。开启：改为在重返海底遗迹的首场战斗胜利时学会。");

            _harmony = new Harmony(Guid);
            // Patch each attributed class separately so one failed binding cannot disable all hooks.
            int patched = 0, failed = 0;
            foreach (var type in typeof(ProjectRebuildPlugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                try
                {
                    _harmony.PatchAll(type);
                    patched++;
                }
                catch (System.Exception e)
                {
                    failed++;
                    Logger.LogError("[ProjectRebuild] Harmony patch failed for " + type.Name + ": " + e);
                }
            }
            Logger.LogInfo("[ProjectRebuild] v0.3.0.0 loaded; patches=" + patched + " failed=" + failed + "; F1 settings registered.");
        }

        private void OnDestroy()
        {
            try
            {
                if (_harmony != null) _harmony.UnpatchSelf();
            }
            catch { }
        }
    }
}

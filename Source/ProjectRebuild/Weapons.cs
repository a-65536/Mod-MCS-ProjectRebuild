using System;
using System.Collections.Generic;
using Bag;
using HarmonyLib;
using JSONClass;
using KBEngine;
using UnityEngine;
using UnityEngine.UI;
using YSGame.Fight;

namespace ProjectRebuild
{
    internal sealed class WeaponRef
    {
        public ITEM_INFO Item;
        public GUIPackage.Skill Skill;
        public int Slot = -1;
        public bool Offhand;
        public bool Temp;
    }

    internal static class WeaponService
    {
        // Item IDs from the vanilla seid166BanList; engine never actually filters them.
        private static readonly HashSet<int> Blacklist = new HashSet<int> { 1, 117, 218, 304, 314 };

        private const int SpiritSwordBase = 65536100;

        private static readonly System.Reflection.FieldInfo FNowWeapon =
            AccessTools.Field(typeof(UIFightWeaponItem), "nowWeapon");
        private static readonly System.Reflection.FieldInfo FNowSkill =
            AccessTools.Field(typeof(UIFightWeaponItem), "nowSkill");
        private static readonly System.Reflection.FieldInfo FHasSkill =
            AccessTools.Field(typeof(UIFightWeaponItem), "hasSkill");
        private static readonly Dictionary<Avatar, string> OffhandCache = new Dictionary<Avatar, string>();

        public static void ClearCache()
        {
            OffhandCache.Clear();
        }

        private static string ReadSavedOffhandUuid(Avatar a)
        {
            try
            {
                var dict = Tools.instance.getPlayer().StreamData.FangAnData.GetCurEquipDict();
                BaseItem b;
                if (dict != null && dict.TryGetValue(3, out b) && b != null && !string.IsNullOrEmpty(b.Uid))
                    return b.Uid;
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Offhand identity must survive destroying the main hand: FightWeapon[1] stays slot 1 in
        /// normal fights, while the lock fallback uses equip order; cache the 控器 second weapon.
        /// </summary>
        private static bool IsOffhand(Avatar a, string uuid, bool fallback)
        {
            try
            {
                string cached;
                if (OffhandCache.TryGetValue(a, out cached) && cached == uuid) return true;
                if (!OffhandCache.ContainsKey(a))
                {
                    string saved = ReadSavedOffhandUuid(a);
                    if (!string.IsNullOrEmpty(saved)) OffhandCache[a] = saved;
                    else if (fallback) OffhandCache[a] = uuid;
                }
                if (OffhandCache.TryGetValue(a, out cached) && cached == uuid) return true;
            }
            catch { }
            return fallback;
        }

        private static ITEM_INFO SlotItem(UIFightWeaponItem slot)
        {
            try { return FNowWeapon != null ? FNowWeapon.GetValue(slot) as ITEM_INFO : null; }
            catch { return null; }
        }

        private static GUIPackage.Skill SlotSkill(UIFightWeaponItem slot)
        {
            try { return FNowSkill != null ? FNowSkill.GetValue(slot) as GUIPackage.Skill : null; }
            catch { return null; }
        }

        private static bool SlotHasSkill(UIFightWeaponItem slot)
        {
            try { return FHasSkill != null && (bool)FHasSkill.GetValue(slot); }
            catch { return false; }
        }

        public static bool IsWeaponLocked()
        {
            try
            {
                if (UIFightPanel.Inst != null && UIFightPanel.Inst.FightWeapon != null)
                {
                    foreach (var s in UIFightPanel.Inst.FightWeapon)
                    {
                        if (s != null && s.Lock != null && s.Lock.activeSelf) return true;
                    }
                }
                if (Tools.instance != null && Tools.instance.monstarMag != null)
                {
                    int ft = (int)Tools.instance.monstarMag.FightType;
                    if (ft == 20 || ft == 21) return true; // 无装备无丹药擂台 / 天劫秘术领悟
                }
            }
            catch { }
            return false;
        }

        private static bool IsWeaponItem(ITEM_INFO it)
        {
            if (it == null) return false;
            _ItemJsonData jd;
            return _ItemJsonData.DataDict.TryGetValue(it.itemId, out jd) && jd.type == 0;
        }

        private static ITEM_INFO FindEquipment(Avatar a, string uuid)
        {
            if (a == null || string.IsNullOrEmpty(uuid)) return null;
            foreach (ITEM_INFO it in a.equipItemList.values)
            {
                if (it != null && it.uuid == uuid) return it;
            }
            return null;
        }

        private static bool IsTempUuid(Avatar a, string uuid)
        {
            AvatarState st;
            if (RuntimeState.States.TryGetValue(a, out st) && st.Temp != null && st.Temp.Uuid == uuid)
                return true;
            return false;
        }

        /// <summary>Current usable weapons, ordered main hand then 控器 offhand.</summary>
        public static List<WeaponRef> GetCandidates(Avatar a)
        {
            var result = new List<WeaponRef>();
            if (a == null) return result;

            if (IsWeaponLocked())
            {
                // Weapons are locked for the whole battle: no weapon skills were created.
                // Fall back to the equipped weapons themselves, in equipment order.
                int idx = 0;
                foreach (ITEM_INFO it in a.equipItemList.values)
                {
                    if (!IsWeaponItem(it) || string.IsNullOrEmpty(it.uuid)) continue;
                    result.Add(new WeaponRef { Item = it, Offhand = IsOffhand(a, it.uuid, idx == 1), Slot = idx });
                    idx++;
                    if (idx >= 2) break;
                }
                return result;
            }

            if (UIFightPanel.Inst != null && UIFightPanel.Inst.FightWeapon != null)
            {
                var slots = UIFightPanel.Inst.FightWeapon;
                for (int i = 0; i < slots.Count && i < 2; i++)
                {
                    var s = slots[i];
                    if (s == null || !s.gameObject.activeInHierarchy) continue;
                    if (!SlotHasSkill(s)) continue; // Clear() leaves nowSkill/nowWeapon non-null
                    var sk = SlotSkill(s);
                    var it = SlotItem(s);
                    if (sk == null || it == null) continue;
                    result.Add(new WeaponRef
                    {
                        Item = it, Skill = sk, Slot = i,
                        Offhand = IsOffhand(a, it.uuid, i == 1),
                        Temp = IsTempUuid(a, it.uuid),
                    });
                }
            }

            if (result.Count == 0)
            {
                // UI fallback: avatar.skill weapon entries are created in slot order.
                int idx = 0;
                foreach (var sk in a.skill)
                {
                    if (sk == null || string.IsNullOrEmpty(sk.weaponuuid)) continue;
                    ITEM_INFO it = FindEquipment(a, sk.weaponuuid);
                    AvatarState st;
                    if (it == null && RuntimeState.States.TryGetValue(a, out st) && st.Temp != null
                        && st.Temp.Uuid == sk.weaponuuid)
                        it = st.Temp.Item;
                    if (it == null) continue;
                    result.Add(new WeaponRef
                    {
                        Item = it, Skill = sk, Slot = idx, Offhand = IsOffhand(a, it.uuid, idx == 1),
                        Temp = IsTempUuid(a, it.uuid) || sk.weaponuuid.StartsWith("PR_TEMP_"),
                    });
                    idx++;
                    if (idx >= 2) break;
                }
            }
            return result;
        }

        public static bool HasAnyWeapon(Avatar a)
        {
            return GetCandidates(a).Count > 0;
        }

        public static int GetQuality(ITEM_INFO it)
        {
            if (it == null) return 0;
            try
            {
                if (it.Seid != null && it.Seid.HasField("quality"))
                {
                    int q = it.Seid["quality"].I;
                    if (q > 0) return q;
                }
                _ItemJsonData jd;
                if (_ItemJsonData.DataDict.TryGetValue(it.itemId, out jd)) return jd.quality;
            }
            catch { }
            return 0;
        }

        /// <summary>
        /// Player-made equipment has a Seid["Desc"] written by LianQiResultManager containing "的手法";
        /// random equipment uses different wording. A PlayerMade marker is also added for future crafts.
        /// </summary>
        public static bool IsPlayerCrafted(ITEM_INFO it)
        {
            if (it == null || it.Seid == null) return false;
            try
            {
                if (it.Seid.HasField("PlayerMade") && it.Seid["PlayerMade"].I == 1) return true;
                if (it.Seid.HasField("Desc"))
                {
                    string d = it.Seid["Desc"].str ?? "";
                    if (d.Contains("的手法")) return true;
                }
            }
            catch { }
            return false;
        }

        public static bool ShouldProtect(WeaponRef w)
        {
            if (w == null || w.Item == null) return true;
            if (Blacklist.Contains(w.Item.itemId)) return true; // unconditional blacklist
            int q = GetQuality(w.Item);
            if (q >= ProjectRebuildPlugin.ProtectGrade.Value) return true;
            if (ProjectRebuildPlugin.ProtectSpecialWeapon.Value && !w.Temp && !IsPlayerCrafted(w.Item)) return true;
            if (ProjectRebuildPlugin.ProtectOffhand.Value && w.Offhand) return true;
            return false;
        }

        /// <summary>First eligible weapon after blacklist/protection filters; main hand has priority.</summary>
        public static WeaponRef PickShatterTarget(Avatar a)
        {
            var list = GetCandidates(a);
            for (int i = 0; i < list.Count; i++)
            {
                if (!ShouldProtect(list[i])) return list[i];
            }
            return null;
        }

        public static void EquipTempSpiritSword(Avatar a)
        {
            if (a == null) return;
            AvatarState st = RuntimeState.For(a);
            if (st.Temp != null) return;
            int tier;
            try { tier = Mathf.Clamp(a.getLevelType(), 1, 5); }
            catch { tier = 1; }
            int id = SpiritSwordBase + tier;
            _ItemJsonData jd;
            if (!_ItemJsonData.DataDict.TryGetValue(id, out jd))
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 灵剑物品不存在: " + id);
                return;
            }

            string uuid = "PR_TEMP_" + Guid.NewGuid().ToString("N");
            var info = new ITEM_INFO
            {
                itemId = id,
                itemCount = 1,
                itemIndex = 0,
                uuid = uuid,
                Seid = new JSONObject(JSONObject.Type.OBJECT),
            };
            GUIPackage.Skill skill;
            try
            {
                skill = new GUIPackage.Skill(id, a.level, 5);
                skill.weaponuuid = uuid;
            }
            catch (Exception e)
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 创建灵剑技能失败: " + e);
                return;
            }

            a.skill.Add(skill);
            var tw = new TempWeapon { Item = info, Skill = skill, Uuid = uuid, Slot = -1 };
            st.Temp = tw;

            if (UIFightPanel.Inst != null && UIFightPanel.Inst.FightWeapon != null && UIFightPanel.Inst.FightWeapon.Count > 0)
            {
                var slots = UIFightPanel.Inst.FightWeapon;
                int slotIndex = -1;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i] != null && !SlotHasSkill(slots[i])) { slotIndex = i; break; }
                }
                if (slotIndex < 0) slotIndex = 0;
                var slot = slots[slotIndex];
                Sprite swordSprite = null;
                try
                {
                    slot.gameObject.SetActive(true);
                    // The slot may still hold the previous weapon's icon (Clear() hides it but does not
                    // null IconImage.sprite). Resolve the new sword icon explicitly and assign it both
                    // before and after SetWeapon: the original method may throw on stale ItemDatebase
                    // entries, and Next's postfix does not run when the original throws. This removes
                    // any "same slot keeps previous item's icon" effect.
                    try
                    {
                        Texture2D swordTex = ResManager.inst.LoadTexture2D("Item Icon/" + jd.ItemIcon);
                        if (swordTex != null)
                            swordSprite = Sprite.Create(swordTex, new Rect(0f, 0f, swordTex.width, swordTex.height),
                                new Vector2(swordTex.width / 2f, swordTex.height / 2f));
                    }
                    catch (Exception e)
                    {
                        ProjectRebuildPlugin.Log.LogWarning("[ProjectRebuild] 灵剑物品图标加载失败，使用占位图: " + e.Message);
                    }
                    if (slot.IconImage != null)
                    {
                        if (swordSprite == null && slot.IconImage.sprite == null)
                        {
                            swordSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
                        }
                        if (swordSprite != null) slot.IconImage.sprite = swordSprite;
                    }
                    slot.SetWeapon(skill, info);
                    tw.Slot = slotIndex;

                    // Re-assert the correct icon after SetWeapon/Next postfix, independent of any
                    // previous sprite or per-slot cached icon.
                    if (slot.IconImage != null && swordSprite != null) slot.IconImage.sprite = swordSprite;
                    try
                    {
                        if (slot.QualityUpImage != null)
                        {
                            var qs = ResManager.inst.LoadSprite("NewUI/Inventory/Icon/MCS_icon_quality_" + (jd.quality + 1));
                            if (qs != null) slot.QualityUpImage.sprite = qs;
                        }
                        slot.RefreshCD();
                    }
                    catch (Exception e)
                    {
                        ProjectRebuildPlugin.Log.LogWarning("[ProjectRebuild] 灵剑图标/冷却刷新后置处理失败: " + e.Message);
                    }
                }
                catch (Exception e)
                {
                    ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 灵剑绑定武器槽失败: " + e);
                    // Even if the vanilla SetWeapon throws (e.g. stale ItemDatebase entry), make the
                    // slot usable and show the correct sword icon.
                    try
                    {
                        if (slot.IconImage != null && swordSprite != null) slot.IconImage.sprite = swordSprite;
                        if (slot.QualityUpImage != null)
                        {
                            var qs = ResManager.inst.LoadSprite("NewUI/Inventory/Icon/MCS_icon_quality_" + (jd.quality + 1));
                            if (qs != null) slot.QualityUpImage.sprite = qs;
                            slot.QualityUpImage.gameObject.SetActive(true);
                        }
                        slot.RefreshCD();
                    }
                    catch { }
                }
            }
            ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 凝剑诀：装备临时灵剑 item=" + id + " uuid=" + uuid + " slot=" + tw.Slot);
        }

        private static void RemoveSkillAndUI(Avatar a, ITEM_INFO item, bool touchUI)
        {
            string uuid = item != null ? item.uuid : null;
            if (string.IsNullOrEmpty(uuid)) return;
            try { a.skill.RemoveAll(s => s != null && s.weaponuuid == uuid); } catch { }
            try
            {
                if (RoundManager.instance != null) RoundManager.instance.WeaponSkillList.Remove(uuid);
            }
            catch { }
            if (touchUI && UIFightPanel.Inst != null && UIFightPanel.Inst.FightWeapon != null)
            {
                foreach (var s in UIFightPanel.Inst.FightWeapon)
                {
                    if (s == null) continue;
                    var wi = SlotItem(s);
                    if (wi != null && wi.uuid == uuid)
                    {
                        try
                        {
                            s.Clear();
                            // Clear() hides the images but leaves their previous sprites assigned; drop
                            // them so a later temp sword in this slot cannot show the old item's icon.
                            if (s.IconImage != null) s.IconImage.sprite = null;
                            if (s.QualityUpImage != null)
                            {
                                s.QualityUpImage.sprite = null;
                                s.QualityUpImage.gameObject.SetActive(false);
                            }
                        }
                        catch { }
                    }
                }
            }
        }

        public static void CleanupTemp(Avatar a, bool touchUI)
        {
            if (a == null) return;
            AvatarState st;
            if (!RuntimeState.States.TryGetValue(a, out st) || st.Temp == null) return;
            var tw = st.Temp;
            st.Temp = null;
            RemoveSkillAndUI(a, tw.Item, touchUI);
            ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 清理临时灵剑 uuid=" + tw.Uuid);
        }

        public static void CleanupAllTemps(bool touchUI)
        {
            try
            {
                var owners = new List<Avatar>(RuntimeState.States.Keys);
                foreach (var a in owners) CleanupTemp(a, touchUI);
            }
            catch { }
        }

        public static bool DestroyTarget(Avatar a, WeaponRef target)
        {
            if (a == null || target == null || target.Item == null) return false;
            if (target.Temp)
            {
                CleanupTemp(a, true);
                try { if (UIFightPanel.Inst != null) UIFightPanel.Inst.RefreshCD(); } catch { }
                ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 碎剑诀：摧毁临时灵剑");
                return true;
            }

            string uuid = target.Item.uuid;
            // Remove the weapon skill/UI first, then permanently delete the real equipment.
            RemoveSkillAndUI(a, target.Item, true);
            try
            {
                a.removeEquipItem(uuid);
            }
            catch (Exception e)
            {
                ProjectRebuildPlugin.Log.LogError("[ProjectRebuild] 碎剑诀移除装备失败: " + e);
            }
            try { if (UIFightPanel.Inst != null) UIFightPanel.Inst.RefreshCD(); } catch { }
            ProjectRebuildPlugin.Log.LogInfo("[ProjectRebuild] 碎剑诀：摧毁真实武器 item=" + target.Item.itemId + " uuid=" + uuid);
            return true;
        }
    }
}

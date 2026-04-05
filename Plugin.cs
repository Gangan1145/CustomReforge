using System.Reflection;
using Terraria;
using Terraria.ID;
using Terraria.Localization;
using TerrariaApi.Server;
using TShockAPI;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using System.IO;

namespace CustomReforge;

[ApiVersion(2, 1)]
public class Plugin : TerrariaPlugin
{
    private readonly Dictionary<string, string> _nameToCategory;
    private readonly Dictionary<string, HashSet<int>> _categoryToIds;
    private static Config _config;

    public override string Name => "CustomReforge";
    public override string Author => "淦";
    public override string Description => "允许玩家在重铸时自主选择想要的词条，支持费用倍率配置";
    public override Version Version => new(2026, 2, 19, 2); // 根据用户提供的特殊武器ID列表修正

    public Plugin(Main game) : base(game)
    {
        _nameToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _categoryToIds = new Dictionary<string, HashSet<int>>();
    }

    public override void Initialize()
    {
        LoadConfig();
        BuildMapsFromYourData();

        Commands.ChatCommands.Add(new Command("customreforge.use", HandleReforge, "reforge", "rw")
        {
            HelpText = "使用: /rw [词条名称] - 若不指定词条，则列出当前物品可用词条；若指定词条，则直接重铸为目标词条"
        });

        Commands.ChatCommands.Add(new Command("customreforge.use", ListPrefixesCommand, "reforgelist", "rwl")
        {
            HelpText = "使用: /rwl - 查看当前手中物品可用的所有词条"
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
    }

    private void LoadConfig()
    {
        string configPath = Path.Combine(TShock.SavePath, "CustomReforgeConfig.json");
        if (File.Exists(configPath))
        {
            _config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(configPath));
        }
        else
        {
            _config = new Config();
            File.WriteAllText(configPath, JsonConvert.SerializeObject(_config, Formatting.Indented));
        }
    }

    private class Config
    {
        public float CostMultiplier { get; set; } = 1.0f;
    }

    private void BuildMapsFromYourData()
    {
        // 配饰修饰语
        string[] accessory = {
            "坚硬", "守护", "装甲", "护佑", "精确", "幸运", "锯齿", "尖刺", "愤怒", "险恶",
            "轻快", "快速", "急速", "迅捷", "狂野", "鲁莽", "勇猛", "暴力", "奥秘"
        };
        foreach (var name in accessory) _nameToCategory[name] = "配饰修饰语";

        // 通用修饰语
        string[] universal = {
            "锐利", "高端", "强力", "碎裂", "破损", "粗劣", "致伤", "强劲", "粗鲁", "虚弱",
            "无情", "神级", "恶魔", "狂热"
        };
        foreach (var name in universal) _nameToCategory[name] = "通用修饰语";

        // 公共修饰语
        string[] common = {
            "迅捷", "致命", "灵活", "灵巧", "残暴", "缓慢", "迟钝", "呆滞", "惹恼", "凶险"
        };
        foreach (var name in common) _nameToCategory[name] = "公共修饰语";

        // 近战修饰语
        string[] melee = {
            "大", "巨大", "危险", "凶残", "锋利", "尖锐", "微小", "可怕", "小", "钝",
            "倒霉", "笨重", "可耻", "重", "轻", "传奇"
        };
        foreach (var name in melee) _nameToCategory[name] = "近战修饰语";

        // 远程修饰语
        string[] ranged = {
            "精准", "迅速", "急速", "恐怖", "致命", "可靠", "讨厌", "无力", "粗笨", "强大",
            "暴怒", "虚幻"
        };
        foreach (var name in ranged) _nameToCategory[name] = "远程修饰语";

        // 魔法修饰语
        string[] magic = {
            "神秘", "精巧", "精湛", "笨拙", "无知", "错乱", "威猛", "禁忌", "天界", "狂怒",
            "狂躁", "神话"
        };
        foreach (var name in magic) _nameToCategory[name] = "魔法修饰语";

        // 召唤修饰语
        string[] summon = {
            "传说", "忠诚", "英勇", "专注", "热切", "弹道", "虬结", "耐心", "狂暴", "暴躁",
            "吝啬", "虚弱", "胆小"
        };
        foreach (var name in summon) _nameToCategory[name] = "召唤修饰语";

        // 遍历所有词条ID，建立分类到ID的映射
        for (int id = 1; id < PrefixID.Count; id++)
        {
            string name = Lang.prefix[id].Value;
            if (string.IsNullOrEmpty(name)) continue;

            if (_nameToCategory.TryGetValue(name, out string category))
            {
                if (!_categoryToIds.ContainsKey(category))
                    _categoryToIds[category] = new HashSet<int>();
                _categoryToIds[category].Add(id);
            }
        }
    }

    private void HandleReforge(CommandArgs args)
    {
        if (args.Parameters.Count == 0)
        {
            ListPrefixesCommand(args);
            return;
        }
        ReforgeCommand(args);
    }

    private void ReforgeCommand(CommandArgs args)
    {
        var player = args.Player;
        if (player.TPlayer.dead)
        {
            player.SendErrorMessage("你不能在死亡状态下重铸物品！");
            return;
        }

        var item = player.TPlayer.inventory[player.TPlayer.selectedItem];
        if (item.type == ItemID.None || item.stack <= 0)
        {
            player.SendErrorMessage("你手中没有物品！");
            return;
        }
        if (!item.accessory && item.damage <= 0)
        {
            player.SendErrorMessage("只有武器和饰品可以重铸！");
            return;
        }

        string prefixName = string.Join(" ", args.Parameters);
        int prefixId = FindPrefixByName(prefixName, item);
        if (prefixId == -1)
        {
            player.SendErrorMessage($"找不到词条 '{prefixName}' 或该词条不适用于当前物品");
            return;
        }

        bool hasGoblin = Main.npc.Any(n => n.active && n.type == NPCID.GoblinTinkerer && player.TPlayer.Distance(n.position) <= 300f);
        if (!hasGoblin)
        {
            player.SendErrorMessage("你需要靠近哥布林工匠才能重铸物品！");
            return;
        }

        long reforgeCost = (long)((item.value / 3) * _config.CostMultiplier);

        long playerCoins = GetPlayerCoins(player);
        if (playerCoins < reforgeCost)
        {
            player.SendErrorMessage($"你缺少足够的资金！需要 {reforgeCost} 铜币，你只有 {playerCoins} 铜币。");
            return;
        }
        if (!TakePlayerCoinsAdvanced(player, reforgeCost))
        {
            player.SendErrorMessage("扣除金钱时发生未知错误，操作取消。");
            return;
        }

        item.prefix = (byte)prefixId;
        player.SendData(PacketTypes.PlayerSlot, "", player.Index, player.TPlayer.selectedItem);
        player.SendSuccessMessage($"已将你的 {item.Name} 重铸为 [{Lang.prefix[prefixId].Value}]！");
    }

    private void ListPrefixesCommand(CommandArgs args)
    {
        var player = args.Player;
        var item = player.TPlayer.inventory[player.TPlayer.selectedItem];
        if (item.type == ItemID.None)
        {
            player.SendErrorMessage("你手中没有物品！");
            return;
        }

        var availablePrefixes = GetAvailablePrefixes(item);
        if (availablePrefixes.Count == 0)
        {
            player.SendErrorMessage("当前物品无法重铸（无可用词条）");
            return;
        }

        player.SendInfoMessage($"=== {item.Name} 可用词条列表 ({availablePrefixes.Count}个) ===");

        var groups = availablePrefixes.GroupBy(p => GetPrefixCategory(p.Key));
        foreach (var group in groups)
        {
            player.SendMessage($"[{group.Key}]", Color.Gold);
            string line = "";
            int count = 0;
            foreach (var prefix in group.OrderBy(p => p.Key))
            {
                line += $"{prefix.Value} ";
                count++;
                if (count % 5 == 0)
                {
                    player.SendMessage(line, Color.White);
                    line = "";
                }
            }
            if (!string.IsNullOrEmpty(line))
                player.SendMessage(line, Color.White);
        }
        player.SendInfoMessage("使用 /reforge <词条名称> 或 /rw <词条名称> 来重铸");
    }

    private int FindPrefixByName(string name, Item item)
    {
        var availablePrefixes = GetAvailablePrefixes(item);
        foreach (var kvp in availablePrefixes)
            if (kvp.Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                return kvp.Key;
        foreach (var kvp in availablePrefixes)
            if (kvp.Value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                return kvp.Key;
        return -1;
    }

    /// <summary>
    /// 判断是否为只能拥有通用词条的特殊武器（矛、悠悠球、回旋镖、链球）
    /// 根据用户提供的物品ID列表进行枚举
    /// </summary>
    private bool IsUniversalOnlyWeapon(Item item)
    {
        int type = item.type;

        // 矛类 (根据用户提供的ID列表)
        if (type == 277   // 三叉戟
            || type == 2332 // 剑鱼
            || type == 1947 // 北极
            || type == 5687 // 史莱姆长矛
            || type == 1228 // 叶绿镋
            || type == 1193 // 山铜长戟
            || type == 3836 // 恐怖关刀
            || type == 274  // 暗黑长枪
            || type == 550  // 永恒之枪
            || type == 390  // 秘银长戟
            || type == 406  // 精金关刀
            || type == 802  // 腐叉
            || type == 756  // 蘑菇长矛
            || type == 1200 // 钛金三叉戟
            || type == 1186 // 钯金刺矛
            || type == 537  // 钴薙刀
            || type == 280  // 长矛
            || type == 4061 // 风暴长矛
            || type == 2331 // 黑曜石剑鱼
            )
            return true;

        // 悠悠球类 (根据用户提供的ID列表)
        if (type == 3278 // 木悠悠球
            || type == 3285 // 對打球
            || type == 3279 // 抑鬱球
            || type == 3280 // 血脈球
            || type == 3281 // 亞馬遜球
            || type == 3262 // 代碼1球
            || type == 5294 // 蜂巢球
            || type == 3282 // 噴流球
            || type == 3317 // 英勇球
            || type == 3315 // 好勝球
            || type == 3283 // 吉克球
            || type == 3290 // 獄火球
            || type == 3289 // 冰雪悠悠球
            || type == 3316 // 漸變球
            || type == 3284 // 代碼2球
            || type == 3286 // 葉列茨球
            || type == 3287 // Red的拋球
            || type == 3288 // 女武神悠悠球
            || type == 3291 // 克拉肯球
            || type == 3292 // 克蘇魯之眼
            || type == 3389 // 泰拉悠悠球
            )
            return true;

        // 回旋镖类 (根据用户提供的ID列表)
        if (type == 5298 // 三尖回旋镖
            || type == 4760 // 中士联盾
            || type == 561  // 光辉飞盘
            || type == 670  // 冰雪回旋镖
            || type == 1513 // 圣骑士锤
            || type == 4818 // 战斗扳手
            || type == 5519 // 斧头回旋镖
            || type == 284  // 木回旋镖
            || type == 1918 // 水果蛋糕旋刃
            || type == 119  // 烈焰回旋镖
            || type == 1122 // 疯狂飞斧
            || type == 191  // 荆棘旋刃
            || type == 4764 // 蘑菇回旋镖
            || type == 1825 // 血腥砍刀
            || type == 55   // 附魔回旋镖
            || type == 3030 // 飞刀
            || type == 1324 // 香蕉回旋镖
            )
            return true;

        // 链球类 (根据用户提供的ID列表)
        if (type == 389   // 太极连枷
            || type == 4272 // 滴滴怪致残者
            || type == 5012 // 烈焰链锤
            || type == 1259 // 花之力
            || type == 163  // 蓝月
            || type == 801  // 血肉之球
            || type == 162  // 链球
            || type == 5011 // 链锤
            || type == 220  // 阳炎之怒
            )
            return true;

        return false;
    }

    /// <summary>
    /// 获取物品可用的所有词条
    /// </summary>
    private Dictionary<int, string> GetAvailablePrefixes(Item item)
    {
        var result = new Dictionary<int, string>();

        // 饰品
        if (item.accessory)
        {
            if (_categoryToIds.TryGetValue("配饰修饰语", out var ids))
                foreach (int id in ids)
                    result[id] = Lang.prefix[id].Value;
            return result;
        }

        // ===== 特殊武器判断 =====
        bool isUniversalOnly = IsUniversalOnlyWeapon(item);

        // 武器类型标志
        bool isRanged = false;
        bool isMagic = false;
        bool isSummon = false;
        bool isMelee = false;

        // 如果不是特殊武器，才进行武器类型分类
        if (!isUniversalOnly)
        {
            // ===== 鞭子特殊处理 =====
            if (item.summon)
            {
                isMelee = true;
            }
            else
            {
                // --- 白名单例外处理 ---
                switch (item.type)
                {
                    // 远程武器白名单（包括鱼叉枪等不消耗弹药的特殊远程武器）
                    case ItemID.Harpoon:
                    case ItemID.Flamethrower:
                    case ItemID.ElfMelter:
                    case ItemID.BubbleGun:
                        isRanged = true;
                        break;
                }

                if (!isRanged && !isMagic && !isSummon && !isMelee)
                {
                    if ((item.useAmmo > 0) ||
                        (item.ammo != 0 && item.shoot > 0 && item.shootSpeed > 0 && item.mana == 0))
                    {
                        isRanged = true;
                    }
                    else if (item.mana > 0 && item.shoot > 0)
                    {
                        isMagic = true;
                    }
                    else if (item.summon)
                    {
                        isSummon = true;
                    }
                    else if (item.damage > 0)
                    {
                        isMelee = true;
                    }
                }
            }
        }

        // 最终安全检查
        if (!isUniversalOnly && !isRanged && !isMagic && !isSummon && !isMelee && item.damage > 0)
        {
            isMelee = true;
        }

        // 添加通用修饰语
        if (_categoryToIds.TryGetValue("通用修饰语", out var universalIds))
            foreach (int id in universalIds)
                result[id] = Lang.prefix[id].Value;

        // 添加公共修饰语
        if (_categoryToIds.TryGetValue("公共修饰语", out var commonIds))
            foreach (int id in commonIds)
                result[id] = Lang.prefix[id].Value;

        // 如果是特殊武器，只返回通用和公共词条
        if (isUniversalOnly)
        {
            return result;
        }

        // 添加专属修饰语
        if (isRanged && _categoryToIds.TryGetValue("远程修饰语", out var rangedIds))
            foreach (int id in rangedIds)
                result[id] = Lang.prefix[id].Value;
        else if (isMagic && _categoryToIds.TryGetValue("魔法修饰语", out var magicIds))
            foreach (int id in magicIds)
                result[id] = Lang.prefix[id].Value;
        else if (isSummon && _categoryToIds.TryGetValue("召唤修饰语", out var summonIds))
            foreach (int id in summonIds)
                result[id] = Lang.prefix[id].Value;
        else if (isMelee && _categoryToIds.TryGetValue("近战修饰语", out var meleeIds))
            foreach (int id in meleeIds)
                result[id] = Lang.prefix[id].Value;

        return result;
    }

    private string GetPrefixCategory(int prefixId)
    {
        string name = Lang.prefix[prefixId].Value;
        if (_nameToCategory.TryGetValue(name, out string category))
            return category;
        return "其他词条";
    }

    private long GetPlayerCoins(TSPlayer player)
    {
        long total = 0;
        for (int i = 0; i < player.TPlayer.inventory.Length; i++)
        {
            Item item = player.TPlayer.inventory[i];
            if (item.type >= ItemID.CopperCoin && item.type <= ItemID.PlatinumCoin)
            {
                total += (long)item.value * item.stack;
            }
        }
        return total;
    }

    private bool TakePlayerCoinsAdvanced(TSPlayer player, long amount)
    {
        long remaining = amount;
        int[] coinTypes = { ItemID.PlatinumCoin, ItemID.GoldCoin, ItemID.SilverCoin, ItemID.CopperCoin };
        long[] coinValues = { 1000000, 10000, 100, 1 };
        HashSet<int> slotsToUpdate = new HashSet<int>();

        for (int idx = 0; idx < coinTypes.Length; idx++)
        {
            int coinType = coinTypes[idx];
            long coinValue = coinValues[idx];
            long needThisCoin = remaining / coinValue;

            if (needThisCoin == 0) continue;

            for (int i = 0; i < player.TPlayer.inventory.Length && needThisCoin > 0; i++)
            {
                Item item = player.TPlayer.inventory[i];
                if (item.type == coinType && item.stack > 0)
                {
                    long takeFromStack = Math.Min(needThisCoin, item.stack);
                    item.stack -= (int)takeFromStack;
                    remaining -= takeFromStack * coinValue;
                    needThisCoin -= takeFromStack;

                    if (item.stack == 0)
                        item.TurnToAir();

                    slotsToUpdate.Add(i);
                }
            }
        }

        if (remaining > 0)
        {
            for (int idx = coinTypes.Length - 1; idx >= 0; idx--)
            {
                int coinType = coinTypes[idx];
                long coinValue = coinValues[idx];

                for (int i = 0; i < player.TPlayer.inventory.Length && remaining > 0; i++)
                {
                    Item item = player.TPlayer.inventory[i];
                    if (item.type == coinType && item.stack > 0)
                    {
                        item.stack--;
                        long valueSpent = coinValue;
                        long change = valueSpent - remaining;
                        remaining = 0;

                        if (item.stack == 0)
                            item.TurnToAir();
                        slotsToUpdate.Add(i);

                        if (change > 0)
                        {
                            GiveCoinsToPlayer(player, change);
                        }
                        break;
                    }
                }
                if (remaining == 0) break;
            }
        }

        foreach (int slot in slotsToUpdate)
        {
            player.SendData(PacketTypes.PlayerSlot, "", player.Index, slot);
        }

        return remaining == 0;
    }

    private void GiveCoinsToPlayer(TSPlayer player, long amount)
    {
        if (amount <= 0) return;

        int[] coinTypes = { ItemID.PlatinumCoin, ItemID.GoldCoin, ItemID.SilverCoin, ItemID.CopperCoin };
        long[] coinValues = { 1000000, 10000, 100, 1 };
        long remaining = amount;

        for (int idx = 0; idx < coinTypes.Length; idx++)
        {
            int coinType = coinTypes[idx];
            long coinValue = coinValues[idx];
            long count = remaining / coinValue;
            if (count > 0)
            {
                player.GiveItem(coinType, (int)count);
                remaining -= count * coinValue;
            }
        }
    }
}
using System.Reflection;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using Sts2Headless;

namespace StsLab;

// Display only. Keep the original Choice, its label, the encoded frame and its action index intact.
public static class ChoiceText
{
    // Use the active game's formatter for Chinese. For another game language, read only the
    // built-in Chinese tables via the game's own loader, without switching the global locale.
    private static readonly Dictionary<string, Dictionary<string, string>> Chinese = new();

    private static string? Lookup(string table, string key, LocString? title = null)
    {
        try
        {
            if (LocManager.Instance is not { } loc) return null;
            if (loc.Language == "zhs")
                return Plain((title ?? LocString.GetIfExists(table, key))?.GetFormattedText());
            if (table is not ("cards" or "monsters" or "relics" or "potions" or "rest_site_ui"
                or "events" or "ancients" or "card_reward_ui" or "gameplay_ui")) return null;
            if (!Chinese.TryGetValue(table, out var entries))
            {
                var load = typeof(LocManager).GetMethod("LoadTable", BindingFlags.NonPublic | BindingFlags.Static,
                    [typeof(string)]);
                var path = $"res://localization/zhs/{table}.json";
                entries = load?.Invoke(null, [path]) as Dictionary<string, string> ?? new();
                Chinese[table] = entries;
            }
            return Plain(entries.GetValueOrDefault(key));
        }
        catch (Exception) { return null; }
    }

    private static string? Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains('{') || text.Contains(".pages.")) return null;
        string s = Regex.Replace(Regex.Replace(text, @"\[[^\]]+\]", ""), @"\s+", " ").Trim();
        return s.Length == 0 ? null : s;
    }

    private static string? Title(LocString? title) =>
        title is null ? null : Lookup(title.LocTable, title.LocEntryKey, title);

    private static string CardName(CardModel card, string fallback)
    {
        // A card can override Title and select a different localized entry as it changes.
        // Match the title the game actually displayed instead of reimplementing those rules.
        if (LocManager.Instance?.Language == "zhs") return Plain(card.Title) ?? fallback;
        var suffix = !card.IsUpgraded ? "" : card.MaxUpgradeLevel > 1 ? $"+{card.CurrentUpgradeLevel}" : "+";
        var title = card.TitleLocString;
        if (Title(title) is { } name) return name + suffix;
        if (Chinese.TryGetValue("cards", out var cards))
        {
            var prefix = title.LocEntryKey + ".";
            var shown = card.Title;
            foreach (var (key, translation) in cards)
                if (key.StartsWith(prefix, StringComparison.Ordinal)
                    && LocString.GetIfExists("cards", key)?.GetFormattedText() + suffix == shown
                    && Plain(translation) is { } variant) return variant + suffix;
        }
        return fallback + suffix;
    }

    private static string Name(object? model, string fallback) => model switch
    {
        CardModel card => CardName(card, fallback),
        RelicModel relic => Title(relic.Title) ?? fallback,
        PotionModel potion => Title(potion.Title) ?? fallback,
        MonsterModel enemy => Title(enemy.Title) ?? fallback,
        _ => fallback
    };

    private static string Target(Choice choice)
    {
        if (choice.B is not Creature target) return "";
        if (target.IsPlayer) return " → 自身";
        var name = Name(target.Monster, "目标");
        return $" → {name}（{target.CurrentHp}血）";
    }

    private static string Event(Choice choice, int index)
    {
        var option = choice.A as EventOption;
        if (option?.IsProceed == true) return "继续前进";
        if (option?.Relic is { } relic) return Name(relic, $"遗物 {index + 1}");
        string key = option?.TextKey ?? choice.Label;
        var name = Title(option?.Title) ?? Lookup("events", key + ".title");
        // Ancient relic options can use an event key without a matching events entry.
        int marker = key.LastIndexOf(".options.", StringComparison.Ordinal);
        if (name is null && marker >= 0)
            name = Lookup("relics", key[(marker + ".options.".Length)..] + ".title");
        return name ?? Name(choice.B, $"事件选项 {index + 1}");
    }

    private static string Route(Decision decision, MapPoint point)
    {
        string room = point.PointType switch
        {
            MapPointType.Monster => "普通战斗", MapPointType.Elite => "精英战斗",
            MapPointType.Boss => "首领战斗", MapPointType.Shop => "商店",
            MapPointType.RestSite => "休息处", MapPointType.Treasure => "宝箱",
            MapPointType.Ancient => "先古之民", MapPointType.Unknown => "未知房间",
            _ => "地图节点"
        };
        // Count only the travel choices. Potion actions can coexist on the same screen.
        var points = decision.Choices.Where(c => c.Kind == ActionKind.MapMove).Select(c => c.A).OfType<MapPoint>();
        int count = points.Count(), left = points.Count(p => p.coord.col < point.coord.col);
        if (count <= 1) return "前往" + room;
        string direction = left == 0 ? "左路" : left == count - 1 ? "右路"
            : count == 3 ? "中路" : $"左起第 {left + 1} 条";
        return $"{direction} · {room}";
    }

    private static string RewardText(Choice choice) => choice.A switch
    {
        GoldReward gold => $"领取 {gold.Amount} 金币",
        PotionReward potion => "领取" + Name(potion.Potion, "药水"),
        RelicReward relic => "领取" + Name(relic.Relic, "遗物"),
        CardReward => "查看卡牌奖励",
        CardRemovalReward => "移除卡牌",
        CardUpgradeReward => "升级卡牌",
        SpecialCardReward => "领取特殊卡牌",
        Reward reward => Title(reward.Description) ?? "领取奖励",
        _ => "领取奖励"
    };

    private static string Alternative(Choice choice)
    {
        string key = (choice.Key ?? choice.Label).Split(':')[^1].ToUpperInvariant();
        return Lookup("card_reward_ui", $"OPTION_{key}.name") ?? (key switch
        {
            "SKIP" => "跳过", "REROLL" => "重掷", "SACRIFICE" => "献祭", _ => "其他奖励选项"
        });
    }

    private static string Leave(Choice choice, DecisionKind kind) => choice.Label switch
    {
        "Open chest" => "打开宝箱", "Open shop inventory" => "查看商品",
        "Continue dialogue" => "继续对话", "Finish divination" => "结束占卜",
        "Proceed from shop" => "前进至地图", "Leave shop" => "收起货架并离开", "Leave rest site" => "离开休息处",
        "Cancel selection" => "取消选择", "Continue after combat" => "前进",
        "Continue after event" => "继续",
        "Confirm map tutorial" => "确认地图教学", "Confirm reward tutorial" => "确认奖励教学",
        "Confirm relic tutorial" => "确认遗物教学", "Confirm potion tutorial" => "确认药水教学",
        "Proceed" when kind == DecisionKind.Rewards && NOverlayStack.Instance?.Peek() is NRewardsScreen screen =>
            LiveRewards.ProceedButton(screen).IsSkip ? "跳过剩余奖励" : "前进",
        _ when kind == DecisionKind.CardSelect => "取消选择",
        _ => "继续前进"
    };

    public static string Describe(Decision decision, int index)
    {
        if (decision is null || (uint)index >= (uint)decision.Choices.Count) return "暂无可用选项";
        var fallback = $"选项 {index + 1}";
        try
        {
            var c = decision.Choices[index];
            string text = c.Kind switch
            {
                ActionKind.EndTurn => "结束回合",
                ActionKind.PlayCard => "打出" + Name(c.A, "卡牌") + Target(c),
                ActionKind.UsePotion => "使用" + Name(c.A, "药水") + Target(c),
                ActionKind.DiscardPotion => "丢弃" + Name(c.A, "药水"),
                ActionKind.SelectCard => (c.B is CardModel ? "升级" : "选择") + Name(c.A, "卡牌"),
                ActionKind.ConfirmSelection when c.Label == "Skip card selection" => "跳过选牌",
                ActionKind.ConfirmSelection => decision.Kind == DecisionKind.Bundle ? "确认卡包" : "确认选择",
                ActionKind.PickCardReward => "拿取" + Name(c.A, "卡牌"),
                ActionKind.CardRewardAlt => Alternative(c),
                ActionKind.PickBundle => $"第 {(int)c.F0 + 1} 个卡包" + (c.A is CardModel ? " · " + Name(c.A, "卡牌") + "等" : ""),
                ActionKind.TakeReward => RewardText(c),
                ActionKind.Leave => Leave(c, decision.Kind),
                ActionKind.EventOption => Event(c, index),
                ActionKind.RestOption when c.A is RestSiteOption rest => Title(rest.Title) ?? $"休息处选项 {index + 1}",
                ActionKind.Buy => (c.A is MerchantCardRemovalEntry ? "移除卡牌" : "购买" + Name(c.A, "商品")) + $"（{(int)c.F0} 金币）",
                ActionKind.MapMove when c.A is MapPoint point => Route(decision, point),
                ActionKind.PickRelic => "拿取" + Name(c.A, "遗物"),
                ActionKind.SkipRelic => "跳过遗物",
                ActionKind.MinigameCell => $"{(c.F2 == 0 ? "小" : "大")}型占卜 · 第 {(int)c.F1 + 1} 行第 {(int)c.F0 + 1} 列",
                _ => fallback
            };
            return text.Length <= 26 ? text : text[..25] + "…";
        }
        catch (Exception) { return fallback; }
    }
}

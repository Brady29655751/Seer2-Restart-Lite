using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Text.RegularExpressions;

public class Buff
{
    public const int BUFFID_TOKEN = -21;
    public const int BUFFID_PVP_IV_120 = 61_0000;
    public const int BUFFID_PET_EXCHANGE = 62_0000;
    public const int BUFFID_PET_RANDOM = 62_0001;
    public const int BUFFID_PROTECT_POWERUP = -2003;
    public const int BUFFID_PROTECT_POWERDOWN = -2004;
    public const int BUFFID_RESIST_BUFF = -2005;
    // public const int BUFFID_RESIST_DAMAGE = -2006;
    public static List<int> powerBuffIds => powerupBuffIds.Concat(powerdownBuffIds).ToList();
    public static List<int> powerupBuffIds => new List<int>() { 1, 3, 5, 7, 9, -9 };
    public static List<int> powerdownBuffIds => new List<int>() { 2, 4, 6, 8, 10, -10 };
    public static List<Buff> yiteEndBuffDatabse => BuffInfo.database.Where(x => x.id.IsInRange(410000, 420000)).Select(x => new Buff(x.id)).ToList();
    public static List<Buff> yiteHardBuffDatabse => BuffInfo.database.Where(x => x.id.IsInRange(430000, 440000) || x.id.IsInRange(400010, 400015) || x.id.IsInRange(950, 999)).Select(x => new Buff(x.id)).ToList();
    public static List<Buff> yiteEasyBuffDatabse => BuffInfo.database.Where(x => x.id.IsInRange(420000, 430000) || x.id.IsInRange(400005, 400010)).Select(x => new Buff(x.id)).ToList();

    /* Basic Data */
    public BuffInfo info => GetBuffInfo(id);
    public int id;
    public string name => info.name;
    public string description => GetDescription();
    public Sprite icon => info.icon;

    /* Battle Data */
    private int _value;
    public int value
    {
        get => Mathf.Clamp(_value, minValue, maxValue);
        set => _value = Mathf.Clamp(value, minValue, maxValue);
    }
    public int turn;
    public bool ignore;
    public int minValue => int.Parse(options.Get("min_val", int.MinValue.ToString()));
    public int maxValue => int.Parse(options.Get("max_val", int.MaxValue.ToString()));
    public bool keep => float.Parse(options.Get("keep", info.keep ? "1" : "0")) != 0;
    public bool inherit => float.Parse(options.Get("inherit", info.inherit ? "1" : "0")) != 0;
    public bool legacy => float.Parse(options.Get("legacy", info.legacy ? "1" : "0")) != 0;
    public bool hide => float.Parse(options.Get("hide", info.hide ? "1" : "0")) != 0;
    public bool removable => float.Parse(options.Get("removable", info.removable ? "1" : "0")) != 0;
    public List<string> groups => options.Get("group", info.options.Get("group"))?.Split('/').ToList() ?? new List<string>();
    public Vector2 infoSize => options.Get("infoSize")?.ToVector2(delimeter: '/') ?? Vector2.zero;

    public List<Effect> effects = new List<Effect>();
    public Dictionary<string, string> options = new Dictionary<string, string>();


    public Buff(int _id, int _turn = -1, int? _value = null)
    {
        id = _id;

        InitOptionsProperty();

        turn = (_turn == -1) ? info.turn : _turn;
        value = _value ?? 0;
        ignore = false;
        effects = info.effects.Select(x => new Effect(x)).ToList();

        foreach (var e in effects)
            e.source = this;

        var data = BuffReferData.ParseDict(info.options.Get("ref_buff"))?.Get(id);
        if (data == null)
            return;

        value = _value ?? data.Value;
        options.Merge(data.options);
    }

    public Buff(BuffReferData data)
    {
        id = data.ID;
        turn = data.Turn;
        value = data.Value;
        ignore = false;
        effects = info.effects.Select(x => new Effect(x)).ToList();

        foreach (var e in effects)
            e.source = this;

        options.Merge(data.options);
    }

    public Buff(Buff rhs)
    {
        id = rhs.id;
        turn = rhs.turn;
        value = rhs.value;
        ignore = rhs.ignore;
        effects = rhs.effects.Select(x => new Effect(x)).ToList();
        options = new Dictionary<string, string>(rhs.options);

        foreach (var e in effects)
        {
            e.source = this;
        }
    }

    private void InitOptionsProperty()
    {
        options.Set("min_val", info.minValue.ToString());
        options.Set("max_val", info.maxValue.ToString());
        options.Set("keep", info.keep ? "1" : "0");
        options.Set("inherit", info.inherit ? "1" : "0");
        options.Set("legacy", info.legacy ? "1" : "0");
        options.Set("hide", info.hide ? "1" : "0");
        options.Set("legacy", info.legacy ? "1" : "0");
        options.Set("removable", info.removable ? "1" : "0");
        options.Set("infoSize", info.options.Get("infoSize", "0/0"));
    }

    public bool IsType(BuffType type)
    {
        if (!string.IsNullOrEmpty(info.overrideType))
            return info.overrideType.ToBuffType() == type;

        return type switch
        {
            BuffType.All => !IsType(BuffType.Power),
            BuffType.Power => IsType(BuffType.Powerup) || IsType(BuffType.Powerdown),
            BuffType.Powerup => IsPowerUp() || (info.type == BuffType.Powerup),
            BuffType.Powerdown => IsPowerDown() || (info.type == BuffType.Powerdown),
            BuffType.Unhealthy => IsUnhealthy(),
            BuffType.Abnormal => IsAbnormal(),
            BuffType.TurnBased => (turn > 0) && (!IsUnhealthy()) && (!IsAbnormal()),
            _ => info.type == type,
        };
    }

    public bool IsUneffectable()
    {
        int[] idList = new int[] { 90, 91, 99, 100 };
        int[] excludeIdList = new int[] { -2003, -2004, };
        return ((id <= 0) && (!excludeIdList.Contains(id)) && (!BuffInfo.IsMod(id))) || (!removable) || idList.Contains(id);
    }

    public bool IsCopyable()
    {
        return !IsPower();
    }

    public bool IsPower()
    {
        return id.IsWithin(1, 10) || id.IsWithin(-9, -10);
    }
    public bool IsPowerUp()
    {
        return powerupBuffIds.Contains(id);
    }
    public bool IsPowerDown()
    {
        return powerdownBuffIds.Contains(id);
    }
    public bool IsAbnormal()
    {
        return (info.type == BuffType.Abnormal) || (id == 199);
    }
    public bool IsUnhealthy()
    {
        return (info.type == BuffType.Unhealthy) || (id == 1999);
    }

    public bool IsUnmovable()
    {
        if (ignore)
            return false;

        if (id == 104)
            return value < 40;

        return !info.movable;
    }

    public bool IsYiTeMedicineItem()
    {
        return id.IsInRange(400005, 400015);
    }

    public static BuffInfo GetBuffInfo(int id)
    {
        return Database.instance.GetBuffInfo(id);
    }

    public static int GetExtendUIBuffId(bool extend)
    {
        return extend ? -6 : -5;
    }

    public static Buff GetExtendUIBuff(bool extend)
    {
        return new Buff(GetExtendUIBuffId(extend));
    }

    public static int GetPowerUpBuffId(int type, int powerup)
    {
        if (powerup == 0)
            return 0;

        if (type == 5)
            return (powerup > 0) ? -9 : -10;

        return 2 * type + (powerup > 0 ? 1 : 2);
    }

    public static int GetProtectBuffTypeId(BuffType type)
    {
        return type switch
        {
            BuffType.TurnBased => -2001,
            BuffType.ChanceBased => -2002,
            BuffType.Powerup => -2003,
            BuffType.Powerdown => -2004,
            _ => 0,
        };
    }

    public static Buff GetWeatherBuff(int weatherId)
    {
        int id = 50_0000 + weatherId;
        if (GetBuffInfo(id) == null)
            return new Buff(50_0000);

        return new Buff(id);
    }

    public static Buff GetFeatureBuff(Pet pet)
    {
        var featureId = pet.feature.feature?.baseId ?? 0;
        int id = (featureId > 0 ? 10_0000 : 90_0000) + Mathf.Abs(featureId);

        if (GetBuffInfo(id) == null)
            return null;

        return new Buff(id);
    }

    public static Buff GetEmblemBuff(Pet pet)
    {
        var emblemId = pet.feature.emblem?.baseId ?? 0;
        int id = (emblemId >= 0 ? 20_0000 : 80_0000) + Mathf.Abs(emblemId);

        if (GetBuffInfo(id) == null)
            return null;

        return new Buff(id, -1, 1);
    }

    public static string GetBuffDescriptionPreview(string rawDescription, Buff referenceBuff = null)
    {
        string desc = rawDescription;

        referenceBuff ??= new Buff(-1, 0, 0);

        string GetPokerValue(int value)
        {
            return value switch
            {
                11 => "J",
                12 => "Q",
                13 => "K",
                1 => "A",
                _ => value.ToString()
            };
        }
        ;

        string GetPowerupValue()
        {
            var result = string.Empty;
            for (int i = 0; i < Status.powerupNames.Length; i++)
            {
                var typeName = Status.powerupNames[i];
                var powerup = referenceBuff.GetBuffIdentifier($"option[{typeName}]");
                // if (powerup != 0)
                result += $"{Status.powerupNamesChinese[i]}{powerup.ToString("+#;-#;+0")}，";
            }
            result = result.TrimEnd("，");
            return result;
        }

        Dictionary<string, Func<int, string>> valueTypeFuncDict = new Dictionary<string, Func<int, string>>()
        {
            { "pet",        (buffValue) => Pet.GetPetInfo(buffValue)?.name ?? "精灵信息错误" },
            { "skill",      (buffValue) => Skill.GetSkill(buffValue, false)?.name ?? "技能信息错误" },
            { "buff",       (buffValue) => Buff.GetBuffInfo(buffValue)?.name ?? "印记信息错误" },
            { "element",    (buffValue) => ((Element)buffValue).GetElementName() },
            { "poker",      (buffValue) => GetPokerValue(buffValue) },
            { "powerup",    (buffValue) => GetPowerupValue() },
            { "personality",(buffValue) => ((Personality)buffValue).ToString() },
            { "who",        (buffValue) => (buffValue == 1) ? "自身" : "对方" },
            { "num",        (buffValue) => buffValue.ToString("+#;-#;0") },
            { "+num",       (buffValue) => buffValue.ToString("+#;-#;+0") },
            { "-num",       (buffValue) => buffValue.ToString("+#;-#;-0") },
            { "value",      (buffValue) => buffValue.ToString() },
        };

        string ReplaceValue(string str, string key)
        {
            var split = key.Split(':');
            var optionKey = split.Get(0, "value");
            var valueType = split.Get(1, "value");

            if (optionKey.TryTrimStart("option", out var optionName)
                && optionName.TryTrimParentheses(out optionName)
                && (!referenceBuff.options.ContainsKey(optionName)))
            {
                return str.Replace($"[{key}]", "空栏位");
            }

            var buffValue = referenceBuff.GetBuffIdentifier(optionKey);
            var valueName = valueTypeFuncDict.Get(valueType, (v) => v.ToString()).Invoke((int)buffValue);
            return str.Replace($"[{key}]", (valueType == "float") ? buffValue.ToString() : valueName);
        }

        // Match [xxx:yyy] or [option[xxx]:yyy] or [option[xxx]]
        Regex regex = new Regex(@"\[(?:option\[(?<key>[^\]]+)\](?::(?<value>[^\]]+))?|(?<left>[^:\]]+):(?<right>[^\]]+))\]");
        var matches = regex.Matches(desc).GroupBy(m => m.Value).Select(g => g.First()).ToList();

        foreach (Match match in matches)
        {
            desc = ReplaceValue(desc, match.Value.TrimParentheses());
        }

        /*
        int index = 0;
        while (true)
        {
            index = desc.IndexOf("[option[", index);
            if (index < 0)
                break;
            var optionKey = desc.Substring(index + 1).TrimParentheses();
            desc = ReplaceValue(desc, $"option[{optionKey}]");
            // desc = desc.Replace($"[option[{optionKey}]]", referenceBuff.options.Get(optionKey, $"空栏位"));
        }
        */

        foreach (var key in valueTypeFuncDict.Keys)
            desc = desc.Replace($"[{key}]", valueTypeFuncDict.Get(key, (v) => v.ToString()).Invoke(referenceBuff.value));

        desc = desc.Replace("[ENDL]", "\n").Replace("[-]", "</color>").Replace("[", "<color=#").Replace("]", ">");
        return desc;
    }

    public string GetDescription()
    {
        string desc = GetBuffDescriptionPreview(info.description, this);

        if (!keep && !IsUnhealthy() && !IsAbnormal())
            desc += "\n（换场不保留原精灵身上）";

        if (inherit)
            desc += "\n（换场继承给下一位精灵）";

        if (legacy)
            desc += "\n（阵亡继承给下一位精灵）";

        if (turn > 0)
            desc += $"\n持续 {turn} 回合";

        var round = GetBuffIdentifier("round");
        if (round > 0)
            desc += $"\n持续 {round} 轮次";

        return desc;
    }

    public float GetBuffIdentifier(string id)
    {
        if (id.TryTrimStart("option", out var trimId))
        {
            trimId = trimId.TrimParentheses();
            return Identifier.GetNumIdentifier(options.Get(trimId, info.options.Get(trimId, "0")));
        }

        if (id.TryTrimStart("group", out trimId))
        {
            var groupList = trimId.TrimParenthesesLoop();
            if (ListHelper.IsNullOrEmpty(groupList))
                return 0;

            return groupList.All(groups.Contains) ? 1 : 0;
        }

        if (id.TryTrimStart("type", out trimId) && trimId.TryTrimParentheses(out trimId))
        {
            var type = trimId.ToBuffType();
            return IsType(type) ? 1 : 0;
        }

        return id switch
        {
            "id" => this.id,
            "type" => (float)info.type,
            "value" => value,
            "turn" => turn,
            "round" => GetBuffIdentifier("option[round]"),
            "ignore" => ignore ? 1 : 0,
            "keep" => keep ? 1 : 0,
            "inherit" => inherit ? 1 : 0,
            "legacy" => legacy ? 1 : 0,
            "hide" => hide ? 1 : 0,
            "removable" => removable ? 1 : 0,
            "movable" => IsUnmovable() ? 0 : 1,
            "maxValue" => maxValue,
            "minValue" => minValue,
            _ => float.MinValue,
        };
    }

    public bool TryGetBuffIdentifier(string id, out float num)
    {
        num = GetBuffIdentifier(id);
        return num != float.MinValue;
    }

    public void SetBuffIdentifier(string id, float num)
    {
        if (id.TryTrimStart("option", out var trimId) && trimId.TryTrimParentheses(out trimId))
        {
            if ((trimId == "min_val") || (trimId == "max_val"))
                options.Set(trimId, ((int)num).ToString());
            else
                options.Set(trimId, num.ToString());
            return;
        }
        switch (id)
        {
            default:
                return;
            
            case "id":
                if (Buff.GetBuffInfo((int)num) == null)
                    return;

                this.id = (int)num;
                effects = info.effects.Select(x => new Effect(x)).ToList();
                foreach (var e in effects)
                    e.source = this;

                // 修改隐藏
                options.Set("hide", info.hide ? "1" : "0");
                return;
            
            case "value":
                this.value = (int)num;
                return;
            
            case "turn":
                turn = (int)num;
                return;
            
            case "round":
                SetBuffIdentifier("option[round]", num);
                return;
            
            case "ignore":
                ignore = num != 0;
                return;

            case "keep":
            case "inherit":
            case "legacy":
            case "hide":
            case "removable":
                SetBuffIdentifier($"option[{id}]", num);
                return;
        }
    }

}

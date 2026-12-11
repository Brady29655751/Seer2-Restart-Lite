using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

public static class Identifier
{
    public static float GetNumIdentifier(string id)
    {
        string trimId;
        float num = 0;

        if (id.TryTrimStart("random", out trimId))
        {
            if (trimId == string.Empty)
                return Random.Range(0, 100);

            if (trimId == "[old]")
                return Player.instance.random;

            if (trimId == "[new]")
            {
                Player.instance.random = Random.Range(0, 100);
                return Player.instance.random;
            }

            return trimId.TrimParentheses().ToIntRange().Random();
        }

        return float.TryParse(id, out num) ? num : 0;
    }

    public static float GetIdentifier(string id)
    {
        id = id.Replace("－", "-");

        string trimId = id;

        if (id.TryTrimStart("date.", out trimId))
        {
            var date = DateTime.Now;
            return trimId switch
            {
                "year" => date.Year,
                "month" => date.Month,
                "day" => date.Day,
                "hour" => date.Hour,
                "minute" => date.Minute,
                "second" => date.Second,
                "millisecond" => date.Millisecond,
                "dayOfWeek" => (float)date.DayOfWeek,
                _ => GetNumIdentifier(trimId),
            };
        }

        if (id.TryTrimStart("player.", out trimId))
        {
            var gameData = Player.instance.gameData;
            if (trimId.TryTrimStart("follower.", out trimId))
                return Player.instance.follower?.GetIdentifier(trimId) ?? float.MinValue;

            if (trimId.TryTrimStart("map.", out trimId))
                return Player.instance.currentMap?.GetMapIdentifier(trimId) ?? float.MinValue;

            if (trimId.TryTrimStart("pet", out trimId))
            {
                if (trimId.TryTrimParentheses(out var petIdExpr))
                {
                    var petId = (int)Identifier.GetIdentifier(petIdExpr);
                    var pet = Pet.GetExamplePet(petId);
                    if (pet == null)
                        return float.MinValue;

                    trimId = trimId.TrimStart($"[{petId}].");
                    return pet.TryGetPetIdentifier(trimId, out var num) ? num : float.MinValue;
                }
            }

            return trimId switch
            {
                "shoot" => gameData.shoot,
                "achievement" => gameData.achievement,
                _ => GetNumIdentifier(trimId),
            };
        }

        if (id.TryTrimStart("plant.", out trimId))
            return Plant.currentPlant?.GetIdentifier(trimId) ?? float.MinValue;

        if (id.TryTrimStart("animal.", out trimId))
            return Animal.currentAnimal?.GetIdentifier(trimId) ?? float.MinValue;

        if (id.TryTrimStart("data.", out trimId))
        {
            var dotIndex = trimId.IndexOf('.');
            var key = (dotIndex < 0) ? trimId : trimId.Substring(0, dotIndex);
            var data = Player.GetSceneData(key, 0);
            return data switch
            {
                Pet pet => pet.GetPetIdentifier(trimId.Substring(dotIndex + 1)),
                _ => GetNumIdentifier(data.ToString()),
            };
        }

        if (id.TryTrimStart("firstPet.", out trimId))
            return GetIdentifier("petBag[0]." + trimId);

        if (id.TryTrimStart("petBag", out trimId))
        {
            if (trimId.StartsWith("["))
            {
                var indexExpr = trimId.TrimParentheses();
                var index = (int)GetIdentifier(indexExpr);
                return Player.instance.petBag[index]?.GetPetIdentifier(trimId.TrimStart("[" + indexExpr + "].")) ?? 0;   
            }
            else
            {
                IEnumerable<Pet> petBag = Player.instance.petBag.Where(x => x != null);
                while (trimId.TryTrimParentheses(out var trimExpr, '(', ')'))
                {
                    var op = "=";
                    var options = trimExpr.Split(':');
                    if (options.Length != 2)
                    {
                        var split = Operator.SplitCondition(trimExpr, out op);
                        options = new string[] { split.Key, split.Value };
                    }
                    petBag = petBag.Where(x => Operator.Condition(op,
                        x.TryGetPetIdentifier(options[0], out var num1) ? num1 : Identifier.GetNumIdentifier(options[0]),
                        x.TryGetPetIdentifier(options[1], out var num2) ? num2 : Identifier.GetNumIdentifier(options[1]))
                    );
                    trimId = trimId.TrimStart("(" + trimExpr + ")");
                }

                trimId = trimId.TrimStart(".");
                var count = petBag.Count();

                if (trimId == "count")
                    return count;

                if (count <= 0)
                    return float.MinValue;

                var func = trimId.Split('.')[0];
                var funcId = trimId.TrimStart(func + ".");
                var defaultPet = petBag.First();
                
                return func switch
                {
                    "sum" => petBag.Sum(x => x.TryGetPetIdentifier(funcId, out var num) ? num : Identifier.GetNumIdentifier(funcId)),
                    "max" => petBag.Max(x => x.TryGetPetIdentifier(funcId, out var num) ? num : Identifier.GetNumIdentifier(funcId)),
                    "min" => petBag.Min(x => x.TryGetPetIdentifier(funcId, out var num) ? num : Identifier.GetNumIdentifier(funcId)),
                    _ => (defaultPet == null) ? 0 : (defaultPet.TryGetPetIdentifier(trimId, out var num) ? num : Identifier.GetNumIdentifier(trimId)),
                };
            }
        }

        if (id.TryTrimStart("activity", out trimId))
        {
            string activityId = trimId.TrimParentheses();

            trimId = trimId.Substring(trimId.IndexOf('.') + 1);

            if (!trimId.Contains("[default]"))
                trimId += "[default]0";

            string dataId = trimId.Substring(0, trimId.IndexOf("[default]"));
            string defaultVal = trimId.Substring(trimId.IndexOf("[default]") + 9);

            var activity = Activity.Find(activityId);
            var dataVal = activity.GetData(dataId, defaultVal);
            return float.TryParse(dataVal, out var num) ? num : 0;
        }

        if (id.TryTrimStart("battle.", out trimId))
        {
            var battle = Player.instance.currentBattle;
            return GetBattleIdentifier("state." + trimId, null, battle?.currentState?.myUnit, battle?.currentState?.opUnit);
        }

        if (id.TryTrimStart("item", out trimId))
        {
            int itemId = int.Parse(trimId.TrimParentheses());
            string dataId = trimId.Substring(trimId.IndexOf('.') + 1);
            Item item = Item.Find(itemId, trimId.StartsWith("_yite") ? YiTeRogueData.instance.itemBag : null);

            return dataId switch
            {
                _ => item?.num ?? 0,
            };
        }

        if (id.TryTrimStart("yite_rogue.", out trimId))
        {
            var rogue = YiTeRogueData.instance;
            return rogue?.GetYiTeRogueIdentifier(trimId) ?? float.MinValue;
        }

        return GetNumIdentifier(id);
    }

    public static float GetIdentifier(string id, Effect effect, Unit lhsUnit, Unit rhsUnit, object otherSource = null, bool useOtherSourceOnlyWhenTarget = true)
    {

        id = id.Replace("－", "-");

        float num = 0;
        bool isOtherSourceAvailable = (otherSource != null) && ((!useOtherSourceOnlyWhenTarget) || id.TryTrimStart("target.", out id));
        object idSource = isOtherSourceAvailable ? otherSource : effect.source;

        if (id.TryTrimStart("random", out var trimId) && trimId.TryTrimParentheses(out trimId))
            return trimId.ToIntRange(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit, otherSource, useOtherSourceOnlyWhenTarget)).Random();

        if (id.TryTrimStart("elementRelation", out trimId))
        {
            var elements = trimId.TrimParenthesesLoop();
            if ((!ListHelper.IsNullOrEmpty(elements)) && (elements.Count >= 2))
            {
                var elementDict = new Dictionary<string, int>();
                for (int i = 0; i < elements.Count; i++)
                {
                    var split = elements[i].Split(':');
                    elementDict[split[0]] = (int)Parser.ParseEffectOperation(split[1], effect, lhsUnit, rhsUnit, otherSource, useOtherSourceOnlyWhenTarget);
                }
                return PetElementSystem.GetElementRelation(elementDict.Get("atk"), (Element)elementDict.Get("def"), (Element)elementDict.Get("def.sub"));
            }
        }

        return idSource switch
        {
            BattlePet battlePet => isOtherSourceAvailable ? GetPetIdentifier(id, lhsUnit.petSystem, battlePet) :
                (battlePet.TryGetPetIdentifier(id, out num) ? num : GetBattleIdentifier(id, effect, lhsUnit, rhsUnit)),
            Pet pet => pet.TryGetPetIdentifier(id, out num) ? num : GetBattleIdentifier(id, effect, lhsUnit, rhsUnit),
            Buff buff => buff.TryGetBuffIdentifier(id, out num) ? num : GetBattleIdentifier(id, effect, lhsUnit, rhsUnit),
            Skill skill => skill.TryGetSkillIdentifier(id, out num) ? num : GetBattleIdentifier(id, effect, lhsUnit, rhsUnit),
            _ => GetBattleIdentifier(id, effect, lhsUnit, rhsUnit),
        };
    }

    public static float GetBattleIdentifier(string id, Effect effect, Unit lhsUnit, Unit rhsUnit)
    {
        string trimId = id;

        if (id.TryTrimStart("state.", out trimId))
        {
            var battle = Player.instance.currentBattle;
            var state = battle.currentState;

            if (trimId.TryTrimStart("last.", out trimId))
            {
                state = state.lastTurnState;
                if (state == null)
                    return 0;

                lhsUnit = state.GetUnitById(lhsUnit.id);
                rhsUnit = state.GetUnitById(rhsUnit.id);
            }

            if (trimId.TryTrimStart("me.", out trimId))
            {
                return trimId switch
                {
                    "order" => ListHelper.IsNullOrEmpty(state.actionOrder) ? 0 : (state.IsGoFirst(lhsUnit) ? 1 : 2),
                    _ => GetBattleIdentifier("me." + trimId, effect, lhsUnit, rhsUnit),
                };
            }

            if (trimId.TryTrimStart("op.", out trimId))
            {
                return trimId switch
                {
                    "order" => ListHelper.IsNullOrEmpty(state.actionOrder) ? 0 : (state.IsGoFirst(rhsUnit) ? 1 : 2),
                    _ => GetBattleIdentifier("op." + trimId, effect, lhsUnit, rhsUnit),
                };
            }

            return battle.GetBattleIdentifier(trimId);
        }

        if (id.TryTrimStart("me.", out trimId))
            return trimId switch
            {
                "pet.defElementRelation[op.pet.element]" => PetElementSystem.GetElementRelation(rhsUnit.pet.battleElementId, lhsUnit.pet),
                "pet.defElementRelation[op.pet.subElement]" => PetElementSystem.GetElementRelation(rhsUnit.pet.subBattleElementId, lhsUnit.pet),
                "pet.normalSkill[me.skill.id].position" => GetUnitIdentifier($"pet.normalSkill[{lhsUnit.skill?.id ?? 0}].position", lhsUnit, effect?.sourcePet),
                _ => GetUnitIdentifier(trimId, lhsUnit, effect?.sourcePet)
            };

        if (id.TryTrimStart("op.", out trimId))
            return trimId switch
            {
                "pet.defElementRelation[me.pet.element]" => PetElementSystem.GetElementRelation(lhsUnit.pet.battleElementId, rhsUnit.pet),
                "pet.defElementRelation[me.pet.subElement]" => PetElementSystem.GetElementRelation(lhsUnit.pet.subBattleElementId, rhsUnit.pet),
                "pet.normalSkill[op.skill.id].position" => GetUnitIdentifier($"pet.normalSkill[{rhsUnit.skill?.id ?? 0}].position", rhsUnit),
                _ => GetUnitIdentifier(trimId, rhsUnit)
            };

        if (id.TryTrimStart("random", out trimId))
        {
            if (trimId == string.Empty)
                return lhsUnit.random;

            if (trimId == "[new]")
                return lhsUnit.RNG();
        }

        return GetIdentifier(id);
    }

    public static float GetUnitIdentifier(string id, Unit unit, BattlePet otherSource = null)
    {
        string trimId = id;
        if (id.TryTrimStart("pet.", out trimId))
            return GetPetIdentifier(trimId, unit.petSystem, otherSource);

        if (id.TryTrimStart("skill.", out trimId))
            return GetSkillIdentifier(trimId, unit.skillSystem);

        if (id.TryTrimStart("card.", out trimId))
            return GetCardIdentifier(trimId, unit.cardSystem);

        if (id.TryTrimStart("buff", out trimId))
            return GetBuffIdentifier(trimId, unit.buffController);

        return GetNumIdentifier(id);
    }

    public static float GetPetIdentifier(string id, UnitPetSystem petSystem, BattlePet otherSource = null)
    {
        string trimId = id;

        if (petSystem.TryGetPetSystemIdentifier(id, out var num))
            return num;

        var pet = otherSource ?? petSystem.pet;

        if (id.TryTrimStart("bag", out trimId))
        {
            IEnumerable<BattlePet> petBag = petSystem.petBag.Where(x => x != null);
            while (trimId.TryTrimParentheses(out var trimExpr, '(', ')'))
            {
                var op = "=";
                var options = trimExpr.Split(':');
                if (options.Length != 2)
                {
                    var split = Operator.SplitCondition(trimExpr, out op);
                    options = new string[] { split.Key, split.Value };
                }
                petBag = petBag.Where(x => Operator.Condition(op,
                    Identifier.GetPetIdentifier(options[0], petSystem, x),
                    Identifier.GetPetIdentifier(options[1], petSystem, x))
                );
                trimId = trimId.TrimStart("(" + trimExpr + ")");
            }

            trimId = trimId.TrimStart(".");
            var count = petBag.Count();

            if (trimId == "count")
                return count;

            if (trimId == "own")
                return count > 0 ? 1 : 0;

            if (count <= 0)
                return float.MinValue;

            var func = trimId.Split('.')[0];
            var funcId = trimId.TrimStart(func + ".");
            return func switch
            {
                "sum" => petBag.Sum(x => GetPetIdentifier(funcId, petSystem, x)),
                "max" => petBag.Max(x => GetPetIdentifier(funcId, petSystem, x)),
                "min" => petBag.Min(x => GetPetIdentifier(funcId, petSystem, x)),                
                _ => GetPetIdentifier(trimId, petSystem, petBag.First()),
            };
        }

        //TODO Extend this with variable, such as op.pet.element
        if (id.TryTrimStart("defElementRelation", out trimId) &&
            trimId.TryTrimParentheses(out trimId) &&
            int.TryParse(trimId, out var elementId))
        {
            return PetElementSystem.GetElementRelation(elementId, pet);
        }

        if (id == "position")
            return petSystem.petBag.IndexOf(pet);

        if (id.StartsWith("status") || id.StartsWith("powerup"))
            return GetPetStatusIdentifier(id, pet.statusController);

        if (id.TryTrimStart("buff", out trimId))
            return GetBuffIdentifier(trimId, pet.buffController);

        if (id.TryTrimStart("personality.", out trimId))
        {
            var personalityBuff = Status.GetPersonalityBuff(pet.basic.personality);
            return personalityBuff[trimId];
        }

        if (id.TryTrimStart("ev.", out trimId))
            return pet.talent.ev[trimId];

        if (id.TryTrimStart("token.", out trimId))
        {
            var token = petSystem.tokenPetBag.Get(petSystem.petBag.IndexOf(pet));
            if (token == null)
                return 0;

            return GetPetIdentifier(trimId, petSystem, token);
        }

        return pet.TryGetPetIdentifier(id, out num) ? num : GetNumIdentifier(id);
    }

    public static float GetPetStatusIdentifier(string id, PetBattleStatusController statusController)
    {
        string trimId = id;
        if (id.TryTrimStart("status.", out trimId))
        {
            return trimId switch
            {
                "maxHp" => statusController.maxHp,
                "lostHp" => statusController.maxHp - statusController.battleStatus["hp"],
                "anger" => statusController.anger,
                "minAnger" => statusController.minAnger,
                "maxAnger" => statusController.maxAnger,
                "lostAnger"=> statusController.maxAnger - statusController.anger,
                _ => statusController.GetStatusIdentifier(trimId),
            };
        }

        if (id.TryTrimStart("powerup.", out trimId))
            return statusController.powerup[trimId];

        return GetNumIdentifier(id);
    }

    public static float GetSkillIdentifier(string id, UnitSkillSystem skillSystem, string key = null)
    {
        float num = 0;

        if (skillSystem.TryGetSkillSystemIdentifier(id, out num))
            return num;

        var skill = skillSystem.GetSkillByKey(key);
        if (skill == null)
            return float.MinValue;

        return skill.TryGetSkillIdentifier(id, out num) ? num : GetNumIdentifier(id);
    }

    public static float GetBuffIdentifier(string id, PetBattleBuffController buffController)
    {
        List<Buff> buffs = buffController.buffs;
        Buff buff = null, testBuff = null;

        if (id == ".count")
            return buffs.Count;

        if (id.StartsWith("["))
        {
            // int buffIdStartIdx = id.IndexOf('[');
            // int buffIdEndIdx = id.IndexOf(']');
            string buffIdExpr = id.TrimParentheses();

            id = id.TrimStart("[" + buffIdExpr + "].");

            // Parse failure => buffIdExpr is BuffType.
            if (!int.TryParse(buffIdExpr, out int buffId))
            {
                BuffType buffType = buffIdExpr.ToBuffType();

                if (buffType == BuffType.Powerup)
                    return id switch
                    {
                        "count" => buffs.Count(x => x.IsPowerUp()),
                        "own" => buffs.Exists(x => x.IsPowerUp()) ? 1 : 0,
                        "block" => Buff.powerupBuffIds.All(buffController.IsBuffIdBlocked) ? 1 : 0,
                        "copy" => Buff.powerupBuffIds.All(buffController.IsBuffIdCopied) ? 1 : 0,
                        _ => 0,
                    };

                if (buffType == BuffType.Powerdown)
                    return id switch
                    {
                        "count" => buffs.Count(x => x.IsPowerDown()),
                        "own" => buffs.Exists(x => x.IsPowerDown()) ? 1 : 0,
                        "block" => Buff.powerdownBuffIds.All(buffController.IsBuffIdBlocked) ? 1 : 0,
                        "copy" => Buff.powerdownBuffIds.All(buffController.IsBuffIdCopied) ? 1 : 0,
                        _ => 0,
                    };

                if (buffType == BuffType.Power)
                    return id switch
                    {
                        "count" => buffs.Count(x => x.IsPower()),
                        "own" => buffs.Exists(x => x.IsPower()) ? 1 : 0,
                        "block" => Buff.powerupBuffIds.Concat(Buff.powerdownBuffIds).All(buffController.IsBuffIdBlocked) ? 1 : 0,
                        "copy" => Buff.powerupBuffIds.Concat(Buff.powerdownBuffIds).All(buffController.IsBuffIdCopied) ? 1 : 0,
                        _ => 0,
                    };

                return id switch
                {
                    "count" => buffs.Count(x => x.IsType(buffType)),
                    "own" => buffs.Exists(x => x.IsType(buffType)) ? 1 : 0,
                    "block" => buffController.IsBuffTypeBlocked(buffType) ? 1 : 0,
                    "copy" => buffController.IsBuffTypeCopied(buffType) ? 1 : 0,
                    "id" => buffController.GetRangeBuff(x => x.IsType(buffType)).FirstOrDefault()?.id ?? 0,
                    _ => 0,
                };
            }

            // Parse success => buffIdExpr is buffId.
            buff = buffs.Find(x => x.id == buffId);
            testBuff = (Buff.GetBuffInfo(buffId) == null) ? null : new Buff(buffId);

            return id switch
            {
                "count" => buffs.Count(x => x.id == buffId),
                "own" => buffs.Exists(x => x.id == buffId) ? 1 : 0,
                "block" => buffController.IsBuffBlocked(testBuff) ? 1 : 0,
                "copy" => buffController.IsBuffCopied(testBuff) ? 1 : 0,
                _ => (buff?.TryGetBuffIdentifier(id, out float num) ?? false) ? num : GetNumIdentifier(id),
            };
        }

        if (id.StartsWith("("))
        {
            var filter = Parser.ParseConditionFilter<Buff>(id, (x, buff) => buff.TryGetBuffIdentifier(x, out float num) ? num : Identifier.GetNumIdentifier(x));
            buffs = buffs.Where(filter).ToList();
            buff = buffs.FirstOrDefault();
            var buffId = buff?.id ?? 0;
            testBuff = Buff.GetBuffInfo(buffId) == null ? null : new Buff(buffId);

            var subStr = id.TrimParenthesesLoop('(', ')')?.ConcatToString(")(");
            id = id.TrimStart("(" + subStr + ")").TrimStart('.');

            var split = id.Split('.');
            if (split.Length <= 1)
                return split[0] switch
                {
                    "count" => buffs.Count,
                    "own" => buffs.Count > 0 ? 1 : 0,
                    _ => (buff?.TryGetBuffIdentifier(split[0], out float num) ?? false) ? num : GetNumIdentifier(split[0]),
                };


            return split[1] switch
            {
                "sum" => buffs.Sum(x => x.GetBuffIdentifier(split[0])),
                "max" => buffs.Max(x => x.GetBuffIdentifier(split[0])),
                "min" => buffs.Min(x => x.GetBuffIdentifier(split[0])),
                _ => (buff?.TryGetBuffIdentifier(id, out float num) ?? false) ? num : GetNumIdentifier(id),
            };
        }

        return GetNumIdentifier(id);
    }

    public static float GetCardIdentifier(string id, UnitCardSystem cardSystem)
    {
        return cardSystem.GetCardIdentifier(id);
    }
}

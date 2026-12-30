using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

public static class EffectAbilityHandler
{
    public static Player player => Player.instance;
    public static Battle battle => player.currentBattle;

    public static bool DefaultAbility(this Effect effect, BattleState state)
    {
        var condExpr = effect.abilityOptionDict.Get("condition");
        if (string.IsNullOrEmpty(condExpr) || (condExpr == "none"))
            return true;

        if (!Effect.TryParse(condExpr, out var condEffects))
        {
            var lhsUnit = (Unit)effect.invokeUnit;
            var rhsUnit = state.GetRhsUnitById(lhsUnit.id);
            condEffects = condExpr.Split('/').Select(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit))
                ?.Select(skillId => Skill.GetSkill(skillId, false)?.effects?.Select(x => new Effect(x)).ToList()
            ).SelectMany(x => x).ToList();
        }

        // Fix timing
        foreach (var e in condEffects)
        {
            if (e.timing == EffectTiming.None)
                e.SetTiming(effect.timing);
        }

        return condEffects.Exists(x => x.Condition(effect.invokeUnit, state));
    }

    public static bool Win(this Effect effect, BattleState state)
    {
        if (state == null)
            return false;

        string who = effect.abilityOptionDict.Get("who", "me");
        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);

        state.phase = EffectTiming.OnBattleEnd;
        state.result.state = lhsUnit.IsMyUnit() ? BattleResultState.Win : BattleResultState.Lose;
        state.myUnit.isDone = state.opUnit.isDone = true;
        state.actionCursor = state.actionOrder.Count;
        return true;
    }

    public static bool Escape(this Effect effect, BattleState state)
    {
        if (state == null)
            return false;

        state.phase = EffectTiming.OnBattleEnd;
        state.result.state = state.atkUnit.IsMyUnit() ? BattleResultState.MyEscape : BattleResultState.OpEscape;
        state.myUnit.isDone = state.opUnit.isDone = true;
        state.actionCursor = state.actionOrder.Count;
        return true;
    }

    public static bool Capture(this Effect effect, BattleState state)
    {
        if (state == null)
            return false;

        string prob = effect.abilityOptionDict.Get("prob", "0");
        if (!float.TryParse(prob, out float value))
            return false;

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = state.GetUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);

        float lostPercent = 1 - (rhsUnit.pet.hp * 1f / rhsUnit.pet.maxHp);
        if (value < 100)
        {
            if (rhsUnit.pet.buffController.GetBuff(-2) != null)
                value /= 3f;

            if (lostPercent <= 0.25f)
                value *= 0.25f;
            else if (lostPercent <= 0.5f)
                value *= 1f;
            else if (lostPercent <= 0.75f)
                value *= 1.5f;
            else
                value *= 2f;
        }

        bool isSuccess = (rhsUnit.pet.basic.baseId == 10) || (value >= lhsUnit.RNG());
        lhsUnit.skill.options.Set("capture_result", isSuccess ? "true" : "false");

        if (isSuccess)
        {
            state.phase = EffectTiming.OnBattleEnd;
            state.result.state = BattleResultState.CaptureSuccess;
            state.myUnit.isDone = state.opUnit.isDone = true;
            state.actionCursor = state.actionOrder.Count;
        }
        return true;
    }

    public static bool PetChange(this Effect effect, BattleState state)
    {
        if (state == null)
            return false;

        string who = effect.abilityOptionDict.Get("who", "me");
        string target = effect.abilityOptionDict.Get("target_index", "-1");

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit rhsUnit = state.GetRhsUnitById(invokeUnit.id);
        Unit petChangeUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : rhsUnit;

        // Check pet bag index.
        var randomIndexList = petChangeUnit.petSystem.petBag.FindAllIndex(x => (x != null) && (x != petChangeUnit.pet) && (!x.isDead)).ToList();
        if ((target == "random") && (randomIndexList.Count == 0))
            return false;

        int targetIndex = (target == "random") ? randomIndexList.Random() : (int)(Parser.ParseEffectOperation(target, effect, invokeUnit, rhsUnit));
        if (targetIndex < 0)
            return false;

        // On before pet change
        var tmpPhase = state.phase;
        state.phase = EffectTiming.OnBeforePetChange;
        state.ApplyBuffs();
        state.phase = tmpPhase;

        // Inherit Buffs: 主動換場繼承
        // Legacy Buffs: 死亡繼承
        bool isDead = petChangeUnit.pet.isDead;
        float anger = petChangeUnit.pet.anger;
        float petSendAngerRatio = (petChangeUnit.pet.buffController.GetBuff(63)?.value ?? 80) / 100f;
        var inheritBuffs = petChangeUnit.pet.buffs.FindAll(x => x.inherit);
        var legacyBuffs = petChangeUnit.pet.buffs.FindAll(x => x.legacy);

        // Remove buffs that dont keep when change pet. Refresh stayTurn of all pet to 0.
        petChangeUnit.pet.buffController.RemoveRangeBuff(x => !x.keep, petChangeUnit, state);
        petChangeUnit.petSystem.cursor = targetIndex;
        petChangeUnit.petSystem.RefreshStayTurn();

        // Set anger to 80% original anger. Inherit buffs according to dead or not.
        float petReceiveAngerRatio = (petChangeUnit.pet.buffController.GetBuff(64)?.value ?? 100) / 100f;
        petChangeUnit.pet.anger = Mathf.FloorToInt(anger * petSendAngerRatio * petReceiveAngerRatio);
        petChangeUnit.pet.buffController.AddRangeBuff((isDead ? legacyBuffs : inheritBuffs), petChangeUnit, state);

        // Record that this pet has participated in fight.
        if (petChangeUnit.id == state.myUnit.id)
            state.result.AddFightPetCursor(targetIndex);

        // On after pet change
        state.phase = EffectTiming.OnAfterPetChange;
        state.ApplyBuffs();
        state.phase = tmpPhase;

        return true;
    }

    public static bool Heal(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string type = effect.abilityOptionDict.Get("type", "skill");
        string add = effect.abilityOptionDict.Get("add", "0");
        string set = effect.abilityOptionDict.Get("set", "none");
        string max = effect.abilityOptionDict.Get("max", "none");
        string option = effect.abilityOptionDict.Get("option", null);

        if (state == null)
        {
            Pet healPet = (Pet)effect.invokeUnit;
            var setHp = Parser.ParseEffectOperation((set == "none") ? add : set, effect, null, null, healPet);
            if (set == "none")
                setHp += healPet.currentStatus.hp;

            healPet.currentStatus.hp = Mathf.Clamp((int)setHp, 0, healPet.normalStatus.hp);
            return true;
        }

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        List<BattlePet> targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);

        bool isSuccess = false;

        for (int i = 0; i < targetList.Count; i++)
        {
            var heal = Parser.ParseEffectOperation(add, effect, lhsUnit, rhsUnit, targetList[i]);
            var rec = targetList[i].battleStatus.rec;
            var setHp = (set == "none") ? 0 : (int)Parser.ParseEffectOperation(set, effect, lhsUnit, rhsUnit, targetList[i]);
            var maxHp = (max == "none") ? 0 : (int)Parser.ParseEffectOperation(max, effect, lhsUnit, rhsUnit, targetList[i]);

            // 效果触发时结算，立即修改数值
            var onEffect = state.GetEffectsByTiming(EffectTiming.OnEffect, state.GetEffectHandler(null, false), x =>
            Parser.ParseConditionFilter<Effect>(x.abilityOptionDict.Get("condition"), (expr, e) => expr switch
            {
                "add" => heal,
                "rec" => rec,
                "set" => setHp,
                "max" => maxHp,
                "key[skill]" => (type.Split("_").First() == "skill") ? 1 : 0,
                "key[buff]" => (type.Split("_").First() == "buff") ? 1 : 0,
                "key[item]" => (type.Split("_").First() == "item") ? 1 : 0,
                _ => e.TryGetEffectIdentifier(expr.Replace('：', ':'), out var value) ? value : Identifier.GetNumIdentifier(expr),
            })(effect)).OrderBy(x => x.priority).ToList();

            onEffect.ForEach(x =>
            {
                var who = x.abilityOptionDict.Get("who", "me");
                var type = x.abilityOptionDict.Get("type");
                var op = x.abilityOptionDict.Get("op");
                var value = x.abilityOptionDict.Get("value");
                if (string.IsNullOrEmpty(type))
                    return;

                var effectInvokeUnit = (Unit)x.invokeUnit;
                var effectLhsUnit = (who == "me") ? state.GetUnitById(effectInvokeUnit.id) : state.GetRhsUnitById(effectInvokeUnit.id);
                if (effectLhsUnit.id != lhsUnit.id)
                    return;

                switch (type)
                {
                    default:
                        break;
                    case "add":
                        heal = Operator.Operate(op, heal, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit, targetList[i]));
                        break;
                    case "rec":
                        rec = Operator.Operate(op, rec, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit, targetList[i]));
                        break;
                    case "set":
                        setHp = (int)Operator.Operate(op, setHp, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit, targetList[i]));
                        break;
                    case "max":
                        maxHp = (int)Operator.Operate(op, maxHp, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit, targetList[i]));
                        break;
                }

                x.PostProcess(true, state);
            });

            if (set != "none")
            {
                if (setHp <= 0)
                {
                    var petBlock = !ListHelper.IsNullOrEmpty(targetList[i].buffController.GetRangeBuff(x => (x.id == 99) || (x.id == -8)));
                    var unitBlock = lhsUnit.unitBuffs.Exists(x => (x.id == 99) || (x.id == -8));
                    if (petBlock || unitBlock)
                        continue;
                }

                targetList[i].hp = setHp;
                isSuccess = true;
                continue;
            }

            if (max != "none")
            {
                if (maxHp <= 0)
                {
                    var petBlock = !ListHelper.IsNullOrEmpty(targetList[i].buffController.GetRangeBuff(x => (x.id == 99) || (x.id == -8)));
                    var unitBlock = lhsUnit.unitBuffs.Exists(x => (x.id == 99) || (x.id == -8));
                    if (petBlock || unitBlock)
                        continue;
                }

                if ((maxHp < targetList[i].maxHp) && (!ListHelper.IsNullOrEmpty(targetList[i].buffController.GetRangeBuff(x => (x.id == -7) || (x.id == -8)))))
                    continue;

                targetList[i].maxHp = maxHp;
                isSuccess = true;
                continue;
            }

            // If already dead, no heal.
            if (targetList[i].hp <= 0)
                continue;

            if (targetList[i].buffController.GetBuff(100) != null)
                rec = Mathf.Max(rec, 100);

            int healAdd = (int)(heal * ((heal > 0) ? (rec / 100f) : 1));
            var isHealCurrentPet = (who == "me") && (targetList[i] == lhsUnit.pet);
            var overHeal = Mathf.Max(0, healAdd - (targetList[i].maxHp - targetList[i].hp));

            if (type == "item")
            {
                if (isHealCurrentPet)
                {
                    lhsUnit.skillSystem.itemHeal += healAdd;
                    if (healAdd > 0)
                        lhsUnit.skillSystem.itemOverHeal += overHeal;
                }
            }
            else if (type == "skill")
            {
                if (isHealCurrentPet)
                {
                    lhsUnit.skillSystem.skillHeal += healAdd;
                    if (healAdd > 0)
                        lhsUnit.skillSystem.skillOverHeal += overHeal;
                }
            }
            else if (type == "buff")
            {
                lhsUnit.skillSystem.buffHeal += healAdd;
                healAdd = 0;
            }
            else
            {
                var healDict = lhsUnit.skillSystem.healDict;
                var keys = option switch
                {
                    "start" => healDict.Keys.Where(x => x.StartsWith(type)),
                    "end" => healDict.Keys.Where(x => x.EndsWith(type)),
                    "contain" => healDict.Keys.Where(x => x.Split("_").Contains(type)),
                    _ => type.SingleToList()
                };

                foreach (var key in keys)
                {
                    if (key.StartsWith("buff") || isHealCurrentPet)
                    {
                        var keyType = key.Split("_")[0];
                        lhsUnit.skillSystem.healDict[key] = lhsUnit.skillSystem.healDict.Get(key, 0) + healAdd;

                        if (isHealCurrentPet && (healAdd > 0))
                        {
                            if (keyType == "skill")
                                lhsUnit.skillSystem.skillOverHeal += overHeal;
                            else if (keyType == "item")
                                lhsUnit.skillSystem.itemOverHeal += overHeal;
                        }
                    }
                }

                if (keys.Any(x => x.StartsWith("buff")))
                    healAdd = 0;
            }

            targetList[i].hp += healAdd;
            isSuccess = true;
        }

        return isSuccess;
    }

    public static bool Rage(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string type = effect.abilityOptionDict.Get("type", "anger");
        string mult = effect.abilityOptionDict.Get("mult", "0/1");
        string add = effect.abilityOptionDict.Get("add", "0");
        string set = effect.abilityOptionDict.Get("set", "none");
        string min = effect.abilityOptionDict.Get("min", "none");
        string max = effect.abilityOptionDict.Get("max", "none");
        string filterList = effect.abilityOptionDict.Get("filter", "none");
        string random = effect.abilityOptionDict.Get("random", "false");
        string randomTypeCountExpr = effect.abilityOptionDict.Get("random_count", "-1");

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);

        var statusController = lhsUnit.pet.statusController;
        var skillController = lhsUnit.pet.skillController;

        var isRandom = bool.Parse(random);
        var randomTypeCount = (int)Parser.ParseEffectOperation(randomTypeCountExpr, effect, lhsUnit, rhsUnit);
        var filter = Parser.ParseConditionFilter<Skill>(filterList, (expr, skill) =>
        {
            return skill.TryGetSkillIdentifier(expr, out var num) ? num : Identifier.GetNumIdentifier(expr);
        });

        var rage = Parser.ParseEffectOperation(add, effect, lhsUnit, rhsUnit);
        var rec = lhsUnit.pet.battleStatus.angrec;
        var setAnger = (int)Parser.ParseEffectOperation(set, effect, lhsUnit, rhsUnit);
        var maxAnger = (max == "none") ? statusController.maxAnger : (int)Parser.ParseEffectOperation(max, effect, lhsUnit, rhsUnit);
        var minAnger = (min == "none") ? statusController.minAnger : (int)Parser.ParseEffectOperation(min, effect, lhsUnit, rhsUnit);

        // 效果触发时结算，立即修改数值
        var onEffect = state.GetEffectsByTiming(EffectTiming.OnEffect, state.GetEffectHandler(null, false), x =>
        Parser.ParseConditionFilter<Effect>(x.abilityOptionDict.Get("condition"), (expr, e) => expr switch
        {
            "add" => rage,
            "rec" => rec,
            "set" => (set == "none") ? -1 : setAnger,
            "max" => (max == "none") ? -1 : maxAnger,
            "min" => (min == "none") ? -1 : minAnger,
            "type[anger]" => (type == "anger") ? 1 : 0,
            "type[pp]" => (type == "pp") ? 1 : 0,
            _ => e.TryGetEffectIdentifier(expr.Replace('：', ':'), out var value) ? value : Identifier.GetNumIdentifier(expr),
        })(effect)).OrderBy(x => x.priority).ToList();

        onEffect.ForEach(x =>
        {
            var who = x.abilityOptionDict.Get("who", "me");
            var type = x.abilityOptionDict.Get("type");
            var op = x.abilityOptionDict.Get("op");
            var value = x.abilityOptionDict.Get("value");
            if (string.IsNullOrEmpty(type))
                return;

            var effectInvokeUnit = (Unit)x.invokeUnit;
            var effectLhsUnit = (who == "me") ? state.GetUnitById(effectInvokeUnit.id) : state.GetRhsUnitById(effectInvokeUnit.id);
            if (effectLhsUnit.id != lhsUnit.id)
                return;

            switch (type)
            {
                default:
                    break;
                case "add":
                    rage = Operator.Operate(op, rage, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit));
                    break;
                case "rec":
                    rec = Operator.Operate(op, rec, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit));
                    break;
                case "set":
                    setAnger = (int)Operator.Operate(op, setAnger, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit));
                    break;
                case "max":
                    maxAnger = (int)Operator.Operate(op, maxAnger, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit));
                    break;
                case "min":
                    minAnger = (int)Operator.Operate(op, minAnger, Parser.ParseEffectOperation(value, x, lhsUnit, rhsUnit));
                    break;
            }
            x.PostProcess(true, state);
        });

        switch (type)
        {
            case "anger":
                statusController.minAnger = minAnger;
                statusController.maxAnger = maxAnger;

                if (set == "none")
                {
                    int angerAdd = (int)(rage * ((rage > 0) ? (rec / 100f) : 1));
                    lhsUnit.pet.anger += angerAdd;
                }
                else
                {
                    lhsUnit.pet.anger = setAnger;
                }
                break;

            case "pp":
                var ppSkills = skillController.allSkills.Where(x => x != null).Where(filter).ToList();
                if (isRandom)
                    ppSkills = ppSkills.Random(randomTypeCount);

                if (set == "none")
                {
                    ppSkills.ForEach(x => x.PP += (int)rage);
                }
                else
                {
                    ppSkills.ForEach(x => x.PP = setAnger);
                }
                break;
        }
        return true;
    }

    //! Note that currently block powerup/down should be together with clear powerup/down
    public static bool Powerup(this Effect effect, BattleState state)
    {
        Status status = new Status();
        string[] typeNames = Status.powerupNames;

        string who = effect.abilityOptionDict.Get("who", "me");
        string random = effect.abilityOptionDict.Get("random", "false");
        string opCopy = effect.abilityOptionDict.Get("copy", "false");
        string min = effect.abilityOptionDict.Get("min", "none");
        string max = effect.abilityOptionDict.Get("max", "none");
        string set = effect.abilityOptionDict.Get("set");

        bool isRandom = false, isOpCopy = false;
        if ((!bool.TryParse(random, out isRandom)) || ((opCopy != "reverse") && (!bool.TryParse(opCopy, out isOpCopy))))
            return false;

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        List<BattlePet> targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);

        for (int j = 0; j < targetList.Count; j++)
        {
            var pet = targetList[j];
            var statusController = pet.statusController;
            var buffController = pet.buffController;

            // Prepare Powerup Status
            for (int type = 0; type < typeNames.Length; type++)
            {
                var powerup = pet.statusController.powerup[type];
                var defaultValue = (set == "true") ? powerup : 0;
                var add = effect.abilityOptionDict.Get(typeNames[type], defaultValue.ToString());

                if (effect.abilityOptionDict.TryGet("all", out var specialValue))
                    add = specialValue;

                if (effect.abilityOptionDict.TryGet("pos", out specialValue) && (powerup > 0))
                    add = specialValue;

                if (effect.abilityOptionDict.TryGet("neg", out specialValue) && (powerup < 0))
                    add = specialValue;

                status[type] = (add == "op") ? rhsUnit.pet.statusController.powerup[type]
                    : Parser.ParseEffectOperation(add, effect, lhsUnit, rhsUnit, pet);

                if (!string.IsNullOrEmpty(set))
                {
                    var setValue = set switch
                    {
                        "true" => status[type],
                        _ => Parser.ParseEffectOperation(set, effect, lhsUnit, rhsUnit, pet),
                    };

                    status[type] = setValue - powerup;
                }
            }

            if (isRandom)
            {
                string pdf = effect.abilityOptionDict.Get("random_pdf", "none");
                string randomTypeCountExpr = effect.abilityOptionDict.Get("random_count", "1");
                int count = status.Count(x => x != 0);
                int randomTypeCount = (int)Parser.ParseEffectOperation(randomTypeCountExpr, effect, lhsUnit, rhsUnit, targetList[j]);

                if (pdf == "none")
                {
                    // pass.
                }
                else if (pdf == "uniform")
                {
                    // Uniformly random can have 2 or more different types powerup.
                    var typeList = Enumerable.Range(0, count).ToList().Random(randomTypeCount, false);
                    for (int i = 0, index = 0; i < typeNames.Length; i++)
                    {
                        if (status[i] == 0)
                            continue;

                        status[i] = typeList.Contains(index) ? status[i] : 0;
                        index++;
                    }
                }
                else
                {
                    // Custom pdf cannot have 2 or more different types powerup.
                    var probList = pdf.ToFloatList('/');
                    var sum = probList.Sum();
                    float rng = Random.Range(0f, sum);
                    int type = 0;
                    for (type = 0; type < probList.Count; type++)
                    {
                        if (probList[type] >= rng)
                            break;

                        rng -= probList[type];
                    }
                    for (int i = 0, index = 0; i < 5; i++)
                    {
                        if (status[i] == 0)
                            continue;

                        status[i] = (index == type) ? status[i] : 0;
                        index++;
                    }
                }
            }

            // Handle min and max powerup.
            if (min != "none")
            {
                var minPowerup = (int)Parser.ParseEffectOperation(min, effect, lhsUnit, rhsUnit, targetList[j]);
                pet.statusController.SetMinPowerUp(minPowerup * Status.one);
            }

            if (max != "none")
            {
                var maxPowerup = (int)Parser.ParseEffectOperation(max, effect, lhsUnit, rhsUnit, targetList[j]);
                pet.statusController.SetMaxPowerUp(maxPowerup * Status.one);
            }

            // Powerup.
            if (set == null)
            {
                if (buffController.GetBuff(45) != null)
                    status = status.Select(x => x * (x > 0 ? 2 : 1));

                if (buffController.GetBuff(46) != null)
                    status = status.Select(x => x * (x < 0 ? 2 : 1));

                if (buffController.GetBuff(94) != null)
                    status *= -1;
            }

            pet.PowerUp(status, lhsUnit, state, set != null);
        }

        if (opCopy == "reverse")
        {
            rhsUnit.pet.PowerUp(-1 * status, rhsUnit, state);
            return true;
        }

        if (isOpCopy)
        {
            rhsUnit.pet.PowerUp(status, rhsUnit, state);
            return true;
        }

        return true;
    }

    //! Note that add hp wont work, since it should be heal.
    //! Note that add anger wont work, since it should be rage.
    public static bool AddStatus(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string key = effect.abilityOptionDict.Get("key", "current");
        string type = effect.abilityOptionDict.Get("type", "5");
        string mult = effect.abilityOptionDict.Get("mult", "0/1");
        string add = effect.abilityOptionDict.Get("add", "0");

        var typeList = type.ToIntList('/');
        if (ListHelper.IsNullOrEmpty(typeList))
            return false;

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        List<BattlePet> targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);

        for (int j = 0; j < targetList.Count; j++)
        {
            var pet = targetList[j];

            for (int i = 0; i < typeList.Count; i++)
            {
                int statusType = typeList[i];
                var statusController = pet.statusController;
                float statusMult = Parser.ParseEffectOperation(mult, effect, lhsUnit, rhsUnit);
                int statusAdd = (int)Parser.ParseEffectOperation(add, effect, lhsUnit, rhsUnit);

                Action<int, float> MultFunc = key switch
                {
                    "init" => statusController.MultInitStatus,
                    _ => statusController.MultCurrentStatus,
                };

                Action<int, int> AddFunc = key switch
                {
                    "init" => statusController.AddInitStatus,
                    _ => statusController.AddBattleStatus,
                };

                if (statusMult != 0)
                    MultFunc(statusType, statusMult);

                //statusAdd += Mathf.FloorToInt(pet.initStatus[statusType] * statusMult);
                AddFunc(statusType, statusAdd);
            }
        }

        return true;
    }

    public static bool BlockOrCopyBuff(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string op = effect.abilityOptionDict.Get("op", "+");
        string spList = effect.abilityOptionDict.Get("sp_list", "none");
        string idList = effect.abilityOptionDict.Get("id_list", "0");
        string typeList = effect.abilityOptionDict.Get("type_list", "none");

        List<int> idBlockList = idList.ToIntList('/');
        List<BuffType> typeBlockList = typeList.Split('/').Select(x => x.ToBuffType()).ToList();

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        var statusController = lhsUnit.pet.statusController;
        var buffController = lhsUnit.pet.buffController;

        Action<List<int>> idFunc = op switch
        {
            "+" => buffController.BlockBuff,
            "-" => buffController.UnblockBuff,
            "*" => buffController.CopyBuff,
            "/" => buffController.UncopyBuff,
            _ => (idList) => { }
            ,
        };

        Action<List<BuffType>> typeFunc = op switch
        {
            "+" => buffController.BlockBuffWithType,
            "-" => buffController.UnblockBuffWithType,
            "*" => buffController.CopyBuffWithType,
            "/" => buffController.UncopyBuffWithType,
            _ => (typeList) => { }
            ,
        };

        Action<string> spFunc = op switch
        {
            "+" => buffController.BlockBuffWithString,
            "-" => buffController.UnblockBuffWithString,
            _ => (spList) => { }
        };

        // Switch special type
        if (typeBlockList.Remove(BuffType.Power))
            idBlockList.AddRange(Buff.powerupBuffIds.Concat(Buff.powerdownBuffIds));

        if (typeBlockList.Remove(BuffType.Powerup))
            idBlockList.AddRange(Buff.powerupBuffIds);

        if (typeBlockList.Remove(BuffType.Powerdown))
            idBlockList.AddRange(Buff.powerdownBuffIds);

        idFunc.Invoke(idBlockList);
        typeFunc.Invoke(typeBlockList);
        spFunc.Invoke(spList);
        return true;
    }

    public static bool AddBuff(this Effect effect, BattleState state)
    {
        string key = effect.abilityOptionDict.Get("key", string.Empty);
        string who = effect.abilityOptionDict.Get("who", "me");
        string id = effect.abilityOptionDict.Get("id", "0");
        string turn = effect.abilityOptionDict.Get("turn", "-1");
        string option = effect.abilityOptionDict.Get("option", string.Empty);
        var isValueExist = effect.abilityOptionDict.TryGet("value", out var value, "0");

        var idExpr = id.TryTrimStart("!", out var idListExpr) ? idListExpr.Substring(1, idListExpr.Length - 2).Split('/') : new string[] { id };
        var turnExpr = turn.TryTrimStart("!", out var turnListExpr) ? turnListExpr.Substring(1, turnListExpr.Length - 2).Split('/') : new string[] { turn };
        var valueExpr = value.TryTrimStart("!", out var valueListExpr) ? valueListExpr.Substring(1, valueListExpr.Length - 2).Split('/') : new string[] { value };
        var optionExpr = option.TryTrimStart("!", out var optionListExpr) ? optionListExpr.Substring(1, optionListExpr.Length - 2).Split('/') : new string[] { option };
        int buffCount = idExpr.Length;

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        List<BattlePet> targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);
        bool isFieldLocked = (lhsUnit.pet.buffController.GetBuff(92) != null) || (rhsUnit.pet.buffController.GetBuff(92) != null);

        bool isSuccess = false;

        for (int j = 0; j < targetList.Count; j++)
        {
            var pet = targetList[j];
            var buffController = targetList[j].buffController;

            for (int k = 0; k < buffCount; k++)
            {
                int buffTurn = (int)Parser.ParseEffectOperation(turnExpr[k], effect, lhsUnit, rhsUnit);
                int buffValue = (int)Parser.ParseEffectOperation(valueExpr[k], effect, lhsUnit, rhsUnit);
                int buffId = 0;
                var buffIdList = new List<int>();

                if (idExpr[k].TryTrimStart("unique", out var trimId))
                {
                    if (trimId.StartsWith("("))
                    {
                        var filter = Parser.ParseConditionFilter<BuffInfo>(trimId, (id, buffInfo) =>
                        {
                            if (buffInfo == null)
                                return float.MinValue;
                            var buff = new Buff(buffInfo.id);
                            return buff.TryGetBuffIdentifier(id, out var num) ? num : Identifier.GetNumIdentifier(id);
                        });

                        buffIdList = Database.instance.buffInfoDict.Where(entry => filter(entry.Value)).Select(entry => entry.Key).ToList();
                    }
                    else if (trimId.TryTrimParentheses(out var buffTypeExpr))
                    {
                        var buffTypeSplitList = buffTypeExpr.Split('|');
                        if (buffTypeSplitList.All(x => x.ToBuffType() != BuffType.None))
                        {
                            foreach (var buffTypeSplit in buffTypeSplitList)
                            {
                                var buffType = buffTypeSplit.ToBuffType();
                                buffIdList = buffIdList.Concat(Database.instance.buffInfoDict.Where(entry => entry.Value.type == buffType).Select(entry => entry.Key)).ToList();
                            }
                        }
                        else
                        {
                            buffIdList = buffTypeExpr.ToIntRange();
                        }   
                    }

                    if (!string.IsNullOrEmpty(key) || buffIdList.Exists(x => Buff.GetBuffInfo(x) == null))
                        return false;

                    buffIdList = buffIdList.Where(x => !buffController.buffs.Exists(y => y.id == x)).ToList();
                    if (ListHelper.IsNullOrEmpty(buffIdList))
                        return false;

                    buffId = buffIdList.Random();
                }
                else if (idExpr[k].TryTrimStart("random", out trimId))
                {
                    if (trimId.StartsWith("("))
                    {
                        var filter = Parser.ParseConditionFilter<BuffInfo>(trimId, (id, buffInfo) =>
                        {
                            if (buffInfo == null)
                                return float.MinValue;

                            var buff = new Buff(buffInfo.id);
                            return buff.TryGetBuffIdentifier(id, out var num) ? num : Identifier.GetNumIdentifier(id);
                        });

                        buffIdList = Database.instance.buffInfoDict.Where(entry => filter(entry.Value)).Select(entry => entry.Key).ToList();
                        buffId = buffIdList.Random();
                    }
                    else if (trimId.TryTrimParentheses(out var buffTypeExpr))
                    {
                        var buffTypeSplitList = buffTypeExpr.Split('|');
                        if (buffTypeSplitList.All(x => x.ToBuffType() != BuffType.None))
                        {
                            foreach (var buffTypeSplit in buffTypeSplitList)
                            {
                                var buffType = buffTypeSplit.ToBuffType();
                                buffIdList = buffIdList.Concat(Database.instance.buffInfoDict.Where(entry => entry.Value.type == buffType).Select(entry => entry.Key)).ToList();
                            }
                            buffId = buffIdList.Random();
                        }
                        else
                        {
                            buffId = (int)Parser.ParseEffectOperation(idExpr[k], effect, lhsUnit, rhsUnit);
                        }
                    }
                }
                else
                {
                    buffId = (int)Parser.ParseEffectOperation(idExpr[k], effect, lhsUnit, rhsUnit);
                }

                var newBuffInfo = Buff.GetBuffInfo(buffId);
                if (string.IsNullOrEmpty(key) && (newBuffInfo == null))
                    return false;

                // The key prefix "rule" is reserved for pvp rules.
                Buff newBuff = (newBuffInfo == null) ? null : new Buff(buffId, buffTurn, isValueExist ? buffValue : null);
                if (!string.IsNullOrEmpty(optionExpr.ElementAtOrDefault(k)))
                {
                    var optionList = optionExpr[k].TrimParenthesesLoop('(', ')');
                    if (!ListHelper.IsNullOrEmpty(optionList))
                    {
                        foreach (var op in optionList)
                        {
                            var split = op.Split(':', 2);
                            var num = Parser.ParseEffectOperation(split[1], effect, lhsUnit, rhsUnit);
                            newBuff.options.Set(split[0], (num == float.MinValue) ? split[1] : num.ToString());
                        }
                    }
                }

                if (!string.IsNullOrEmpty(key))
                {
                    if ((isFieldLocked && (key == "field")) || key.StartsWith("rule"))
                        continue;

                    if (key == "unit")
                    {
                        isSuccess |= lhsUnit.AddBuff(newBuff);
                        continue;
                    }

                    state.stateBuffs.RemoveAll(x => x.Key == key);
                    if (newBuff != null)
                    {
                        state.stateBuffs.Add(new KeyValuePair<string, Buff>(key, newBuff));
                        isSuccess = true;
                    }
                    continue;
                }

                isSuccess |= buffController.AddBuff(newBuff, lhsUnit, invokeUnit, state);
            }
        }
        return isSuccess;
    }

    public static bool RemoveBuff(this Effect effect, BattleState state)
    {
        string keyList = effect.abilityOptionDict.Get("key", string.Empty);
        string who = effect.abilityOptionDict.Get("who", "me");
        string idList = effect.abilityOptionDict.Get("id", "0");
        string typeList = effect.abilityOptionDict.Get("type", "none");
        string filterList = effect.abilityOptionDict.Get("filter", "none");
        string randomCountExpr = effect.abilityOptionDict.Get("random_count", "-1");

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        var buffController = lhsUnit.pet.buffController;
        var statusController = lhsUnit.pet.statusController;

        // The key prefix "rule" is reserved for pvp rules.
        string[] keyRange = keyList.Split('/').Where(x => !x.StartsWith("rule")).ToArray();
        List<int> idRange = idList.Split('/').Select(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit)).Where(x => Buff.GetBuffInfo(x) != null).ToList();
        List<BuffType> typeRange = typeList.Split('/').Select(x => x.ToBuffType()).Where(x => x != BuffType.None).ToList();

        // Switch special type
        if (typeRange.Contains(BuffType.Power))
        {
            typeRange.Add(BuffType.Powerup);
            typeRange.Add(BuffType.Powerdown);
        }

        if (typeRange.Contains(BuffType.Powerup))
            idRange.AddRange(Buff.powerupBuffIds);

        if (typeRange.Contains(BuffType.Powerdown))
            idRange.AddRange(Buff.powerdownBuffIds);

        bool isKey = !string.IsNullOrEmpty(keyList);
        bool isId = (idRange.Count > 0) && (!idRange.All(x => x == 0));
        bool isType = typeRange.Count > 0;

        var filter = Parser.ParseConditionFilter<Buff>(filterList, (id, buff) =>
        {
            if (buff == null)
                return float.MinValue;

            return Parser.ParseEffectOperation(id, effect, lhsUnit, rhsUnit, buff, false);
        });
        int randomCount = (int)Parser.ParseEffectOperation(randomCountExpr, effect, lhsUnit, rhsUnit);

        var idRangeResult = buffController.GetRangeBuff(x => idRange.Contains(x.id) && !x.IsPower()).Select(x => x.id).Distinct().ToList();
        var buffPowerResult = buffController.GetRangeBuff(x => idRange.Contains(x.id) && x.IsPower()).Random((randomCount >= 0) ? randomCount : int.MaxValue, false);
        var idPowerResult = buffPowerResult.Select(x => x.id).Distinct().ToList();

        bool isSuccess = false;

        if (isKey)
        {
            // Unit Buffs
            if (keyList == "unit")
            {
                if (isType)
                {
                    foreach (var type in typeRange)
                        isSuccess |= lhsUnit.RemoveBuff(x => (!x.IsUneffectable()) && x.IsType(type) && filter(x));
                }
                if (isId)
                    isSuccess |= lhsUnit.RemoveBuff(x => idRange.Contains(x.id) && filter(x));
            }
            else
            {
                // State Buffs
                bool isFieldLocked = (lhsUnit.pet.buffController.GetBuff(92) != null) || (rhsUnit.pet.buffController.GetBuff(92) != null);
                Func<string, bool> fieldLockFilter = (key) => !(isFieldLocked && (key == "field"));
                isSuccess |= state.stateBuffs.RemoveAll(x => keyRange.Contains(x.Key) && filter(x.Value) && fieldLockFilter(x.Key)) > 0;
            }
            return isSuccess;
        }

        if (isType)
        {
            foreach (var type in typeRange)
            {
                if (buffController.GetBuff(Buff.GetProtectBuffTypeId(type)) != null)
                    continue;

                isSuccess |= buffController.RemoveRangeBuff(x => (!x.IsUneffectable()) && x.IsType(type) && filter(x), lhsUnit, state, randomCount);
            }
        }

        if (isId)
        {
            foreach (var buff in buffPowerResult)
            {
                int id = buff.id;
                if ((buff.IsPowerUp() && (buffController.GetBuff(Buff.BUFFID_PROTECT_POWERUP) != null)) ||
                    (buff.IsPowerDown() && (buffController.GetBuff(Buff.BUFFID_PROTECT_POWERDOWN) != null)))
                {
                    idPowerResult.Remove(id);
                    continue;
                }

                int powerId = id.IsWithin(-9, -10) ? 5 : ((id - 1) / 2);

                // id % 2 == 1 => want to clear powerup
                // powerup < 0 => current is powerdown
                // ^ is xor operator, which returns false when both true or both false
                if ((Mathf.Abs(id) % 2 == 1) ^ (statusController.powerup[powerId] < 0))
                    statusController.SetPowerUp(powerId, 0);
            }
            isSuccess |= buffController.RemoveRangeBuff(x => idPowerResult.Contains(x.id), lhsUnit, state, int.MaxValue);
            isSuccess |= buffController.RemoveRangeBuff(x => idRangeResult.Contains(x.id) && filter(x), lhsUnit, state, randomCount);
        }

        return isSuccess;
    }

    public static bool CopyBuff(this Effect effect, BattleState state)
    {
        string idList = effect.abilityOptionDict.Get("id", "0");
        string typeList = effect.abilityOptionDict.Get("type", "none");
        string filterList = effect.abilityOptionDict.Get("filter", "none");
        string source = effect.abilityOptionDict.Get("source", "op");
        string target = effect.abilityOptionDict.Get("target", "me");
        string transfer = effect.abilityOptionDict.Get("transfer", "false");
        string reverse = effect.abilityOptionDict.Get("reverse", "false");
        string exchange = effect.abilityOptionDict.Get("exchange", "false");
        string mult = effect.abilityOptionDict.Get("mult", "1");

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (source == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = (target == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        var lhsBuffController = lhsUnit.pet.buffController;
        var rhsBuffController = rhsUnit.pet.buffController;
        var filter = Parser.ParseConditionFilter<Buff>(filterList, (id, buff) =>
        {
            if (buff == null)
                return float.MinValue;

            return Parser.ParseEffectOperation(id, effect, lhsUnit, rhsUnit, buff, false);
        });
        IEnumerable<Buff> buffs = new List<Buff>();

        List<int> GetRandomBuff(bool unique = false)
        {
            var all = lhsBuffController.GetRangeBuff(x => (!x.hide) && (!x.IsUneffectable()) &&
                (!x.IsPower()) && (!x.IsType(BuffType.Item)) && filter(x))
                .Select(x => x.id).ToList();

            if (unique)
                all.RemoveAll(id => rhsBuffController.GetBuff(id) != null);

            if (ListHelper.IsNullOrEmpty(all))
                return new List<int>();

            return all.Random(1);
        }

        List<int> idRange = idList switch
        {
            "random" => GetRandomBuff(false),
            "unique[random]" => GetRandomBuff(true),
            _ => idList.ToIntList('/').Where(x => x != 0).ToList(),
        };
        List<BuffType> typeRange = typeList.Split('/').Select(x => x.ToBuffType()).Where(x => x != BuffType.None).ToList();

        // Switch special type.
        if (typeRange.Remove(BuffType.Power))
        {
            typeRange.Add(BuffType.Powerup);
            typeRange.Add(BuffType.Powerdown);
        }

        if (typeRange.Remove(BuffType.Powerup))
            idRange.AddRange(Buff.powerupBuffIds);

        if (typeRange.Remove(BuffType.Powerdown))
            idRange.AddRange(Buff.powerdownBuffIds);

        bool isId = (idRange.Count > 0) && (!idRange.All(x => x == 0));
        bool isType = typeRange.Count > 0;

        if (!isId && !isType)
            return false;

        if (!bool.TryParse(transfer, out bool isTransfer) || !bool.TryParse(reverse, out bool isReverse) || !bool.TryParse(exchange, out bool isExchange))
            return false;

        if (isId)
        {
            if (isExchange)
            {
                var lhsBuffs = lhsBuffController.GetRangeBuff(x => idRange.Contains(x.id) && filter(x));
                var rhsBuffs = rhsBuffController.GetRangeBuff(x => idRange.Contains(x.id) && filter(x));
                buffs = lhsBuffs.Concat(rhsBuffs);

                var lhsPowerup = lhsUnit.pet.statusController.powerup;
                var rhsPowerup = rhsUnit.pet.statusController.powerup;

                var lhsStatus = new Status();
                var rhsStatus = new Status();

                for (int type = 0; type < Status.powerupNames.Length; type++)
                {
                    var powerupBuffId = Buff.GetPowerUpBuffId(type, 1);
                    var powerdownBuffId = Buff.GetPowerUpBuffId(type, -1);
                    if ((!idRange.Contains(powerupBuffId)) && (!idRange.Contains(powerdownBuffId)))
                        continue;

                    if ((idRange.Contains(powerupBuffId) && ((lhsPowerup[type] > 0) || (rhsPowerup[type] > 0))) ||
                        (idRange.Contains(powerdownBuffId) && ((lhsPowerup[type] < 0) || (rhsPowerup[type] < 0))))
                    {
                        lhsStatus[type] = rhsPowerup[type];
                        rhsStatus[type] = lhsPowerup[type];

                        lhsUnit.pet.statusController.SetPowerUp(type, 0);
                        rhsUnit.pet.statusController.SetPowerUp(type, 0);   
                    }
                }

                lhsUnit.pet.PowerUp(lhsStatus, lhsUnit, state, true);
                rhsUnit.pet.PowerUp(rhsStatus, rhsUnit, state, true);

                var lhsNotPowerBuffs = lhsBuffs.Where(x => !Buff.powerBuffIds.Contains(x.id));
                var rhsNotPowerBuffs = rhsBuffs.Where(x => !Buff.powerBuffIds.Contains(x.id));

                lhsBuffController.RemoveRangeBuff(lhsNotPowerBuffs, lhsUnit, state);
                rhsBuffController.RemoveRangeBuff(rhsNotPowerBuffs, rhsUnit, state);

                lhsBuffController.AddRangeBuff(rhsNotPowerBuffs, lhsUnit, state);
                rhsBuffController.AddRangeBuff(lhsNotPowerBuffs, rhsUnit, state);
            }
            else
            {
                buffs = lhsBuffController.GetRangeBuff(x => idRange.Contains(x.id) && filter(x));
                var powerup = lhsUnit.pet.statusController.powerup;
                var status = new Status();
                foreach (var buff in buffs.Select(x => new Buff(x)))
                {
                    if (!buff.IsPower())
                    {
                        rhsBuffController.AddBuff(buff, rhsUnit, invokeUnit, state);
                        continue;
                    }

                    if (isTransfer || isReverse)
                    {
                        if ((buff.IsPowerUp() && (lhsBuffController.GetBuff(Buff.BUFFID_PROTECT_POWERUP) != null)) ||
                            (buff.IsPowerDown() && (lhsBuffController.GetBuff(Buff.BUFFID_PROTECT_POWERDOWN) != null)))
                        {
                            buffs = buffs.Where(x => x.id != buff.id);
                            continue;
                        }
                    }

                    int type = buff.id.IsWithin(-9, -10) ? 5 : (buff.id - 1) / 2;
                    int statusMult = (int)Parser.ParseEffectOperation(mult, effect, lhsUnit, rhsUnit);
                    status[type] = (isReverse ? -1 : 1) * statusMult * powerup[type];

                    if (isTransfer || isReverse)
                    {
                        lhsUnit.pet.statusController.SetPowerUp(type, 0);
                    }
                }
                rhsUnit.pet.PowerUp(status, rhsUnit, state);   
            }
        }

        if (isType)
        {
            if (isExchange)
            {
                var lhsBuffs = new List<Buff>();
                var rhsBuffs = new List<Buff>();
                foreach (var type in typeRange)
                {
                    lhsBuffs.AddRange(lhsBuffController.GetRangeBuff(x => (!x.IsUneffectable()) && x.IsType(type) && filter(x)));
                    rhsBuffs.AddRange(rhsBuffController.GetRangeBuff(x => (!x.IsUneffectable()) && x.IsType(type) && filter(x)));
                    buffs = lhsBuffs.Concat(rhsBuffs);
                }

                lhsBuffController.RemoveRangeBuff(lhsBuffs, lhsUnit, state);
                rhsBuffController.RemoveRangeBuff(rhsBuffs, rhsUnit, state);

                lhsBuffController.AddRangeBuff(rhsBuffs, lhsUnit, state);
                rhsBuffController.AddRangeBuff(lhsBuffs, rhsUnit, state);
            }
            else
            {
                foreach (var type in typeRange)
                {
                    if (lhsBuffController.GetBuff(Buff.GetProtectBuffTypeId(type)) != null)
                        continue;

                    buffs = buffs.Concat(lhsBuffController.GetRangeBuff(x => (!x.IsUneffectable()) && x.IsType(type) && filter(x)));
                }
                rhsBuffController.AddRangeBuff(buffs.Select(x => new Buff(x)), rhsUnit, invokeUnit, state);   
            }
        }

        if (isTransfer)
        {
            lhsBuffController.RemoveRangeBuff(buffs, lhsUnit, state);
        }
        return !ListHelper.IsNullOrEmpty(buffs);
    }

    public static bool SetBuff(this Effect effect, BattleState state)
    {
        string key = effect.abilityOptionDict.Get("key", string.Empty);
        string filterList = effect.abilityOptionDict.Get("filter", "none");
        string who = effect.abilityOptionDict.Get("who", "me");
        string id = effect.abilityOptionDict.Get("id", "0");
        string type = effect.abilityOptionDict.Get("type", "value");
        string op = effect.abilityOptionDict.Get("op", "+");
        string value = effect.abilityOptionDict.Get("value", "0");
        string randomCountExpr = effect.abilityOptionDict.Get("random_count", "-1");
        string options = effect.abilityOptionDict.Get("option", string.Empty);

        var typeExpr = type.TryTrimStart("!", out var typeListExpr) ? typeListExpr.Substring(1, typeListExpr.Length - 2).Split('/') : new string[] { type };
        var opExpr = op.TryTrimStart("!", out var opListExpr) ? opListExpr.Substring(1, opListExpr.Length - 2).Split('/') : new string[] { op };
        var valueExpr = value.TryTrimStart("!", out var valueListExpr) ? valueListExpr.Substring(1, valueListExpr.Length - 2).Split('/') : new string[] { value };

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);

        var buffId = (int)Parser.ParseEffectOperation(id, effect, lhsUnit, rhsUnit);
        var filter = Parser.ParseConditionFilter<Buff>(filterList, (id, buff) =>
        {
            if (buff == null)
                return float.MinValue;

            return Parser.ParseEffectOperation(id, effect, lhsUnit, rhsUnit, buff, false);
        });

        var buffList = new List<Buff>();
        if (string.IsNullOrEmpty(key))
        {
            if (buffId == 0)
                buffList = lhsUnit.pet.buffController.GetRangeBuff(x => filter(x));
            else
                buffList = lhsUnit.pet.buffController.GetBuff(buffId).SingleToList();
        }
        else if (key == "unit")
            buffList = lhsUnit.unitBuffs.FindAll(x => filter(x) && (x.id == buffId));
        else
            buffList = state.stateBuffs.FindAll(x => x.Key == key).Select(x => x.Value).ToList();

        var randomCount = (int)Parser.ParseEffectOperation(randomCountExpr, effect, lhsUnit, rhsUnit);
        if (randomCount >= 0)
            buffList = buffList.Random(randomCount);

        // 特殊通道：多個印記轉化為一個印記
        if (string.IsNullOrEmpty(key) && (buffList.Count > 1) && (typeExpr[0] == "id") && (opExpr[0] == "SET") && (options == "merge"))
        {
            var targetBuffId = (int)Parser.ParseEffectOperation(valueExpr[0], effect, lhsUnit, rhsUnit);
            var buff = lhsUnit.pet.buffController.GetBuff(targetBuffId);

            if (buff == null)
                buff = buffList[0];
            else
                buffList.Insert(0, buff);

            buff.SetBuffIdentifier("id", targetBuffId);
            buff.turn += buffList.Skip(1).Sum(x => x.turn);
            lhsUnit.pet.buffController.RemoveRangeBuff(buffList.Skip(1), lhsUnit, null);
            lhsUnit.pet.buffController.OnAddBuff(buff, lhsUnit, state);
            return true;
        }

        var success = false;
        foreach (var buff in buffList)
        {
            if (buff == null)
                continue;

            for (int i = 0; i < typeExpr.Length; i++)
            {
                var currentType = typeExpr[i];
                var currentOp = opExpr[i];
                var currentValue = valueExpr[i];

                if (currentType == "option[infoSize]")
                {
                    buff.options.Set("infoSize", currentValue);
                    success = true;
                    continue;
                }

                float oldValue = buff.GetBuffIdentifier(currentType);
                float newValue = Parser.ParseEffectOperation(currentValue, effect, lhsUnit, rhsUnit);

                buff.SetBuffIdentifier(currentType, Operator.Operate(currentOp, oldValue, newValue));

                if (currentType == "id")
                {
                    if (string.IsNullOrEmpty(key))
                        lhsUnit.pet.buffController.OnAddBuff(buff, lhsUnit, state);
                }

                if (buff.info.autoRemove && buff.value <= 0)
                {
                    if (string.IsNullOrEmpty(key))
                        lhsUnit.pet.buffController.RemoveBuff(buff, lhsUnit, state);
                    else if (key == "unit")
                        lhsUnit.unitBuffs.RemoveAll(x => x == buff);
                    else
                        state.stateBuffs.RemoveAll(x => x.Value == buff);
                }

                success = true;
            }
        }
        return success;
    }

    public static bool SetDamage(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string turn = effect.abilityOptionDict.Get("state", "current");
        string type = effect.abilityOptionDict.Get("type", "skill");
        string op = effect.abilityOptionDict.Get("op", "+");
        string value = effect.abilityOptionDict.Get("value", "0");
        string option = effect.abilityOptionDict.Get("option", null);

        BattleState damageState = turn switch
        {
            "last" => state.lastTurnState,
            _ => state,
        };

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit damageUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : damageState.GetRhsUnitById(invokeUnit.id);
        var skillSystem = damageUnit.skillSystem;
        float damage = 0;

        if (damageState != null)
        {
            Unit lhsUnit = damageState.GetUnitById(invokeUnit.id);
            Unit rhsUnit = damageState.GetRhsUnitById(lhsUnit.id);
            damage = Parser.ParseEffectOperation(value, effect, lhsUnit, rhsUnit);
        }

        if ((state.phase == EffectTiming.OnTurnEnd) && UnitSkillSystem.normalHpType.Contains(type))
        {
            skillSystem.buffDamage = (int)Operator.Operate(op, skillSystem.buffDamage, damage);
        }
        else if (type == "skill")
        {
            skillSystem.skillDamage = (int)Operator.Operate(op, skillSystem.skillDamage, damage);
        }
        else if (type == "item")
        {
            skillSystem.itemDamage = (int)Operator.Operate(op, skillSystem.itemDamage, damage);
        }
        else
        {
            var keys = option switch
            {
                "start" => skillSystem.damageDict.Keys.Where(x => x.StartsWith(type)),
                "end" => skillSystem.damageDict.Keys.Where(x => x.EndsWith(type)),
                "contain" => skillSystem.damageDict.Keys.Where(x => x.Split("_").Contains(type)),
                _ => type.SingleToList()
            };

            foreach (var key in keys)
                skillSystem.damageDict[key] = (int)Operator.Operate(op, skillSystem.damageDict.Get(key, 0), damage);
        }

        return true;
    }

    public static bool SetSkill(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string key = effect.abilityOptionDict.Get("key", null);
        string type = effect.abilityOptionDict.Get("type", "none");
        string op = effect.abilityOptionDict.Get("op", "+");
        string value = effect.abilityOptionDict.Get("value", "0");

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        var lhsSystem = lhsUnit.skillSystem;
        var lhsSkill = lhsSystem.GetSkillByKey(key);

        if (type == "id")
        {
            string setAnger = effect.abilityOptionDict.Get("set_anger", "false");
            string resetParam = effect.abilityOptionDict.Get("reset_param", "false");
            if ((!bool.TryParse(setAnger, out bool isSetAnger)) || (!bool.TryParse(resetParam, out bool isResetParam)))
                return false;

            var availableAnger = (lhsUnit.pet.buffController.GetBuff(61) == null) ? lhsUnit.pet.anger : int.MaxValue;
            Skill newSkill = new Skill(value switch
            {
                "-1" => Skill.GetNoOpSkill(),
                "-3" => Skill.GetPetChangeSkillWithTiming(lhsSkill, EffectTiming.OnTurnEnd),
                "-4" => Skill.GetEscapeSkill(),
                "random" => Skill.GetRandomSkill(),
                "random[available]" => lhsUnit.pet.skillController.GetAvailableSkills(availableAnger).Random(),
                _ => Skill.GetSkill((int)Parser.ParseEffectOperation(value, effect, lhsUnit, rhsUnit)),
            });

            if (!isSetAnger)
                newSkill.anger = lhsUnit.skill.anger;

            switch (key)
            {
                default:
                    lhsUnit.skillSystem.skill = newSkill;
                    break;
                case "counter":
                    lhsUnit.skillSystem.counterSkill = newSkill;
                    break;
            }

            if (isResetParam)
                lhsUnit.skillSystem.PrepareDamageParam(state.atkUnit.pet, state.defUnit.pet);

            return true;
        }

        if (type == "effect")
        {
            string randomTypeCountExpr = effect.abilityOptionDict.Get("random_count", "1");
            string randomRepeatExpr = effect.abilityOptionDict.Get("random_repeat", "false");
            int randomTypeCount = (int)Parser.ParseEffectOperation(randomTypeCountExpr, effect, lhsUnit, rhsUnit);

            var skillIdList = value.Split('/').Select(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit)).ToList();
            skillIdList = skillIdList.Random(randomTypeCount, bool.Parse(randomRepeatExpr));

            if (!ListHelper.IsNullOrEmpty(skillIdList))
            {
                var effectList = new List<Effect>();
                skillIdList.ForEach(skillId => effectList.AddRange(Skill.GetSkill(skillId, false)?.effects.Select(x => new Effect(x)) ?? new List<Effect>()));

                if (op == "SET")
                    lhsUnit.skillSystem.GetSkillByKey(key)?.SetEffects(effectList);
                else if (op == "+")
                    lhsUnit.skillSystem.GetSkillByKey(key)?.AddEffects(effectList);

                return true;
            }
        }

        float oldValue = Identifier.GetSkillIdentifier(type, lhsSystem, key);
        float newValue = Parser.ParseEffectOperation(value, effect, lhsUnit, rhsUnit);

        if (type == "order.direction")
        {
            float oldOrderDir = state.GetStateIdentifier("order.direction");
            float newOrderDir = Operator.Operate(op, oldOrderDir, newValue);
            state.SetStateIdentifier("order.direction", newOrderDir);
            return true;
        }
        else if (type == "parallelTargetIndex")
        {
            if (value == "random")
                newValue = rhsUnit.petSystem.petBag.FindAllIndex(x => x != null && !x.isDead).ToList().Random();
        }

        lhsSystem.SetSkillSystemIdentifier(type, Operator.Operate(op, oldValue, newValue), key);

        if ((battle.settings.parallelCount > 1) && (type == "parallelTargetIndex"))
        {
            var cursor = (int)(lhsSystem.GetSkillByKey(key)?.GetSkillIdentifier("parallelTargetIndex") ?? 0);
            if (rhsUnit.petSystem.petBag.Get(cursor) == null)
                return false;

            rhsUnit.petSystem.cursor = cursor;
        }

        return true;
    }

    public static bool SetPet(this Effect effect, BattleState state)
    {
        string who = effect.abilityOptionDict.Get("who", "me");
        string type = effect.abilityOptionDict.Get("type", "none");
        string op = effect.abilityOptionDict.Get("op", "+");
        string value = effect.abilityOptionDict.Get("value", "0");
        float oldValue, newValue;

        if (state == null)
        {
            var petBagMode = (PetBagMode)int.Parse(effect.abilityOptionDict.Get("pet_bag_mode", "0"));
            IEnumerable<Pet> petBag = ((Pet)effect.invokeUnit).SingleToList();
            if (effect.target == EffectTarget.CurrentPetBag)
            {
                petBag = petBagMode switch
                {
                    PetBagMode.Normal => Player.instance.petBag,
                    PetBagMode.YiTeRogue => YiTeRogueData.instance.petBag,
                    _ => petBag,
                };
            }
            var isSuccess = false;
            foreach (var pet in petBag)
            {
                if (pet == null)
                    continue;

                isSuccess |= ResidentSetPet(pet);
            }
            SaveSystem.SaveData();
            return isSuccess;


            bool ResidentSetPet(Pet pet)
            {
                oldValue = pet.GetPetIdentifier(type);
                newValue = pet.TryGetPetIdentifier(value, out var num) ? num : Identifier.GetNumIdentifier(value);
                // Evolve pet.
                if (type == "id")
                {
                    if (op == "-")
                        return pet.Devolve();

                    if (op == "SET")
                    {
                        var evolveId = (int)newValue;
                        if (Pet.GetPetInfo(evolveId) == null)
                            return false;

                        string keepSkillExpr = effect.abilityOptionDict.Get("keep_skill", "true");
                        if (!bool.TryParse(keepSkillExpr, out var keepSkill))
                            return false;

                        pet.EvolveTo(evolveId, keepSkill);
                        return true;
                    }
                }
                // Name.
                if (type == "name")
                {
                    switch (op)
                    {
                        default:
                            pet.name = value;
                            break;
                        case "+":
                            pet.name += value;
                            break;
                    }
                    return true;
                }
                // Add Skin.
                if ((type == "skinId") && (op == "+"))
                {
                    var newSkinId = value.ToIntList('/');
                    pet.ui.specialSkinList.AddRange(newSkinId.Where(id => Pet.GetPetInfo(id) != null));
                    return true;
                }
                // Reset ev.
                if (type == "evReset")
                {
                    pet.talent.ResetEV();
                    return true;
                }
                // Set personality.
                if ((type == "personality") && ((value == "-1") || (value == "-2")))
                {
                    var petBagController = GameObject.FindObjectOfType<PetBagController>();
                    if (petBagController == null)
                        return false;

                    petBagController.SetPetPersonality(int.Parse(value));
                    return true;
                }
                // Learn skill.
                if (type == "skill")
                {
                    if (!int.TryParse(value, out var skillId))
                        return false;

                    var skill = Skill.GetSkill(skillId, false);
                    if (skill == null)
                        return false;

                    Func<Skill, bool> skillFunc = op switch
                    {
                        "+" => pet.skills.LearnNewSkill,
                        "-" => pet.skills.RemoveOldSkill,
                        _ => pet.skills.LearnNewSkill,
                    };

                    return skillFunc(skill);
                }
                // Add buff
                if (type == "buff")
                {
                    if (!int.TryParse(value, out var buffId))
                        return false;

                    if (op == "+")
                        pet.feature.afterwardBuffIds.Add(buffId);
                    else
                        pet.feature.afterwardBuffIds.Remove(buffId);

                    return true;
                }
                // Icon frame size
                if (type.TryTrimStart("record", out var trimRecord) && trimRecord.TryTrimParentheses(out var recordKey))
                {
                    if ((recordKey == "iconFrameSizeOffset") || (recordKey == "iconSizeOffset"))
                    {
                        pet.record.SetRecord(recordKey, value.Replace("，", ","));
                        return true;
                    }
                    
                    if ((recordKey == "iconFrame") && (op == "SET") && (newValue == 0))
                    {
                        pet.record.CleanIconFrame();
                        return true;
                    }
                }
                pet.SetPetIdentifier(type, Operator.Operate(op, oldValue, newValue));

                // Kizuna
                if ((petBagMode == PetBagMode.Normal) && type.ToLower().Contains("kizuna"))
                {
                    var gifts = pet.info.kizuna?.gifts;
                    if (gifts != null)
                    {
                        var hasGift = false;
                        foreach (var g in gifts)
                            hasGift |= g.CheckAndApply(pet);

                        if (hasGift)
                            Hintbox.OpenHintboxWithContent($"<color=#ffbb33>{pet.name}</color>与你更亲密了\n它赠送给你一些礼物！", 14);
                    }
                }
                return true;
            }
        }

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        BattlePet battlePet = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit)?.FirstOrDefault();

        if (battlePet == null)
            return false;

        oldValue = battlePet.GetPetIdentifier(type);
        newValue = Parser.ParseEffectOperation(value, effect, lhsUnit, rhsUnit);

        bool TryGetShiftedSkills(BattlePet pet, Pet newPet, out Skill[] normalSkills, out Skill superSkill, string normalSkillKey = "normal_skill", string superSkillKey = "super_skill")
        {
            normalSkills = null;
            superSkill = null;

            var isNormalSkillShift = effect.abilityOptionDict.TryGet(normalSkillKey, out var normalSkillExpr, "none");
            var isSuperSkillShift = effect.abilityOptionDict.TryGet(superSkillKey, out var superSkillExpr, "0");
            if ((!isNormalSkillShift) && (!isSuperSkillShift))
                return false;

            // If normal_skill/super_skill is op, take op's skill.
            // Else if they are shift[COUNT], shift current skill ids with COUNT.
            // Else take it as an int list and get skill ids.
            if (isNormalSkillShift)
            {
                if (normalSkillExpr == "op")
                {
                    var opSkillController = rhsUnit.pet.skillController;
                    normalSkills = (ListHelper.IsNullOrEmpty(opSkillController.normalSkills) ? opSkillController.loopSkills : opSkillController.normalSkills)
                        .Where(x => x != null).GroupBy(x => x?.id ?? 0).Select(x => x.First()).Take(4).ToArray();

                    Array.Resize(ref normalSkills, 4);
                }
                else if (normalSkillExpr == "secret")
                {
                    var secretPet = Pet.GetExamplePet(newPet.id);
                    var secretSkills = secretPet.skills.secretSkill.Where(x => x.type != SkillType.必杀).TakeLast(4).ToArray();
                    if (secretSkills.Length < 4)
                    {
                        var otherSkills = secretPet.ownSkill.Where(x => (x.type != SkillType.必杀) && (!secretSkills.Contains(x))).ToList();
                        secretSkills = secretSkills.Concat(otherSkills.Random(4 - secretSkills.Length, false)).ToArray();
                    }
                    normalSkills = secretSkills;
                }
                else if (normalSkillExpr == "satan")
                {
                    normalSkills = (ListHelper.IsNullOrEmpty(pet.skillController.normalSkills) ? pet.skillController.loopSkills : pet.skillController.normalSkills)
                        .Select(x => (x == null) ? null : Skill.GetSkill(x.id.IsWithin(14788, 14795) ? (x.id - 3283) : x.id, false)).Take(4).ToArray();
                }
                else if (normalSkillExpr.TryTrimStart("shift", out var normalTrim) &&
                    normalTrim.TryTrimParentheses(out var normalShift) &&
                    int.TryParse(normalShift, out var normalShiftCount))
                {
                    normalSkills = (ListHelper.IsNullOrEmpty(pet.skillController.normalSkills) ? pet.skillController.loopSkills : pet.skillController.normalSkills)
                        .Select(x => (x == null) ? null : Skill.GetSkill(x.id + normalShiftCount, false)).Take(4).ToArray();
                }
                else
                {
                    normalSkills = normalSkillExpr.Split('/').Select(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit, pet)).Take(4).Select(id => Skill.GetSkill(id, false)).ToArray();
                }
            }

            if (isSuperSkillShift)
            {
                if (superSkillExpr == "op")
                {
                    superSkill = rhsUnit.pet.skillController.superSkill;
                }
                else if (superSkillExpr == "secret")
                {
                    var secretPet = Pet.GetExamplePet(newPet.id);
                    superSkill = secretPet.skills.secretSkill.LastOrDefault(x => x.type == SkillType.必杀);
                    superSkill ??= secretPet.skills.ownSuperSkill.LastOrDefault(x => x.type == SkillType.必杀);
                }
                else if (superSkillExpr.TryTrimStart("shift", out var superTrim) &&
                    superTrim.TryTrimParentheses(out var superShift) &&
                    int.TryParse(superShift, out var superShiftCount))
                {
                    superSkill = (pet.skillController.superSkill == null) ? null : (Skill.GetSkill(pet.skillController.superSkill.id + superShiftCount, false));
                }
                else
                {
                    var superSkillId = (int)Parser.ParseEffectOperation(superSkillExpr, effect, lhsUnit, rhsUnit);
                    superSkill = Skill.GetSkill(superSkillId, false);
                }
            }
            return true;
        }

        bool TrySetSkill(string trimType, PetBattleSkillController skillController, int skillIndex)
        {
            Skill newSkill = value switch
            {
                "-1" => Skill.GetNoOpSkill(),
                "-4" => Skill.GetEscapeSkill(),
                "random" => Skill.GetRandomSkill(),
                _ => Skill.GetSkill((int)newValue, false),
            };

            newSkill = (newSkill == null) ? null : new Skill(newSkill);

            if (skillIndex < 0)
            {
                if (trimType == "id")
                {
                    if (newSkill == null)
                    {
                        skillController.superSkill?.effects
                            .Where(x => x.timing == EffectTiming.OnRemoveBuff).OrderBy(x => x.priority).ToList()
                            .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                    }
                    skillController.superSkill = newSkill;
                    skillController.superSkill?.effects
                        .Where(x => x.timing == EffectTiming.OnAddBuff).OrderBy(x => x.priority).ToList()
                        .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                }
                else
                {
                    if (skillController.superSkill == null)
                        return true;

                    oldValue = skillController.superSkill.GetSkillIdentifier(trimType);
                    skillController.superSkill.SetSkillIdentifier(trimType, Operator.Operate(op, oldValue, newValue));
                }
            }
            else
            {
                if (trimType == "id")
                {
                    if (newSkill == null)
                    {
                        skillController.normalSkills[skillIndex]?.effects
                            .Where(x => x.timing == EffectTiming.OnRemoveBuff).OrderBy(x => x.priority).ToList()
                            .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                    }
                    skillController.normalSkills[skillIndex] = newSkill;
                    skillController.normalSkills[skillIndex]?.effects
                        .Where(x => x.timing == EffectTiming.OnAddBuff).OrderBy(x => x.priority).ToList()
                        .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                }
                else
                {
                    if (skillController.normalSkills[skillIndex] == null)
                        return true;

                    oldValue = skillController.normalSkills[skillIndex].GetSkillIdentifier(trimType);
                    skillController.normalSkills[skillIndex].SetSkillIdentifier(trimType, Operator.Operate(op, oldValue, newValue));
                }
            }

            return true;
        }

        if (type == "state")
        {
            switch (value)
            {
                default:
                    return false;

                case "state.last.me.pet":
                    var lastPet = state?.lastTurnState?.GetUnitById(lhsUnit.id)?.pet;
                    if (lastPet == null)
                        return false;

                    lhsUnit.petSystem.petBag[lhsUnit.petSystem.cursor] = new BattlePet(lastPet);
                    return true;
            }
        }

        // Name.
        if (type == "name")
        {
            switch (op)
            {
                default:
                    battlePet.name = value;
                    break;
                case "+":
                    battlePet.name += value;
                    break;
            }
            return true;
        }

        // Switch to special pet.
        if (type == "id")
        {
            if (!bool.TryParse(effect.abilityOptionDict.Get("mod", "false"), out var withMod))
                return false;

            // Special value.
            if (value == "random")
                newValue = Pet.GetRandomPetInfo(withMod).id;

            // Prepare kill list.
            var petSystem = lhsUnit.petSystem;
            var petBagIds = petSystem.petBag.Where(x => (x != null) && (!x.isDead)).Select(x => x.id).ToList();
            var killList = effect.abilityOptionDict.Get("kill", "none").ToIntList('/');

            for (int i = 0; i < killList.Count; i++)
            {
                if (!petBagIds.Remove(killList[i]))
                    return false;
            }

            for (int i = 0; i < killList.Count; i++)
            {
                var index = petSystem.petBag.FindIndex(x => (x?.id ?? 0) == killList[i]);
                petSystem.petBag[index].hp = 0;
            }

            // Switch Pet.
            var inheritList = effect.abilityOptionDict.Get("inherit", "buff").Split('/');
            Pet switchPet = new Pet((int)newValue, battlePet);
            bool isSkillShifted = TryGetShiftedSkills(battlePet, switchPet, out var normalSkills, out var superSkill);
            switchPet.record.SetRecord("lastSwitchPetId", battlePet.id);
            switchPet.normalSkill = isSkillShifted ? normalSkills : battlePet.skillController.normalSkills.ToArray();
            switchPet.superSkill = isSkillShifted ? superSkill : battlePet.skillController.superSkill;

            // Check if inherit skin.
            if (inheritList.Contains("skin"))
                switchPet.ui.skinId = battlePet.ui.skinId;

            // Check if inherit hp.
            var cursor = lhsUnit.petSystem.cursor;
            lhsUnit.petSystem.petBag[cursor] = BattlePet.GetBattlePet(switchPet);
            if (inheritList.Contains("hp"))
                lhsUnit.petSystem.petBag[cursor].hp = battlePet.hp;

            if (inheritList.Contains("anger"))
                lhsUnit.petSystem.petBag[cursor].anger = battlePet.anger;

            lhsUnit.petSystem.petBag[cursor].skillController.loopSkills = lhsUnit.pet.skillController.normalSkills.Where(x => x != null).ToList();
            lhsUnit.petSystem.petBag[cursor].PowerUp(battlePet.statusController.powerup, lhsUnit, state);

            // Add feature and emblem buffs
            List<Buff> buffs = new List<Buff>
            {
                Buff.GetFeatureBuff(lhsUnit.pet),
                Buff.GetEmblemBuff(lhsUnit.pet)
            };
            buffs.AddRange(lhsUnit.pet.initBuffs);

            // Check if inherit buff.
            if (inheritList.Contains("buff"))
            {
                buffs.AddRange(battlePet.buffController.GetRangeBuff(x => (x != null) && (!x.IsPower()) &&
                    (x.id != Buff.GetFeatureBuff(battlePet).id) &&
                    (x.id != Buff.GetEmblemBuff(battlePet).id) &&
                    (!x.IsUnhealthy()) && (!x.IsAbnormal()) &&
                    (!battlePet.info.ui.defaultBuffIds.Exists(y => x.id == y)) &&
                    (!lhsUnit.pet.initBuffs.Exists(y => x.id == y.id))
                ));
            }

            if (state.stateBuffs.Exists(x => x.Value.id == 600000))
                buffs.RemoveAll(x => x.IsType(BuffType.Item));

            lhsUnit.pet.buffController.AddRangeBuff(buffs, lhsUnit, state);
            if (lhsUnit.pet.buffController.GetBuff(-7) != null)
            {
                lhsUnit.pet.maxHp = Mathf.Max(lhsUnit.pet.maxHp, battlePet.maxHp);
                lhsUnit.pet.hp = lhsUnit.pet.maxHp;
                if (!ListHelper.IsNullOrEmpty(battlePet.skillController.loopSkills))
                {
                    lhsUnit.pet.skillController.loopSkills = battlePet.skillController.loopSkills;
                    lhsUnit.pet.skillController.superSkill = battlePet.skillController.superSkill;
                }
            }

            lhsUnit.pet.skillController.allSkills.Where(x => x != null).SelectMany(x => x.effects)
                .Where(x => (x != null) && (x.timing == EffectTiming.OnAddBuff)).OrderBy(x => x.priority).ToList()
                .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: lhsUnit.pet));

            return true;
        }

        // Set pet skill.
        if (type.TryTrimStart("skill", out var trimType))
        {
            var isSuccess = false;
            var skillController = battlePet.skillController;
            var filter = Parser.ParseConditionFilter<Skill>(effect.abilityOptionDict.Get("filter"),
                (expr, skill) => skill.TryGetSkillIdentifier(expr, out var num) ? num : Identifier.GetNumIdentifier(expr));
            var skillList = (skillController.normalSkills ?? new List<Skill>()).Append(skillController.superSkill).Where(x => (x != null) && filter(x)).ToList();

            // 若為skill[xxx].yyy形式，則xxx為技能id
            if (trimType.TryTrimParentheses(out var trimSkillExpr))
            {
                int trimSkillId = (int)Parser.ParseEffectOperation(trimSkillExpr, effect, lhsUnit, rhsUnit);
                if (trimSkillId.IsInRange(0, skillList.Count))
                    skillList = skillList.Get(trimSkillId)?.SingleToList() ?? new List<Skill>();
                else
                    skillList = skillList.Where(x => x.id == trimSkillId).Take(1).ToList();

                trimType = trimType.TrimStart("[" + trimSkillExpr + "]");
            }

            if (string.IsNullOrEmpty(trimType))
                trimType = ".id";

            trimType = trimType.TrimStart('.');

            for (int i = 0; i < skillList.Count; i++)
            {
                bool isSuperSkill = (skillController.superSkill?.id ?? 0) == skillList[i].id;
                int normalSkillIndex = skillController.normalSkills.FindIndex(x => (x?.id ?? 0) == skillList[i].id);
                int skillIndex = isSuperSkill ? -1 : normalSkillIndex;
                isSuccess |= TrySetSkill(trimType, skillController, skillIndex);
            }

            return isSuccess;
        }

        if (type.TryTrimStart("normalSkill", out var trimNormalSkill))
        {
            TryGetShiftedSkills(battlePet, battlePet, out var normalSkills, out var superSkill, normalSkillKey: "value");
            if (trimNormalSkill.TryTrimParentheses(out var skillIndexExpr)
                && int.TryParse(skillIndexExpr, out var skillIndex))
            {
                trimNormalSkill = trimNormalSkill.TrimStart("[" + skillIndexExpr + "]").TrimStart(".");
                var newSkill = normalSkills.Get(skillIndex, normalSkills.FirstOrDefault());

                if (string.IsNullOrEmpty(trimNormalSkill) || trimNormalSkill == "id")
                {
                    if (newSkill == null)
                    {
                        battlePet.skillController.normalSkills[skillIndex]?.effects
                            .Where(x => x.timing == EffectTiming.OnRemoveBuff).OrderBy(x => x.priority).ToList()
                            .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                    }

                    var newIndex = battlePet.skillController.normalSkills.Set(skillIndex, newSkill);
                    battlePet.skillController.normalSkills[newIndex]?.effects
                        .Where(x => x.timing == EffectTiming.OnAddBuff).OrderBy(x => x.priority).ToList()
                        .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));
                }
                else
                {
                    TrySetSkill(trimNormalSkill, battlePet.skillController, skillIndex);
                }

                return true;
            }

            battlePet.skillController.normalSkills = normalSkills.ToList();
            battlePet.skillController.normalSkills.Where(x => x != null).SelectMany(x => x.effects)
                .Where(x => x.timing == EffectTiming.OnAddBuff).OrderBy(x => x.priority).ToList()
                .ForEach(x => x.CheckAndApply(lhsUnit, state, false, sourcePet: battlePet));

            return true;
        }

        if (type.TryTrimStart("superSkill", out var trimSuperSkill))
        {
            TryGetShiftedSkills(battlePet, battlePet, out var normalSkills, out var superSkill, superSkillKey: "value");

            trimSuperSkill = trimSuperSkill.TrimStart(".");
            if (string.IsNullOrEmpty(trimSuperSkill) || trimSuperSkill == "id")
            {
                if (superSkill == null)
                {
                    battlePet.skillController.superSkill?.effects
                        .Where(x => x.timing == EffectTiming.OnRemoveBuff).OrderBy(x => x.priority).ToList()
                        .ForEach(x => x.CheckAndApply(lhsUnit, state, false));
                }

                battlePet.skillController.superSkill = superSkill;
                battlePet.skillController.superSkill?.effects
                    .Where(x => x.timing == EffectTiming.OnAddBuff).OrderBy(x => x.priority).ToList()
                    .ForEach(x => x.CheckAndApply(lhsUnit, state, false));
            }
            else
            {
                TrySetSkill(trimSuperSkill, battlePet.skillController, -1);
            }

            return true;
        }

        if (type == "dead")
        {
            var deadCondition = Parser.ParseConditionFilter<BattlePet>(value, (expr, pet) =>
            {
                if (pet == null)
                    return float.MinValue;

                return Identifier.GetPetIdentifier(expr, lhsUnit.petSystem, pet);
            });

            if (op == "SET")
            {
                battlePet.deadCondition = deadCondition;
            } 
            else if (op == "+")
            {
                battlePet.deadCondition += deadCondition;
            }
            return true;
        }

        if (type == "specialChance")
        {
            lhsUnit.petSystem.specialChance = (int)Operator.Operate(op, lhsUnit.petSystem.specialChance, newValue);
            return true;
        }

        battlePet.SetPetIdentifier(type, Operator.Operate(op, oldValue, newValue));

        return true;
    }

    public static bool SetWeather(this Effect effect, BattleState state)
    {
        string weatherId = effect.abilityOptionDict.Get("weather", "0");

        if (!int.TryParse(weatherId, out int weather))
            return false;

        if (state.masterUnit.pet.buffController.IsBuffTypeBlocked(BuffType.Weather) ||
            state.clientUnit.pet.buffController.IsBuffTypeBlocked(BuffType.Weather))
            return false;

        state.weather = weather;
        return true;
    }

    public static bool SetPlayer(this Effect effect, BattleState state,
        NpcController npc = null, NpcButtonHandler handler = null,
        Dictionary<int, NpcController> npcList = null)
    {
        string action = effect.abilityOptionDict.Get("action", "none");
        string value = effect.abilityOptionDict.Get("param_count", "0");
        string mod = effect.abilityOptionDict.Get("mod", "false");
        string path = effect.abilityOptionDict.Get("path", string.Empty);

        if (!int.TryParse(value, out var count))
            return false;

        switch (action)
        {
            default:
                break;

            case "set_bgm":
                state.options.Set("bgm_path", path);
                state.options.Set("bgm_mod", mod);
                return true;

            case "set_background":
                state.options.Set("background_path", path);
                state.options.Set("background_mod", mod);
                return true;
        }

        // 對玩家的進行的效果，PVP不生效
        if ((state != null) && (state.settings.mode == BattleMode.PVP))
            return false;

        List<string> paramList = new List<string>();
        for (int i = 0; i < count; i++)
            paramList.Add(effect.abilityOptionDict.Get("param[" + i + "]").Replace("[ENDL]", "\n")
                .Replace("，", ",").Replace("＝", "=").Replace("＆", "&").Replace("｜", "|"));

        handler ??= new NpcButtonHandler()
        {
            actionType = action,
            param = paramList,
        };

        NpcHandler.GetNpcAction(npc, handler, npcList)?.Invoke();
        return true;
    }

    public static bool Poker(this Effect effect, BattleState state)
    {
        var who = effect.abilityOptionDict.Get("who", "me");
        var type = effect.abilityOptionDict.Get("type", "get");
        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        BattlePet battlePet = lhsUnit.pet;
        var buffController = battlePet.buffController;
        var cards = buffController.GetRangeBuff(x => (x.info.options.Get("group") == "poker") && (x.turn < 0));
        var count = cards.Count;

        bool GetCard()
        {
            if (cards.Count >= 52)
                return false;

            var color = 3200 + Random.Range(0, 4);
            var point = Random.Range(1, 14);
            while (!ListHelper.IsNullOrEmpty(buffController.GetRangeBuff(x => (x.id == color) && (x.value == point) && (x.turn < 0))))
            {
                color = 3200 + Random.Range(0, 4);
                point = Random.Range(1, 14);
            }
            var buff = new Buff(color, -1, point);
            return buffController.AddBuff(buff, lhsUnit, invokeUnit, state);
        }

        bool isSuccess = true;
        switch (type)
        {
            default:
                return false;
            case "get":
                return GetCard();
            case "refresh":
                isSuccess &= buffController.RemoveRangeBuff(x => (x.info.options.Get("group") == "poker") && (x.turn < 0), lhsUnit, state);
                for (int i = 0; i < count; i++)
                    isSuccess &= GetCard();

                return isSuccess;
        }
    }

    public static bool SetPetBag(this Effect effect, BattleState state)
    {
        var who = effect.abilityOptionDict.Get("who", "me");
        var type = effect.abilityOptionDict.Get("type", string.Empty);
        var op = effect.abilityOptionDict.Get("op", "SET");
        var value = effect.abilityOptionDict.Get("value", "0");
        var options = effect.abilityOptionDict.Get("option", null)?.TrimParenthesesLoop('(', ')') ?? new List<string>();

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        var targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);
        var newValue = Parser.ParseEffectOperation(value, effect, lhsUnit, rhsUnit);
        var cursor = (int)Parser.ParseEffectOperation(effect.abilityOptionDict.Get("target_index", "-1"), effect, lhsUnit, rhsUnit);
        bool isSuccess = false;

        switch (type)
        {
            default:
                if (op == "+")
                {
                    Pet pet = null;
                    var filter = Parser.ParseConditionFilter<Pet>(effect.abilityOptionDict.Get("filter", null),
                        (expr, pet) => pet.TryGetPetIdentifier(expr, out var num) ? num : Identifier.GetNumIdentifier(expr));

                    pet = value switch
                    {
                        "random" => PetInfo.database.Where(x => !ListHelper.IsNullOrEmpty(x.skills.skillList)).Select(x => Pet.GetExamplePet(x.id)).Where(filter).ToList().Random(),
                        "op" => new Pet(rhsUnit.pet),
                        _ => Pet.GetExamplePet((int)newValue),
                    };

                    pet.normalSkill = (value switch
                    {
                        "random" => pet.ownSkill.Where(x => x.type != SkillType.必杀).ToList().Random(4, false),
                        "op" => rhsUnit.pet.skillController.allSkills.Where(x => x != null && x.type != SkillType.必杀).TakeLast(4),
                        _ => pet.ownSkill.Where(x => x.type != SkillType.必杀).TakeLast(4),
                    }).ToArray();

                    pet.superSkill = value switch
                    {
                        "random" => pet.ownSkill.Where(x => x.type == SkillType.必杀).ToList().Random(),
                        "op" => rhsUnit.pet.skillController.superSkill,
                        _ => pet.ownSkill.FirstOrDefault(x => x.type == SkillType.必杀),
                    };

                    var battlePet = BattlePet.GetBattlePet(pet);
                    var buffs = new List<Buff>() { Buff.GetFeatureBuff(battlePet), Buff.GetEmblemBuff(battlePet) };

                    buffs.AddRange(battlePet.initBuffs);
                    battlePet.buffController.AddRangeBuff(buffs, lhsUnit, state);

                    lhsUnit.petSystem.AddNewPet(battlePet);
                }
                else if (op == "-")
                {
                    foreach (var pet in targetList)
                    {
                        var myIndex = lhsUnit.petSystem.petBag.IndexOf(pet);
                        var opIndex = rhsUnit.petSystem.petBag.IndexOf(pet);
                        var unit = (myIndex >= 0) ? lhsUnit : rhsUnit;
                        var index = (myIndex >= 0) ? myIndex : opIndex;

                        if (unit.petSystem.alivePetNum > 1)
                            unit.petSystem.petBag[index] = null;
                        else
                            unit.petSystem.petBag[index].hp = 0;

                        isSuccess |= (index >= 0);
                    }
                }
                else if (op == "SET")
                {
                    isSuccess = lhsUnit.petSystem.SwapBackupPet((int)newValue);
                    if (lhsUnit.petSystem.petBag.ElementAtOrDefault(cursor) != null)
                        lhsUnit.petSystem.cursor = cursor;
                }

                if (lhsUnit.pet == null)
                {
                    lhsUnit.petSystem.cursor = (lhsUnit.petSystem.petBag.ElementAtOrDefault(cursor) == null) ? lhsUnit.petSystem.GetNextCursorCircular() : cursor;
                    if (lhsUnit.petSystem.cursor < 0)
                        lhsUnit.petSystem.cursor = lhsUnit.petSystem.GetNextCursorCircular(petFilter: x => true);
                }

                if (rhsUnit.pet == null)
                {
                    rhsUnit.petSystem.cursor = rhsUnit.petSystem.GetNextCursorCircular();
                    if (rhsUnit.petSystem.cursor < 0)
                        rhsUnit.petSystem.cursor = rhsUnit.petSystem.GetNextCursorCircular(petFilter: x => true);
                }

                break;

            case "token":
                if (op == "+")
                {
                    var pet = BattlePet.GetBattlePet(new Pet((int)newValue, lhsUnit.pet));
                    pet.skillController.normalSkills = new List<Skill>();
                    pet.skillController.superSkill = null;
                    
                    lhsUnit.petSystem.tokenPetBag[lhsUnit.petSystem.cursor] = pet;

                    var buffs = new List<Buff>() { Buff.GetFeatureBuff(pet), Buff.GetEmblemBuff(pet), new Buff(Buff.BUFFID_TOKEN) };
                    buffs.AddRange(pet.initBuffs);
                    pet.buffController.AddRangeBuff(buffs, lhsUnit, state);
                    return true;
                }
                if (op == "-")
                {
                    lhsUnit.petSystem.tokenPetBag[lhsUnit.petSystem.cursor] = null;
                    return true;
                }
                if (op == "SET")
                {
                    isSuccess = lhsUnit.petSystem.SwapTokenPet((int)newValue);
                }

                if (lhsUnit.pet == null)
                {
                    lhsUnit.petSystem.cursor = (lhsUnit.petSystem.petBag.ElementAtOrDefault(cursor) == null) ? lhsUnit.petSystem.GetNextCursorCircular() : cursor;
                    if (lhsUnit.petSystem.cursor < 0)
                        lhsUnit.petSystem.cursor = lhsUnit.petSystem.GetNextCursorCircular(petFilter: x => true);
                }

                if (rhsUnit.pet == null)
                {
                    rhsUnit.petSystem.cursor = rhsUnit.petSystem.GetNextCursorCircular();
                    if (rhsUnit.petSystem.cursor < 0)
                        rhsUnit.petSystem.cursor = rhsUnit.petSystem.GetNextCursorCircular(petFilter: x => true);
                }

                break;
        }

        return isSuccess;
    }

    public static bool Card(this Effect effect, BattleState state)
    {
        var who = effect.abilityOptionDict.Get("who", "me");
        var type = effect.abilityOptionDict.Get("type", string.Empty);
        var op = effect.abilityOptionDict.Get("op", "SET");
        var valueExpr = effect.abilityOptionDict.Get("value", "0");
        var countExpr = effect.abilityOptionDict.Get("count", "1");
        var options = effect.abilityOptionDict.Get("option", null)?.TrimParenthesesLoop('(', ')') ?? new List<string>();

        Unit invokeUnit = (Unit)effect.invokeUnit;
        Unit lhsUnit = (who == "me") ? state.GetUnitById(invokeUnit.id) : state.GetRhsUnitById(invokeUnit.id);
        Unit rhsUnit = state.GetRhsUnitById(lhsUnit.id);
        var cardSystem = lhsUnit.cardSystem;

        var targetList = Parser.GetBattlePetTargetList(state, effect, lhsUnit, rhsUnit);

        switch (type)
        {
            default:
                break;

            case "token":
                if (op == "+")
                {
                    var tokens = new List<Skill>();
                    var values = valueExpr.Split('/').Select(x => (int)Parser.ParseEffectOperation(x, effect, lhsUnit, rhsUnit)).ToList();
                    var counts = countExpr.Split('/').Select(x => (int)Parser.ParseEffectOperation(countExpr, effect, lhsUnit, rhsUnit)).ToList();

                    for (int i = 0; i < Mathf.Min(values.Count, counts.Count); i++)
                        for (int j = 0; j < counts[i]; j++)
                            tokens.Add(new Skill(Skill.GetSkill(values[i])));

                    cardSystem.GetToken(tokens);
                    return true;
                }
                break;

            case "draw":
                var count = (int)Parser.ParseEffectOperation(countExpr, effect, lhsUnit, rhsUnit);
                var filter = Parser.ParseConditionFilter<Skill>(effect.abilityOptionDict.Get("filter"),
                    (type, skill) => Parser.ParseEffectOperation(type, effect, lhsUnit, rhsUnit, skill, false));

                if (op == "+")
                {
                    var getCards = cardSystem.Draw(count, filter);
                    var set = effect.abilityOptionDict.Get("set");
                    if (string.IsNullOrEmpty(set))
                        break;

                    var setOptions = set.TrimParenthesesLoop('(', ')');
                    foreach (var card in getCards)
                    {
                        foreach (var o in setOptions)
                        {
                            var split = o.Split(':', 2);
                            card?.SetSkillIdentifier(split[0], Parser.ParseEffectOperation(split[1], effect, lhsUnit, rhsUnit, card, false));
                        }
                    }
                }
                else if (op == "-")
                {
                    if (countExpr == "all")
                        count = int.MaxValue;

                    cardSystem.Discard(count, filter);
                }
                break;
        }

        return true;
    }
}

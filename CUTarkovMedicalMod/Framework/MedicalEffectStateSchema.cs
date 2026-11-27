using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

internal static class MedicalEffectStateSchema
{
    private static readonly Dictionary<Type, string[]> Fields = new()
    {
        [typeof(EtgStimEffectController)] = new[] { "_remaining", "_accumulator", "_isDebuffPhase", "_debuffRemaining" },
        [typeof(PropitalEffectController)] = new[] { "_phase", "_phaseTimer", "_elapsed", "_tickAccumulator", "_statPenaltyApplied", "_tunnelTremorActive", "_tunnelTremorRemaining" },
        [typeof(PnbEffectController)] = new[] { "_phase", "_phaseTimer", "_strengthPenaltyApplied" },
        [typeof(BluebloodEffectController)] = new[] { "_timer", "_sideEffectDelayTimer", "_sideEffectRemaining", "_tickAccumulator", "_sideEffectStarted", "_bleedingPhase" },
        [typeof(MildronateEffectController)] = new[] { "_phase", "_phaseTimer", "_drainTimer", "_drainAccumulator", "_drainActive" },
        [typeof(TwoATwoBTGEffectController)] = new[] { "_phase", "_phaseTimer", "_drainTimer", "_drainAccumulator", "_drainActive" },
        [typeof(Xtg12EffectController)] = new[] { "_remaining", "_accumulator", "_vomitChecked", "_immunityModified", "_isTremorPhase", "_tremorRemaining", "_infectionClearRemaining", "_initialInfections", "_initialSepticShock" },
        [typeof(SJ6EffectController)] = new[] { "_phase", "_phaseTimer", "_elapsed", "_staminaCapBaseline", "_jumpSpeedBaseline", "_tunnelTremorActive", "_tunnelTremorRemaining" },
        [typeof(P22EffectController)] = new[] { "_elapsed", "_sideEffectApplied", "_damageReductionActive", "_lastMuscleHealth" },
        [typeof(ThreeBTGEffectController)] = new[] { "_elapsed", "_staminaAcc", "_hungerAcc", "_hungerPhase", "_hungerRemaining", "_tremorPhase", "_tremorRemaining", "_tremorAcc" },
        [typeof(GoldenStarEffectController)] = new[] { "_painReliefTimer", "_concLockTimer", "_painReliefRemaining", "_concLockRemaining", "_painReliefActive", "_concLockActive" },
        [typeof(MorphineEffectController)] = new[] { "_remaining" },
        [typeof(MuleEffectController)] = new[] { "_buffRemaining", "_debuffRemaining", "_delayTimer", "_drainAccumulator", "_clampTimer", "_active" },
        [typeof(Obdolbos2EffectController)] = new[] { "_phaseTimer", "_sideEffectTimer", "_tickAccumulator", "_staminaCapBaseline", "_buffStarted", "_sideEffectActive", "_sideEffectCompleted", "_injectionCount" },
        [typeof(R1EEffectController)] = new[] { "_phase", "_phaseTimer", "_elapsed", "_buffRemaining", "_buffStarted", "_sideEffectActive" },
        [typeof(SJ12EffectController)] = new[] { "_phase", "_phaseTimer", "_tickAccumulator", "_initialTemp" },
        [typeof(Sj1EffectController)] = new[] { "_phase", "_phaseTimer", "_drainAccumulator", "_elapsed", "_staminaCapBaseline" },
        [typeof(Sj9EffectController)] = new[] { "_timer", "_sideEffectTimer", "_tickAccumulator", "_sideEffectStarted" },
        [typeof(TrimadolEffectController)] = new[] { "_phase", "_phaseTimer", "_drainAccumulator", "_elapsed", "_buffRemaining" },
        [typeof(ZagustinEffectController)] = new[] { "_remaining", "_accumulator", "_sideEffectRemaining" },
        [typeof(LibatineEffectController)] = new[] { "_timer", "_initialInfections", "_infectionReduceActive", "_infectionReduceRemaining" },
        [typeof(IbuprofenEffectController)] = new[] { "_timer", "_initialInfections", "_infectionReduceActive", "_infectionReduceRemaining", "_initialPains", "_painReduceActive", "_painReduceRemaining", "_sepsisReduceActive", "_sepsisReduceRemaining", "_overdoseTriggered", "_overdosePainActive", "_overdosePainTimer", "_overdoseVomitActive", "_overdoseVomitTimer", "_tripleOverdoseTriggered", "_triplePainActive", "_triplePainTimer", "_tripleBrainActive", "_tripleBrainTimer", "_tripleBrainLossAccumulator", "_lastUseTime", "_lastOverdoseTime" },
        [typeof(ObdolbosEffectController)] = new[] { "_timer", "_outcome", "_outcomeApplied", "_combatStimActive", "_tickAccumulator", "_godModeElapsed", "_godModeBloodVolAcc", "_godModeClearInitStroke", "_godModeClearInitFibr", "_godModeClearInitRad", "_godModeClearInitToxin", "_godModeClearInitHearing", "_godModeClearInitSick", "_godModeClearInitSepsis", "_godModeClearInitInf", "_godModeWeightAcc", "_godModeCommaTriggered", "_godModeCommaElapsed", "_godModeStaminaInitial", "_godModeBleedInitHemothorax", "_godModeBleedInitInternal", "_godModeBleedInitLimb", "_initialTemp" }
    };

    internal static JObject? Capture(MonoBehaviour controller)
    {
        if (!Fields.TryGetValue(controller.GetType(), out var names)) return null;
        var state = new JObject { ["schema"] = 2 };
        foreach (var name in names)
        {
            var field = controller.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) continue;
            var value = field.GetValue(controller);
            if (value is Dictionary<Limb, float> limbValues)
            {
                var values = new JObject();
                var body = controller.GetComponent<Body>() ?? controller.GetComponent<Limb>()?.body;
                if (body?.limbs != null)
                    for (int i = 0; i < body.limbs.Length; i++)
                        if (body.limbs[i] != null && limbValues.TryGetValue(body.limbs[i], out var amount)) values[i.ToString()] = amount;
                state[name] = values;
            }
            else if (value is float timestamp && (name == "_lastUseTime" || name == "_lastOverdoseTime"))
                state[name] = timestamp - Time.time;
            else if (value != null) state[name] = field.FieldType.IsEnum ? new JValue(Convert.ToInt32(value)) : JToken.FromObject(value);
        }
        return state;
    }

    internal static void Restore(MonoBehaviour controller, JObject? state)
    {
        if (state == null || !Fields.TryGetValue(controller.GetType(), out var names)) return;
        foreach (var name in names)
        {
            var field = controller.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            var token = state[name];
            if (field == null || token == null) continue;
            if (field.FieldType == typeof(Dictionary<Limb, float>) && token is JObject values)
            {
                var restored = new Dictionary<Limb, float>();
                var body = controller.GetComponent<Body>() ?? controller.GetComponent<Limb>()?.body;
                if (body?.limbs != null)
                    foreach (var entry in values.Properties())
                        if (int.TryParse(entry.Name, out var index) && index >= 0 && index < body.limbs.Length && body.limbs[index] != null)
                            restored[body.limbs[index]] = entry.Value.Value<float>();
                field.SetValue(controller, restored);
            }
            else if (field.FieldType == typeof(float) && (name == "_lastUseTime" || name == "_lastOverdoseTime"))
                field.SetValue(controller, Time.time + token.Value<float>());
            else field.SetValue(controller, field.FieldType.IsEnum ? Enum.ToObject(field.FieldType, token.Value<int>()) : token.ToObject(field.FieldType));
        }
    }
}

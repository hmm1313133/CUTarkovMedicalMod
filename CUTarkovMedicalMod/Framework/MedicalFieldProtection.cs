using System;

namespace CUTarkovMedicalMod.Framework;

/// <summary>医疗效果期间保护被效果直接修改、但服务器健康包也会写入的字段。</summary>
internal static class MedicalFieldProtection
{
    private static float _bloodOxygen, _brainHealth, _clawHealth, _dirtyness, _happiness;
    private static float _heartRate, _hemothorax, _internalBleeding, _miscShake, _radiation;
    private static float _sickness, _temperature;
    private static float _energy, _hearingLoss;
    private static bool _sleeping, _protectMindwipe;
    private static float _stamina, _consciousness, _stroke, _immunity, _antibiotic;

    private static readonly float[] BandageSlow = new float[32];
    private static readonly float[] BoneHeal = new float[32];
    private static readonly float[] Disinfection = new float[32];
    private static readonly float[] Dislocation = new float[32];
    private static readonly float[] Infection = new float[32];
    private static readonly float[] SkinHeal = new float[32];
    private static readonly bool[] BlockedBleeding = new bool[32];
    private static readonly bool[] Splinted = new bool[32];
    private static readonly bool[] Dislocated = new bool[32];
    private static readonly bool[] Broken = new bool[32];
    private static readonly int[] Shrapnel = new int[32];
    private static readonly float[] BrokenPainMult = new float[32];

    private static int _str, _res, _int;
    private static float _expStr, _expRes, _expInt;
    private static bool _hasSkills;

    internal static void Save(Body body)
    {
        if (body == null) return;
        _bloodOxygen = body.bloodOxygen;
        _brainHealth = body.brainHealth;
        _clawHealth = body.clawHealth;
        _dirtyness = body.dirtyness;
        _happiness = body.happiness;
        _heartRate = body.heartRate;
        _hemothorax = body.hemothorax;
        _internalBleeding = body.internalBleeding;
        _miscShake = body.miscShakeIntensity;
        _radiation = body.radiationSickness;
        _sickness = body.sicknessAmount;
        _temperature = body.temperature;
        _stamina = body.stamina;
        _consciousness = body.consciousness;
        _protectMindwipe = body.mindWipe != null;
        _energy = body.energy;
        _hearingLoss = body.hearingLoss;
        _sleeping = body.sleeping;
        _stroke = body.strokeAmount;
        _immunity = body.immunity;
        _antibiotic = body.antibioticImmunityTime;

        if (body.limbs == null) return;
        for (int i = 0; i < body.limbs.Length && i < 32; i++)
        {
            var l = body.limbs[i];
            if (l == null) continue;
            BandageSlow[i] = l.bandageSlowAmount;
            BoneHeal[i] = l.boneHealTimer;
            Disinfection[i] = l.disinfectionTime;
            Dislocation[i] = l.dislocationTimer;
            Infection[i] = l.infectionAmount;
            SkinHeal[i] = l.skinHealAmount;
            BlockedBleeding[i] = l.blockedBleeding;
            Splinted[i] = l.splinted;
            Dislocated[i] = l.dislocated;
            Broken[i] = l.broken;
            Shrapnel[i] = l.shrapnel;
            BrokenPainMult[i] = l.brokenPainMultiplier;
        }

        var s = body.skills;
        if (s != null)
        {
            _str = s.STR; _res = s.RES; _int = s.INT;
            _expStr = s.expSTR; _expRes = s.expRES; _expInt = s.expINT;
            _hasSkills = true;
        }
    }

    internal static void Restore(Body body)
    {
        if (body == null) return;
        body.bloodOxygen = _bloodOxygen;
        body.brainHealth = _brainHealth;
        body.clawHealth = _clawHealth;
        body.dirtyness = _dirtyness;
        body.happiness = _happiness;
        body.heartRate = _heartRate;
        body.hemothorax = _hemothorax;
        body.internalBleeding = _internalBleeding;
        body.miscShakeIntensity = _miscShake;
        body.radiationSickness = _radiation;
        body.sicknessAmount = _sickness;
        body.temperature = _temperature;
        body.stamina = _stamina;
        body.consciousness = _consciousness;
        if (_protectMindwipe)
        {
            body.energy = _energy;
            body.hearingLoss = _hearingLoss;
            body.sleeping = _sleeping;
        }
        body.strokeAmount = _stroke;
        body.immunity = _immunity;
        body.antibioticImmunityTime = _antibiotic;

        if (body.limbs == null) return;
        for (int i = 0; i < body.limbs.Length && i < 32; i++)
        {
            var l = body.limbs[i];
            if (l == null) continue;
            l.bandageSlowAmount = BandageSlow[i];
            l.boneHealTimer = BoneHeal[i];
            l.disinfectionTime = Disinfection[i];
            l.dislocationTimer = Dislocation[i];
            l.infectionAmount = Infection[i];
            l.skinHealAmount = SkinHeal[i];
            l.blockedBleeding = BlockedBleeding[i];
            l.splinted = Splinted[i];
            l.dislocated = Dislocated[i];
            l.broken = Broken[i];
            l.shrapnel = Shrapnel[i];
            l.brokenPainMultiplier = BrokenPainMult[i];
        }

        if (_hasSkills && body.skills != null)
        {
            body.skills.STR = _str; body.skills.RES = _res; body.skills.INT = _int;
            body.skills.expSTR = _expStr; body.skills.expRES = _expRes; body.skills.expINT = _expInt;
        }
    }
}

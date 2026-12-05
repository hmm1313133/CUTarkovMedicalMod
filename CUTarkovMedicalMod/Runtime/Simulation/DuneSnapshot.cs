using System;

namespace CUTarkovMedicalMod.Runtime.Simulation;

/// <summary>Dune 物种针剂缩放用的使用前快照（v0.5 DuneDrugScaling.Snapshot，字段不变）。</summary>
internal class DuneSnapshot
{
    internal float Energy, Stamina, Happiness, Immunity, Hunger, Thirst, Blood, Adrenaline;
    internal float Sickness, Radiation, InternalBleeding;
    internal float[] Muscle = Array.Empty<float>();
    internal float[] Skin = Array.Empty<float>();
    internal float[] Bleed = Array.Empty<float>();
    internal float[] Pain = Array.Empty<float>();
}

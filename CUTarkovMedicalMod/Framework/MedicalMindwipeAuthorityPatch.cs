using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

[HarmonyPatch]
internal static class MedicalMindwipeAuthorityPatch
{
    private static bool Prepare() => AccessTools.TypeByName("Together.MindwipeScript_WipeRoutine_MultiplayerPatch") != null;

    private static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(
        AccessTools.TypeByName("Together.MindwipeScript_WipeRoutine_MultiplayerPatch"), "Copypasted_WipeRoutine");

    private static bool Prefix(MindwipeScript __0, ref IEnumerator __result)
    {
        var body = __0.GetComponent<Body>();
        if (!KrokMpHelper.IsMultiplayer || !MedicalAuthorityService.IsAuthority || body == PlayerCamera.main?.body)
            return true;
        __result = Run(__0, body);
        return false;
    }

    private static IEnumerator Run(MindwipeScript effect, Body body)
    {
        yield return new WaitForSeconds(2f);
        float elapsed = 0f;
        while (elapsed < 3f && body != null)
        {
            body.Ragdoll();
            body.shock = 20f;
            body.hearingLoss += Time.deltaTime * 50f;
            foreach (var limb in body.limbs)
            {
                if (limb == null) continue;
                if (limb.rb != null)
                {
                    limb.rb.angularVelocity += Random.Range(-400f, 400f);
                    limb.rb.velocity += Random.insideUnitCircle * 2f;
                }
                limb.pain += Time.deltaTime * 100f;
            }
            elapsed += Time.deltaTime;
            yield return null;
        }
        if (body == null || effect == null) yield break;
        foreach (var limb in body.limbs) if (limb != null) limb.pain = 0f;
        body.consciousness = 0f;
        body.energy = 0f;
        body.sleeping = true;
        body.hearingLoss = 80f;
        if (body.alive) body.brainHealth = Mathf.Min(100f, body.brainHealth + 50f);
        body.strokeAmount = 0f;
        body.skills.INT = 0;
        body.skills.expINT = 0f;
        body.skills.UpdateExpBoundaries();
        effect.active = true;
    }
}

using CUCoreLib.Helpers;
using UnityEngine;

namespace CUTarkovMedicalMod.Core;

/// <summary>
/// 每个 Body 最多一个的运行时泵。状态本体在 MedicalEffectStatus(BodyStatus)，
/// 本组件只负责：主机侧定期捕获、客户端侧按 Revision 重建控制器、每帧写公式贡献。
/// 它不是存档对象，也不持有业务状态。
/// </summary>
public sealed class MedicalEffectBridge : MonoBehaviour
{
    private Body _body = null!;
    private float _captureAccumulator;
    private int _lastRevision = -1;

    private void Awake()
    {
        _body = GetComponent<Body>();
        if (_body == null)
        {
            Plugin.Log.LogWarning("[MedicalEffectBridge] attached to a GameObject without Body; removing.");
            Destroy(this);
        }
    }

    private void Update()
    {
        if (_body == null) return;
        var status = _body.GetStatus<MedicalEffectStatus>();

        if (MedicalExecution.IsAuthority)
        {
            _captureAccumulator += Time.deltaTime;
            if (_captureAccumulator >= 1f)
            {
                _captureAccumulator = 0f;
                MedicalEffects.CaptureInto(_body, status);
            }
            MedicalFormula.Apply(_body);
            _lastRevision = status.Revision;
        }
        else if (status.Revision != _lastRevision)
        {
            _lastRevision = status.Revision;
            MedicalEffects.RestoreFrom(_body, status);
        }
    }

    private void OnDestroy()
    {
        if (_body != null) MedicalFormula.Reset(_body);
    }
}

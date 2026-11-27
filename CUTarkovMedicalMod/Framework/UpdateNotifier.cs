using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CUTarkovMedicalMod.Framework;

/// <summary>
/// 更新提醒逻辑（非 MonoBehaviour，由 Plugin 驱动）。
/// 游戏启动时异步检查 GitHub Releases 最新版本，
/// 若本地版本低于远程版本，在主菜单左上角显示更新提醒。
/// 支持「自动更新」（下载 zip → 暂存 → 生成批处理 → 重启游戏）
/// 和「跳转下载页面」两种方式。
/// </summary>
public sealed class UpdateNotifier
{
    private const string GitHubApiUrl =
        "https://api.github.com/repos/hmm1313133/CUTarkovMedicalMod/releases/latest";

    private const string ReleasePageUrl =
        "https://github.com/hmm1313133/CUTarkovMedicalMod/releases/latest";

    private const float CheckDelaySeconds = 2f;

    /// <summary>下载停滞超时（连续 N 秒无数据则判定失败）</summary>
    private const int StallTimeoutSeconds = 30;

    /// <summary>整体下载超时上限</summary>
    private const int OverallTimeoutSeconds = 300;

    // ── 状态机 ──────────────────────────────────────────────

    private enum UpdateState
    {
        Idle,
        Checking,
        UpToDate,
        UpdateAvailable,
        Downloading,
        Installing,
        Restarting,
        UpdateFailed,
        UpdateCancelled,
        Error
    }

    private UpdateState _state = UpdateState.Idle;
    private string _statusText = "";
    private string _detailText = "";
    private string _remoteVersion = "";
    private string _downloadUrl = "";   // zip asset 直链
    private bool _dismissed;

    // ── 下载进度（跨线程，用 volatile）─────────────────────

    private volatile float _downloadProgress;     // 0..1，-1 表示未知大小
    private volatile string _downloadProgressText = "";
    private CancellationTokenSource? _cts;
    private long _totalBytes = -1;
    private long _downloadedBytes;

    // ── 版本检查计时 ────────────────────────────────────────

    private float _timer;
    private bool _checkStarted;
    private bool _guiLogged;

    /// <summary>由 Plugin.Update() 每帧调用</summary>
    public void Tick()
    {
        if (_checkStarted) return;

        _timer += Time.deltaTime;
        if (_timer < CheckDelaySeconds) return;

        _checkStarted = true;
        Plugin.Log.LogInfo($"[UpdateNotifier] Starting update check (local version: {Plugin.ModVersion})...");
        _ = BeginCheckAsync();
    }

    // ── 版本检查 ────────────────────────────────────────────

    private async Task BeginCheckAsync()
    {
        _state = UpdateState.Checking;
        _statusText = "Checking for updates...";

        try
        {
            var (remoteVersion, downloadUrl) = await FetchLatestReleaseAsync();
            _remoteVersion = remoteVersion;
            _downloadUrl = downloadUrl;

            if (string.IsNullOrEmpty(remoteVersion))
            {
                _state = UpdateState.Error;
                _statusText = "Could not retrieve latest version info.";
                return;
            }

            bool outdated = IsVersionOutdated(Plugin.ModVersion, remoteVersion);

            if (outdated)
            {
                _state = UpdateState.UpdateAvailable;
                _statusText = $"New version: v{remoteVersion} (current: v{Plugin.ModVersion})";
                Plugin.Log.LogInfo($"[UpdateNotifier] Update found: v{remoteVersion} (current: v{Plugin.ModVersion})");
            }
            else
            {
                _state = UpdateState.UpToDate;
                _statusText = $"Up to date (v{Plugin.ModVersion})";
                Plugin.Log.LogInfo($"[UpdateNotifier] Up to date: v{Plugin.ModVersion}");
            }
        }
        catch (Exception ex)
        {
            _state = UpdateState.Error;
            _statusText = "";
            Plugin.Log.LogWarning($"[UpdateNotifier] Update check failed: {ex.Message}");
        }
    }

    private static async Task<(string version, string url)> FetchLatestReleaseAsync()
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CUTarkovMedicalMod-UpdateChecker/1.0");
        client.Timeout = TimeSpan.FromSeconds(10);

        var response = await client.GetAsync(GitHubApiUrl);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        var obj = JObject.Parse(json);

        string tagName = obj["tag_name"]?.ToString() ?? "";
        string version = tagName.TrimStart('v').Trim();

        // 查找 zip asset 下载链接
        string downloadUrl = "";
        string assetVersion = "";
        var assets = obj["assets"] as JArray;
        if (assets != null)
        {
            foreach (var asset in assets)
            {
                string name = asset["name"]?.ToString() ?? "";
                if (name.IndexOf("CUTarkovMedicalMod", StringComparison.OrdinalIgnoreCase) >= 0
                    && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = asset["browser_download_url"]?.ToString() ?? "";

                    // 从文件名中提取版本号（如 CUTarkovMedicalMod_v0.1.0.zip -> 0.1.0）
                    int vIdx = name.IndexOf("_v", StringComparison.OrdinalIgnoreCase);
                    if (vIdx >= 0)
                    {
                        string sub = name.Substring(vIdx + 2);
                        int dotZip = sub.LastIndexOf(".zip", StringComparison.OrdinalIgnoreCase);
                        if (dotZip > 0)
                            assetVersion = sub.Substring(0, dotZip);
                    }

                    break;
                }
            }
        }

        // tag_name 不是数字版本号时，使用从 asset 文件名提取的版本
        if (!IsNumericVersion(version) && !string.IsNullOrEmpty(assetVersion))
        {
            version = assetVersion;
        }

        // 如果没有找到 zip，用 release html_url 作为跳转
        if (string.IsNullOrEmpty(downloadUrl))
        {
            downloadUrl = obj["html_url"]?.ToString() ?? "";
        }

        return (version, downloadUrl);
    }

    /// <summary>
    /// 简单版本比较：按 . 分隔后逐段比较数值。
    /// </summary>
    private static bool IsVersionOutdated(string local, string remote)
    {
        if (string.IsNullOrEmpty(local) || string.IsNullOrEmpty(remote))
            return false;

        var localParts = local.Split('.');
        var remoteParts = remote.Split('.');
        int maxLen = Math.Max(localParts.Length, remoteParts.Length);

        for (int i = 0; i < maxLen; i++)
        {
            int l = i < localParts.Length && int.TryParse(localParts[i], out var lv) ? lv : 0;
            int r = i < remoteParts.Length && int.TryParse(remoteParts[i], out var rv) ? rv : 0;

            if (r > l) return true;
            if (r < l) return false;
        }

        return false; // 完全相等
    }

    /// <summary>
    /// 判断字符串是否为数字版本号（如 "0.2.0" 或 "0.2.0.0"）。
    /// </summary>
    private static bool IsNumericVersion(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        var parts = s.Split('.');
        foreach (var p in parts)
        {
            if (!int.TryParse(p, out _)) return false;
        }
        return parts.Length > 0;
    }

    // ── 自动更新流程 ─────────────────────────────────────────
    /// <summary>
    /// 打开发布页 / 下载页（安全策略 7A：不再自动下载并覆盖插件 DLL，由玩家手动更新）。
    /// 优先打开 zip 资产直链，缺失时回落到 release 页面。
    /// </summary>
    private void OpenReleasePage()
    {
        var url = !string.IsNullOrEmpty(_downloadUrl)
            && _downloadUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            ? _downloadUrl
            : ReleasePageUrl;
        Application.OpenURL(url);
    }

    // ── IMGUI 绘制（由 Plugin.OnGUI() 调用）──────────────────

    public void OnGUI()
    {
        if (!_guiLogged)
        {
            _guiLogged = true;
            Plugin.Log.LogInfo(
                $"[UpdateNotifier] OnGUI first frame. State={_state}, Dismissed={_dismissed}, IsInGame={IsInGame()}");
        }

        if (_dismissed) return;

        bool shouldShow = _state == UpdateState.UpdateAvailable
            || _state == UpdateState.Downloading
            || _state == UpdateState.Installing
            || _state == UpdateState.Restarting
            || _state == UpdateState.UpdateFailed
            || _state == UpdateState.UpdateCancelled;

        if (!shouldShow) return;

        // 下载中/安装中/重启中：即使进入游戏也继续显示
        bool inGame = IsInGame();
        if (inGame && _state == UpdateState.UpdateAvailable) return;
        if (inGame && (_state == UpdateState.UpdateFailed || _state == UpdateState.UpdateCancelled))
            return;

        DrawUpdateNotification();
    }

    private void DrawUpdateNotification()
    {
        float x = 10f;
        float y = 10f;
        float width = 380f;
        float height = GetPanelHeight();

        var rect = new Rect(x, y, width, height);

        // 半透明背景
        var oldColor = GUI.color;
        GUI.color = new Color(0.12f, 0.12f, 0.15f, 0.92f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = oldColor;

        // 边框
        var borderColor = GetBorderColor();
        DrawBorder(rect, borderColor, 2f);

        // 标题
        var titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.UpperLeft
        };
        titleStyle.normal.textColor = borderColor;

        var titleRect = new Rect(x + 10, y + 6, width - 60, 20);
        GUI.Label(titleRect, GetTitle(), titleStyle);

        // 关闭按钮（下载/安装/重启中不显示）
        if (CanClose())
        {
            var closeRect = new Rect(x + width - 28, y + 4, 22, 22);
            if (GUI.Button(closeRect, "X"))
            {
                _dismissed = true;
                return;
            }
        }

        // 状态文本
        var bodyStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            wordWrap = true,
            alignment = TextAnchor.UpperLeft
        };
        bodyStyle.normal.textColor = Color.white;

        var bodyRect = new Rect(x + 10, y + 28, width - 20, 20);
        GUI.Label(bodyRect, _statusText, bodyStyle);

        float currentY = y + 50;

        // ── 下载中：进度条 + Cancel 按钮 ──
        if (_state == UpdateState.Downloading)
        {
            currentY = DrawProgressBar(x, currentY, width);
            currentY += 6;

            var cancelRect = new Rect(x + 10, currentY, 130, 24);
            if (GUI.Button(cancelRect, "Cancel Download"))
            {
                _cts?.Cancel();
            }
            currentY += 28;
        }

        // ── 错误详情 ──
        if (!string.IsNullOrEmpty(_detailText))
        {
            var detailStyle = new GUIStyle(bodyStyle) { fontSize = 11 };
            detailStyle.normal.textColor = new Color(1f, 0.5f, 0.5f);
            var detailRect = new Rect(x + 10, currentY, width - 20, 28);
            GUI.Label(detailRect, _detailText, detailStyle);
            currentY += 30;
        }

        // ── 按钮行 ──
        DrawButtons(x, currentY, width);
    }

    private float DrawProgressBar(float x, float y, float width)
    {
        float barWidth = width - 20;
        float barHeight = 22;

        // 背景
        var oldColor = GUI.color;
        GUI.color = new Color(0.2f, 0.2f, 0.25f, 1f);
        GUI.DrawTexture(new Rect(x + 10, y, barWidth, barHeight), Texture2D.whiteTexture);
        GUI.color = oldColor;

        if (_downloadProgress >= 0)
        {
            // 确定性进度条
            float fillWidth = barWidth * Mathf.Clamp01(_downloadProgress);
            GUI.color = new Color(0.3f, 0.7f, 1f, 1f);
            GUI.DrawTexture(new Rect(x + 10, y, fillWidth, barHeight), Texture2D.whiteTexture);
            GUI.color = oldColor;
        }
        else
        {
            // 不确定大小 — 移动指示器
            float t = (Time.realtimeSinceStartup % 1.5f) / 1.5f;
            float indWidth = 80f;
            float indX = x + 10 + t * (barWidth - indWidth);
            GUI.color = new Color(0.3f, 0.7f, 1f, 0.8f);
            GUI.DrawTexture(new Rect(indX, y, indWidth, barHeight), Texture2D.whiteTexture);
            GUI.color = oldColor;
        }

        // 进度文本
        var progStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleCenter
        };
        progStyle.normal.textColor = Color.white;

        string progText;
        if (_downloadProgress >= 0)
            progText = $"{_downloadProgress * 100:F0}%  |  {_downloadProgressText}";
        else
            progText = _downloadProgressText;

        GUI.Label(new Rect(x + 10, y, barWidth, barHeight), progText, progStyle);

        return y + barHeight;
    }

    private void DrawButtons(float x, float y, float width)
    {
        switch (_state)
        {
            case UpdateState.UpdateAvailable:
                DrawUpdateAvailableButtons(x, y);
                break;

            case UpdateState.UpdateFailed:
            case UpdateState.UpdateCancelled:
                DrawFailedCancelledButtons(x, y);
                break;
        }
    }

    private void DrawUpdateAvailableButtons(float x, float y)
    {
        // Download Page（手动下载）
        if (GUI.Button(new Rect(x + 10, y, 130, 24), "Download Page"))
        {
            OpenReleasePage();
        }

        // Release Page
        if (GUI.Button(new Rect(x + 150, y, 120, 24), "Release Page"))
        {
            Application.OpenURL(ReleasePageUrl);
        }

        // Remind Later
        if (GUI.Button(new Rect(x + 280, y, 70, 24), "Later"))
        {
            _dismissed = true;
        }
    }

    private void DrawFailedCancelledButtons(float x, float y)
    {
        // Retry / Try Again
        string retryLabel = "Download Page";
        if (GUI.Button(new Rect(x + 10, y, 100, 24), retryLabel))
        {
            OpenReleasePage();
        }

        // Dismiss
        if (GUI.Button(new Rect(x + 120, y, 80, 24), "Dismiss"))
        {
            _dismissed = true;
        }

        // Release Page
        if (GUI.Button(new Rect(x + 210, y, 120, 24), "Release Page"))
        {
            Application.OpenURL(ReleasePageUrl);
        }
    }

    private float GetPanelHeight()
    {
        switch (_state)
        {
            case UpdateState.UpdateAvailable:
                return 82f;
            case UpdateState.Downloading:
                return 110f;
            case UpdateState.Installing:
            case UpdateState.Restarting:
                return 58f;
            case UpdateState.UpdateFailed:
                return _detailText.Length > 0 ? 114f : 84f;
            case UpdateState.UpdateCancelled:
                return 82f;
            default:
                return 82f;
        }
    }

    private Color GetBorderColor()
    {
        switch (_state)
        {
            case UpdateState.Downloading:
            case UpdateState.Installing:
            case UpdateState.Restarting:
                return new Color(0.3f, 0.7f, 1f, 0.9f);
            case UpdateState.UpdateFailed:
                return new Color(1f, 0.3f, 0.3f, 0.9f);
            case UpdateState.UpdateCancelled:
                return new Color(0.9f, 0.8f, 0.3f, 0.9f);
            default:
                return new Color(1f, 0.65f, 0.2f, 0.9f);
        }
    }

    private string GetTitle()
    {
        switch (_state)
        {
            case UpdateState.Downloading:
                return "Downloading Update...";
            case UpdateState.Installing:
                return "Installing Update...";
            case UpdateState.Restarting:
                return "Restarting Game...";
            case UpdateState.UpdateFailed:
                return "Update Failed";
            case UpdateState.UpdateCancelled:
                return "Update Cancelled";
            default:
                return "CUTarkov Medical Mod - Update Available";
        }
    }

    private bool CanClose()
    {
        return _state == UpdateState.UpdateAvailable
            || _state == UpdateState.UpdateFailed
            || _state == UpdateState.UpdateCancelled;
    }

    private static void DrawBorder(Rect rect, Color color, float thickness)
    {
        var oldColor = GUI.color;
        GUI.color = color;

        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, thickness), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.y + rect.height - thickness, rect.width, thickness), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.y, thickness, rect.height), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(rect.x + rect.width - thickness, rect.y, thickness, rect.height), Texture2D.whiteTexture);

        GUI.color = oldColor;
    }

    /// <summary>
    /// 判断是否在游戏内（非主菜单）。
    /// </summary>
    private static bool IsInGame()
    {
        try
        {
            var worldType = Type.GetType("WorldGeneration, Assembly-CSharp");
            if (worldType == null) return false;

            var field = worldType.GetField("world", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (field == null) return false;

            var world = field.GetValue(null);
            return world != null;
        }
        catch
        {
            return false;
        }
    }
}

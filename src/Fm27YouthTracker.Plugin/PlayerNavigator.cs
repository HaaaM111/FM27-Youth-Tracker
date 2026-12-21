using FM.UI;
using SI.Bindable;
using SI.Core;
using UnityEngine;

namespace Fm27YouthTracker.Plugin;

/// <summary>Opens the game's player report using the selected person's binding reference.</summary>
internal static class PlayerNavigator
{
    private const string PlayerReportPanel = "PlayerReport";
    private const string PlayerParameter = "player";

    public static bool TryOpen(TypedValue reference, out string status)
    {
        status = "无法打开球员页面";
        try
        {
            if (reference.Get()?.TryCast<PersonReference>() is null)
            {
                status = "球员引用不可用，请刷新名单后重试";
                return false;
            }

            var manager = PanelManager.Instance;
            if (manager is null)
            {
                status = "游戏面板管理器尚未就绪";
                return false;
            }

            var panel = FindPlayerReport(manager);
            if (panel is null)
            {
                status = "未找到游戏的球员页面，详见 plugin.log";
                PluginLog.Warn("PlayerNavigator: 未找到 PlayerReport 面板。");
                return false;
            }

            var parameters = panel.Description?.parameters;
            string? playerParameter = null;
            if (parameters is not null)
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    if (string.Equals(parameters[i], PlayerParameter, StringComparison.OrdinalIgnoreCase))
                    {
                        playerParameter = parameters[i];
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(playerParameter))
            {
                status = "球员页面缺少 player 参数，详见 plugin.log";
                PluginLog.Warn("PlayerNavigator: PlayerReport 未声明 player 参数。");
                return false;
            }

            var opened = manager.Open(panel, playerParameter, reference, null, string.Empty, RebindMethod.RebindIfOpen);
            if (opened is null)
            {
                status = "游戏未能打开球员页面，详见 plugin.log";
                PluginLog.Warn("PlayerNavigator: PanelManager.Open 未返回面板。");
                return false;
            }

            status = "已打开球员页面";
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Error("PlayerNavigator: 打开球员页面失败", ex);
            status = "跳转失败，详见 plugin.log";
            return false;
        }
    }

    private static PanelID? FindPlayerReport(PanelManager manager)
    {
        var panels = manager.Panels;
        if (panels is not null)
        {
            for (var i = 0; i < panels.Count; i++)
            {
                var panel = panels[i];
                if (panel is not null && string.Equals(panel.name, PlayerReportPanel, StringComparison.Ordinal))
                    return panel;
            }
        }

        var loaded = Resources.FindObjectsOfTypeAll<PanelID>();
        if (loaded is null)
            return null;
        for (var i = 0; i < loaded.Length; i++)
        {
            var panel = loaded[i];
            if (panel is not null && string.Equals(panel.name, PlayerReportPanel, StringComparison.Ordinal))
                return panel;
        }
        return null;
    }
}

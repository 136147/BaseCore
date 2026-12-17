// EntityCrud（partial）：「设置」下拉 + 批量删除（开关 / 首列多选 / 确认弹窗 / 调用 Dels 接口）
// 类型解析范围与 EntityCrud.State.cs 一致，显式重复 Components/_Imports.razor 的 using。
using BootstrapBlazor.Components;
using BaseCore.Admin.Extensions;
using BaseCore.Admin.Components;
using BaseCore.Admin.Components.Layout;
using BaseCore.Admin.Components.Shared;
using BaseCore.Admin.Components.Pages.Sys;
using BaseCore.Admin.Components.Pages.Plat;
using BaseCore.Admin.Components.Pages;
using Microsoft.AspNetCore.Components.Web.Virtualization;

namespace BaseCore.Admin.Components.Shared;

public partial class EntityCrud
{
    // ── 「设置」下拉：把列设置 / 批量删除 / 模板 / 导出 / 导入收进一个按钮 ──────────────

    private void ToggleSettingsMenu()
    {
        _settingsOpen = !_settingsOpen;
    }

    private void CloseSettingsMenu()
    {
        _settingsOpen = false;
    }

    private async Task OpenColumnPanelFromSettingsAsync()
    {
        _settingsOpen = false;
        await OpenColumnPanelAsync();
    }

    /// <summary>执行下拉里的动作前先把下拉收起来（模板/导出/导入、列设置都走这里）</summary>
    private async Task RunSettingsActionAsync(Func<Task> action)
    {
        _settingsOpen = false;
        await action();
    }

    // ── 批量删除开关 ─────────────────────────────────────────────────────────

    /// <summary>
    /// 从「设置」里点「批量删除」：首次点击开启——工具栏出现批量删除按钮、表格首列出现勾选框；
    /// 再点一次关闭并清空已勾选（避免关掉再开时残留历史勾选）。
    /// </summary>
    private void ToggleBatchMode()
    {
        _settingsOpen = false;
        _batchMode = !_batchMode;
        if (!_batchMode)
        {
            _batchSelection.Clear();
        }
    }

    private bool IsBatchSelected(string? rowKey)
        => !string.IsNullOrWhiteSpace(rowKey) && _batchSelection.Contains(rowKey!);

    private void SetBatchSelected(string? rowKey, bool on)
    {
        if (string.IsNullOrWhiteSpace(rowKey))
        {
            return;
        }

        if (on)
        {
            _batchSelection.Add(rowKey!);
        }
        else
        {
            _batchSelection.Remove(rowKey!);
        }
    }

    /// <summary>当前页里允许批量删除的行（按行规则过滤 + 有主键的）</summary>
    private IEnumerable<Dictionary<string, JsonElement>> BatchSelectableRows()
        => _rows.Where(IsRowDeletable).Where(row => !string.IsNullOrWhiteSpace(IdOf(row)));

    private bool AnyBatchSelectable() => BatchSelectableRows().Any();

    private bool AllBatchSelected()
    {
        var keys = BatchSelectableRows().Select(IdOf).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        return keys.Count > 0 && keys.All(k => _batchSelection.Contains(k!));
    }

    private void OnBatchToggleAll(ChangeEventArgs e)
    {
        var on = e.Value is bool b && b;
        foreach (var row in BatchSelectableRows())
        {
            SetBatchSelected(IdOf(row), on);
        }
    }

    /// <summary>
    /// 列表换了一批（查询/翻页/删除/还原缓存）后，把已勾选的主键裁剪到当前页还存在的行上：
    /// 否则「第 1 页勾了几条 → 翻到第 2 页 → 点批量删除」会把看不见的那几条一起删掉。
    /// </summary>
    private void PruneBatchSelection()
    {
        if (_batchSelection.Count == 0)
        {
            return;
        }

        var current = _rows
            .Select(IdOf)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _batchSelection.IntersectWith(current);
    }

    /// <summary>
    /// 批量删除已勾选的记录：先弹框架确认框（与单条删除同一套 UiConfirmHost），
    /// 确认后把主键集合提交给同一个删除接口（<c>ids</c> 集合体，见 <see cref="DeleteMode"/>）。
    /// </summary>
    private async Task BatchDeleteAsync()
    {
        // 与单条删除同一道防重入：一个请求没走完，第二次点击直接忽略
        if (_deleting)
        {
            return;
        }

        var rowsToDelete = BatchSelectableRows().Where(row => IsBatchSelected(IdOf(row))).ToList();
        if (rowsToDelete.Count == 0)
        {
            _batchSelection.Clear();
            StateHasChanged();
            return;
        }

        _deleting = true;
        try
        {
            var accepted = await Confirm.AskAsync(new UiConfirmRequest
            {
                Title = "批量删除确认",
                Message = $"确定删除选中的 {rowsToDelete.Count} 条记录吗？删除后无法恢复。",
                ConfirmText = "删除",
                Danger = true
            });
            if (!accepted)
            {
                return;
            }

            var ids = new List<object>();
            foreach (var row in rowsToDelete)
            {
                var id = IdOf(row);
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                ids.Add(decimal.TryParse(id, out var idNumber) ? idNumber : id!);
            }

            if (ids.Count == 0)
            {
                return;
            }

            var result = await Api.PostAsync<bool>($"/api/{Controller}/{DeleteAction}",
                new Dictionary<string, object?> { ["ids"] = ids });
            if (result.Succeeded)
            {
                Toast.Success($"已删除 {ids.Count} 条记录。");
                ClearDictCacheIfDictionaryPage();
            }
            else
            {
                // 失败原因由 UiApiClient 统一弹「接口报错」对话框（固定宽度、带消息ID），这里不再弹气泡
            }

            // 当前页被删空时退一页（批量可能一次删掉整页）：与单条删除「删掉末行退一页」同一口径
            if (result.Succeeded && rowsToDelete.Count >= _rows.Count && _pageIndex > 1)
            {
                _pageIndex--;
            }

            // 删掉的行里包含当前选中行：选中一起作废，交给刷新后的「接选中」逻辑重新落点
            if (_selectedRowKey is not null
                && rowsToDelete.Any(row => string.Equals(IdOf(row), _selectedRowKey, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedRowKey = null;
            }

            _batchSelection.Clear();

            await DelayRefreshAsync();
            await LoadAsync();
            if (result.Succeeded)
            {
                await AfterChanged.InvokeAsync();
            }
        }
        finally
        {
            _deleting = false;
        }
    }
}

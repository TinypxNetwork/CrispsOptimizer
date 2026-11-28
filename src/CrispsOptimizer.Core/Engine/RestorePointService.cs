using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Engine;

public sealed record RestorePointResult(bool Created, string Message);

/// <summary>
/// 创建系统还原点（可选的额外保险）。本程序自己的备份已能逐项还原，
/// 还原点用于连同其它软件造成的改动一起回滚的场景。
/// </summary>
public sealed class RestorePointService(IPowerShellHost powerShell)
{
    // Checkpoint-Computer 在“系统保护已关闭”时报错；在 24 小时内已有还原点时只给警告而不创建。
    // 两种情况都如实告诉用户，但都不阻止后续优化。
    private const string Script = """
        $warnings = @()
        Checkpoint-Computer -Description 'Crisps Optimizer' -RestorePointType 'MODIFY_SETTINGS' -WarningVariable warnings -WarningAction SilentlyContinue
        if ($warnings.Count -gt 0) { 'SKIPPED' } else { 'CREATED' }
        """;

    public async Task<RestorePointResult> CreateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var output = await powerShell.RunAsync(Script, null, cancellationToken).ConfigureAwait(false);
            return output.Contains("CREATED", StringComparison.Ordinal)
                ? new RestorePointResult(true, "已创建系统还原点。")
                : new RestorePointResult(false, "Windows 在 24 小时内已创建过还原点，本次未重复创建。");
        }
        catch (PowerShellException ex)
        {
            return new RestorePointResult(false, $"未能创建系统还原点：{ex.Message}");
        }
    }
}

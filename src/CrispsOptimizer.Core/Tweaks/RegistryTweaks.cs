using System.Text.Json.Serialization.Metadata;
using CrispsOptimizer.Core.Platform;

namespace CrispsOptimizer.Core.Tweaks;

/// <summary>一个注册表值的原始状态。</summary>
public sealed record RegistrySnapshot
{
    /// <summary>优化前该值是否存在。不存在时，还原操作是“删除”而不是“写回某个值”。</summary>
    public bool Existed { get; set; }

    public RegValue? Value { get; set; }

    public static RegistrySnapshot Capture(IRegistry registry, RegHive hive, string key, string name)
    {
        var value = registry.GetValue(hive, key, name);
        return new RegistrySnapshot { Existed = value is not null, Value = value };
    }

    public void Restore(IRegistry registry, RegHive hive, string key, string name)
    {
        if (Existed && Value is not null)
        {
            registry.SetValue(hive, key, name, Value);
        }
        else
        {
            registry.DeleteValue(hive, key, name);
        }
    }
}

/// <summary>
/// 把单个注册表值改为目标值的通用优化项（MMCSS、GlobalTimerResolutionRequests 等）。
/// </summary>
public sealed class RegistryValueTweak(
    TweakDescriptor descriptor,
    RegHive hive,
    string keyPath,
    string valueName,
    RegValue target) : Tweak<RegistrySnapshot>(descriptor)
{
    /// <summary>判断“当前值是否已经是优化状态”。默认要求与目标值完全相等。</summary>
    public Func<RegValue?, bool>? IsOptimized { get; init; }

    /// <summary>Windows 默认值；null 表示默认情况下该值不存在。</summary>
    public RegValue? WindowsDefault { get; init; }

    /// <summary>返回非 null 时表示本机不适用，并给出原因。</summary>
    public Func<SystemInfo, string?>? NotApplicableReason { get; init; }

    /// <summary>把当前值转成给人看的文字（可附带解释）。</summary>
    public Func<RegValue?, string>? Describe { get; init; }

    protected override JsonTypeInfo<RegistrySnapshot> SnapshotType => CoreJsonContext.Default.RegistrySnapshot;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        if (NotApplicableReason?.Invoke(services.System) is { } reason)
        {
            return Task.FromResult(TweakStatus.NotApplicable(reason));
        }

        var current = services.Registry.GetValue(hive, keyPath, valueName);
        var optimized = IsOptimized?.Invoke(current) ?? target.ValueEquals(current);
        var text = Describe?.Invoke(current) ?? current?.ToDisplayString() ?? "未设置（系统默认）";
        var details = new[] { new StatusDetail(valueName, text, optimized) };
        return Task.FromResult(new TweakStatus(
            optimized ? TweakState.Optimized : TweakState.NotOptimized,
            $"当前值：{text}",
            details));
    }

    protected override Task<RegistrySnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult(RegistrySnapshot.Capture(services.Registry, hive, keyPath, valueName));

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        services.Registry.SetValue(hive, keyPath, valueName, target);
        MarkReboot(scope);
        return Task.CompletedTask;
    }

    protected override Task RestoreCoreAsync(RegistrySnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        // 备份文件是外部输入：只接受与目标值同类型的数据，避免被篡改的备份写入任意类型的内容。
        if (snapshot is { Existed: true, Value: not null } && snapshot.Value.Kind != target.Kind)
        {
            throw new InvalidDataException($"“{Descriptor.Title}”的备份数据类型不符，已拒绝写入。");
        }

        snapshot.Restore(services.Registry, hive, keyPath, valueName);
        MarkReboot(scope);
        return Task.CompletedTask;
    }

    protected override Task<RegistrySnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult<RegistrySnapshot?>(new RegistrySnapshot { Existed = WindowsDefault is not null, Value = WindowsDefault });

    private void MarkReboot(OperationScope scope)
    {
        if (Descriptor.RequiresReboot)
        {
            scope.RequireReboot();
        }
    }
}

/// <summary>指针加速参数的原始值。</summary>
public sealed record MouseSnapshot
{
    public int Threshold1 { get; set; }

    public int Threshold2 { get; set; }

    public int Speed { get; set; }
}

/// <summary>
/// 关闭“提高指针精确度”（鼠标加速）。通过 SystemParametersInfo 立即生效并写回用户配置。
/// </summary>
public sealed class MouseAccelerationTweak(TweakDescriptor descriptor) : Tweak<MouseSnapshot>(descriptor)
{
    protected override JsonTypeInfo<MouseSnapshot> SnapshotType => CoreJsonContext.Default.MouseSnapshot;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        if (services.System.RunsAsDifferentUser)
        {
            return Task.FromResult(TweakStatus.NotApplicable("当前以另一个管理员账户提权运行，无法修改登录用户自己的指针设置。"));
        }

        var current = services.Mouse.Get();
        var optimized = !current.AccelerationEnabled;
        var text = optimized ? "已关闭" : "已开启（Windows 默认）";
        return Task.FromResult(new TweakStatus(
            optimized ? TweakState.Optimized : TweakState.NotOptimized,
            $"提高指针精确度：{text}",
            [new StatusDetail("提高指针精确度", text, optimized)]));
    }

    protected override Task<MouseSnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var current = services.Mouse.Get();
        return Task.FromResult(new MouseSnapshot
        {
            Threshold1 = current.Threshold1,
            Threshold2 = current.Threshold2,
            Speed = current.Speed,
        });
    }

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        services.Mouse.Set(MouseParameters.NoAcceleration);
        return Task.CompletedTask;
    }

    protected override Task RestoreCoreAsync(MouseSnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        services.Mouse.Set(new MouseParameters(
            Math.Clamp(snapshot.Threshold1, 0, 1000),
            Math.Clamp(snapshot.Threshold2, 0, 1000),
            Math.Clamp(snapshot.Speed, 0, 2)));
        return Task.CompletedTask;
    }

    protected override Task<MouseSnapshot?> GetDefaultSnapshotAsync(TweakServices services, CancellationToken cancellationToken)
    {
        var defaults = MouseParameters.WindowsDefault;
        return Task.FromResult<MouseSnapshot?>(new MouseSnapshot
        {
            Threshold1 = defaults.Threshold1,
            Threshold2 = defaults.Threshold2,
            Speed = defaults.Speed,
        });
    }
}

/// <summary>
/// Windows 11“窗口化游戏优化”开关（设置 → 系统 → 屏幕 → 显示卡 → 默认图形设置）。
/// 存放在一个形如 <c>VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;</c> 的字符串里，
/// 修改时必须保留其中的其它选项。
/// </summary>
public sealed class WindowedOptimizationTweak(TweakDescriptor descriptor) : Tweak<RegistrySnapshot>(descriptor)
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string ValueName = "DirectXUserGlobalSettings";
    public const string Token = "SwapEffectUpgradeEnable";

    protected override JsonTypeInfo<RegistrySnapshot> SnapshotType => CoreJsonContext.Default.RegistrySnapshot;

    public override Task<TweakStatus> GetStatusAsync(TweakServices services, CancellationToken cancellationToken)
    {
        if (services.System.Build < SystemInfo.Windows11_22H2Build)
        {
            return Task.FromResult(TweakStatus.NotApplicable("此开关从 Windows 11 22H2 开始提供。"));
        }

        if (services.System.RunsAsDifferentUser)
        {
            return Task.FromResult(TweakStatus.NotApplicable("当前以另一个管理员账户提权运行，无法修改登录用户自己的图形设置。"));
        }

        var raw = services.Registry.GetValue(RegHive.CurrentUser, KeyPath, ValueName)?.Text;
        var value = GetToken(raw, Token);
        var optimized = value == "1";
        var text = value switch
        {
            "1" => "已开启",
            "0" => "已关闭",
            _ => "未设置（系统默认）",
        };
        return Task.FromResult(new TweakStatus(
            optimized ? TweakState.Optimized : TweakState.NotOptimized,
            $"窗口化游戏优化：{text}",
            [new StatusDetail("窗口化游戏优化", text, optimized)]));
    }

    protected override Task<RegistrySnapshot> CaptureCoreAsync(TweakServices services, CancellationToken cancellationToken) =>
        Task.FromResult(RegistrySnapshot.Capture(services.Registry, RegHive.CurrentUser, KeyPath, ValueName));

    public override Task ApplyAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        WriteToken(services.Registry, "1");
        return Task.CompletedTask;
    }

    protected override Task RestoreCoreAsync(RegistrySnapshot snapshot, TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        if (snapshot is { Existed: true, Value: not null } && snapshot.Value.Kind != RegKind.String)
        {
            throw new InvalidDataException($"“{Descriptor.Title}”的备份数据类型不符，已拒绝写入。");
        }

        snapshot.Restore(services.Registry, RegHive.CurrentUser, KeyPath, ValueName);
        return Task.CompletedTask;
    }

    /// <summary>没有备份时的“关闭”：只把这一个开关置 0，其它图形选项原样保留。</summary>
    public override Task ResetToDefaultAsync(TweakServices services, OperationScope scope, CancellationToken cancellationToken)
    {
        WriteToken(services.Registry, "0");
        return Task.CompletedTask;
    }

    private static void WriteToken(IRegistry registry, string value)
    {
        var raw = registry.GetValue(RegHive.CurrentUser, KeyPath, ValueName)?.Text;
        registry.SetValue(RegHive.CurrentUser, KeyPath, ValueName, RegValue.Str(SetToken(raw, Token, value)));
    }

    internal static string? GetToken(string? settings, string name)
    {
        foreach (var (key, value) in Parse(settings))
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }
        }

        return null;
    }

    internal static string SetToken(string? settings, string name, string value)
    {
        var pairs = Parse(settings);
        var index = pairs.FindIndex(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            pairs[index] = (pairs[index].Key, value);
        }
        else
        {
            pairs.Add((name, value));
        }

        return string.Concat(pairs.Select(p => $"{p.Key}={p.Value};"));
    }

    private static List<(string Key, string Value)> Parse(string? settings)
    {
        var pairs = new List<(string Key, string Value)>();
        if (string.IsNullOrWhiteSpace(settings))
        {
            return pairs;
        }

        foreach (var part in settings.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var separator = part.IndexOf('=');
            if (separator > 0)
            {
                pairs.Add((part[..separator].Trim(), part[(separator + 1)..].Trim()));
            }
        }

        return pairs;
    }
}

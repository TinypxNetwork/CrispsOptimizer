namespace CrispsOptimizer.Core.Platform;

/// <summary>系统时钟中断分辨率（毫秒）。</summary>
public readonly record struct TimerResolutionInfo(double CoarsestMs, double FinestMs, double CurrentMs);

public static class TimerResolution
{
    /// <summary>读取系统当前的时钟分辨率。失败时返回 null。</summary>
    public static TimerResolutionInfo? Query()
    {
        try
        {
            if (NativeMethods.NtQueryTimerResolution(out var coarsest, out var finest, out var current) != 0)
            {
                return null;
            }

            return new TimerResolutionInfo(coarsest / 10_000.0, finest / 10_000.0, current / 10_000.0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }
}

/// <summary>
/// 在本进程存活期间请求系统最高时钟分辨率（通常 0.5 ms）。
/// <para>
/// Windows 11 对被遮挡/最小化窗口的进程会忽略其时钟分辨率请求；玩家进入全屏游戏后本程序
/// 恰好处于这种状态，所以同时声明 <c>PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 关</c>，
/// 让请求始终被系统采纳。配合 <c>GlobalTimerResolutionRequests=1</c>，该分辨率对 javaw.exe 同样生效。
/// </para>
/// </summary>
public sealed class TimerResolutionHolder : IDisposable
{
    private readonly object _gate = new();
    private uint _requested;

    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _requested != 0;
            }
        }
    }

    /// <returns>是否成功持有。</returns>
    public bool Acquire()
    {
        lock (_gate)
        {
            if (_requested != 0)
            {
                return true;
            }

            try
            {
                if (NativeMethods.NtQueryTimerResolution(out _, out var finest, out _) != 0 || finest == 0)
                {
                    return false;
                }

                OptOutOfTimerThrottling();
                if (NativeMethods.NtSetTimerResolution(finest, true, out _) != 0)
                {
                    return false;
                }

                _requested = finest;
                return true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (_requested == 0)
            {
                return;
            }

            try
            {
                NativeMethods.NtSetTimerResolution(_requested, false, out _);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // 进程退出时系统也会自动撤销请求。
            }

            _requested = 0;
        }
    }

    public void Dispose() => Release();

    private static unsafe void OptOutOfTimerThrottling()
    {
        try
        {
            // ControlMask 置位、StateMask 清零 = “始终采纳本进程的时钟分辨率请求”。
            var state = new NativeMethods.PROCESS_POWER_THROTTLING_STATE
            {
                Version = NativeMethods.PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = NativeMethods.PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION,
                StateMask = 0,
            };
            NativeMethods.SetProcessInformation(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.ProcessPowerThrottling,
                &state,
                (uint)sizeof(NativeMethods.PROCESS_POWER_THROTTLING_STATE));
        }
        catch (EntryPointNotFoundException)
        {
            // 旧版 Windows 10 没有这个限制，也不需要此声明。
        }
    }
}

using System;
using System.Runtime.InteropServices;

namespace FocusPet.Presentation;

/// <summary>
/// Desktop OS uptime clock including sleep, no additional native binaries or dependencies.
/// Loss of a live process still falls back to Core's persisted UTC deadline.
/// Godot mobile platforms use the fallback lifecycle reconciliation until explicitly supported.
/// </summary>
internal static class DesktopClock
{
    internal record Choice(TimeProvider Provider, bool IncludesSleep, string Source);

    internal static Choice Create()
    {
        try
        {
            if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid() && Environment.Is64BitProcess)
                return Select(LinuxMilliseconds, "Linux CLOCK_BOOTTIME");
            if (OperatingSystem.IsWindows())
                return Select(() => checked((long)GetTickCount64()), "Windows GetTickCount64");
            if (OperatingSystem.IsMacOS())
            {
                if (MachTimebaseInfo(out var scale) != 0 || scale.Denominator == 0)
                    return Fallback();
                // Use UInt128 for the exact tick -> milliseconds conversion without integer overflow.
                return Select(() => checked((long)((UInt128)MachContinuousTime() * scale.Numerator /
                    scale.Denominator / 1_000_000)), "macOS mach_continuous_time");
            }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (InvalidOperationException) { }
        return Fallback();
    }

    private static Choice Select(Func<long> getMilliseconds, string source)
    {
        _ = getMilliseconds(); // Validate the OS entry point before choosing the clock.
        return new Choice(new BootTimeProvider(getMilliseconds), true, source);
    }

    private static Choice Fallback() => new(TimeProvider.System, false, "System monotonic + UTC lifecycle fallback");
    private sealed class BootTimeProvider(Func<long> getMilliseconds) : TimeProvider
    {
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => getMilliseconds();
    }

    // Linux 64-bit ABI: struct timespec contains two 64-bit signed longs.
    [StructLayout(LayoutKind.Sequential)] private struct Timespec { public long Seconds, Nanoseconds; }
    [DllImport("libc", EntryPoint="clock_gettime", SetLastError=true)]
    private static extern int ClockGetTime(int clockId, out Timespec time);
    private static long LinuxMilliseconds()
    {
        const int ClockBoottime = 7;
        if (ClockGetTime(ClockBoottime, out var time) != 0)
            throw new InvalidOperationException($"CLOCK_BOOTTIME failed: {Marshal.GetLastPInvokeError()}");
        return checked(time.Seconds * 1000 + time.Nanoseconds / 1_000_000);
    }

    [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();

    [StructLayout(LayoutKind.Sequential)] private struct MachTimebase { public uint Numerator, Denominator; }
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint="mach_timebase_info")]
    private static extern int MachTimebaseInfo(out MachTimebase info);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint="mach_continuous_time")]
    private static extern ulong MachContinuousTime();
}

using System;
using System.Runtime.InteropServices;
using Godot;

namespace FocusPet.Presentation;

/// <summary>
/// Platform uptime clock including sleep, no additional native binaries or dependencies.
/// Android additionally attempts to identify the boot for process-restart recovery.
/// UTC remains the bounded fallback after reboot or when the boot identity is unavailable.
/// </summary>
internal static class DesktopClock
{
    internal record Choice(TimeProvider Provider, bool IncludesSleep, string Source, string? BootIdentity = null);

    internal static Choice Create()
    {
        try
        {
            if (Godot.OS.GetName() == "Android")
                return Android();
            if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid() && System.Environment.Is64BitProcess)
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

    private static Choice Android()
    {
        // Godot 4.8's built-in JNI wrapper; no custom Java plug-in is required for the clock.
        var clock = JavaClassWrapper.Wrap("android.os.SystemClock");
        if (clock is null) return Fallback();
        long ReadClock()
        {
            var result = clock.Call("elapsedRealtime");
            if (JavaClassWrapper.GetException() is not null || result.VariantType != Variant.Type.Int)
                throw new InvalidOperationException("Android elapsedRealtime unavailable.");
            return result.AsInt64();
        }
        var choice = Select(ReadClock, "Android SystemClock.elapsedRealtime");
        try
        {
            // BOOT_COUNT is public on Android API 24+. A missing/denied result
            // must not prevent the timer from functioning.
            var runtime = Engine.GetSingleton("AndroidRuntime");
            var context = runtime?.Call("getApplicationContext").AsGodotObject();
            var resolver = context?.Call("getContentResolver").AsGodotObject();
            var global = JavaClassWrapper.Wrap("android.provider.Settings$Global");
            if (resolver is null || global is null) return choice;
            var result = global.Call("getInt", resolver, "boot_count", -1);
            if (JavaClassWrapper.GetException() is null && result.VariantType == Variant.Type.Int && result.AsInt32() >= 0)
                return choice with { BootIdentity = $"android:{result.AsInt32()}" };
        }
        catch (Exception e)
        {
            GD.PushWarning($"Android boot identity unavailable: {e.GetType().Name}");
        }
        return choice;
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

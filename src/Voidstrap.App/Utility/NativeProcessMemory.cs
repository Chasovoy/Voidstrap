using System;
using System.Runtime.InteropServices;

namespace Voidstrap.Utility;

/// <summary>
/// Thin Windows-only adapter for Roblox process memory, priority, and affinity APIs implemented in Rust.
/// A null status means the native library/export is unavailable and the caller
/// should use the existing managed Win32 fallback. A zero status means success;
/// any other value is a Win32 error code.
/// </summary>
internal static partial class NativeProcessMemory
{
    private const uint SupportedAbiVersion = 1;

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_version")]
    private static partial uint GetVersion();

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_set_memory_priority")]
    private static partial uint SetMemoryPriorityNative(nint processHandle, uint memoryPriority);

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_trim_working_set")]
    private static partial uint TrimWorkingSetNative(nint processHandle);

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_set_priority_class")]
    private static partial uint SetPriorityClassNative(nint processHandle, uint priorityClass);

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_get_affinity_mask")]
    private static partial uint GetAffinityMaskNative(
        nint processHandle,
        out ulong processAffinityMask,
        out ulong systemAffinityMask
    );

    [LibraryImport("voidprocess", EntryPoint = "voidprocess_set_affinity_mask")]
    private static partial uint SetAffinityMaskNative(nint processHandle, ulong processAffinityMask);


    [LibraryImport("voidprocess", EntryPoint = "voidprocess_configure_working_set")]
    private static partial uint ConfigureWorkingSetNative(
        uint processId,
        uint mode,
        ulong limitBytes,
        ulong minimumFloorBytes,
        out uint stage,
        out uint disposition
    );


    internal static int? ConfigureWorkingSet(
        uint processId,
        uint mode,
        ulong limitBytes,
        ulong minimumFloorBytes,
        out uint stage,
        out uint disposition
    )
    {
        stage = 0;
        disposition = 0;
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)ConfigureWorkingSetNative(
                processId,
                mode,
                limitBytes,
                minimumFloorBytes,
                out stage,
                out disposition
            ));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            stage = 0;
            disposition = 0;
            return null;
        }
    }

    internal static int? SetMemoryPriority(nint processHandle, uint memoryPriority)
    {
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)SetMemoryPriorityNative(processHandle, memoryPriority));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            return null;
        }
    }

    internal static int? TrimWorkingSet(nint processHandle)
    {
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)TrimWorkingSetNative(processHandle));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            return null;
        }
    }


    internal static int? SetPriorityClass(nint processHandle, uint priorityClass)
    {
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)SetPriorityClassNative(processHandle, priorityClass));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            return null;
        }
    }

    internal static int? GetProcessAffinityMask(
        nint processHandle,
        out ulong processAffinityMask,
        out ulong systemAffinityMask
    )
    {
        processAffinityMask = 0;
        systemAffinityMask = 0;
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)GetAffinityMaskNative(
                processHandle,
                out processAffinityMask,
                out systemAffinityMask
            ));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            processAffinityMask = 0;
            systemAffinityMask = 0;
            return null;
        }
    }

    internal static int? SetProcessAffinityMask(nint processHandle, ulong processAffinityMask)
    {
        if (!IsAvailable())
            return null;

        try
        {
            return unchecked((int)SetAffinityMaskNative(processHandle, processAffinityMask));
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            return null;
        }
    }

    private static bool IsAvailable()
    {
        if (!Platform.IsWindows)
            return false;

        try
        {
            return GetVersion() == SupportedAbiVersion;
        }
        catch (Exception exception) when (IsNativeUnavailable(exception))
        {
            return false;
        }
    }

    private static bool IsNativeUnavailable(Exception exception) =>
        exception is DllNotFoundException
            or EntryPointNotFoundException
            or BadImageFormatException
            or MarshalDirectiveException;
}

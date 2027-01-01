using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Voidstrap.Advisor;

/// <summary>
/// Transitional adapter for the Rust-owned built-in preset catalog.
/// The managed catalog remains a compatibility fallback until every target
/// packages and validates the native library.
/// </summary>
internal static partial class NativeControlPresets
{
    private const string Library = "voidcontrol";
    private const int StateUnknown = 0;
    private const int StateReady = 1;
    private const int StateMissing = 2;
    private const int StatusOk = 0;
    private const int MaximumIdentifierBytes = 128;
    private const int MaximumJsonBytes = 16 * 1024;

    private static int _state;

    [LibraryImport(Library, EntryPoint = "voidcontrol_version")]
    private static partial uint Version();

    [LibraryImport(Library, EntryPoint = "voidcontrol_get_preset")]
    private static unsafe partial int GetPreset(
        byte* id,
        nuint idLength,
        out IntPtr output,
        out nuint outputLength
    );

    [LibraryImport(Library, EntryPoint = "voidcontrol_free")]
    private static partial void Free(IntPtr buffer, nuint length);

    internal static bool IsAvailable
    {
        get
        {
            int state = Volatile.Read(ref _state);
            if (state != StateUnknown)
                return state == StateReady;

            int resolved;
            try
            {
                resolved = Version() == 1 ? StateReady : StateMissing;
            }
            catch (Exception ex) when (
                ex is DllNotFoundException
                or EntryPointNotFoundException
                or BadImageFormatException
            )
            {
                resolved = StateMissing;
            }

            Interlocked.CompareExchange(ref _state, resolved, StateUnknown);
            return Volatile.Read(ref _state) == StateReady;
        }
    }

    public static unsafe bool TryGetPreset(
        string id,
        out IReadOnlyDictionary<string, string> values
    )
    {
        values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(id) || !IsAvailable)
            return false;

        byte[] identifier = Encoding.UTF8.GetBytes(id);
        if (identifier.Length is 0 or > MaximumIdentifierBytes)
            return false;

        IntPtr output = IntPtr.Zero;
        nuint outputLength = 0;
        try
        {
            int status;
            fixed (byte* idPointer = identifier)
            {
                status = GetPreset(
                    idPointer,
                    (nuint)identifier.Length,
                    out output,
                    out outputLength
                );
            }

            if (
                status != StatusOk
                || output == IntPtr.Zero
                || outputLength == 0
                || outputLength > (nuint)MaximumJsonBytes
            )
            {
                return false;
            }

            byte[] json = new byte[(int)outputLength];
            Marshal.Copy(output, json, 0, json.Length);
            Dictionary<string, string>? decoded =
                JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (decoded == null || decoded.Count is 0 or > 32)
                return false;

            foreach (KeyValuePair<string, string> pair in decoded)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null)
                    return false;
            }

            values = new Dictionary<string, string>(decoded, StringComparer.Ordinal);
            return true;
        }
        catch (Exception ex) when (
            ex is DllNotFoundException
            or EntryPointNotFoundException
            or BadImageFormatException
            or JsonException
            or MarshalDirectiveException
        )
        {
            Volatile.Write(ref _state, StateMissing);
            return false;
        }
        finally
        {
            if (output != IntPtr.Zero)
                Free(output, outputLength);
        }
    }
}

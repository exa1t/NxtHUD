using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using NxtHUD.Core.Stats;

namespace NxtHUD.Services;

/// <summary>Lists all processes with their processor time and memory, and finds out what they are called.</summary>
/// <remarks>
/// One call to Windows (the one Task Manager makes) returns all of them, including those of other
/// users and of administrators, without opening a single one. That takes a few milliseconds and no
/// special rights. Not thread-safe.
/// </remarks>
internal sealed class ProcessReader : IDisposable
{
    private const int SystemProcessInformation = 5;
    private const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

    // SYSTEM_PROCESS_INFORMATION on 64-bit Windows, the only kind the app runs on.
    private const int PrivateMemoryOffset = 8;
    private const int StartedOffset = 32;
    private const int UserTimeOffset = 40;
    private const int KernelTimeOffset = 48;
    private const int NameLengthOffset = 56;
    private const int NameOffset = 64;
    private const int IdOffset = 80;

    private IntPtr _buffer;
    private int _size;

    /// <summary>The names already read, so that hundreds of texts are not copied at every reading.</summary>
    private Dictionary<(int, long), string> _names = [];

    /// <summary>All processes, or none when Windows does not say.</summary>
    public IReadOnlyList<ProcessSample> Read()
    {
        if (!Fill())
        {
            return [];
        }

        var found = new List<ProcessSample>(400);
        var names = new Dictionary<(int, long), string>(400);
        var entry = _buffer;
        while (true)
        {
            var id = (int)Marshal.ReadInt64(entry, IdOffset);
            var started = Marshal.ReadInt64(entry, StartedOffset);
            if (!_names.TryGetValue((id, started), out var name))
            {
                var text = Marshal.ReadIntPtr(entry, NameOffset);
                name = text == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(text, (ushort)Marshal.ReadInt16(entry, NameLengthOffset) / 2);
            }

            names[(id, started)] = name;
            found.Add(new ProcessSample(
                id,
                started,
                name,
                TimeSpan.FromTicks(Marshal.ReadInt64(entry, UserTimeOffset) + Marshal.ReadInt64(entry, KernelTimeOffset)),
                Marshal.ReadInt64(entry, PrivateMemoryOffset)));

            var next = Marshal.ReadInt32(entry);
            if (next == 0)
            {
                break;
            }

            entry += next;
        }

        _names = names;
        return found;
    }

    /// <summary>The name in the program's file, such as "Google Chrome", or the file's own name; and where it is.</summary>
    public static (string Name, string? Path) Describe(ProcessSample process)
    {
        // Windows keeps the paths of its own core processes to itself, but they are where they always are.
        var path = GetPath((uint)process.Id) ?? FindInSystemFolder(process.Image);
        var name = path is null ? null : GetFileDescription(path);
        return (string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(process.Image) : name, path);
    }

    private static string? FindInSystemFolder(string image)
    {
        if (image.Length == 0 || Path.GetFileName(image) != image || !image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = Path.Combine(Environment.SystemDirectory, image);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The path of a process's program, or null when Windows does not say.</summary>
    public static string? GetPath(uint processId)
    {
        // The limited right is granted for elevated apps too, unlike what Process.MainModule needs.
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            var length = buffer.Capacity;
            return QueryFullProcessImageName(process, 0, buffer, ref length) ? buffer.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>What a program calls itself, or its file name.</summary>
    public static string GetFileDescription(string path)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description))
            {
                return description;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Fall back to the file name.
        }

        return Path.GetFileNameWithoutExtension(path);
    }

    public void Dispose()
    {
        Marshal.FreeHGlobal(_buffer);
        _buffer = IntPtr.Zero;
        _size = 0;
    }

    private bool Fill()
    {
        for (var tries = 0; tries < 5; tries++)
        {
            var status = NtQuerySystemInformation(SystemProcessInformation, _buffer, _size, out var needed);
            if (status == 0)
            {
                return _size > 0;
            }

            if (status != StatusInfoLengthMismatch)
            {
                return false;
            }

            // Some room to spare: processes keep starting.
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _size = 0;
            var size = needed + (64 * 1024);
            _buffer = Marshal.AllocHGlobal(size);
            _size = size;
        }

        return false;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, IntPtr buffer, int size, out int needed);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}

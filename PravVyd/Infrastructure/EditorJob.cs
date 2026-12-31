using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PravVyd.Infrastructure;

/// <summary>Закрытие последнего дескриптора останавливает наш процесс модели даже при аварийном выходе.</summary>
internal sealed class EditorJob : IDisposable
{
    private readonly SafeFileHandle _job;
    private readonly SafeProcessHandle _process;

    private EditorJob(SafeFileHandle job, SafeProcessHandle process) => (_job, _process) = (job, process);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public uint Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, Columns, Rows, FillAttribute, Flags;
        public ushort ShowWindow, ReservedLength;
        public nint ReservedBuffer, StandardInput, StandardOutput, StandardError, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public Limits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObject(nint attributes, nint name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, int size);
    [DllImport("kernel32.dll")]
    private static extern bool InitializeProcThreadAttributeList(nint list, uint count, uint flags, ref nuint size);
    [DllImport("kernel32.dll")]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nuint attribute, nint value,
        nuint size, nint previous, nint resultSize);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessW(string exe, StringBuilder commandLine, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint flags, byte[] environment, string directory,
        ref StartupInfoEx startup, out ProcessInfo created);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint ms);

    private static SafeFileHandle Create()
    {
        const uint killOnJobClose = 0x2000;
        const int extendedLimitInformation = 9;
        var job = CreateJobObject(0, 0);
        var limits = new ExtendedLimits { Basic = new Limits { Flags = killOnJobClose } };
        if (!job.IsInvalid && SetInformationJobObject(job, extendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>()))
            return job;
        job.Dispose();
        throw new InvalidOperationException("Model lifetime control unavailable.");
    }

    // PROC_THREAD_ATTRIBUTE_JOB_LIST назначает Job при создании, до исполнения первой команды.
    // Даже между запуском и возвратом из CreateProcessW процесс не останется без владельца.
    public static EditorJob Start(string exe, string directory, string[] arguments, IDictionary<string, string?> env)
    {
        const uint extendedStartup = 0x80000, noWindow = 0x08000000, unicode = 0x400, belowNormal = 0x4000;
        const nuint jobList = 0x2000D;
        var command = new StringBuilder();
        // Аргументы закрытого набора. Текст, ключ доступа и переменные среды в командную строку не входят.
        foreach (string arg in arguments.Prepend(exe))
        {
            if (arg.Contains('"') || arg.Contains('\0') || arg.EndsWith('\\')) throw new ArgumentException("Invalid option");
            if (command.Length != 0) command.Append(' ');
            command.Append('"').Append(arg).Append('"');
        }
        nuint bytes = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref bytes);
        if (bytes == 0 || bytes > 65536) throw new InvalidOperationException("Invalid startup size");
        var job = Create();
        nint storage = 0;
        bool initialized = false;
        try
        {
            storage = Marshal.AllocHGlobal((int)bytes + IntPtr.Size);
            nint attributes = storage + IntPtr.Size;
            Marshal.WriteIntPtr(storage, job.DangerousGetHandle());
            initialized = InitializeProcThreadAttributeList(attributes, 1, 0, ref bytes);
            if (!initialized || !UpdateProcThreadAttribute(attributes, 0, jobList, storage, (nuint)IntPtr.Size, 0, 0))
                throw new InvalidOperationException("Cannot limit child process lifetime.");
            var startup = new StartupInfoEx { Size = (uint)Marshal.SizeOf<StartupInfoEx>(), Attributes = attributes };
            var values = env.Where(x => x.Value != null).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase);
            var block = Encoding.Unicode.GetBytes(string.Join('\0', values.Select(x => x.Key + "=" + x.Value)) + "\0\0");
            try
            {
                if (!CreateProcessW(exe, command, 0, 0, false, extendedStartup | noWindow | unicode | belowNormal,
                        block, directory, ref startup, out var created))
                    throw new InvalidOperationException("Cannot start local editor.");
                using var thread = new SafeWaitHandle(created.Thread, true);
                return new EditorJob(job, new SafeProcessHandle(created.Process, true));
            }
            finally { CryptographicOperations.ZeroMemory(block); }
        }
        catch
        {
            job.Dispose();
            throw;
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(storage + IntPtr.Size);
            Marshal.FreeHGlobal(storage);
        }
    }

    public bool HasExited => WaitForSingleObject(_process, 0) != 258; // WAIT_TIMEOUT

    public void Dispose()
    {
        _job.Dispose();
        if (!_process.IsClosed) WaitForSingleObject(_process, 2200);
        _process.Dispose();
    }
}

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// .NET Framework 4 has no Process.Kill(entireProcessTree). Own only this invocation's processes.
internal static class KggProcess
{
	private const int PollMilliseconds = 200;

	public static int Run(ProcessStartInfo info, Action checkProgress)
	{
		if (Environment.OSVersion.Platform == PlatformID.Win32NT)
			return RunWindows(info, checkProgress);

		// Mono on Linux: give the helper a private session before executing it.
		const string setsid = "/usr/bin/setsid";
		bool separateGroup = File.Exists(setsid);
		if (separateGroup)
		{
			info.Arguments = "\"" + info.FileName + "\" " + info.Arguments;
			info.FileName = setsid;
		}
		using (Process process = Process.Start(info))
		{
			try
			{
				while (!process.WaitForExit(PollMilliseconds)) checkProgress();
				return process.ExitCode;
			}
			finally
			{
				if (!process.HasExited)
				{
					int pid = process.Id;
					if (!separateGroup || pid <= 1 || getpgid(pid) != pid || kill(-pid, 9) != 0)
					{
						try { process.Kill(); }
						catch (InvalidOperationException) when (process.HasExited) { }
					}
					if (!process.WaitForExit(5000)) throw new IOException("未能结束 KGG 辅助程序");
				}
			}
		}
	}

	private static int RunWindows(ProcessStartInfo info, Action checkProgress)
	{
		const uint CreateSuspended = 0x4, UnicodeEnvironment = 0x400, CreateNoWindow = 0x08000000;
		const uint KillOnJobClose = 0x2000, WaitTimeout = 258;
		const int ExtendedLimitInformation = 9;
		var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)) };
		if (!info.CreateNoWindow)
		{
			// Keep the native helper's diagnostics visible when --batch is run from a console.
			startup.Input = GetStdHandle(-10);
			startup.Output = GetStdHandle(-11);
			startup.Error = GetStdHandle(-12);
			if (IsValid(startup.Input) && IsValid(startup.Output) && IsValid(startup.Error))
				startup.Flags = 0x100; // STARTF_USESTDHANDLES
		}
		var command = new StringBuilder("\"" + info.FileName + "\" " + info.Arguments);
		var variables = info.EnvironmentVariables.Keys.Cast<string>().OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
			.Select(key => key + "=" + info.EnvironmentVariables[key]);
		byte[] environment = Encoding.Unicode.GetBytes(string.Join("\0", variables) + "\0\0");
		uint flags = CreateSuspended | UnicodeEnvironment | (info.CreateNoWindow ? CreateNoWindow : 0);
		IntPtr job = CreateJobObject(IntPtr.Zero, null);
		if (job == IntPtr.Zero) throw new Win32Exception();
		var child = new ProcessInformation();
		bool assigned = false;
		try
		{
			var limits = new ExtendedLimits { LimitFlags = KillOnJobClose };
			if (!SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf(limits)))
				throw new Win32Exception();

			// Assign while suspended so even a worker spawned at startup belongs to this job.
			if (!CreateProcess(info.FileName, command, IntPtr.Zero, IntPtr.Zero, startup.Flags != 0, flags,
				environment, info.WorkingDirectory, ref startup, out child)) throw new Win32Exception();
			assigned = AssignProcessToJobObject(job, child.Process);
			if (!assigned || ResumeThread(child.Thread) == uint.MaxValue) throw new Win32Exception();

			uint result;
			while ((result = WaitForSingleObject(child.Process, PollMilliseconds)) == WaitTimeout) checkProgress();
			if (result != 0 || !GetExitCodeProcess(child.Process, out int code)) throw new Win32Exception();
			return code;
		}
		finally
		{
			if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread);
			if (!assigned && child.Process != IntPtr.Zero) TerminateProcess(child.Process, 1);
			CloseHandle(job);
			if (child.Process != IntPtr.Zero)
			{
				uint result = WaitForSingleObject(child.Process, 5000);
				CloseHandle(child.Process);
				if (result != 0) throw new IOException("未能结束 KGG 辅助程序");
			}
		}
	}

	private static bool IsValid(IntPtr handle) => handle != IntPtr.Zero && handle != new IntPtr(-1);

	[DllImport("kernel32.dll")]
	private static extern IntPtr GetStdHandle(int which);

	[StructLayout(LayoutKind.Sequential)]
	private struct StartupInfo
	{
		public int Size;
		public IntPtr Reserved, Desktop, Title;
		public uint X, Y, Width, Height, Columns, Rows, Attributes, Flags;
		public ushort ShowWindow, ReservedSize;
		public IntPtr ReservedBytes, Input, Output, Error;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct ProcessInformation
	{
		public IntPtr Process, Thread;
		public uint ProcessId, ThreadId;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct ExtendedLimits
	{
		public long ProcessTime, JobTime;
		public uint LimitFlags;
		public UIntPtr MinimumWorkingSet, MaximumWorkingSet;
		public uint ActiveProcessLimit;
		public UIntPtr Affinity;
		public uint PriorityClass, SchedulingClass;
		public ulong Reads, Writes, Other, BytesRead, BytesWritten, OtherBytes;
		public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimits limits, int length);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes,
		IntPtr threadAttributes, bool inheritHandles, uint flags, byte[] environment, string directory,
		ref StartupInfo startup, out ProcessInformation process);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern uint ResumeThread(IntPtr thread);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern uint WaitForSingleObject(IntPtr handle, int milliseconds);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetExitCodeProcess(IntPtr process, out int code);

	[DllImport("kernel32.dll")]
	private static extern bool TerminateProcess(IntPtr process, uint code);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(IntPtr handle);

	[DllImport("libc")]
	private static extern int getpgid(int pid);

	[DllImport("libc")]
	private static extern int kill(int pid, int signal);
}

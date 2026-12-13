using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

internal sealed partial class BatchConverter
{
	private static readonly string[] KggAudioExtensions = { ".flac", ".ogg", ".mp3", ".wav", ".m4a" };
	private const string KggOutputSuffix = "_kgg-dec";
	private static readonly TimeSpan KggIdleTimeout = TimeSpan.FromMinutes(2);

	private static IEnumerable<List<string>> GroupKggInputs(IEnumerable<string> inputs)
	{
		var byStem = inputs.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase).ToList();
		var stems = new HashSet<string>(byStem.Select(group => group.Key), StringComparer.OrdinalIgnoreCase);
		var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var group in byStem)
		{
			if (group.Count() > 1) ambiguous.Add(group.Key);
			string suffixed = group.Key + KggOutputSuffix;
			if (stems.Contains(suffixed))
			{
				ambiguous.Add(group.Key);
				ambiguous.Add(suffixed);
			}
		}

		// A suffixed result can also be an unsuffixed result for another input. Isolate those inputs.
		var regular = new List<string>();
		foreach (var group in byStem)
		{
			if (ambiguous.Contains(group.Key))
			{
				foreach (string input in group) yield return new List<string> { input };
			}
			else
			{
				regular.AddRange(group);
			}
		}
		if (regular.Count > 0) yield return regular;
	}

	private void ConvertKgg(List<string> inputs, CancellationToken cancellation)
	{
		log("  解密 KGG  (" + inputs.Count + " 个)");
		string infra = Path.Combine(programDirectory, InfraDll.FileName);
		string problem = InfraDll.Check(infra);
		string helper = FindExternalHelper();
		// Replacement helpers may have their own dependencies.
		if (helper == null && problem != null)
		{
			foreach (string input in inputs)
			{
				cancellation.ThrowIfCancellationRequested();
				Complete(input, null, problem);
			}
			return;
		}

		// A separate batch directory keeps prior outputs and concurrent runs out of the result count.
		string stagingDirectory = Path.Combine(Path.GetTempPath(), "KGMDecrypt-" + Guid.NewGuid().ToString("N"));
		var stagedInputs = new List<string>();
		try
		{
			Directory.CreateDirectory(stagingDirectory);
			foreach (string input in inputs)
			{
				cancellation.ThrowIfCancellationRequested();
				string stagedInput = Path.Combine(stagingDirectory, Path.GetFileName(input));
				try
				{
					CopyToStaging(input, stagedInput, cancellation);
					stagedInputs.Add(input);
				}
				catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception ex)
				{
					Complete(input, null, ex.Message);
				}
			}
			if (stagedInputs.Count == 0)
			{
				return;
			}

			if (File.Exists(infra))
			{
				CopyToStaging(infra, Path.Combine(stagingDirectory, InfraDll.FileName), cancellation);
			}
			helper ??= ExtractKggHelper(stagingDirectory);
			var startInfo = new ProcessStartInfo(helper, "\"" + stagingDirectory + "\"")
			{
				UseShellExecute = false,
				CreateNoWindow = quiet,
				WorkingDirectory = stagingDirectory
			};
			// Keep the original program directory available for native dependency lookup.
			startInfo.EnvironmentVariables["PATH"] = programDirectory + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
			int exitCode = RunKggHelper(startInfo, cancellation, KggIdleTimeout);
			if (exitCode != 0)
			{
				summary.HelperFailed = true;
				log("  [!] kgg-dec 返回错误码 " + exitCode);
			}

			var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (FileInfo file in new DirectoryInfo(stagingDirectory).GetFiles())
			{
				if (IsKggAudio(file.Extension)) outputs[file.Name] = file.FullName;
			}
			foreach (string input in stagedInputs)
			{
				cancellation.ThrowIfCancellationRequested();
				try
				{
					string saved = SaveKggOutput(input, outputs, cancellation);
					string error = exitCode == 0 ? "没有生成对应的音频文件" :
						problem ?? "KGG 转换失败，请检查 infra.dll 是否兼容，并先在本机酷狗播放该曲目";
					Complete(input, saved, saved == null ? error : null);
				}
				catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception ex)
				{
					Complete(input, null, ex.Message);
				}
			}
		}
		catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			log("  [!] 运行 kgg-dec 失败: " + ex.Message);
			foreach (string input in inputs)
			{
				Complete(input, null, ex.Message);
			}
		}
		finally
		{
			try
			{
				Directory.Delete(stagingDirectory, recursive: true);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
			log("");
		}
	}

	private static void CopyToStaging(string input, string destination, CancellationToken cancellation)
	{
		// Do not copy the source's read-only attribute or expose a partial file to the helper.
		string partial = Path.Combine(Path.GetDirectoryName(destination), "copy.tmp");
		using (var source = File.OpenRead(input))
		using (var output = File.Create(partial))
		{
			new AudioSource(source).CopyTo(output, cancellation);
		}
		File.Move(partial, destination);
	}

	private static int RunKggHelper(ProcessStartInfo info, CancellationToken cancellation, TimeSpan idleLimit)
	{
		cancellation.ThrowIfCancellationRequested();
		var idle = Stopwatch.StartNew();
		var sample = Stopwatch.StartNew();
		long previousBytes = 0;
		int exitCode = KggProcess.Run(info, () =>
		{
			cancellation.ThrowIfCancellationRequested();
			if (sample.ElapsedMilliseconds < 1000 && idle.Elapsed < idleLimit) return;
			long bytes = new DirectoryInfo(info.WorkingDirectory).EnumerateFiles()
				.Where(file => IsKggAudio(file.Extension) && file.Exists).Sum(file => file.Length);
			if (bytes != previousBytes)
			{
				previousBytes = bytes;
				idle.Restart();
			}
			sample.Restart();
			if (idle.Elapsed >= idleLimit) throw new TimeoutException("KGG 辅助程序长时间未更新音频输出，已停止转换");
		});
		cancellation.ThrowIfCancellationRequested();
		return exitCode;
	}

	private string FindExternalHelper()
	{
		foreach (string name in new[] { "kgg-dec.exe", "酷狗kgg转换.exe" })
		{
			string helper = Path.Combine(programDirectory, name);
			if (File.Exists(helper))
			{
				log("  解密程序: " + name);
				return helper;
			}
		}

		return null;
	}

	private string ExtractKggHelper(string stagingDirectory)
	{
		string embeddedHelper = Path.Combine(stagingDirectory, "kgg-dec.exe");
		using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("KGGDEC"))
		using (FileStream destination = File.Create(embeddedHelper))
		{
			resource.CopyTo(destination);
		}
		log("  解密程序: 内置 kgg-dec");
		return embeddedHelper;
	}

	private string SaveKggOutput(string input, Dictionary<string, string> outputs, CancellationToken cancellation)
	{
		// GroupKggInputs isolates ambiguous stems. Prefer the bundled helper's suffix, then the bare stem.
		string stem = Path.GetFileNameWithoutExtension(input);
		string error = null;
		foreach (string suffix in new[] { KggOutputSuffix, "" })
		{
			foreach (string extension in KggAudioExtensions)
			{
				if (!outputs.TryGetValue(stem + suffix + extension, out string path)) continue;
				cancellation.ThrowIfCancellationRequested();
				FileStream audio;
				try { audio = File.OpenRead(path); }
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
					error = ex.Message;
					continue;
				}
				using (audio)
				{
					var source = new AudioSource(audio);
					string format = AudioFormat.Detect(source, out string issue, cancellation);
					if (format == null)
					{
						error = "KGG 输出的" + issue;
						continue;
					}
					return Save(GetTarget(input, "." + format), source, cancellation);
				}
			}
		}
		if (error != null) throw new InvalidDataException(error);
		return null;
	}

	private static bool IsKggAudio(string extension) => KggAudioExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal sealed class ConversionResult
{
	public string Input { get; }
	public string Output { get; }
	public string Error { get; }

	public ConversionResult(string input, string output, string error)
	{
		Input = input;
		Output = output;
		Error = error;
	}
}

internal sealed class BatchSummary
{
	public int Succeeded { get; set; }
	public int Failed { get; set; }
	public bool HelperFailed { get; set; }
}

internal sealed partial class BatchConverter
{
	private readonly string programDirectory;
	private readonly string outputDirectory;
	private readonly Action<string> log;
	private readonly Action<ConversionResult> report;
	private readonly bool quiet;
	private readonly BatchSummary summary = new BatchSummary();
	private readonly HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);

	public BatchConverter(string programDirectory, string outputDirectory, Action<string> log,
		Action<ConversionResult> report, bool quiet)
	{
		this.programDirectory = programDirectory;
		this.outputDirectory = outputDirectory;
		this.log = log;
		this.report = report;
		this.quiet = quiet;
	}

	public static bool IsSupported(string path)
	{
		switch (Path.GetExtension(path).ToLowerInvariant())
		{
			case ".kgm":
			case ".kgma":
			case ".vpr":
			case ".kgg":
				return true;
			default:
				return false;
		}
	}

	public BatchSummary Run(IEnumerable<string> inputs, CancellationToken cancellation = default)
	{
		var kgg = new List<string>();
		foreach (string input in inputs)
		{
			cancellation.ThrowIfCancellationRequested();
			if (Path.GetExtension(input).Equals(".kgg", StringComparison.OrdinalIgnoreCase))
			{
				kgg.Add(input);
				continue;
			}

			log("  " + Path.GetFileName(input));
			try
			{
				using var raw = File.OpenRead(input);
				bool vpr = Path.GetExtension(input).Equals(".vpr", StringComparison.OrdinalIgnoreCase);
				var audio = new AudioSource(raw, vpr);
				string format = AudioFormat.Detect(audio, out string error, cancellation);
				if (format == null) throw new InvalidDataException(error);
				string output = Save(GetTarget(input, "." + format), audio, cancellation);
				log("      " + Fmt(raw.Length) + " -> " + Fmt(audio.Length) + "   (" + format.ToUpperInvariant() + ")");
				Complete(input, output, null);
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

		// Files from separate source directories can have identical names.
		foreach (var group in kgg.GroupBy(Path.GetDirectoryName, StringComparer.Ordinal))
		{
			foreach (List<string> batch in GroupKggInputs(group))
			{
				cancellation.ThrowIfCancellationRequested();
				ConvertKgg(batch, cancellation);
			}
		}
		return summary;
	}

	private string GetTarget(string input, string extension)
	{
		string directory = outputDirectory ?? Path.GetDirectoryName(input);
		return Path.Combine(directory, Path.GetFileNameWithoutExtension(input) + extension);
	}

	private void Complete(string input, string output, string error)
	{
		if (!reported.Add(input)) return;
		if (output != null)
		{
			summary.Succeeded++;
			log("      已保存: " + output);
		}
		else
		{
			summary.Failed++;
			log("      失败: " + Path.GetFileName(input) + "（" + error + "）");
		}
		report(new ConversionResult(input, output, error));
	}

	private string Save(string target, AudioSource audio, CancellationToken cancellation)
	{
		if (outputDirectory != null)
		{
			return WriteOutput(target, audio, cancellation);
		}

		string fileName = Path.GetFileName(target);
		string[] locations =
		{
			target,
			Path.Combine(Path.GetDirectoryName(target), "KGM解密输出", fileName),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "KGM解密输出", fileName),
			Path.Combine(Path.GetTempPath(), "KGM解密输出", fileName)
		};
		Exception lastError = null;
		for (int i = 0; i < locations.Length; i++)
		{
			int attempts = i == 0 ? 3 : 1;
			for (int attempt = 1; attempt <= attempts; attempt++)
			{
				try
				{
					return WriteOutput(locations[i], audio, cancellation);
				}
				catch (IOException ex)
				{
					lastError = ex;
					if (attempt < attempts && cancellation.WaitHandle.WaitOne(400))
						cancellation.ThrowIfCancellationRequested();
				}
				catch (UnauthorizedAccessException ex)
				{
					lastError = ex;
					break;
				}
			}
		}
		throw new IOException("无法保存输出文件", lastError);
	}

	private static string WriteOutput(string target, AudioSource audio, CancellationToken cancellation)
	{
		string directory = Path.GetDirectoryName(target);
		Directory.CreateDirectory(directory);
		string stem = Path.Combine(directory, Path.GetFileNameWithoutExtension(target));
		string extension = Path.GetExtension(target);
		for (int suffix = 1; ; suffix++)
		{
			cancellation.ThrowIfCancellationRequested();
			string destination = suffix == 1 ? target : stem + " (" + suffix + ")" + extension;
			FileStream stream;
			try
			{
				stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
			}
			catch (IOException) when (File.Exists(destination) || Directory.Exists(destination))
			{
				continue;
			}
			catch (UnauthorizedAccessException) when (Directory.Exists(destination))
			{
				continue;
			}

			try
			{
				using (stream)
				{
					audio.CopyTo(stream, cancellation);
				}
				return destination;
			}
			catch
			{
				try
				{
					File.Delete(destination);
				}
				catch (IOException)
				{
				}
				catch (UnauthorizedAccessException)
				{
				}
				throw;
			}
		}
	}

	private static string Fmt(long n)
	{
		if (n >= 1048576)
		{
			return ((double)n / 1048576.0).ToString("0.00") + " MiB";
		}
		if (n >= 1024)
		{
			return ((double)n / 1024.0).ToString("0.0") + " KiB";
		}
		return n + " B";
	}
}

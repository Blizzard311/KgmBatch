using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class Launcher
{
	private static readonly FileVersionInfo App = FileVersionInfo.GetVersionInfo(typeof(Launcher).Assembly.Location);
	internal static string Credit => "v" + App.ProductVersion + " · " + App.CompanyName;

	[DllImport("kernel32.dll")]
	private static extern bool AttachConsole(uint processId);

	[DllImport("kernel32.dll")]
	private static extern bool SetConsoleOutputCP(uint cp);

	[STAThread]
	private static int Main(string[] args)
	{
		string programDirectory = AppDomain.CurrentDomain.BaseDirectory;
		if (args.Length > 0)
		{
			switch (args[0])
			{
				case "--license":
				case "/license":
					PrepareConsole();
					Console.Write(GetLicenseText());
					return 0;
				case "--batch":
					PrepareConsole();
					return RunConsoleBatch(programDirectory);
			}
		}

		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		var form = new BatchForm(programDirectory, args);
		form.Shown += (_, __) => CheckForUpdates(form, manual: false);
		form.UpdateLink.Click += (_, __) => CheckForUpdates(form, manual: true);
		Application.Run(form);
		return 0;
	}

	private static void CheckForUpdates(BatchForm owner, bool manual)
	{
		if (!owner.UpdateLink.Enabled) return;
		owner.UpdateLink.Enabled = false;
		owner.UpdateLink.Text = "检查中…";
		var check = new BackgroundWorker();
		check.DoWork += (_, e) => e.Result = UpdateChecker.Check(App.ProductVersion);
		check.RunWorkerCompleted += (_, e) =>
		{
			check.Dispose();
			if (owner.IsDisposed || owner.Disposing || !owner.IsHandleCreated) return;
			owner.UpdateLink.Text = "检查更新";
			owner.UpdateLink.Enabled = true;
			string tag = e.Error == null ? e.Result as string : null;
			if (tag == null && !manual) return;
			if (tag != null && !UpdateChecker.IsNewer(tag, App.ProductVersion))
			{
				if (manual) MessageBox.Show(owner, "当前版本为 v" + App.ProductVersion + "，未发现新版本。",
					"检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return;
			}

			string message = tag == null ? "暂时无法获取版本信息。" :
				"发现新版本 " + tag + "，当前版本为 v" + App.ProductVersion + "。";
			var answer = MessageBox.Show(owner, message + "\r\n\r\n要打开 GitHub 发布页吗？",
				tag == null ? "检查更新" : "发现更新", MessageBoxButtons.YesNo,
				MessageBoxIcon.Information, MessageBoxDefaultButton.Button2);
			if (answer != DialogResult.Yes) return;

			try
			{
				Process.Start(new ProcessStartInfo(UpdateChecker.ReleasesPage) { UseShellExecute = true });
			}
			catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
			{
				MessageBox.Show(owner, "无法打开浏览器。你可以复制下面的网址访问发布页。\r\n\r\n" + UpdateChecker.ReleasesPage,
					"无法打开发布页", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			}
		};
		check.RunWorkerAsync();
	}

	private static void PrepareConsole()
	{
		if (Environment.OSVersion.Platform == PlatformID.Win32NT)
		{
			AttachConsole(uint.MaxValue);
			SetConsoleOutputCP(65001);
		}
		Console.OutputEncoding = new UTF8Encoding(false);
	}

	private static int RunConsoleBatch(string directory)
	{
		StreamWriter log = null;
		try
		{
			log = new StreamWriter(Path.Combine(directory, "一键解密.log"), false, new UTF8Encoding(true));
		}
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }

		void Say(string message)
		{
			Console.WriteLine(message);
			try
			{
				log?.WriteLine(message);
				log?.Flush();
			}
			catch (IOException) { }
		}

		using (log)
		{
			Say("  ===== 酷狗 KGG / KGM / KGMA / VPR 一键解密 =====");
			Say("  时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
			Say("  目录: " + directory);
			string[] inputs = Directory.GetFiles(directory).Where(BatchConverter.IsSupported)
				.OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
			if (inputs.Length == 0)
			{
				Say("  这个文件夹里没有 .kgg / .kgm / .kgma / .vpr 文件。");
				return 0;
			}
			var converter = new BatchConverter(directory, null, Say, _ => { }, quiet: false);
			BatchSummary summary = converter.Run(inputs);
			Say("  完成：成功 " + summary.Succeeded + " 个" + (summary.Failed > 0 ? "，失败 " + summary.Failed + " 个" : ""));
			return summary.Failed > 0 || summary.HelperFailed ? 1 : 0;
		}
	}

	internal static string GetLicenseText()
	{
		var text = new StringBuilder();
		text.AppendLine($"""
			第三方许可
			KgmBatch {Credit}

			本软件使用了以下开源项目及第三方组件，感谢原作者及所有贡献者的工作。

			1. KgmWasm
			原项目　nullptr-0/KgmWasm
			开源协议　Apache License 2.0
			项目地址　https://github.com/nullptr-0/KgmWasm

			用于处理 KGM、KGMA 和 VPR 格式文件。KgmBatch 基于原项目进行了 C# 移植，并针对批量处理及内存占用进行了优化。

			2. kgg-dec
			原作者　LSR
			项目版本　v0.5.1
			开源协议　MIT License
			项目地址　https://git.unlock-music.dev/um/kgg-dec
			Copyright (c) 2024 LSR

			用于处理 KGG 格式文件。KgmBatch 基于原项目进行了兼容性调整、异常处理及稳定性优化，并重新编译后集成。

			3. LLVM-MinGW
			项目地址　https://github.com/mstorsjo/llvm-mingw

			用于构建内置辅助程序。相关运行库遵循各自的开源许可证。

			版权与使用声明

			KgmBatch 是由 Blizzard311 独立开发和维护的第三方工具，与酷狗音乐及其关联公司不存在隶属、合作或授权关系。

			本软件不包含、不分发酷狗音乐客户端及其专有组件，包括 infra.dll。相关商标、名称及知识产权归各自权利人所有。

			请仅在法律允许的范围内处理您拥有合法权利或已获得必要授权的音频文件。请勿使用本软件侵犯他人著作权、规避未经授权的访问限制或进行非法传播。

			本软件按现状提供，在适用法律允许的范围内，不提供任何明示或暗示的担保。

			开源许可证全文
			以下依次附上各组件的原始许可证及版权声明。
			""");

		AppendLicense("KgmWasm · Apache License 2.0", "APACHE_LICENSE");
		AppendLicense("kgg-dec · MIT License", "KGGDEC_LICENSE");
		AppendLicense("LLVM-MinGW · LLVM / MinGW-w64", "KGGDEC_TOOLCHAIN_LICENSE");
		return text.ToString().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);

		void AppendLicense(string title, string resource)
		{
			using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
			using var reader = new StreamReader(stream, Encoding.UTF8);
			text.AppendLine().AppendLine(title).AppendLine();
			text.AppendLine(reader.ReadToEnd());
		}
	}
}

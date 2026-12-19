using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal sealed class BatchForm : DpiForm
{
	// The Walkman organizer uses this color palette and the same header, workspace and status bar rhythm.
	private static readonly Color Canvas = Color.FromArgb(237, 242, 247);
	private static readonly Color Ink = Color.FromArgb(27, 43, 64);
	private static readonly Color Muted = Color.FromArgb(80, 99, 121);
	private static readonly Color Border = Color.FromArgb(211, 222, 235);
	private static readonly Color Blue = Color.FromArgb(26, 81, 173);
	private static readonly Color BlueTint = Color.FromArgb(232, 240, 254);
	private static readonly Color Green = Color.FromArgb(26, 104, 77);
	private static readonly Color Amber = Color.FromArgb(139, 82, 10);
	private static readonly Color Error = Color.FromArgb(169, 49, 53);
	private static readonly Color Alternate = Color.FromArgb(245, 248, 252);

	private readonly string programDirectory;
	private readonly Dictionary<string, DataGridViewRow> queued = new Dictionary<string, DataGridViewRow>(StringComparer.OrdinalIgnoreCase);
	private readonly BackgroundWorker worker = new BackgroundWorker { WorkerReportsProgress = true };
	private readonly DataGridView grid = new DataGridView();
	private readonly Label outputPath = new Label();
	private readonly Label dependency = new Label();
	private readonly Label queueCount = new Label();
	private readonly Label emptyQueue = new Label();
	internal readonly ToolStripStatusLabel UpdateLink = new ToolStripStatusLabel("检查更新") { IsLink = true, LinkColor = Blue, ActiveLinkColor = Blue };
	private readonly ToolStripStatusLabel status = new ToolStripStatusLabel("就绪");
	private readonly ToolStripProgressBar progress = new ToolStripProgressBar { AutoSize = false };
	private readonly ToolStripStatusLabel progressCount = new ToolStripStatusLabel("0 / 0");
	private Button addFiles, addFolder, chooseOutput, resetOutput, start, cancel, remove, clear, openOutput;
	private string outputDirectory;
	private CancellationTokenSource cancellation;
	private bool closeAfterCancellation;
	private int completed;

	public BatchForm(string programDirectory, string[] inputPaths)
		: base(new Size(1160, 704), new Size(930, 570))
	{
		this.programDirectory = programDirectory;
		Text = "KgmBatch";
		StartPosition = FormStartPosition.CenterScreen;
		BackColor = Canvas;
		ForeColor = Ink;

		var shell = Column(92, -1, 36);
		var work = new TableLayoutPanel
		{
			Dock = DockStyle.Fill, Margin = Padding.Empty,
			ColumnCount = 2, RowCount = 1
		};
		work.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
		AtDpi(() =>
		{
			work.Padding = Insets(22, 18, 22, 16);
			work.ColumnStyles[0].Width = Px(278);
		});
		work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		work.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
		work.Controls.Add(BuildSettings(), 0, 0);
		work.Controls.Add(BuildQueue(), 1, 0);
		shell.Controls.Add(BuildHeader(), 0, 0);
		shell.Controls.Add(work, 0, 1);
		shell.Controls.Add(BuildStatusBar(), 0, 2);
		Controls.Add(shell);
		WireDrop(this);
		WireDrop(grid);
		WireDrop(emptyQueue);

		worker.DoWork += (_, e) =>
		{
			try { e.Result = ((Func<BatchSummary>)e.Argument)(); }
			catch (OperationCanceledException) { e.Cancel = true; }
		};
		worker.ProgressChanged += (_, e) => ShowResult((ConversionResult)e.UserState);
		worker.RunWorkerCompleted += (_, e) => FinishConversion(e);
		FormClosing += (_, e) =>
		{
			if (!worker.IsBusy) return;
			e.Cancel = true;
			closeAfterCancellation = true;
			CancelConversion();
		};
		Shown += (_, __) =>
		{
			RefreshDependency();
			AddPaths(inputPaths.Length > 0 ? inputPaths : new[] { programDirectory });
		};
		Activated += (_, __) => RefreshDependency();
		SetOutputDirectory(null);
	}

	private Control BuildHeader()
	{
		var header = TwoColumns(298);
		AtDpi(() => header.Padding = Insets(24, 14, 24, 12));
		var copy = Column(39, -1);
		copy.Controls.Add(Heading("KgmBatch", 18f), 0, 0);
		copy.Controls.Add(Body("批量转换 KGM、KGMA、VPR 和 KGG 文件"), 0, 1);
		addFiles = ActionButton("添加文件…", 126, accent: true);
		addFolder = ActionButton("添加文件夹…", 142);
		addFiles.Click += (_, __) => SelectFiles();
		addFolder.Click += (_, __) => SelectFolder(false);
		var actions = ActionBar(addFolder, addFiles);
		actions.FlowDirection = FlowDirection.RightToLeft;
		AtDpi(() => actions.Padding = Insets(0, 12, 0, 0));
		header.Controls.Add(copy, 0, 0);
		header.Controls.Add(actions, 1, 0);
		return header;
	}

	private Control BuildSettings()
	{
		var settings = Column(43, 29, 53, 45, 18, 32, -1);
		settings.BackColor = Color.White;
		AtDpi(() =>
		{
			settings.Margin = Insets(0, 0, 14, 0);
			settings.Padding = Insets(16, 13, 16, 12);
		});
		settings.Controls.Add(Heading("转换设置", 14f), 0, 0);
		settings.Controls.Add(Heading("输出位置", 10f), 0, 1);

		var location = new Panel { Dock = DockStyle.Fill, BackColor = BlueTint };
		AtDpi(() =>
		{
			location.Padding = Insets(11, 0, 10, 0);
			location.Margin = Insets(0, 0, 0, 10);
		});
		StyleBody(outputPath, Blue);
		outputPath.AccessibleName = "输出路径";
		location.Controls.Add(outputPath);
		settings.Controls.Add(location, 0, 2);
		chooseOutput = ActionButton("选择文件夹…", 120);
		resetOutput = ActionButton("恢复默认", 88);
		chooseOutput.Click += (_, __) => SelectFolder(true);
		resetOutput.Click += (_, __) => SetOutputDirectory(null);
		settings.Controls.Add(ActionBar(chooseOutput, resetOutput), 0, 3);
		settings.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 1, Margin = Padding.Empty, BackColor = Border }, 0, 4);
		settings.Controls.Add(Heading("KGG 支持", 10f), 0, 5);
		StyleBody(dependency, Amber);
		dependency.AutoEllipsis = false;
		dependency.TextAlign = ContentAlignment.TopLeft;
		settings.Controls.Add(dependency, 0, 6);
		return settings;
	}

	private Control BuildQueue()
	{
		var panel = Column(76, 46, -1, 38);
		panel.BackColor = Color.White;
		AtDpi(() => panel.Padding = Insets(19, 13, 19, 10));
		var top = TwoColumns(232);
		var copy = Column(39, 30);
		copy.Controls.Add(Heading("转换队列", 18f), 0, 0);
		StyleBody(queueCount, Muted);
		copy.Controls.Add(queueCount, 0, 1);
		start = ActionButton("开始转换", 128, primary: true);
		start.Click += (_, __) => StartConversion();
		cancel = ActionButton("取消转换", 89);
		cancel.Click += (_, __) => CancelConversion();
		var run = ActionBar(start, cancel);
		run.FlowDirection = FlowDirection.RightToLeft;
		AtDpi(() => run.Padding = Insets(0, 10, 0, 0));
		top.Controls.Add(copy, 0, 0);
		top.Controls.Add(run, 1, 0);
		panel.Controls.Add(top, 0, 0);

		remove = ActionButton("移除选中", 98);
		clear = ActionButton("清空队列", 98);
		openOutput = ActionButton("打开输出位置", 133);
		remove.Click += (_, __) => RemoveSelected();
		clear.Click += (_, __) =>
		{
			grid.Rows.Clear();
			queued.Clear();
			ResetProgress();
			RefreshQueue("已清空队列");
		};
		openOutput.Click += (_, __) => OpenOutput();
		panel.Controls.Add(ActionBar(remove, clear, openOutput), 0, 1);

		ConfigureGrid();
		var list = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White };
		list.Controls.Add(grid);
		StyleBody(emptyQueue, Muted);
		emptyQueue.Dock = DockStyle.None;
		emptyQueue.Text = "添加文件，或将文件拖到这里";
		emptyQueue.TextAlign = ContentAlignment.MiddleCenter;
		list.Controls.Add(emptyQueue);
		emptyQueue.BringToFront();
		void ResizePlaceholder()
		{
			int inset = Px(2);
			emptyQueue.SetBounds(inset, grid.ColumnHeadersHeight + inset,
				Math.Max(0, list.ClientSize.Width - 2 * inset),
				Math.Max(0, list.ClientSize.Height - grid.ColumnHeadersHeight - 2 * inset));
		}
		list.SizeChanged += (_, __) => ResizePlaceholder();
		AtDpi(ResizePlaceholder);
		panel.Controls.Add(list, 0, 2);
		panel.Controls.Add(Body("支持 KGM、KGMA、VPR、KGG  ·  同名输出自动编号"), 0, 3);
		return panel;
	}

	private void ConfigureGrid()
	{
		grid.Dock = DockStyle.Fill;
		grid.Margin = Padding.Empty;
		grid.AllowUserToAddRows = false;
		grid.AllowUserToDeleteRows = false;
		grid.AllowUserToResizeRows = false;
		grid.AllowUserToResizeColumns = false;
		grid.ReadOnly = true;
		grid.RowHeadersVisible = false;
		grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
		grid.MultiSelect = true;
		grid.BackgroundColor = Color.White;
		grid.BorderStyle = BorderStyle.FixedSingle;
		grid.GridColor = Canvas;
		grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
		grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
		grid.EnableHeadersVisualStyles = false;
		grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
		grid.DefaultCellStyle = new DataGridViewCellStyle
		{
			BackColor = Color.White, ForeColor = Ink,
			SelectionBackColor = BlueTint, SelectionForeColor = Ink
		};
		grid.AlternatingRowsDefaultCellStyle.BackColor = Alternate;
		grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
		{
			BackColor = Canvas, ForeColor = Muted,
			Alignment = DataGridViewContentAlignment.MiddleLeft
		};
		AtDpi(() =>
		{
			grid.DefaultCellStyle.Font = Font;
			grid.ColumnHeadersDefaultCellStyle.Font = UiFont(10, FontStyle.Bold);
			grid.DefaultCellStyle.Padding = grid.ColumnHeadersDefaultCellStyle.Padding = Insets(5, 0, 4, 0);
			grid.ColumnHeadersHeight = Px(35);
			grid.RowTemplate.Height = Px(36);
			foreach (DataGridViewRow row in grid.Rows) row.Height = grid.RowTemplate.Height;
		});
		AddColumn("序号", 61, false);
		AddColumn("文件名", 46, true);
		AddColumn("格式", 77, false);
		AddColumn("状态", 89, false);
		AddColumn("输出文件 / 失败原因", 54, true);
		grid.SelectionChanged += (_, __) => UpdateActions();
	}

	private void AddColumn(string label, int size, bool fill)
	{
		var column = new DataGridViewTextBoxColumn
		{
			HeaderText = label, SortMode = DataGridViewColumnSortMode.NotSortable,
			AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
			FillWeight = fill ? size : 100
		};
		AtDpi(() =>
		{
			column.MinimumWidth = Px(fill ? 90 : size);
			if (!fill) column.Width = Px(size);
		});
		grid.Columns.Add(column);
	}

	private Control BuildStatusBar()
	{
		var strip = new StatusStrip
		{
			Dock = DockStyle.Fill, Margin = Padding.Empty,
			BackColor = Color.White, ForeColor = Muted, SizingGrip = false
		};
		status.Spring = true;
		status.TextAlign = ContentAlignment.MiddleLeft;
		var licensing = new ToolStripStatusLabel("第三方许可") { IsLink = true, LinkColor = Blue, ActiveLinkColor = Blue };
		licensing.Click += (_, __) => ShowLicense();
		var credit = new ToolStripStatusLabel(Launcher.Credit);
		AtDpi(() =>
		{
			strip.SuspendLayout();
			strip.Font = Font;
			strip.Padding = Insets(22, 0, 22, 0);
			progress.Size = new Size(Px(144), Px(18));
			progress.Margin = Insets(0, 9, 8, 9);
			progressCount.Margin = Insets(0, 2, 22, 2);
			UpdateLink.Margin = Insets(0, 2, 18, 2);
			credit.Margin = Insets(18, 2, 0, 2);
			strip.ResumeLayout(true);
		});
		strip.Items.AddRange(new ToolStripItem[] { status, progress, progressCount, UpdateLink, licensing, credit });
		return strip;
	}

	private void SelectFiles()
	{
		using (var picker = new OpenFileDialog
		{
			Title = "添加音频文件", Multiselect = true,
			Filter = "支持的音频文件 (*.kgm;*.kgma;*.vpr;*.kgg)|*.kgm;*.kgma;*.vpr;*.kgg|所有文件 (*.*)|*.*"
		})
		{
			if (picker.ShowDialog(this) == DialogResult.OK) AddPaths(picker.FileNames);
		}
	}

	private void SelectFolder(bool output)
	{
		using (var picker = new FolderBrowserDialog
		{
			Description = output ? "选择转换文件的保存位置" : "选择要扫描的文件夹",
			ShowNewFolderButton = output
		})
		{
			if (output && outputDirectory != null) picker.SelectedPath = outputDirectory;
			if (picker.ShowDialog(this) != DialogResult.OK) return;
			if (output) SetOutputDirectory(picker.SelectedPath);
			else AddPaths(new[] { picker.SelectedPath });
		}
	}

	private void WireDrop(Control target)
	{
		target.AllowDrop = true;
		target.DragEnter += (_, e) => e.Effect = !worker.IsBusy && e.Data.GetDataPresent(DataFormats.FileDrop)
			? DragDropEffects.Copy : DragDropEffects.None;
		target.DragDrop += (_, e) =>
		{
			if (!worker.IsBusy && e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
		};
	}

	private void AddPaths(IEnumerable<string> paths)
	{
		int before = queued.Count;
		string error = null;
		foreach (string path in paths)
		{
			try
			{
				string[] files = Directory.Exists(path) ? Directory.GetFiles(path) : new[] { path };
				foreach (string file in files.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
				{
					if (File.Exists(file) && BatchConverter.IsSupported(file)) AddFile(Path.GetFullPath(file));
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
			{
				error = ex.Message;
			}
		}
		grid.ClearSelection();
		int added = queued.Count - before;
		if (added > 0) ResetProgress();
		RefreshQueue(error ?? (added > 0 ? "已添加 " + added + " 个文件" : "没有新的可转换文件"));
	}

	private void AddFile(string path)
	{
		if (queued.ContainsKey(path)) return;
		int index = grid.Rows.Add(queued.Count + 1, Path.GetFileName(path), Path.GetExtension(path).Substring(1).ToUpperInvariant(), "待转换", "");
		DataGridViewRow row = grid.Rows[index];
		row.Tag = path;
		row.Cells[1].ToolTipText = path;
		row.Cells[3].Style.ForeColor = Muted;
		queued.Add(path, row);
	}

	private void RemoveSelected()
	{
		DataGridViewRow[] selection = grid.SelectedRows.Cast<DataGridViewRow>().ToArray();
		foreach (DataGridViewRow row in selection)
		{
			queued.Remove((string)row.Tag);
			grid.Rows.Remove(row);
		}
		for (int i = 0; i < grid.Rows.Count; i++) grid.Rows[i].Cells[0].Value = i + 1;
		ResetProgress();
		RefreshQueue("已移除 " + selection.Length + " 个文件");
	}

	private void SetOutputDirectory(string directory)
	{
		outputDirectory = directory;
		outputPath.Text = directory ?? "与源文件同一文件夹";
		outputPath.AccessibleDescription = outputPath.Text;
		UpdateActions();
	}

	private void RefreshDependency()
	{
		string problem = InfraDll.Check(Path.Combine(programDirectory, InfraDll.FileName));
		dependency.Text = problem ?? "● 已检测到 32 位 infra.dll";
		dependency.ForeColor = problem == null ? Green : problem == InfraDll.Missing ? Amber : Error;
	}

	private void RefreshQueue(string message)
	{
		queueCount.Text = queued.Count == 0 ? "尚未添加文件" : "共 " + queued.Count + " 个文件";
		emptyQueue.Visible = queued.Count == 0;
		status.Text = message;
		UpdateActions();
	}

	private void UpdateActions()
	{
		if (start == null || remove == null || openOutput == null || addFiles == null) return;
		bool ready = !worker.IsBusy;
		addFiles.Enabled = addFolder.Enabled = chooseOutput.Enabled = ready;
		resetOutput.Enabled = ready && outputDirectory != null;
		start.Enabled = ready && grid.Rows.Cast<DataGridViewRow>().Any(NeedsConversion);
		clear.Enabled = ready && queued.Count > 0;
		cancel.Visible = !ready;
		cancel.Enabled = !ready && cancellation != null && !cancellation.IsCancellationRequested;
		remove.Enabled = ready && grid.SelectedRows.Count > 0;
		openOutput.Enabled = ready && GetOutputToOpen() != null;
	}

	private static bool NeedsConversion(DataGridViewRow row) => row.Cells[4].Tag == null;

	private void ResetProgress()
	{
		completed = 0;
		progress.Value = 0;
		progress.Maximum = 1;
		progressCount.Text = "0 / 0";
	}

	private void StartConversion()
	{
		if (worker.IsBusy || queued.Count == 0) return;
		DataGridViewRow[] rows = grid.Rows.Cast<DataGridViewRow>().Where(NeedsConversion).ToArray();
		if (rows.Length == 0) return;
		RefreshDependency();
		string[] inputs = rows.Select(row => (string)row.Tag).ToArray();
		string destination = outputDirectory;
		ResetProgress();
		progress.Maximum = inputs.Length;
		progressCount.Text = "0 / " + inputs.Length;
		foreach (DataGridViewRow row in rows)
		{
			row.Cells[3].Value = "转换中";
			row.Cells[3].Style.ForeColor = Blue;
			row.Cells[4].Value = "";
			row.Cells[4].Tag = null;
			row.Cells[4].ToolTipText = "";
		}
		cancellation = new CancellationTokenSource();
		CancellationToken token = cancellation.Token;
		Func<BatchSummary> convert = () =>
		{
			var converter = new BatchConverter(programDirectory, destination, _message => { },
				result => worker.ReportProgress(0, result), quiet: true);
			return converter.Run(inputs, token);
		};
		status.Text = "正在转换 " + inputs.Length + " 个文件…";
		worker.RunWorkerAsync(convert);
		UpdateActions();
	}

	private void CancelConversion()
	{
		if (cancellation == null || cancellation.IsCancellationRequested) return;
		cancellation.Cancel();
		status.Text = "正在取消转换…";
		UpdateActions();
	}

	private void ShowResult(ConversionResult result)
	{
		if (!queued.TryGetValue(result.Input, out DataGridViewRow row)) return;
		bool success = result.Output != null;
		row.Cells[3].Value = success ? "已完成" : "失败";
		row.Cells[3].Style.ForeColor = success ? Green : Error;
		row.Cells[4].Value = success ? Path.GetFileName(result.Output) : result.Error;
		row.Cells[4].Tag = result.Output;
		row.Cells[4].ToolTipText = result.Output ?? result.Error;
		progress.Value = ++completed;
		progressCount.Text = completed + " / " + progress.Maximum;
	}

	private void FinishConversion(RunWorkerCompletedEventArgs e)
	{
		cancellation.Dispose();
		cancellation = null;
		if (e.Cancelled)
		{
			foreach (DataGridViewRow row in grid.Rows)
			{
				if (!Equals(row.Cells[3].Value, "转换中")) continue;
				row.Cells[3].Value = "已取消";
				row.Cells[3].Style.ForeColor = Muted;
			}
			status.Text = "转换已取消 · 已处理 " + completed + " / " + progress.Maximum;
		}
		else if (e.Error != null)
		{
			foreach (var entry in queued.Where(entry => Equals(entry.Value.Cells[3].Value, "转换中")))
				ShowResult(new ConversionResult(entry.Key, null, e.Error.Message));
			status.Text = "转换中断 · " + e.Error.Message;
		}
		else
		{
			var summary = (BatchSummary)e.Result;
			status.Text = "转换完成 · 成功 " + summary.Succeeded + " · 失败 " + summary.Failed
				+ (summary.HelperFailed && summary.Failed == 0 ? " · KGG 辅助程序返回异常" : "");
		}
		UpdateActions();
		if (closeAfterCancellation) Close();
	}

	private string GetOutputToOpen()
	{
		var rows = grid.SelectedRows.Count > 0
			? grid.SelectedRows.Cast<DataGridViewRow>()
			: grid.Rows.Cast<DataGridViewRow>();
		return rows.Select(row => row.Cells[4].Tag as string).FirstOrDefault(File.Exists);
	}

	private void OpenOutput()
	{
		string output = GetOutputToOpen();
		if (output == null) return;
		try
		{
			Process.Start(new ProcessStartInfo(Path.GetDirectoryName(output)) { UseShellExecute = true });
		}
		catch (Exception ex)
		{
			status.Text = "无法打开输出位置 · " + ex.Message;
		}
	}

	private void ShowLicense()
	{
		using (var dialog = new DpiForm(new Size(760, 540), Size.Empty) { Text = "第三方许可", StartPosition = FormStartPosition.CenterParent })
		{
			var notice = new TextBox
			{
				Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
				MaxLength = 0, Text = Launcher.GetLicenseText(), BackColor = Color.White, ForeColor = Ink,
				BorderStyle = BorderStyle.None
			};
			dialog.BackColor = Color.White;
			dialog.Padding = new Padding(dialog.Font.Height);
			dialog.FontChanged += (_, __) => dialog.Padding = new Padding(dialog.Font.Height);
			dialog.Controls.Add(notice);
			dialog.Shown += (_, __) => notice.Select(0, 0);
			dialog.ShowDialog(this);
		}
	}

	private TableLayoutPanel Column(params int[] heights)
	{
		var column = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = heights.Length };
		column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		foreach (int height in heights)
			column.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute));
		AtDpi(() =>
		{
			for (int i = 0; i < heights.Length; i++)
				if (heights[i] >= 0) column.RowStyles[i].Height = Px(heights[i]);
		});
		return column;
	}

	private TableLayoutPanel TwoColumns(int right)
	{
		var panel = new TableLayoutPanel
		{
			Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White, ColumnCount = 2, RowCount = 1
		};
		panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
		panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
		panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
		AtDpi(() => panel.ColumnStyles[1].Width = Px(right));
		return panel;
	}

	private Label Heading(string text, float size)
	{
		var label = new Label
		{
			Text = text, ForeColor = Ink,
			Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
		};
		AtDpi(() => label.Font = UiFont(size, FontStyle.Bold));
		return label;
	}

	private static Label Body(string text)
	{
		var label = new Label { Text = text };
		StyleBody(label, Muted);
		return label;
	}

	private static void StyleBody(Label label, Color color)
	{
		label.Dock = DockStyle.Fill;
		label.Margin = Padding.Empty;
		label.ForeColor = color;
		label.TextAlign = ContentAlignment.MiddleLeft;
		label.AutoEllipsis = true;
	}

	private static FlowLayoutPanel ActionBar(params Control[] controls)
	{
		var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
		row.Controls.AddRange(controls);
		return row;
	}

	private Button ActionButton(string text, int width, bool accent = false, bool primary = false)
	{
		var button = new Button
		{
			Text = text,
			FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
			BackColor = primary ? Blue : (accent ? BlueTint : Color.White),
			ForeColor = primary ? Color.White : (accent ? Blue : Ink)
		};
		AtDpi(() =>
		{
			button.Size = new Size(Px(width), Px(34));
			button.Margin = Insets(0, 0, 5, 0);
		});
		button.FlatAppearance.BorderColor = accent ? Color.FromArgb(185, 205, 242) : Border;
		button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(20, 65, 145) : Canvas;
		if (primary)
		{
			button.FlatAppearance.BorderSize = 0;
			button.EnabledChanged += (_, __) =>
			{
				button.BackColor = button.Enabled ? Blue : Canvas;
				button.ForeColor = button.Enabled ? Color.White : Muted;
			};
		}
		return button;
	}
}

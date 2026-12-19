using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class DpiChecks
{
	private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance;

	// Exercise the same WM_DPICHANGED path as moving the window between monitors.
	private static void ChangeDpi(Form form, int dpi)
	{
		IntPtr rect = Marshal.AllocHGlobal(16);
		try
		{
			int[] bounds = { 0, 0, 1160 * dpi / 96, 704 * dpi / 96 };
			Marshal.Copy(bounds, 0, rect, bounds.Length);
			var msg = Message.Create(form.Handle, 0x02E0, (IntPtr)(dpi | (dpi << 16)), rect);
			form.GetType().GetMethod("WndProc", Members).Invoke(form, new object[] { msg });
			Application.DoEvents();
		}
		finally { Marshal.FreeHGlobal(rect); }
	}

	private static void Check(bool passed, string context)
	{
		if (!passed) throw new Exception(context);
	}

	[STAThread]
	private static void Main(string[] args)
	{
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		var type = Assembly.LoadFrom(Path.GetFullPath(args[0])).GetType("BatchForm", true);
		string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			File.WriteAllBytes(Path.Combine(folder, "sample.kgm"), new byte[0]);
			using var form = (Form)Activator.CreateInstance(type, new object[] { folder, new string[0] });
			form.Show();
			Application.DoEvents();
			T Field<T>(string name) => (T)type.GetField(name, Members).GetValue(form);
			var grid = Field<DataGridView>("grid");
			var row = grid.Rows[0];
			row.Selected = true;
			foreach (int dpi in new[] { 96, 144, 192, 120, 168, 240, 96 })
			{
				ChangeDpi(form, dpi);
				int Px(int size) => (size * dpi + 48) / 96;
				Check(Math.Abs(form.Font.Size - 10 * dpi / 72f) < 0.1, "body font");
				Check(grid.ColumnHeadersHeight == Px(35) && grid.Columns[2].Width == Px(77), "grid header");
				Check(row.Height == Px(36) && grid.RowTemplate.Height == row.Height, "row height");
				Check(grid.Rows.Count == 1 && row.Selected && row == grid.Rows[0], "queue state");
				var update = Field<ToolStripStatusLabel>("UpdateLink");
				Check(update.IsLink && update.Text == "检查更新" && update.Bounds.Width > 0 &&
					update.Owner.ClientRectangle.Contains(update.Bounds), "update link clipped " + update.Bounds + " in " + update.Owner.ClientRectangle);
				var progress = Field<ToolStripProgressBar>("progress");
				Check(progress.Width == Px(144) && progress.Height == Px(18), "progress width " + progress.Width);
				foreach (string name in new[] { "addFiles", "addFolder", "chooseOutput", "resetOutput", "start", "openOutput" })
				{
					var button = Field<Button>(name);
					Check(button.Height == Px(34) && button.Parent.ClientRectangle.Contains(button.Bounds), name + " clipped");
				}
				Console.WriteLine("PASS {0} DPI, grid {1}, button {2}, progress {3}", dpi, grid.Size, Field<Button>("start").Size, progress.Size);
			}
		}
		finally
		{
			File.Delete(Path.Combine(folder, "sample.kgm"));
			Directory.Delete(folder);
		}
	}
}

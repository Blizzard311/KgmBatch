using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// .NET Framework 4.0 predates WinForms per-monitor scaling. Reapply the original
// 96-DPI dimensions on each change so fractional scale factors do not accumulate.
internal class DpiForm : Form
{
	private const int WmDpiChanged = 0x02E0;
	private const int DefaultDpi = 96;
	private readonly Size initialClient;
	private readonly Size minimum;
	private readonly FontFamily family;
	private readonly List<Font> fonts = new List<Font>();
	private Action applyMetrics;
	private int dpi = DefaultDpi;
	private bool loaded;

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(IntPtr window);

	public DpiForm(Size initialClient, Size minimum)
	{
		this.initialClient = initialClient;
		this.minimum = minimum;
		AutoScaleMode = AutoScaleMode.None;
		ClientSize = initialClient;
		var families = FontFamily.Families;
		family = families.FirstOrDefault(f => f.Name == "Microsoft YaHei UI")
			?? families.FirstOrDefault(f => f.Name == "Noto Sans CJK SC")
			?? SystemFonts.MessageBoxFont.FontFamily;
		AtDpi(() => Font = UiFont(10));
	}

	protected int Px(int value) => (value * dpi + DefaultDpi / 2) / DefaultDpi;
	protected Padding Insets(int left, int top, int right, int bottom) =>
		new Padding(Px(left), Px(top), Px(right), Px(bottom));

	protected Font UiFont(float points, FontStyle style = FontStyle.Regular)
	{
		var font = new Font(family, points * dpi / 72f, style, GraphicsUnit.Pixel);
		fonts.Add(font);
		return font;
	}

	protected void AtDpi(Action apply)
	{
		apply();
		applyMetrics += apply;
	}

	private int WindowDpi()
	{
		if (Environment.OSVersion.Platform == PlatformID.Win32NT)
		{
			try
			{
				int value = (int)GetDpiForWindow(Handle);
				if (value > 0) return value;
			}
			catch (EntryPointNotFoundException) { } // Before Windows 10 version 1607.
		}
		using (var graphics = CreateGraphics()) return (int)Math.Round(graphics.DpiX);
	}

	protected override void OnLoad(EventArgs e)
	{
		ApplyDpi(WindowDpi(), null);
		loaded = true;
		base.OnLoad(e);
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == WmDpiChanged && loaded && m.LParam != IntPtr.Zero)
		{
			// Windows supplies the recommended outer bounds as a RECT in physical pixels.
			var rect = Rectangle.FromLTRB(Marshal.ReadInt32(m.LParam, 0), Marshal.ReadInt32(m.LParam, 4),
				Marshal.ReadInt32(m.LParam, 8), Marshal.ReadInt32(m.LParam, 12));
			ApplyDpi((int)(m.WParam.ToInt64() & 0xffff), rect);
			m.Result = IntPtr.Zero;
			return;
		}
		base.WndProc(ref m);
	}

	private void ApplyDpi(int newDpi, Rectangle? suggested)
	{
		if (newDpi <= 0) return;
		var screen = suggested.HasValue ? Screen.FromRectangle(suggested.Value) : Screen.FromHandle(Handle);
		Rectangle area = screen.WorkingArea;
		SuspendLayout();
		try
		{
			if (dpi != newDpi)
			{
				dpi = newDpi;
				int oldCount = fonts.Count;
				applyMetrics();
				for (int i = 0; i < oldCount; i++) fonts[i].Dispose();
				fonts.RemoveRange(0, oldCount);
			}

			MinimumSize = new Size(Math.Min(Px(minimum.Width), area.Width), Math.Min(Px(minimum.Height), area.Height));
			if (suggested.HasValue)
			{
				Bounds = suggested.Value;
			}
			else
			{
				ClientSize = new Size(Px(initialClient.Width), Px(initialClient.Height));
				Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
				Rectangle center = Owner?.Bounds ?? area;
				Location = new Point(
					Math.Max(area.Left, Math.Min(area.Right - Width, center.Left + (center.Width - Width) / 2)),
					Math.Max(area.Top, Math.Min(area.Bottom - Height, center.Top + (center.Height - Height) / 2)));
			}
		}
		finally { ResumeLayout(true); }
		Invalidate(true);
	}

	protected override void Dispose(bool disposing)
	{
		base.Dispose(disposing);
		if (disposing)
		{
			foreach (Font font in fonts) font.Dispose();
			fonts.Clear();
		}
	}
}

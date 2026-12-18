using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal class DarkWindow : Form
{
	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr h, int key, ref int val, int size);

	[DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
	private static extern int SetWindowTheme(IntPtr h, string app, string sub);

	protected DarkWindow()
	{
		base.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		if (!SystemInformation.HighContrast)
		{
			int val = 1;
			int val2 = 986381;
			int val3 = 16052978;
			int val4 = 2367520;
			if (DwmSetWindowAttribute(base.Handle, 20, ref val, 4) != 0)
			{
				DwmSetWindowAttribute(base.Handle, 19, ref val, 4);
			}
			DwmSetWindowAttribute(base.Handle, 35, ref val2, 4);
			DwmSetWindowAttribute(base.Handle, 36, ref val3, 4);
			DwmSetWindowAttribute(base.Handle, 34, ref val4, 4);
		}
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		if (keyData == Keys.Escape && !(this is Live))
		{
			Close();
			return true;
		}
		return base.ProcessCmdKey(ref msg, keyData);
	}

	protected static void FillRoundRect(Graphics g, Brush fill, Pen border, Rectangle r, int radius)
	{
		int d = radius * 2;
		using System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
		path.AddArc(r.X, r.Y, d, d, 180, 90);
		path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
		path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
		path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
		path.CloseFigure();
		if (fill != null) g.FillPath(fill, path);
		if (border != null) g.DrawPath(border, path);
	}

	protected static void Theme(Control c)
	{
		c.HandleCreated += delegate
		{
			if (!SystemInformation.HighContrast)
			{
				SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
			}
		};
	}
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

internal class MiniHudForm : Form
{
	private static readonly Color Bg = Color.FromArgb(16, 17, 20);
	private static readonly Color Edge = Color.FromArgb(48, 52, 60);
	private static readonly Color White = Color.FromArgb(242, 242, 244);
	private static readonly Color Gray = Color.FromArgb(146, 146, 153);
	private static readonly Color Green = Color.FromArgb(89, 219, 136);
	private static readonly Color Blue = Color.FromArgb(66, 156, 250);

	private UsbSpeedSnapshot snapshot = new UsbSpeedSnapshot();
	private readonly Queue<double> totalHistory = new Queue<double>(48);
	private Point dragStart;
	private bool dragging;
	private Rectangle closeRect;

	public MiniHudForm()
	{
		FormBorderStyle = FormBorderStyle.None;
		TopMost = true;
		ShowInTaskbar = false;
		DoubleBuffered = true;
		BackColor = Bg;
		Opacity = 0.94;
		Size = new Size(320, 66);
		StartPosition = FormStartPosition.Manual;
		Rectangle wa = Screen.PrimaryScreen.WorkingArea;
		Location = new Point(wa.Right - Width - 18, wa.Bottom - Height - 18);
	}

	public void UpdateSnapshot(UsbSpeedSnapshot snap)
	{
		snapshot = snap ?? new UsbSpeedSnapshot();
		totalHistory.Enqueue(snapshot.TotalWriteBps);
		while (totalHistory.Count > 48)
		{
			totalHistory.Dequeue();
		}
		if (Visible && !IsDisposed)
		{
			Invalidate();
		}
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (e.Button == MouseButtons.Left)
		{
			if (closeRect.Contains(e.Location))
			{
				Hide();
				return;
			}
			dragging = true;
			dragStart = e.Location;
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Cursor = closeRect.Contains(e.Location) ? Cursors.Hand : Cursors.SizeAll;
		if (dragging)
		{
			Location = new Point(Location.X + e.X - dragStart.X, Location.Y + e.Y - dragStart.Y);
		}
	}

	protected override void OnMouseUp(MouseEventArgs e)
	{
		base.OnMouseUp(e);
		dragging = false;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		g.Clear(Bg);

		bool writing = snapshot.TotalWriteBps >= 10240.0;
		using Pen border = new Pen(writing ? Color.FromArgb(150, Green) : Edge, 1.5f);
		g.DrawRectangle(border, 1, 1, Width - 3, Height - 3);

		using SolidBrush dotBrush = new SolidBrush(writing ? Green : Gray);
		g.FillEllipse(dotBrush, 12, 16, 8, 8);

		using Font fMain = new Font("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fSub = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bGray = new SolidBrush(Gray);

		g.DrawString("W " + UsbSpeedMonitor.FormatSpeed(snapshot.TotalWriteBps), fMain, writing ? bGreen : bWhite, 26, 10);

		string driveTag = snapshot.Drives.Count == 0
			? "No USB drive"
			: string.Join(", ", snapshot.Drives.Select(d => !string.IsNullOrEmpty(d.Letters) ? d.Letters.Split(',')[0].Split(' ')[0] : ("Disk " + d.DiskIndex)).Take(3));
		g.DrawString("R " + UsbSpeedMonitor.FormatSpeed(snapshot.TotalReadBps) + "  ·  " + driveTag, fSub, bGray, 12, 38);

		// Mini sparkline
		Rectangle spark = new Rectangle(Width - 116, 14, 84, 38);
		using Pen pSparkEdge = new Pen(Color.FromArgb(35, 38, 45));
		g.DrawRectangle(pSparkEdge, spark);
		double[] hist = totalHistory.ToArray();
		if (hist.Length >= 2)
		{
			double maxV = Math.Max(1024.0 * 1024.0, hist.Max() * 1.15);
			PointF[] pts = new PointF[hist.Length];
			for (int i = 0; i < hist.Length; i++)
			{
				float px = spark.X + 2 + (float)i * (spark.Width - 4) / Math.Max(1, hist.Length - 1);
				float r = (float)Math.Min(1.0, Math.Max(0.0, hist[i] / maxV));
				pts[i] = new PointF(px, spark.Bottom - 2 - r * (spark.Height - 6));
			}
			using Pen pLine = new Pen(writing ? Green : Blue, 1.4f);
			g.DrawLines(pLine, pts);
		}

		// Close button
		closeRect = new Rectangle(Width - 26, 6, 20, 20);
		using StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
		g.DrawString("×", fMain, bGray, closeRect, sf);
	}
}

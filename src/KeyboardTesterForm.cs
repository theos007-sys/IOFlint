using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal class KeyboardTesterForm : DarkWindow
{
	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUTDEVICE
	{
		public ushort usUsagePage;
		public ushort usUsage;
		public uint dwFlags;
		public IntPtr hwndTarget;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUTHEADER
	{
		public uint dwType;
		public uint dwSize;
		public IntPtr hDevice;
		public IntPtr wParam;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWKEYBOARD
	{
		public ushort MakeCode;
		public ushort Flags;
		public ushort Reserved;
		public ushort VKey;
		public uint Message;
		public uint ExtraInformation;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUT_KB
	{
		public RAWINPUTHEADER Header;
		public RAWKEYBOARD Keyboard;
	}

	private const int WM_INPUT = 0x00FF;
	private const uint RID_INPUT = 0x10000003;
	private const uint RIM_TYPEKEYBOARD = 1;
	private const ushort RI_KEY_BREAK = 1;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, out RAWINPUT_KB pData, ref uint pcbSize, uint cbSizeHeader);

	private static readonly Color Bg = Color.FromArgb(13, 13, 15);
	private static readonly Color Card = Color.FromArgb(20, 20, 22);
	private static readonly Color Edge = Color.FromArgb(32, 32, 36);
	private static readonly Color White = Color.FromArgb(242, 242, 244);
	private static readonly Color Gray = Color.FromArgb(146, 146, 153);
	private static readonly Color Green = Color.FromArgb(89, 219, 136);
	private static readonly Color Amber = Color.FromArgb(255, 182, 46);
	private static readonly Color Red = Color.FromArgb(255, 91, 89);
	private static readonly Color Blue = Color.FromArgb(66, 156, 250);

	private readonly Dictionary<ushort, long> downTicks = new Dictionary<ushort, long>();
	private readonly Dictionary<ushort, long> lastUpTicks = new Dictionary<ushort, long>();
	private readonly Queue<double> intervalsMs = new Queue<double>(120);
	private readonly Timer uiTimer = new Timer { Interval = 80 };

	private long lastAnyTicks;
	private double minIntervalMs = double.MaxValue;
	private double minHoldMs = double.MaxValue;
	private double estMaxHz;
	private int peakNkro;
	private int chatterCount;
	private string lastChatterKey = "";
	private long totalEvents;
	private Rectangle resetRect;

	public KeyboardTesterForm()
	{
		Text = "IOFlint   ·   Keyboard Polling, Chatter & NKRO Tester";
		BackColor = Bg;
		DoubleBuffered = true;
		ClientSize = new Size(580, 380);
		MinimumSize = new Size(500, 340);
		StartPosition = FormStartPosition.CenterParent;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;

		uiTimer.Tick += delegate
		{
			Invalidate();
		};
		uiTimer.Start();
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[1];
		rid[0].usUsagePage = 0x01;
		rid[0].usUsage = 0x06; // Keyboard
		rid[0].dwFlags = 0;
		rid[0].hwndTarget = Handle;
		RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
	}

	protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
	{
		// Keep focus in window during rapid key tests
		if (keyData == Keys.Escape)
		{
			Close();
			return true;
		}
		return true;
	}

	protected override void WndProc(ref Message m)
	{
		if (m.Msg == WM_INPUT)
		{
			uint size = (uint)Marshal.SizeOf(typeof(RAWINPUT_KB));
			uint hdrSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
			if (GetRawInputData(m.LParam, RID_INPUT, out RAWINPUT_KB raw, ref size, hdrSize) > 0 && raw.Header.dwType == RIM_TYPEKEYBOARD)
			{
				long now = Stopwatch.GetTimestamp();
				ushort vk = raw.Keyboard.VKey;
				bool isUp = (raw.Keyboard.Flags & RI_KEY_BREAK) != 0;

				if (vk != 0 && vk < 255)
				{
					totalEvents++;
					if (lastAnyTicks != 0)
					{
						double dt = (now - lastAnyTicks) * 1000.0 / Stopwatch.Frequency;
						if (dt > 0.05 && dt < 500.0)
						{
							intervalsMs.Enqueue(dt);
							while (intervalsMs.Count > 100)
							{
								intervalsMs.Dequeue();
							}
							if (dt < minIntervalMs)
							{
								minIntervalMs = dt;
								estMaxHz = Math.Min(8000.0, 1000.0 / Math.Max(0.125, minIntervalMs));
							}
						}
					}
					lastAnyTicks = now;

					if (!isUp)
					{
						if (!downTicks.ContainsKey(vk))
						{
							if (lastUpTicks.TryGetValue(vk, out long prevUp))
							{
								double bounceMs = (now - prevUp) * 1000.0 / Stopwatch.Frequency;
								if (bounceMs > 0.1 && bounceMs < 35.0)
								{
									chatterCount++;
									lastChatterKey = ((Keys)vk).ToString() + " (" + bounceMs.ToString("0.0") + " ms)";
								}
							}
							downTicks[vk] = now;
							if (downTicks.Count > peakNkro)
							{
								peakNkro = downTicks.Count;
							}
						}
					}
					else
					{
						if (downTicks.TryGetValue(vk, out long pressedAt))
						{
							double holdMs = (now - pressedAt) * 1000.0 / Stopwatch.Frequency;
							if (holdMs > 0.1 && holdMs < minHoldMs)
							{
								minHoldMs = holdMs;
							}
							downTicks.Remove(vk);
						}
						lastUpTicks[vk] = now;
					}
				}
			}
		}
		base.WndProc(ref m);
	}

	private void ResetStats()
	{
		downTicks.Clear();
		lastUpTicks.Clear();
		intervalsMs.Clear();
		lastAnyTicks = 0;
		minIntervalMs = double.MaxValue;
		minHoldMs = double.MaxValue;
		estMaxHz = 0;
		peakNkro = 0;
		chatterCount = 0;
		lastChatterKey = "";
		totalEvents = 0;
		Invalidate();
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (resetRect.Contains(e.Location))
		{
			ResetStats();
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Cursor = resetRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		g.Clear(Bg);

		int w = ClientSize.Width;
		int h = ClientSize.Height;

		using Font fTitle = new Font("Segoe UI", 14f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fBig = new Font("Segoe UI", 30f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fSub = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fBold = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGray = new SolidBrush(Gray);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bAmber = new SolidBrush(Amber);
		using SolidBrush bRed = new SolidBrush(Red);
		using SolidBrush bBlue = new SolidBrush(Blue);
		using SolidBrush bCard = new SolidBrush(Card);
		using Pen pEdge = new Pen(Edge);

		g.DrawString("Keyboard Scan Rate, Switch Chatter & NKRO Tester", fTitle, bWhite, 18, 12);
		g.DrawString("Tap keys rapidly or press multiple keys at once. Press Esc to close.", fSub, bGray, 18, 34);

		resetRect = new Rectangle(w - 92, 16, 74, 28);
		g.FillRectangle(bCard, resetRect);
		g.DrawRectangle(pEdge, resetRect);
		using StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
		g.DrawString("Reset", fBold, bWhite, resetRect, sfCenter);

		// Top stats card
		Rectangle topCard = new Rectangle(18, 66, w - 36, 112);
		g.FillRectangle(bCard, topCard);
		g.DrawRectangle(pEdge, topCard);

		string hzStr = estMaxHz > 0 ? ("~" + Math.Round(estMaxHz).ToString("0") + " Hz") : "0 Hz";
		g.DrawString(hzStr, fBig, estMaxHz > 0 ? bGreen : bGray, 34, 78);
		g.DrawString("Min delta: " + (minIntervalMs < 1e6 ? (minIntervalMs.ToString("0.00") + " ms") : "—") + "   ·   " + totalEvents + " events", fSub, bGray, 36, 122);
		g.DrawString("Shortest hold: " + (minHoldMs < 1e6 ? (minHoldMs.ToString("0.0") + " ms") : "—"), fSub, bGray, 36, 144);

		int colX = w - 250;
		g.DrawString("Held now (NKRO):  " + downTicks.Count + "  (Peak " + peakNkro + ")", fBold, bBlue, colX, 82);
		g.DrawString("Switch chatter (<35 ms):  " + chatterCount, fBold, chatterCount > 0 ? bRed : bGreen, colX, 108);
		if (!string.IsNullOrEmpty(lastChatterKey))
		{
			g.DrawString("Last chatter: " + lastChatterKey, fSub, bAmber, colX, 132);
		}
		else
		{
			g.DrawString("No switch double-click detected", fSub, bGray, colX, 132);
		}

		// Held keys strip
		Rectangle heldCard = new Rectangle(18, 190, w - 36, 54);
		g.FillRectangle(bCard, heldCard);
		g.DrawRectangle(pEdge, heldCard);
		g.DrawString("Held keys:", fBold, bGray, 30, 208);
		string heldStr = downTicks.Count == 0
			? "(none)"
			: string.Join("  +  ", downTicks.Keys.Select(k => ((Keys)k).ToString()).Take(10));
		g.DrawString(heldStr, fBold, downTicks.Count > 0 ? bGreen : bGray, 108, 208);

		// Interval history graph
		Rectangle graphRect = new Rectangle(18, 256, w - 36, h - 274);
		g.FillRectangle(bCard, graphRect);
		g.DrawRectangle(pEdge, graphRect);
		g.DrawString("Recent Key Event Intervals (ms — lower is faster)", fBold, bGray, graphRect.X + 12, graphRect.Y + 8);

		double[] hist = intervalsMs.ToArray();
		if (hist.Length >= 2)
		{
			double maxMs = Math.Max(20.0, Math.Min(250.0, hist.Max() * 1.15));
			PointF[] pts = new PointF[hist.Length];
			float gx = graphRect.X + 10;
			float gw = graphRect.Width - 20;
			float gBottom = graphRect.Bottom - 10;
			float gh = graphRect.Height - 38;
			for (int i = 0; i < hist.Length; i++)
			{
				float px = gx + (float)i * gw / Math.Max(1, hist.Length - 1);
				float r = (float)Math.Min(1.0, Math.Max(0.0, hist[i] / maxMs));
				pts[i] = new PointF(px, gBottom - r * gh);
			}
			using Pen linePen = new Pen(Green, 1.8f);
			g.DrawLines(linePen, pts);
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			uiTimer.Dispose();
		}
		base.Dispose(disposing);
	}
}

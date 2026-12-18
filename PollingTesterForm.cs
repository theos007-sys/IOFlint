using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal class PollingTesterForm : DarkWindow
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
	private struct RAWMOUSE
	{
		public ushort usFlags;
		public ushort usPadding;
		public uint ulButtons;
		public uint ulRawButtons;
		public int lLastX;
		public int lLastY;
		public uint ulExtraInformation;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct RAWINPUT
	{
		public RAWINPUTHEADER header;
		public RAWMOUSE mouse;
	}

	private const int WM_INPUT = 0x00FF;
	private const int WM_APP_QUIT = 0x8001;
	private const uint RIDEV_REMOVE = 0x00000001;
	private const uint RIDEV_INPUTSINK = 0x00000100;
	private const uint RID_INPUT = 0x10000003;
	private const uint RIM_TYPEMOUSE = 0;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, ref RAWINPUT pData, ref uint pcbSize, uint cbSizeHeader);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

	private sealed class RawMouseCollectorWindow : NativeWindow
	{
		private readonly PollingTesterForm owner;
		private readonly uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
		private readonly uint rawInputSize = (uint)Marshal.SizeOf(typeof(RAWINPUT));

		public RawMouseCollectorWindow(PollingTesterForm owner)
		{
			this.owner = owner;
			CreateParams cp = new CreateParams
			{
				Caption = "IOFlintRawMouseSink",
				Parent = new IntPtr(-3) // HWND_MESSAGE
			};
			CreateHandle(cp);

			RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[1];
			rid[0].usUsagePage = 0x01; // Generic Desktop
			rid[0].usUsage = 0x02;     // Mouse
			rid[0].dwFlags = RIDEV_INPUTSINK;
			rid[0].hwndTarget = Handle;
			RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
		}

		protected override void WndProc(ref Message m)
		{
			if (m.Msg == WM_INPUT)
			{
				if (owner.isActive)
				{
					long now = Stopwatch.GetTimestamp();
					RAWINPUT raw = default;
					uint size = rawInputSize;
					uint read = GetRawInputData(m.LParam, RID_INPUT, ref raw, ref size, headerSize);
					if (read != uint.MaxValue && raw.header.dwType == RIM_TYPEMOUSE)
					{
						// Only count real sensor motion reports (ignore clicks/scrolls/zero-delta packets)
						if (raw.mouse.lLastX != 0 || raw.mouse.lLastY != 0)
						{
							owner.RecordSample(now, raw.header.hDevice);
						}
					}
				}
				base.WndProc(ref m);
				return;
			}
			if (m.Msg == WM_APP_QUIT)
			{
				RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[1];
				rid[0].usUsagePage = 0x01;
				rid[0].usUsage = 0x02;
				rid[0].dwFlags = RIDEV_REMOVE;
				rid[0].hwndTarget = IntPtr.Zero;
				RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
				DestroyHandle();
				Application.ExitThread();
				return;
			}
			base.WndProc(ref m);
		}
	}

	private static readonly Color Bg = Color.FromArgb(13, 13, 15);
	private static readonly Color Card = Color.FromArgb(20, 20, 22);
	private static readonly Color Edge = Color.FromArgb(32, 32, 36);
	private static readonly Color White = Color.FromArgb(242, 242, 244);
	private static readonly Color Gray = Color.FromArgb(146, 146, 153);
	private static readonly Color Green = Color.FromArgb(89, 219, 136);
	private static readonly Color Amber = Color.FromArgb(255, 182, 46);
	private static readonly Color Blue = Color.FromArgb(66, 156, 250);

	// Ring buffer holds up to 16,384 QPC timestamps (~2 full seconds at 8,000 Hz)
	private const int RingCapacity = 16384;
	private readonly long[] ringTimestamps = new long[RingCapacity];
	private readonly object sampleLock = new object();
	private int ringHead;
	private int ringCount;
	private IntPtr activeDevice = IntPtr.Zero;
	private long totalEvents;
	private long lastEventTicks;
	private volatile bool isActive = true;

	private Thread collectorThread;
	private RawMouseCollectorWindow collectorWindow;
	private IntPtr collectorHwnd;
	private readonly ManualResetEventSlim collectorReady = new ManualResetEventSlim(false);

	private readonly Queue<double> hzHistory = new Queue<double>(120);
	private readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer { Interval = 100 };

	private double currentHz;
	private double peakHz;
	private double avgMs;
	private double jitterUs;
	private double latePct;
	private Rectangle resetRect;

	public PollingTesterForm()
	{
		Text = "IOFlint   ·   Mouse Polling Rate & Jitter Tester";
		BackColor = Bg;
		DoubleBuffered = true;
		ClientSize = new Size(580, 380);
		MinimumSize = new Size(500, 340);
		StartPosition = FormStartPosition.CenterParent;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;

		isActive = true;

		StartCollectorThread();

		uiTimer.Tick += delegate
		{
			Recompute();
			Invalidate();
		};
		uiTimer.Start();
	}

	private void StartCollectorThread()
	{
		collectorThread = new Thread((ThreadStart)delegate
		{
			try
			{
				RawMouseCollectorWindow win = new RawMouseCollectorWindow(this);
				collectorWindow = win;
				collectorHwnd = win.Handle;
				collectorReady.Set();
				Application.Run();
				GC.KeepAlive(win);
			}
			catch
			{
				collectorReady.Set();
			}
		});
		collectorThread.IsBackground = true;
		collectorThread.Priority = ThreadPriority.AboveNormal;
		collectorThread.Name = "IOFlintRawMouseCollector";
		collectorThread.SetApartmentState(ApartmentState.STA);
		collectorThread.Start();
		collectorReady.Wait(1000);
	}

	private void RecordSample(long qpcTicks, IntPtr hDevice)
	{
		lock (sampleLock)
		{
			// If a different mouse/touchpad moves, switch cleanly so two devices never double the Hz
			if (activeDevice != IntPtr.Zero && hDevice != IntPtr.Zero && hDevice != activeDevice)
			{
				ringHead = 0;
				ringCount = 0;
			}
			if (hDevice != IntPtr.Zero)
			{
				activeDevice = hDevice;
			}

			ringTimestamps[ringHead] = qpcTicks;
			ringHead = (ringHead + 1) % RingCapacity;
			if (ringCount < RingCapacity)
			{
				ringCount++;
			}
			totalEvents++;
			lastEventTicks = qpcTicks;
		}
	}

	private void Recompute()
	{
		long now = Stopwatch.GetTimestamp();
		long freq = Stopwatch.Frequency;
		long windowTicks = freq / 4; // 250 ms sliding window (accurate across 125 Hz to 8,000+ Hz)
		long idleTicks = (long)(freq * 0.35);

		long[] windowSamples;
		long lastTickSnapshot;

		lock (sampleLock)
		{
			lastTickSnapshot = lastEventTicks;
			if (ringCount < 6 || lastTickSnapshot == 0 || (now - lastTickSnapshot) > idleTicks)
			{
				windowSamples = null;
			}
			else
			{
				long cutoff = now - windowTicks;
				// Walk backwards from newest sample to find how many fall within the 250 ms window
				int take = 0;
				int idx = (ringHead - 1 + RingCapacity) % RingCapacity;
				while (take < ringCount && ringTimestamps[idx] >= cutoff)
				{
					take++;
					idx = (idx - 1 + RingCapacity) % RingCapacity;
				}
				if (take < 6)
				{
					windowSamples = null;
				}
				else
				{
					windowSamples = new long[take];
					int startIdx = (ringHead - take + RingCapacity) % RingCapacity;
					for (int i = 0; i < take; i++)
					{
						windowSamples[i] = ringTimestamps[(startIdx + i) % RingCapacity];
					}
				}
			}
		}

		if (windowSamples == null)
		{
			currentHz = 0;
			avgMs = 0;
			jitterUs = 0;
			latePct = 0;
			hzHistory.Enqueue(0);
			while (hzHistory.Count > 120)
			{
				hzHistory.Dequeue();
			}
			return;
		}

		// Compute true continuous-motion polling rate over valid intervals (< 50 ms)
		// Never drops sub-0.04 ms coalesced packets, so 4K & 8K Hz report exact totals
		double totalActiveSec = 0;
		int validIntervals = 0;
		double[] dtsMs = new double[windowSamples.Length - 1];
		int dtCount = 0;

		for (int i = 1; i < windowSamples.Length; i++)
		{
			double dtSec = (double)(windowSamples[i] - windowSamples[i - 1]) / freq;
			if (dtSec >= 0 && dtSec < 0.05)
			{
				totalActiveSec += dtSec;
				validIntervals++;
				dtsMs[dtCount++] = dtSec * 1000.0;
			}
		}

		if (validIntervals < 5 || totalActiveSec <= 0.005)
		{
			currentHz = 0;
			hzHistory.Enqueue(0);
			while (hzHistory.Count > 120)
			{
				hzHistory.Dequeue();
			}
			return;
		}

		currentHz = validIntervals / totalActiveSec;
		avgMs = 1000.0 / currentHz;
		if (currentHz > peakHz && totalActiveSec >= 0.08 && validIntervals >= 15)
		{
			peakHz = currentHz;
		}

		double varSum = 0;
		int late = 0;
		double lateThreshold = avgMs * 1.5;
		for (int i = 0; i < dtCount; i++)
		{
			double d = dtsMs[i] - avgMs;
			varSum += d * d;
			if (dtsMs[i] > lateThreshold)
			{
				late++;
			}
		}
		jitterUs = Math.Sqrt(varSum / dtCount) * 1000.0;
		latePct = late * 100.0 / dtCount;

		hzHistory.Enqueue(currentHz);
		while (hzHistory.Count > 120)
		{
			hzHistory.Dequeue();
		}
	}

	private void ResetStats()
	{
		lock (sampleLock)
		{
			ringHead = 0;
			ringCount = 0;
			totalEvents = 0;
			lastEventTicks = 0;
			activeDevice = IntPtr.Zero;
		}
		hzHistory.Clear();
		currentHz = 0;
		peakHz = 0;
		avgMs = 0;
		jitterUs = 0;
		latePct = 0;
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

	private static double ChooseScaleCeiling(double maxSeen)
	{
		if (maxSeen <= 1100.0) return 1200.0;
		if (maxSeen <= 2200.0) return 2400.0;
		if (maxSeen <= 4400.0) return 4600.0;
		if (maxSeen <= 8500.0) return 8800.0;
		return maxSeen * 1.12;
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
		using Font fBig = new Font("Segoe UI", 34f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fSub = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fTiny = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fBold = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGray = new SolidBrush(Gray);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bAmber = new SolidBrush(Amber);
		using SolidBrush bCard = new SolidBrush(Card);
		using Pen pEdge = new Pen(Edge);

		g.DrawString("Live Raw Input Mouse Polling Tester (1K / 4K / 8K Hz)", fTitle, bWhite, 18, 14);
		g.DrawString("Move mouse in brisk circles inside this window (use 1600+ DPI to saturate 4K/8K Hz).", fSub, bGray, 18, 36);

		resetRect = new Rectangle(w - 92, 16, 74, 28);
		FillRoundRect(g, bCard, pEdge, resetRect, 6);
		using StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
		g.DrawString("Reset", fBold, bWhite, resetRect, sfCenter);

		// Main readout card
		Rectangle topCard = new Rectangle(18, 66, w - 36, 98);
		FillRoundRect(g, bCard, pEdge, topCard, 10);

		string hzText = currentHz > 0 ? (Math.Round(currentHz).ToString("0") + " Hz") : "0 Hz";
		g.DrawString(hzText, fBig, currentHz > 0 ? bGreen : bGray, 34, 80);

		long eventsSnap;
		lock (sampleLock) { eventsSnap = totalEvents; }
		g.DrawString("Peak " + Math.Round(peakHz).ToString("0") + " Hz   ·   " + eventsSnap + " motion reports", fSub, bGray, 36, 132);

		int colX = w - 235;
		string avgText = avgMs > 0 ? (avgMs < 0.5 ? avgMs.ToString("0.000") + " ms" : avgMs.ToString("0.00") + " ms") : "—";
		g.DrawString("Avg interval:  " + avgText, fBold, bWhite, colX, 82);
		g.DrawString("Jitter (σ):     " + (avgMs > 0 ? (jitterUs.ToString("0") + " µs") : "—"), fBold, jitterUs > 250 ? bAmber : bWhite, colX, 106);
		g.DrawString("Late packets: " + (avgMs > 0 ? (latePct.ToString("0.0") + "%") : "—"), fBold, latePct > 3.0 ? bAmber : bWhite, colX, 130);

		// Sparkline card
		Rectangle graphRect = new Rectangle(18, 178, w - 36, h - 196);
		FillRoundRect(g, bCard, pEdge, graphRect, 10);
		g.DrawString("Live Polling Rate History (Hz)", fBold, bGray, graphRect.X + 12, graphRect.Y + 8);

		double[] hist = hzHistory.ToArray();
		double maxSeen = hist.Length > 0 ? Math.Max(peakHz, hist.Max()) : 1000.0;
		double maxHz = ChooseScaleCeiling(maxSeen);

		float gx = graphRect.X + 10;
		float gw = graphRect.Width - 20;
		float gBottom = graphRect.Bottom - 10;
		float gh = graphRect.Height - 40;

		// Reference gridlines (1k / 2k / 4k / 8k)
		int[] refs = { 1000, 2000, 4000, 8000 };
		using (Pen pGrid = new Pen(Color.FromArgb(42, 42, 48)) { DashStyle = DashStyle.Dot })
		{
			foreach (int r in refs)
			{
				if (r <= maxHz * 0.96)
				{
					float y = gBottom - (float)(r / maxHz) * gh;
					g.DrawLine(pGrid, gx, y, gx + gw, y);
					g.DrawString((r / 1000) + "k", fTiny, bGray, gx + gw - 24, y - 13);
				}
			}
		}

		if (hist.Length >= 2)
		{
			PointF[] pts = new PointF[hist.Length];
			for (int i = 0; i < hist.Length; i++)
			{
				float px = gx + (float)i * gw / Math.Max(1, hist.Length - 1);
				float ratio = (float)Math.Min(1.0, Math.Max(0.0, hist[i] / maxHz));
				pts[i] = new PointF(px, gBottom - ratio * gh);
			}
			using (GraphicsPath fillPath = new GraphicsPath())
			{
				fillPath.AddLines(pts);
				fillPath.AddLine(pts[pts.Length - 1].X, gBottom, pts[0].X, gBottom);
				fillPath.CloseFigure();
				using SolidBrush fillBrush = new SolidBrush(Color.FromArgb(40, Blue));
				g.FillPath(fillBrush, fillPath);
			}
			using Pen linePen = new Pen(Blue, 1.8f);
			g.DrawLines(linePen, pts);
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			isActive = false;
			uiTimer.Dispose();
			if (collectorHwnd != IntPtr.Zero)
			{
				PostMessage(collectorHwnd, WM_APP_QUIT, IntPtr.Zero, IntPtr.Zero);
				collectorHwnd = IntPtr.Zero;
			}
			if (collectorThread != null && collectorThread.IsAlive)
			{
				collectorThread.Join(500);
			}
			collectorReady.Dispose();
		}
		base.Dispose(disposing);
	}
}

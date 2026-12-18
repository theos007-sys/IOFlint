using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal class ControllerTesterForm : DarkWindow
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
	private struct XINPUT_GAMEPAD
	{
		public ushort wButtons;
		public byte bLeftTrigger;
		public byte bRightTrigger;
		public short sThumbLX;
		public short sThumbLY;
		public short sThumbRX;
		public short sThumbRY;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct XINPUT_STATE
	{
		public uint dwPacketNumber;
		public XINPUT_GAMEPAD Gamepad;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct JOYINFOEX
	{
		public int dwSize;
		public int dwFlags;
		public int dwXpos;
		public int dwYpos;
		public int dwZpos;
		public int dwRpos;
		public int dwUpos;
		public int dwVpos;
		public int dwButtons;
		public int dwButtonNumber;
		public int dwPOV;
		public int dwReserved1;
		public int dwReserved2;
	}

	private const int WM_INPUT = 0x00FF;
	private const int WM_APP_QUIT = 0x8002;
	private const uint RIDEV_REMOVE = 0x00000001;
	private const uint RIDEV_INPUTSINK = 0x00000100;
	private const uint RIM_TYPEHID = 2;
	private const uint RID_HEADER = 0x10000005;
	private const uint RIDI_DEVICENAME = 0x20000007;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, out RAWINPUTHEADER pData, ref uint pcbSize, uint cbSizeHeader);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern uint GetRawInputDeviceInfoW(IntPtr hDevice, uint uiCommand, StringBuilder pData, ref uint pcbSize);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

	[DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool HidD_GetProductString(SafeFileHandle hidDevice, StringBuilder buffer, int bufferLength);

	[DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
	private static extern uint XInputGetState14(uint dwUserIndex, out XINPUT_STATE pState);

	[DllImport("winmm.dll")]
	private static extern int joyGetPosEx(int uJoyID, ref JOYINFOEX pji);

	private sealed class RawHidCollectorWindow : NativeWindow
	{
		private readonly ControllerTesterForm owner;
		private readonly uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));

		public RawHidCollectorWindow(ControllerTesterForm owner)
		{
			this.owner = owner;
			CreateParams cp = new CreateParams
			{
				Caption = "IOFlintRawHidSink",
				Parent = new IntPtr(-3) // HWND_MESSAGE
			};
			CreateHandle(cp);

			RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[2];
			rid[0].usUsagePage = 0x01;
			rid[0].usUsage = 0x05; // Gamepad
			rid[0].dwFlags = RIDEV_INPUTSINK;
			rid[0].hwndTarget = Handle;
			rid[1].usUsagePage = 0x01;
			rid[1].usUsage = 0x04; // Joystick
			rid[1].dwFlags = RIDEV_INPUTSINK;
			rid[1].hwndTarget = Handle;
			RegisterRawInputDevices(rid, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
		}

		protected override void WndProc(ref Message m)
		{
			if (m.Msg == WM_INPUT)
			{
				if (owner.isActive)
				{
					long now = Stopwatch.GetTimestamp();
					uint size = headerSize;
					if (GetRawInputData(m.LParam, RID_HEADER, out RAWINPUTHEADER hdr, ref size, headerSize) == headerSize && hdr.dwType == RIM_TYPEHID)
					{
						owner.RecordSample(now, hdr.hDevice);
					}
				}
				base.WndProc(ref m);
				return;
			}
			if (m.Msg == WM_APP_QUIT)
			{
				RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[2];
				rid[0].usUsagePage = 0x01;
				rid[0].usUsage = 0x05;
				rid[0].dwFlags = RIDEV_REMOVE;
				rid[0].hwndTarget = IntPtr.Zero;
				rid[1].usUsagePage = 0x01;
				rid[1].usUsage = 0x04;
				rid[1].dwFlags = RIDEV_REMOVE;
				rid[1].hwndTarget = IntPtr.Zero;
				RegisterRawInputDevices(rid, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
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
	private static readonly Color Purple = Color.FromArgb(156, 118, 255);
	private static readonly Color Blue = Color.FromArgb(66, 156, 250);

	// Ring buffer holds up to 16,384 QPC timestamps (~2 full seconds at 8,000 Hz)
	private const int RingCapacity = 16384;
	private readonly long[] ringTimestamps = new long[RingCapacity];
	private readonly object sampleLock = new object();
	private int ringHead;
	private int ringCount;
	private long totalEvents;
	private long lastEventTicks;
	private IntPtr activeDevice = IntPtr.Zero;
	private IntPtr pendingNameDevice = IntPtr.Zero;
	private volatile bool isActive = true;

	private Thread collectorThread;
	private RawHidCollectorWindow collectorWindow;
	private IntPtr collectorHwnd;
	private readonly ManualResetEventSlim collectorReady = new ManualResetEventSlim(false);

	private readonly Dictionary<IntPtr, string> deviceNames = new Dictionary<IntPtr, string>();
	private readonly Queue<double> hzHistory = new Queue<double>(120);
	private readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer { Interval = 33 };

	private string activeName = "Waiting for controller input…";
	private double currentHz;
	private double peakHz;
	private double avgMs;
	private double minMs;
	private double maxMs;
	private double jitterUs;
	private double latePct;
	private Rectangle resetRect;

	// Stick drift & circularity state (72 angular sectors each)
	private double lx, ly, rx, ry;
	private readonly double[] lMaxSector = new double[72];
	private readonly double[] rMaxSector = new double[72];
	private bool stickSignal;
	private int uiTickCounter;

	public ControllerTesterForm()
	{
		Text = "IOFlint   ·   Controller Polling Rate, Drift & Circularity";
		BackColor = Bg;
		DoubleBuffered = true;
		ClientSize = new Size(680, 560);
		MinimumSize = new Size(620, 520);
		StartPosition = FormStartPosition.CenterParent;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;

		isActive = true;

		StartCollectorThread();

		uiTimer.Tick += delegate
		{
			SampleSticks();
			uiTickCounter++;
			if (uiTickCounter % 3 == 0)
			{
				Recompute();
			}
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
				RawHidCollectorWindow win = new RawHidCollectorWindow(this);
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
		collectorThread.Name = "IOFlintRawHidCollector";
		collectorThread.SetApartmentState(ApartmentState.STA);
		collectorThread.Start();
		collectorReady.Wait(1000);
	}

	private void RecordSample(long qpcTicks, IntPtr hDevice)
	{
		lock (sampleLock)
		{
			if (hDevice != IntPtr.Zero && hDevice != activeDevice)
			{
				activeDevice = hDevice;
				pendingNameDevice = hDevice;
				ringHead = 0;
				ringCount = 0;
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

	private void SampleSticks()
	{
		// Try XInput first (exact 16-bit signed axes for Xbox / XInput pads)
		bool got = false;
		try
		{
			for (uint i = 0; i < 4; i++)
			{
				if (XInputGetState14(i, out XINPUT_STATE st) == 0)
				{
					lx = Math.Max(-1.0, Math.Min(1.0, st.Gamepad.sThumbLX / 32767.0));
					ly = Math.Max(-1.0, Math.Min(1.0, -st.Gamepad.sThumbLY / 32767.0));
					rx = Math.Max(-1.0, Math.Min(1.0, st.Gamepad.sThumbRX / 32767.0));
					ry = Math.Max(-1.0, Math.Min(1.0, -st.Gamepad.sThumbRY / 32767.0));
					got = true;
					break;
				}
			}
		}
		catch
		{
		}

		// Fallback to WinMM joyGetPosEx (DualSense / DualShock / DirectInput)
		if (!got)
		{
			try
			{
				JOYINFOEX j = new JOYINFOEX { dwSize = Marshal.SizeOf(typeof(JOYINFOEX)), dwFlags = 0xFF };
				if (joyGetPosEx(0, ref j) == 0)
				{
					lx = (j.dwXpos - 32767.5) / 32767.5;
					ly = (j.dwYpos - 32767.5) / 32767.5;
					rx = (j.dwZpos - 32767.5) / 32767.5;
					ry = (j.dwRpos - 32767.5) / 32767.5;
					got = true;
				}
			}
			catch
			{
			}
		}

		stickSignal = got;
		if (got)
		{
			RecordSector(lMaxSector, lx, ly);
			RecordSector(rMaxSector, rx, ry);
		}
	}

	private static void RecordSector(double[] sectors, double x, double y)
	{
		double mag = Math.Sqrt(x * x + y * y);
		if (mag < 0.35)
		{
			return;
		}
		double ang = Math.Atan2(y, x);
		if (ang < 0) ang += 2.0 * Math.PI;
		int idx = (int)(ang / (2.0 * Math.PI) * sectors.Length) % sectors.Length;
		if (mag > sectors[idx])
		{
			sectors[idx] = Math.Min(1.42, mag);
		}
	}

	private static double ComputeCircularityError(double[] sectors, out int covered)
	{
		double sumErr = 0;
		covered = 0;
		for (int i = 0; i < sectors.Length; i++)
		{
			if (sectors[i] >= 0.5)
			{
				sumErr += Math.Abs(sectors[i] - 1.0);
				covered++;
			}
		}
		return covered > 0 ? (sumErr / covered * 100.0) : 0.0;
	}

	private string ResolveDeviceName(IntPtr hDevice)
	{
		if (deviceNames.TryGetValue(hDevice, out string cached))
		{
			return cached;
		}
		string resolved = "USB Game Controller";
		try
		{
			uint len = 0;
			GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, null, ref len);
			if (len > 1 && len < 1024)
			{
				StringBuilder path = new StringBuilder((int)len);
				if (GetRawInputDeviceInfoW(hDevice, RIDI_DEVICENAME, path, ref len) > 0)
				{
					string devPath = path.ToString();
					using (SafeFileHandle h = CreateFileW(devPath, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
					{
						if (!h.IsInvalid)
						{
							StringBuilder prod = new StringBuilder(256);
							if (HidD_GetProductString(h, prod, prod.Capacity * 2))
							{
								string p = prod.ToString().Trim();
								if (!string.IsNullOrEmpty(p))
								{
									resolved = p;
								}
							}
						}
					}
					if (resolved == "USB Game Controller")
					{
						Match m = Regex.Match(devPath, @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
						if (m.Success)
						{
							resolved = "Controller (" + m.Groups[1].Value.ToUpperInvariant() + ":" + m.Groups[2].Value.ToUpperInvariant() + ")";
						}
					}
				}
			}
		}
		catch
		{
		}
		deviceNames[hDevice] = resolved;
		return resolved;
	}

	private void Recompute()
	{
		long now = Stopwatch.GetTimestamp();
		long freq = Stopwatch.Frequency;
		long windowTicks = freq / 4; // 250 ms sliding window (accurate across 125 Hz to 8,000+ Hz)
		long idleTicks = (long)(freq * 0.45);

		long[] windowSamples;
		IntPtr resolveDev;

		lock (sampleLock)
		{
			resolveDev = pendingNameDevice;
			pendingNameDevice = IntPtr.Zero;

			if (ringCount < 6 || lastEventTicks == 0 || (now - lastEventTicks) > idleTicks)
			{
				windowSamples = null;
			}
			else
			{
				long cutoff = now - windowTicks;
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

		if (resolveDev != IntPtr.Zero)
		{
			activeName = ResolveDeviceName(resolveDev);
		}

		if (windowSamples == null)
		{
			currentHz = 0;
			avgMs = 0;
			minMs = 0;
			maxMs = 0;
			jitterUs = 0;
			latePct = 0;
			hzHistory.Enqueue(0);
			while (hzHistory.Count > 120)
			{
				hzHistory.Dequeue();
			}
			return;
		}

		// Compute true continuous polling rate over valid intervals (< 80 ms)
		// Never drops sub-0.04 ms coalesced packets, so 1K / 4K / 8K Hz controllers read accurately
		double totalActiveSec = 0;
		int validIntervals = 0;
		double[] dtsMs = new double[windowSamples.Length - 1];
		int dtCount = 0;
		double mn = double.MaxValue;
		double mx = 0;

		for (int i = 1; i < windowSamples.Length; i++)
		{
			double dtSec = (double)(windowSamples[i] - windowSamples[i - 1]) / freq;
			if (dtSec >= 0 && dtSec < 0.08)
			{
				totalActiveSec += dtSec;
				validIntervals++;
				double ms = dtSec * 1000.0;
				dtsMs[dtCount++] = ms;
				if (ms < mn) mn = ms;
				if (ms > mx) mx = ms;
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
		minMs = mn;
		maxMs = mx;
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
		}
		hzHistory.Clear();
		Array.Clear(lMaxSector, 0, lMaxSector.Length);
		Array.Clear(rMaxSector, 0, rMaxSector.Length);
		currentHz = 0;
		peakHz = 0;
		avgMs = 0;
		minMs = 0;
		maxMs = 0;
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
		if (maxSeen <= 260.0) return 300.0;
		if (maxSeen <= 550.0) return 600.0;
		if (maxSeen <= 1100.0) return 1200.0;
		if (maxSeen <= 2200.0) return 2400.0;
		if (maxSeen <= 4400.0) return 4600.0;
		if (maxSeen <= 8500.0) return 8800.0;
		return maxSeen * 1.12;
	}

	private void DrawStickRadar(Graphics g, Rectangle box, string title, double x, double y, double[] sectors, Font fBold, Font fSub)
	{
		using SolidBrush bCard = new SolidBrush(Card);
		using Pen pEdge = new Pen(Edge);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGray = new SolidBrush(Gray);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bAmber = new SolidBrush(Amber);

		FillRoundRect(g, bCard, pEdge, box, 10);
		g.DrawString(title, fBold, bWhite, box.X + 12, box.Y + 8);

		float cx = box.X + 86;
		float cy = box.Y + 102;
		float rad = 60f;

		using Pen pRing = new Pen(Color.FromArgb(55, 60, 72), 1.2f);
		using Pen pDead = new Pen(Color.FromArgb(65, Amber), 1f);
		g.DrawEllipse(pRing, cx - rad, cy - rad, rad * 2, rad * 2);
		g.DrawLine(pRing, cx - rad, cy, cx + rad, cy);
		g.DrawLine(pRing, cx, cy - rad, cx, cy + rad);
		g.DrawEllipse(pDead, cx - rad * 0.08f, cy - rad * 0.08f, rad * 0.16f, rad * 0.16f);

		// Circularity sweep polygon
		List<PointF> poly = new List<PointF>();
		for (int i = 0; i < sectors.Length; i++)
		{
			if (sectors[i] >= 0.5)
			{
				double a = i * 2.0 * Math.PI / sectors.Length;
				float rr = (float)Math.Min(1.2, sectors[i]) * rad;
				poly.Add(new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr));
			}
		}
		if (poly.Count >= 3)
		{
			using SolidBrush bFill = new SolidBrush(Color.FromArgb(35, Blue));
			using Pen pPoly = new Pen(Blue, 1.4f);
			g.FillPolygon(bFill, poly.ToArray());
			g.DrawPolygon(pPoly, poly.ToArray());
		}

		// Live stick dot
		float px = cx + (float)Math.Max(-1.15, Math.Min(1.15, x)) * rad;
		float py = cy + (float)Math.Max(-1.15, Math.Min(1.15, y)) * rad;
		using Pen pVec = new Pen(Green, 1.4f);
		g.DrawLine(pVec, cx, cy, px, py);
		g.FillEllipse(bGreen, px - 4, py - 4, 8, 8);

		double mag = Math.Sqrt(x * x + y * y) * 100.0;
		double err = ComputeCircularityError(sectors, out int cov);
		int tx = box.X + 162;
		g.DrawString("X: " + x.ToString("+0.00;-0.00;0.00"), fSub, bWhite, tx, box.Y + 42);
		g.DrawString("Y: " + y.ToString("+0.00;-0.00;0.00"), fSub, bWhite, tx, box.Y + 62);
		g.DrawString("Offset: " + mag.ToString("0.0") + "%", fBold, (mag > 4.0 && mag < 25.0) ? bAmber : bGray, tx, box.Y + 86);
		g.DrawString("Circ. Err: " + (cov >= 12 ? (err.ToString("0.0") + "%") : "Sweep rim"), fBold, err > 10.0 ? bAmber : bGreen, tx, box.Y + 112);
		g.DrawString(stickSignal ? ("Sectors: " + cov + "/72") : "No axis signal", fSub, bGray, tx, box.Y + 136);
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
		using Font fBig = new Font("Segoe UI", 32f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fSub = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fTiny = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fBold = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGray = new SolidBrush(Gray);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bAmber = new SolidBrush(Amber);
		using SolidBrush bPurple = new SolidBrush(Purple);
		using SolidBrush bCard = new SolidBrush(Card);
		using Pen pEdge = new Pen(Edge);

		g.DrawString("Controller Polling Rate, Drift & Circularity (up to 8K Hz)", fTitle, bWhite, 18, 12);
		g.DrawString("Swirl both analog sticks around the outer rim to measure Hz, jitter, drift & circularity.", fSub, bGray, 18, 34);

		IntPtr activeDevSnap;
		long eventsSnap;
		lock (sampleLock)
		{
			activeDevSnap = activeDevice;
			eventsSnap = totalEvents;
		}
		g.DrawString("Active: " + activeName, fBold, activeDevSnap != IntPtr.Zero ? bPurple : bGray, 18, 54);

		resetRect = new Rectangle(w - 92, 16, 74, 28);
		FillRoundRect(g, bCard, pEdge, resetRect, 6);
		using StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
		g.DrawString("Reset", fBold, bWhite, resetRect, sfCenter);

		// Main polling card
		Rectangle topCard = new Rectangle(18, 78, w - 36, 96);
		FillRoundRect(g, bCard, pEdge, topCard, 10);

		string hzText = currentHz > 0 ? (Math.Round(currentHz).ToString("0") + " Hz") : "0 Hz";
		g.DrawString(hzText, fBig, currentHz > 0 ? bGreen : bGray, 34, 88);
		g.DrawString("Peak " + Math.Round(peakHz).ToString("0") + " Hz   ·   " + eventsSnap + " reports", fSub, bGray, 36, 138);

		int colX = w - 260;
		string fmtAvg = avgMs > 0 ? (avgMs < 0.5 ? avgMs.ToString("0.000") + " ms" : avgMs.ToString("0.00") + " ms") : "—";
		string fmtMinMax = avgMs > 0
			? (avgMs < 0.5 ? (minMs.ToString("0.000") + " / " + maxMs.ToString("0.000") + " ms") : (minMs.ToString("0.00") + " / " + maxMs.ToString("0.00") + " ms"))
			: "—";
		g.DrawString("Avg interval:  " + fmtAvg, fBold, bWhite, colX, 86);
		g.DrawString("Min / Max:     " + fmtMinMax, fSub, bGray, colX, 108);
		g.DrawString("Jitter (σ):     " + (avgMs > 0 ? (jitterUs.ToString("0") + " µs") : "—"), fBold, jitterUs > 500 ? bAmber : bWhite, colX, 128);
		g.DrawString("Late packets: " + (avgMs > 0 ? (latePct.ToString("0.0") + "%") : "—"), fBold, latePct > 3.0 ? bAmber : bWhite, colX, 148);

		// Dual-Stick Drift & Circularity Radars
		int halfW = (w - 48) / 2;
		DrawStickRadar(g, new Rectangle(18, 186, halfW, 180), "Left Stick (Drift & Circularity)", lx, ly, lMaxSector, fBold, fSub);
		DrawStickRadar(g, new Rectangle(30 + halfW, 186, halfW, 180), "Right Stick (Drift & Circularity)", rx, ry, rMaxSector, fBold, fSub);

		// Sparkline card
		Rectangle graphRect = new Rectangle(18, 378, w - 36, h - 394);
		FillRoundRect(g, bCard, pEdge, graphRect, 10);
		g.DrawString("Live Controller Polling Rate History (Hz)", fBold, bGray, graphRect.X + 12, graphRect.Y + 8);

		double[] hist = hzHistory.ToArray();
		double maxSeen = hist.Length > 0 ? Math.Max(peakHz, hist.Max()) : 250.0;
		double maxHz = ChooseScaleCeiling(maxSeen);

		float gx = graphRect.X + 10;
		float gw = graphRect.Width - 20;
		float gBottom = graphRect.Bottom - 10;
		float gh = graphRect.Height - 38;

		// Reference gridlines (250 / 500 / 1k / 2k / 4k / 8k)
		int[] refs = { 250, 500, 1000, 2000, 4000, 8000 };
		using (Pen pGrid = new Pen(Color.FromArgb(42, 42, 48)) { DashStyle = DashStyle.Dot })
		{
			foreach (int r in refs)
			{
				if (r <= maxHz * 0.96 && r >= maxHz * 0.18)
				{
					float y = gBottom - (float)(r / maxHz) * gh;
					g.DrawLine(pGrid, gx, y, gx + gw, y);
					string lbl = r >= 1000 ? ((r / 1000) + "k") : r.ToString();
					g.DrawString(lbl, fTiny, bGray, gx + gw - 26, y - 13);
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
				using SolidBrush fillBrush = new SolidBrush(Color.FromArgb(44, Purple));
				g.FillPath(fillBrush, fillPath);
			}
			using Pen linePen = new Pen(Purple, 1.8f);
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

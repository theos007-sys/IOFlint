using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class IoHealthSnapshot
{
	public string DriverText = "Drivers: …";
	public bool DriverWarn;
	public string NetText = "Net: …";
	public bool NetWarn;
	public string DiskText = "Disks: …";
	public bool DiskWarn;
}

internal class Map : Control
{
	private class Hit
	{
		public Rectangle R;

		public Action Click;
	}

	private class Wire
	{
		public PointF A;

		public PointF B;

		public Color C;

		public int Hz;

		public float Offset;

		public bool Focus;
	}

	private class Node
	{
		public Port P;

		public Socket S;

		public bool Best;

		public Node Parent;

		public int X;

		public int Y;
	}

	public int Scans;

	public int Ticks;

	public Action Read;

	public Action ToggleHud;

	public Action OpenPollingTester;

	public Action OpenControllerTester;

	public Action OpenKeyboardTester;


	public Action OpenEventLog;


	public Action<string> SafeEject;

	public Action<string> RunVerify;

	public Action<string> RunMalwareScan;

	public Action<bool> AutoScanChanged;

	public Action OpenDriverHealth;

	public Action OpenEthernet;

	public Action OpenStorage;

	private IoHealthSnapshot ioHealth = new IoHealthSnapshot();

	public void UpdateIoHealth(IoHealthSnapshot snap)
	{
		if (snap == null) return;
		ioHealth = snap;
		Rebuild();
		Invalidate();
	}




	private string searchQuery = "";


	public void SetSearchQuery(string q)
	{
		string next = (q ?? "").Trim();
		if (next != searchQuery)
		{
			searchQuery = next;
			Rebuild();
		}
	}

	public bool AlertsEnabled => prefs.AlertsEnabled;

	public bool AutoScanUsb => prefs.AutoScanUsb;

	public void SetAutoScanUsb(bool enabled)
	{
		prefs.AutoScanUsb = enabled;
		prefs.Save();
		Rebuild();
	}

	public double ThrottleAlertMBps => prefs.ThrottleAlertMBps;

	public void SetAlertsEnabled(bool enabled)
	{
		prefs.AlertsEnabled = enabled;
		prefs.Save();
	}


	public Action<string> RunBenchmark;

	public Action<string> ToggleSuspend;

	public Func<string, string, string> PromptNickname;

	private static Color bg = Hex(855311);

	private static Color card = Hex(1315862);

	private static Color line = Hex(2105380);

	private static Color white = Hex(15921908);

	private static Color gray = Hex(9605785);

	private static Color green = Hex(5888648);

	private static Color blue = Hex(4365306);

	private static Color amber = Hex(16757550);

	private static Color red = Hex(16734553);

	private List<Hit> hits = new List<Hit>();

	private List<Wire> wires = new List<Wire>();

	private Dictionary<int, Font> fonts = new Dictionary<int, Font>();

	private Bitmap scene;

	private Graphics g;

	private float scale;

	private float displayDpi;

	private int width;

	private int right;

	private int height;

	private int offset;

	private int grab = -1;

	private bool hovering;

	private Rectangle hoveredHit = Rectangle.Empty;

	private Stopwatch clock = Stopwatch.StartNew();

	private Scan data;

	private bool expanded;

	private string status = "Scanning…";

	private string cpu = "CPU";

	private string detail = "";

	private string detailTitle = "";

	private string signature = "";

	private double expire;

	private bool drawing;

	private UsbSpeedSnapshot speeds = new UsbSpeedSnapshot();

	private string speedDriveSig = "";

	private int speedCardY = -1;

	private int speedCardH;

	private List<Tuple<string, Rectangle>> speedSlots = new List<Tuple<string, Rectangle>>();

	private List<Tuple<string, Rectangle, bool>> controllerSlots = new List<Tuple<string, Rectangle, bool>>();

	private List<Tuple<string, Rectangle>> portRightHits = new List<Tuple<string, Rectangle>>();

	private UserPrefs prefs = UserPrefs.Load();

	private Dictionary<string, string> prevPortIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private Dictionary<string, double> recentChanges = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

	private string pendingScrollPort = "";

	public int PulseCount => wires.Count;

	private int Limit
	{
		get
		{
			if (scene != null)
			{
				return Math.Max(0, scene.Height - base.ClientSize.Height);
			}
			return 0;
		}
	}

	private int Track => Math.Max(1, base.ClientSize.Height - 12);

	private int Thumb => Math.Min(Track, Math.Max(34, (int)((double)Track * (double)base.ClientSize.Height / (double)Math.Max(1, base.ClientSize.Height + Limit))));

	private int ThumbTop => 6 + (int)Math.Round((double)(Track - Thumb) * (double)offset / (double)Math.Max(1, Limit));

	public void CheckScroll()
	{
		Snapshot("dark-scroll.png", 0.5);
		OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 80, 80, -120));
		if (offset <= 0)
		{
			throw new Exception("Mouse wheel did not scroll");
		}
		int y = ThumbTop + 3;
		OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, base.Width - 6, y, 0));
		OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, base.Width - 6, base.Height - 1, 0));
		OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, base.Width - 6, base.Height - 1, 0));
		if (offset != Limit)
		{
			throw new Exception("Scrollbar did not reach end");
		}
		ScrollTo(0);
	}

	public void CheckControls()
	{
		hits[1].Click();
		if (!expanded)
		{
			throw new Exception("Expansion failed");
		}
		hits[4].Click();
		if (detail == "")
		{
			throw new Exception("Inspection failed");
		}
		CloseDetails();
		Toggle();
	}

	private static Color Hex(int x)
	{
		return Color.FromArgb(255, (x >> 16) & 0xFF, (x >> 8) & 0xFF, x & 0xFF);
	}

	public Map(float dpi)
	{
		displayDpi = (scale = dpi);
		DoubleBuffered = true;
		BackColor = bg;
		base.TabStop = true;
		SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, value: true);
		try
		{
			cpu = Convert.ToString(Registry.GetValue("HKEY_LOCAL_MACHINE\\HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString", "CPU")).Trim();
		}
		catch
		{
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			if (scene != null)
			{
				scene.Dispose();
			}
			foreach (Font value in fonts.Values)
			{
				value.Dispose();
			}
		}
		base.Dispose(disposing);
	}

	public void Status(string s)
	{
		status = s;
		expire = clock.Elapsed.TotalSeconds + 3.0;
		Invalidate();
	}

	public void UpdateData(Scan s, bool manual)
	{
		Scans++;
		string text = string.Join("|", s.Controllers.Select((Controller c) => c.Key + c.Name + c.Route + c.Partial + string.Join(",", c.All.Select((Port p) => p.Path + p.Status + p.Id + p.Name + p.Hz + p.Iso + p.Ma + p.Speed + p.Companion + p.External + p.Fast)))) + string.Join("/", s.Notes) + s.Suspend;
		bool flag = text != signature;
		data = s;
		status = "";
		Dictionary<string, string> curPorts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (Controller c in s.Controllers)
		{
			foreach (Port p in c.All.Where((Port x) => !string.IsNullOrEmpty(x.Path)))
			{
				curPorts[p.Path] = p.Status + ":" + p.Id;
			}
		}
		if (prevPortIds.Count > 0)
		{
			double until = clock.Elapsed.TotalSeconds + 8.0;
			foreach (KeyValuePair<string, string> kv in curPorts)
			{
				if ((!prevPortIds.TryGetValue(kv.Key, out string oldVal) || oldVal != kv.Value) && kv.Value.StartsWith("1:"))
				{
					recentChanges[kv.Key] = until;
					if (string.IsNullOrEmpty(pendingScrollPort))
					{
						pendingScrollPort = kv.Key;
					}
				}
			}
		}
		prevPortIds = curPorts;
		if (flag || manual)
		{
			if (flag && signature != "")
			{
				CloseDetails();
				Status(string.IsNullOrEmpty(pendingScrollPort) ? "USB map updated" : ("Device updated at " + pendingScrollPort));
			}
			else if (manual && signature != "")
			{
				Status("Scan complete");
			}
			signature = text;
			Rebuild();
		}
	}

	public void UpdateSpeeds(UsbSpeedSnapshot snap)
	{
		speeds = snap ?? new UsbSpeedSnapshot();
		string sig = string.Join("|", speeds.Drives.Select((UsbDriveSpeed d) => d.Key + ":" + d.Letters));
		if (sig != speedDriveSig && data != null)
		{
			speedDriveSig = sig;
			Rebuild();
		}
		else
		{
			Invalidate();
		}
	}

	public void Toggle()
	{
		expanded = !expanded;
		Rebuild();
	}

	public void CloseDetails()
	{
		detail = "";
		Invalidate();
	}

	private void Inspect(string name, string info)
	{
		detailTitle = name;
		detail = info;
		Invalidate();
	}

	protected override void OnSizeChanged(EventArgs e)
	{
		base.OnSizeChanged(e);
		if (data != null)
		{
			Rebuild();
		}
	}

	private void ScrollTo(int y)
	{
		offset = Math.Max(0, Math.Min(Limit, y));
		Invalidate();
	}

	protected override void OnMouseWheel(MouseEventArgs e)
	{
		if (detail == "")
		{
			ScrollTo(offset - (int)Math.Round((double)((float)e.Delta * scale) * 0.82));
		}
		base.OnMouseWheel(e);
	}

	protected override bool ProcessCmdKey(ref Message m, Keys key)
	{
		if (detail == "")
		{
			switch (key)
			{
			case Keys.Next:
				ScrollTo(offset + Track - 24);
				return true;
			case Keys.Prior:
				ScrollTo(offset - Track + 24);
				return true;
			case Keys.Home:
				ScrollTo(0);
				return true;
			case Keys.End:
				ScrollTo(Limit);
				return true;
			case Keys.Down:
				ScrollTo(offset + 40);
				return true;
			case Keys.Up:
				ScrollTo(offset - 40);
				return true;
			}
		}
		return base.ProcessCmdKey(ref m, key);
	}

	private Point Local(Point p)
	{
		return new Point((int)((float)p.X / scale), (int)((float)(p.Y + offset) / scale));
	}

	private bool Rail(int x)
	{
		if (Limit > 0)
		{
			return (float)x >= (float)base.ClientSize.Width - 15f * scale;
		}
		return false;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		hovering = Rail(e.X);
		if (grab >= 0)
		{
			ScrollTo((int)Math.Round((double)(e.Y - 6 - grab) * (double)Limit / (double)Math.Max(1, Track - Thumb)));
			return;
		}
		Point pos = Local(e.Location);
		Hit matched = (detail == "") ? hits.LastOrDefault((Hit h) => h.R.Contains(pos)) : null;
		Rectangle nextHover = matched != null ? matched.R : Rectangle.Empty;
		if (nextHover != hoveredHit)
		{
			hoveredHit = nextHover;
			Invalidate();
		}
		Cursor = ((detail != "" || matched != null) ? Cursors.Hand : Cursors.Default);
	}

	protected override void OnMouseLeave(EventArgs e)
	{
		hovering = false;
		if (hoveredHit != Rectangle.Empty)
		{
			hoveredHit = Rectangle.Empty;
			Invalidate();
		}
		base.OnMouseLeave(e);
	}

	protected override void OnMouseCaptureChanged(EventArgs e)
	{
		if (!base.Capture)
		{
			grab = -1;
		}
		base.OnMouseCaptureChanged(e);
	}

	protected override void OnMouseUp(MouseEventArgs e)
	{
		grab = -1;
		base.Capture = false;
		base.OnMouseUp(e);
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		Focus();
		if (detail != "")
		{
			CloseDetails();
		}
		else if (Rail(e.X))
		{
			if (e.Y >= ThumbTop && e.Y < ThumbTop + Thumb)
			{
				grab = e.Y - ThumbTop;
				base.Capture = true;
			}
			else
			{
				ScrollTo(offset + ((e.Y >= ThumbTop) ? 1 : (-1)) * (Track - 24));
			}
		}
		else if (e.Button == MouseButtons.Right)
		{
			Point pos = Local(e.Location);
			Tuple<string, Rectangle> pr = portRightHits.LastOrDefault((Tuple<string, Rectangle> h) => h.Item2.Contains(pos));
			if (pr != null && PromptNickname != null)
			{
				string curNick = prefs.GetNickname(pr.Item1);
				string nextNick = PromptNickname(pr.Item1, curNick);
				if (nextNick != null)
				{
					prefs.SetNickname(pr.Item1, nextNick);
					Status(string.IsNullOrWhiteSpace(nextNick) ? ("Cleared label for " + pr.Item1) : ("Labeled " + pr.Item1 + " as " + nextNick.Trim()));
					Rebuild();
				}
			}
		}
		else
		{
			Point pos = Local(e.Location);
			hits.LastOrDefault((Hit h) => h.R.Contains(pos))?.Click();
		}
	}

	private void Bind(int x, int y, int w, int h, Action click)
	{
		hits.Add(new Hit
		{
			R = new Rectangle(x, y, w, h),
			Click = click
		});
	}

	private Font F(int size, bool bold)
	{
		int key = (bold ? (-size) : size);
		if (!fonts.ContainsKey(key))
		{
			fonts[key] = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
		}
		return fonts[key];
	}

	private void T(string text, int x, int y, int w, int h, Color color, int size = 12, bool bold = false, bool wrap = false, bool center = false)
	{
		if (w < 2)
		{
			return;
		}
		using SolidBrush brush = new SolidBrush(color);
		using StringFormat stringFormat = new StringFormat();
		stringFormat.Trimming = StringTrimming.EllipsisCharacter;
		if (!wrap)
		{
			stringFormat.FormatFlags = StringFormatFlags.NoWrap;
		}
		stringFormat.Alignment = (center ? StringAlignment.Center : StringAlignment.Near);
		stringFormat.LineAlignment = ((!wrap) ? StringAlignment.Center : StringAlignment.Near);
		g.DrawString(text, F(size, bold), brush, new RectangleF(x, y, w, h), stringFormat);
	}

	private void Box(int x, int y, int w, int h, int r, Color fill, Color edge)
	{
		using GraphicsPath graphicsPath = new GraphicsPath();
		int num = r * 2;
		graphicsPath.AddArc(x, y, num, num, 180f, 90f);
		graphicsPath.AddArc(x + w - num, y, num, num, 270f, 90f);
		graphicsPath.AddArc(x + w - num, y + h - num, num, num, 0f, 90f);
		graphicsPath.AddArc(x, y + h - num, num, num, 90f, 90f);
		graphicsPath.CloseFigure();
		using (SolidBrush brush = new SolidBrush(fill))
		{
			g.FillPath(brush, graphicsPath);
		}
		if (edge.A != 0)
		{
			using (Pen pen = new Pen(edge))
			{
				g.DrawPath(pen, graphicsPath);
				return;
			}
		}
	}

	private void Dot(float x, float y, float radius, Color c)
	{
		using SolidBrush brush = new SolidBrush(c);
		g.FillEllipse(brush, x - radius, y - radius, 2f * radius, 2f * radius);
	}

	private int Badge(string text, int end, int cy, Color c)
	{
		int num = (int)g.MeasureString(text, F(12, bold: true)).Width + 25;
		Box(end - num, cy - 12, num, 24, 12, Color.FromArgb(47, c), Color.Transparent);
		Dot(end - num + 11, cy, 3f, c);
		T(text, end - num + 18, cy - 12, num - 19, 24, white, 12, bold: true);
		return end - num;
	}

	private void Btn(string label, int x, int w, Action click, bool accent = false)
	{
		Box(x, 54, w, 32, 6, accent ? Color.FromArgb(20, 42, 30) : Hex(1513241), accent ? Color.FromArgb(110, green) : Hex(3158068));
		T(label, x, 54, w, 32, accent ? green : white, 12, bold: accent, wrap: false, center: true);
		Bind(x, 54, w, 32, click);
	}

	private static PointF Along(Wire a, double t)
	{
		double num = 1.0 - t;
		return new PointF((float)((double)a.A.X + (double)(a.B.X - a.A.X) * (3.0 * num * num * t * 0.46 + 3.0 * num * t * t * 0.54 + t * t * t)), (float)((double)a.A.Y + (double)(a.B.Y - a.A.Y) * (3.0 * num * t * t + t * t * t)));
	}

	private void Link(int x, int y, int xx, int yy, Color c, int rate, bool strong)
	{
		float num = xx - x;
		Wire wire = new Wire();
		wire.A = new PointF(x, y);
		wire.B = new PointF(xx, yy);
		wire.Hz = rate;
		wire.C = c;
		wire.Offset = (float)wires.Count * 0.371f % 1f;
		wire.Focus = strong;
		Wire item = wire;
		wires.Add(item);
		using (GraphicsPath graphicsPath = new GraphicsPath())
		{
			graphicsPath.AddBezier(x, y, (float)x + num * 0.46f, y, (float)x + num * 0.54f, yy, xx, yy);
			if (strong)
			{
				using Pen pen = new Pen(Color.FromArgb(28, c), 7f);
				g.DrawPath(pen, graphicsPath);
			}
			using Pen pen2 = new Pen(Color.FromArgb(strong ? 190 : 95, c), strong ? 2.2f : 1.25f);
			g.DrawPath(pen2, graphicsPath);
		}
		Dot(xx, yy, 5f, Color.FromArgb(46, c));
		Dot(xx, yy, 2.3f, c);
	}

	private static string Speed(Port p)
	{
		return p.Speed switch
		{
			"Low" => "1.5 Mbps", 
			"Full" => "12 Mbps", 
			"High" => "480 Mbps", 
			"SuperSpeed" => "5 Gbps", 
			"SuperSpeed+" => "10+ Gbps", 
			_ => "", 
		};
	}

	private static string Join(params string[] values)
	{
		return string.Join("  ·  ", values.Where((string x) => !string.IsNullOrEmpty(x)));
	}

	private static string Power(Port p)
	{
		if (p.Ma < 0)
		{
			return "";
		}
		return p.Ma + " mA";
	}

	private static string Rate(Port p)
	{
		if (p.Hz <= 0)
		{
			return "";
		}
		return p.Hz + " Hz";
	}

	private static string Place(Port p)
	{
		if (p.Depth <= 0)
		{
			if (!(p.Panel != ""))
			{
				if (p.External != false)
				{
					return "Root port";
				}
				return "Internal";
			}
			return p.Panel;
		}
		return "External hub (+" + p.Depth + " hop" + ((p.Depth == 1) ? "" : "s") + ")";
	}

	private static string Grade(Port p, Controller c)
	{
		if (p.Depth <= 0)
		{
			if (c.Base != 100)
			{
				if (!c.Partial && c.Base != 40)
				{
					return "Good";
				}
				return "Check";
			}
			return "Optimal";
		}
		return "Hub hop";
	}

	private static Color RouteColor(Controller c)
	{
		if (c.Base < 80)
		{
			if (c.Base != 40)
			{
				return blue;
			}
			return gray;
		}
		return green;
	}

	private void Tree(List<Node> rows, Port p, Node parent)
	{
		if (p.Status == 0)
		{
			return;
		}
		Node node = new Node();
		node.P = p;
		node.Parent = parent;
		Node node2 = node;
		rows.Add(node2);
		foreach (Port child in p.Children)
		{
			Tree(rows, child, node2);
		}
	}

	private List<Node> Rows(Controller c, Socket best)
	{
		List<Node> list = new List<Node>();
		foreach (Port p in c.Ports)
		{
			List<Socket> sockets = data.Sockets;
			Func<Socket, bool> predicate = (Socket x) => x.C == c && x.A == p;
			Socket socket = sockets.FirstOrDefault(predicate);
			if (socket != null && socket.Free && (expanded || socket == best))
			{
				list.Add(new Node
				{
					S = socket,
					Best = (socket == best),
					P = p
				});
			}
			else if (p.Status != 0)
			{
				Tree(list, p, null);
			}
		}
		return list;
	}

	private void Rebuild()
	{
		if (drawing || data == null)
		{
			return;
		}
		drawing = true;
		try
		{
			hits.Clear();
			wires.Clear();
			speedSlots.Clear();
			controllerSlots.Clear();
			portRightHits.Clear();
			scale = Math.Min(displayDpi, Math.Max(0.5f, (float)base.ClientSize.Width / 940f));
			width = Math.Max(940, (int)((float)base.ClientSize.Width / scale));
			right = width - 19;
			Socket best = data.Ranked.FirstOrDefault();
			var list = data.Controllers.Select((Controller c) => new
			{
				C = c,
				Rows = Rows(c, best)
			}).ToList();
			var list2 = data.Controllers.SelectMany((Controller c) => from p in c.Devices
				where p.LikelyMouse
				select new
				{
					C = c,
					P = p
				}).ToList();
			if (list2.Count == 0)
			{
				list2 = data.Controllers.SelectMany((Controller c) => from p in c.Devices
					where p.Mouse
					select new
					{
						C = c,
						P = p
					}).ToList();
			}
			int num = Math.Max(225, list.Sum(a => Math.Max(2, a.Rows.Count) * 60 + 24) + 105);
			speedCardH = 59 + Math.Max(1, speeds.Drives.Count) * 94;
			int num2 = 59 + Math.Max(1, list2.Count) * 108;
			int stripOff = 44;
			height = num + stripOff + speedCardH + 18 + num2 + 378;
			if (scene != null)
			{
				scene.Dispose();
			}
			scene = new Bitmap((int)Math.Ceiling((float)width * scale), (int)Math.Ceiling((float)height * scale));
			using (g = Graphics.FromImage(scene))
			{
				g.ScaleTransform(scale, scale);
				g.SmoothingMode = SmoothingMode.AntiAlias;
				g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
				g.Clear(bg);
				for (int i = width / 5; i < width; i += 8)
				{
					for (int j = 0; j < 110; j += 8)
					{
						Dot(i, j, 0.85f, Color.FromArgb(6 + 35 * i / width, green));
					}
				}
				T("IOFlint", 16, 14, width - 290, 37, white, 24, bold: true);
				T("Ctrl+F Search · Ctrl+Shift+U Mini HUD", 17, 53, Math.Max(220, right - 406), 32, gray, 12);
				Btn("HUD", right - 380, 44, delegate { ToggleHud?.Invoke(); });
				Btn("Mouse", right - 330, 54, delegate { OpenPollingTester?.Invoke(); });
				Btn("Pad", right - 270, 42, delegate { OpenControllerTester?.Invoke(); });
				Btn("Keys", right - 222, 44, delegate { OpenKeyboardTester?.Invoke(); });
				Btn("Events", right - 172, 54, delegate { OpenEventLog?.Invoke(); });
				Btn(expanded ? "Act" : "All", right - 112, 42, Toggle);
				Btn("Rescan", right - 64, 64, delegate
				{
					if (Read != null)
					{
						Read();
					}
				}, accent: true);
				// All-I/O Health Strip (3 clickable diagnostic pills)
				var pills = new Tuple<string, bool, Action>[]
				{
					Tuple.Create(ioHealth.DriverText, ioHealth.DriverWarn, (Action)delegate { OpenDriverHealth?.Invoke(); }),
					Tuple.Create(ioHealth.NetText, ioHealth.NetWarn, (Action)delegate { OpenEthernet?.Invoke(); }),
					Tuple.Create(ioHealth.DiskText, ioHealth.DiskWarn, (Action)delegate { OpenStorage?.Invoke(); })
				};
				int stripTotalW = right - 15;
				int pillGap = 8;
				int pillW = (stripTotalW - pillGap * (pills.Length - 1)) / pills.Length;
				for (int pi = 0; pi < pills.Length; pi++)
				{
					int px = 15 + pi * (pillW + pillGap);
					int pw = (pi == pills.Length - 1) ? (right - px) : pillW;
					string pText = pills[pi].Item1 ?? "—";
					bool pWarn = pills[pi].Item2;
					bool pNeutral = pText.EndsWith("—") || pText.EndsWith("…") || pText.EndsWith("None");
					Color dotCol = pWarn ? amber : (pNeutral ? gray : green);
					Color bdrCol = pWarn ? Color.FromArgb(145, amber) : (pNeutral ? line : Color.FromArgb(70, green));
					Color txtCol = pWarn ? amber : (pNeutral ? gray : white);
					Box(px, 96, pw, 36, 8, card, bdrCol);
					Dot(px + 13, 114, 3.2f, dotCol);
					T(pText, px + 23, 96, Math.Max(40, pw - 27), 36, txtCol, 11, bold: true, wrap: false, center: false);
					Action act = pills[pi].Item3;
					Bind(px, 96, pw, 36, act);
				}

				Box(15, 105 + stripOff, right - 15, num, 12, bg, line);
				T("Live Port Map", 31, 117 + stripOff, 200, 30, white, 14, bold: true);
				int num3 = Badge("Hub Hop", right - 16, 132 + stripOff, red);
				num3 = Badge("Chipset", num3 - 8, 132 + stripOff, blue);
				Badge("CPU Direct", num3 - 8, 132 + stripOff, green);
				for (int k = 42; k < right - 28; k += 26)
				{
					for (int l = 166 + stripOff; l < num + stripOff + 53; l += 26)
					{
						Dot(k, l, 0.65f, Hex(2368551));
					}
				}
				int num4 = 174 + stripOff;
				foreach (var item in list)
				{
					int num5 = Math.Max(2, item.Rows.Count) * 60;
					DrawGroup(item.C, item.Rows, num4, num5);
					num4 += num5 + 24;
				}
				if (list.Count == 0)
				{
					T("No USB controller available. Press F5 to retry.", 36, 185 + stripOff, width - 85, 48, amber, 14);
				}
				T(data.Notes.Any() ? data.Notes.First() : "Click any node for details · Right-click a port to label it · Plug/move a device to highlight.", 30, num + stripOff + 59, Math.Max(200, width - 525), 32, data.Notes.Any() ? amber : gray);
				// Inline Save/Clear Baseline pill
				string baseLbl = prefs.HasBaseline ? "Clear baseline" : "Save baseline";
				int baseX = right - 472;
				Box(baseX, num + stripOff + 62, 108, 25, 6, Hex(1513241), prefs.HasBaseline ? amber : Hex(3158068));
				T(baseLbl, baseX, num + stripOff + 62, 108, 25, prefs.HasBaseline ? amber : white, 11, bold: true, wrap: false, center: true);
				Bind(baseX, num + stripOff + 62, 108, 25, delegate
				{
					if (prefs.HasBaseline)
					{
						prefs.ClearBaseline();
						Status("Saved baseline cleared");
					}
					else
					{
						prefs.SaveBaseline(data);
						Status("USB baseline saved (" + prefs.Baseline.Count + " ports)");
					}
					Rebuild();
				});
				// Inline USB Selective Suspend toggle pill
				int susX = right - 354;
				bool susOn = string.Equals(data.Suspend, "Enabled", StringComparison.OrdinalIgnoreCase);
				Box(susX, num + stripOff + 62, 182, 25, 6, Hex(1513241), susOn ? amber : Hex(3158068));
				T("USB Suspend: " + data.Suspend, susX, num + stripOff + 62, 182, 25, susOn ? amber : green, 11, bold: true, wrap: false, center: true);
				Bind(susX, num + stripOff + 62, 182, 25, delegate
				{
					ToggleSuspend?.Invoke(data.Suspend);
				});
				Dot(right - 160, num + stripOff + 75, 3f, green);
				T("Live   " + data.Time.ToString("hh:mm:ss tt"), right - 152, num + stripOff + 59, 148, 32, gray, 12, bold: false, wrap: false);
				speedCardY = num + stripOff + 124;
				Box(15, speedCardY, right - 15, speedCardH, 12, bg, line);
				T("Live USB Write Speed", 31, speedCardY + 12, 200, 30, white, 14, bold: true);
				int asX = 210;
				bool asOn = prefs.AutoScanUsb;
				Box(asX, speedCardY + 14, 134, 24, 6, Hex(1513241), asOn ? Color.FromArgb(90, green) : Hex(3158068));
				T(asOn ? "Auto-Scan: ON" : "Auto-Scan: OFF", asX, speedCardY + 14, 134, 24, asOn ? green : gray, 11, bold: true, wrap: false, center: true);
				Bind(asX, speedCardY + 14, 134, 24, delegate
				{
					bool next = !prefs.AutoScanUsb;
					SetAutoScanUsb(next);
					AutoScanChanged?.Invoke(next);
					Status(next ? "Auto malware scan on new USB drives enabled" : "Auto malware scan disabled");
				});
				int speedRowY = speedCardY + 51;
				foreach (UsbDriveSpeed drv in speeds.Drives)
				{
					UsbDriveSpeed dRef = drv;
					Rectangle slot = new Rectangle(31, speedRowY, right - 47, 84);
					Box(slot.X, slot.Y, slot.Width, slot.Height, 8, card, line);
					speedSlots.Add(Tuple.Create(dRef.Key, slot));
					Bind(slot.X, slot.Y, slot.Width, slot.Height, delegate
					{
						UsbDriveSpeed cur = speeds.Drives.FirstOrDefault((UsbDriveSpeed x) => x.Key == dRef.Key) ?? dRef;
						string portLine = string.IsNullOrEmpty(cur.PortPath) ? "Port: unmapped" : ("Port: " + cur.PortPath + " (" + cur.LinkSpeed + ")");
						string warnLine = string.IsNullOrEmpty(cur.Bottleneck) ? "" : ("\nWarning: " + cur.Bottleneck);
						string benchLine = (string.IsNullOrEmpty(cur.BenchSummary) ? "" : ("\n" + cur.BenchSummary)) + (string.IsNullOrEmpty(cur.ScanDetail) ? "" : ("\n\nMalware Scan:\n" + cur.ScanDetail));
						string smartLine = (cur.TempC > 0 ? (cur.TempC + "°C") : "") + (!string.IsNullOrEmpty(cur.SmartHealth) ? (" · Health " + cur.SmartHealth) : "");
						Inspect(cur.Model, Join(cur.Letters, cur.Capacity, cur.Protocol, portLine, smartLine) + "\n\nLive write speed:   " + UsbSpeedMonitor.FormatSpeed(cur.WriteBps) + "\nLive read speed:    " + UsbSpeedMonitor.FormatSpeed(cur.ReadBps) + "\nSession peak write: " + UsbSpeedMonitor.FormatSpeed(cur.PeakWriteBps) + warnLine + benchLine);
					});
					int ejX = slot.Right - 64;
					int ejY = slot.Y + 29;
					Box(ejX, ejY, 52, 26, 6, Hex(1513241), Hex(3158068));
					T("Eject", ejX, ejY, 52, 26, amber, 11, bold: true, wrap: false, center: true);
					Bind(ejX, ejY, 52, 26, delegate
					{
						SafeEject?.Invoke(dRef.Key);
					});
					if (!string.IsNullOrEmpty(dRef.FirstRoot))
					{
						int vx = ejX - 54;
						int vy = slot.Y + 29;
						Box(vx, vy, 48, 26, 6, card, line);
						T("Check", vx, vy, 48, 26, blue, 11, bold: true, wrap: false, center: true);
						Bind(vx, vy, 48, 26, delegate
						{
							RunVerify?.Invoke(dRef.Key);
						});
						int bx = vx - 54;
						int by = slot.Y + 29;
						Box(bx, by, 48, 26, 6, card, line);
						T("Bench", bx, by, 48, 26, white, 11, bold: true, wrap: false, center: true);
						Bind(bx, by, 48, 26, delegate
						{
							RunBenchmark?.Invoke(dRef.Key);
						});
						int sx = bx - 54;
						int sy = slot.Y + 29;
						Box(sx, sy, 48, 26, 6, card, line);
						T("Scan", sx, sy, 48, 26, green, 11, bold: true, wrap: false, center: true);
						Bind(sx, sy, 48, 26, delegate
						{
							RunMalwareScan?.Invoke(dRef.Key);
						});
					}
					speedRowY += 94;
				}
				int num6 = speedCardY + speedCardH + 18;
				Box(15, num6, right - 15, num2, 12, bg, line);
				T("Mouse Health & Recommendations", 31, num6 + 12, 440, 30, white, 14, bold: true);
				int num7 = num6 + 51;
				if (list2.Count == 0)
				{
					T("No mouse interface detected. Click All to inspect composite receivers.", 36, num7, width - 90, 70, gray, 13);
				}
				foreach (var item2 in list2)
				{
					Port p2 = item2.P;
					Controller c2 = item2.C;
					Box(31, num7, right - 47, 97, 8, card, line);
					Box(47, num7 + 17, 9, 13, 4, Color.Transparent, green);
					Dot(51.5f, num7 + 21, 1f, green);
					T(p2.Name, 64, num7 + 8, width - 220, 30, white, 13, bold: true);
					Badge(Grade(p2, c2), right - 30, num7 + 23, (p2.Depth > 0) ? red : green);
					T(Join(c2.Route, "Port " + p2.Path, Rate(p2) + ((p2.Hz > 0) ? (" (~" + 1000000 / p2.Hz + " µs)") : ""), Power(p2)), 44, num7 + 38, width - 100, 22, gray);
					T(Report.ForDevice(data, c2, p2).Split(new string[1] { "hops. " }, StringSplitOptions.None).Last(), 44, num7 + 62, width - 100, 25, white);
					Bind(31, num7, right - 47, 97, delegate
					{
						DeviceDetails(c2, p2);
					});
					num7 += 108;
				}
				Guide(num6 + num2 + 18);
			}
			ScrollTo(offset);
		}
		finally
		{
			drawing = false;
		}
	}

	private bool HasRfInterference(Controller c, Port p)
	{
		return p.IsWirelessDongle && c.Devices.Any(d => d != p && !d.Hub && !string.IsNullOrEmpty(d.Speed) && d.Speed.StartsWith("SuperSpeed", StringComparison.OrdinalIgnoreCase));
	}

	private bool HasAudioStorageContention(Controller c, Port p)
	{
		if (!(p.Audio || p.Iso) || p.Hub || speeds == null || speeds.Drives == null) return false;
		return speeds.Drives.Any(d => string.Equals(d.ControllerKey, c.Key, StringComparison.OrdinalIgnoreCase));
	}

	private void DeviceDetails(Controller c, Port p)
	{
		string specLine = Join(p.UsbSpecText, Speed(p), p.SelfPowered.HasValue ? (p.SelfPowered.Value ? "Self-Powered" : "Bus-Powered") : "", Power(p));
		string pollLine = p.BInterval > 0 ? ("bInterval = " + p.BInterval + " (" + Rate(p) + ")") : Rate(p);
		string tierLine = p.Depth == 0 ? "Direct Root Port (Tier 0)" : ("External Hub Tier " + p.Depth + " / 5" + (p.Depth >= 4 ? "  ⚠ Near 5-hub USB limit" : ""));
		List<string> lines = new List<string>
		{
			Join(p.Path, p.Id, c.Route),
			Join(Place(p), specLine),
			Join(pollLine, tierLine),
			Join(p.Mouse ? "Mouse HID" : "", p.Keyboard ? "Keyboard HID" : "", p.Audio ? "USB Audio" : "", p.Iso ? "Isochronous" : "", p.Hub ? "USB hub" : "")
		};
		if (!string.IsNullOrEmpty(p.AudioMode))
		{
			lines.Add("Audio Mode: " + p.AudioMode + (p.AudioLowQuality ? "  ⚠ Low-quality Hands-Free mode" : ""));
		}
		if (HasAudioStorageContention(c, p))
		{
			lines.Add("⚠ Audio Contention: Shares this USB controller with an active USB storage drive — move audio or storage to another controller if you hear crackles/dropouts.");
		}
		if (p.IsUsb2Fallback)
		{
			lines.Add("⚠ USB 2.0 Fallback (Check Cable): This USB 3.x-capable device negotiated USB 2.0 High-Speed (480 Mbps) on a USB 3.x port. Try a certified USB 3.x data cable or flip/reseat the USB-C connector.");
		}
		if (HasRfInterference(c, p))
		{
			lines.Add("⚠ 2.4 GHz RF Interference Risk: Wireless dongle shares this controller with an active USB 3.x SuperSpeed device. Move the receiver to a USB 2.0 port or short USB 2.0 extension.");
		}
		lines.Add(p.Hub ? "Connected devices appear on the indented branches." : Report.ForDevice(data, c, p));
		lines.Add("Hz is estimated from hardware bInterval. mA is declared max draw, not live current.");
		Inspect(p.Name, string.Join("\n", lines.Where(x => !string.IsNullOrEmpty(x))));
	}

	private void DrawGroup(Controller c, List<Node> rows, int top, int h)
	{
		int num = top + h / 2 - 5;
		int num2 = (int)((double)width * 0.264);
		int num3 = (int)((double)width * 0.219);
		int num4 = (int)((double)width * 0.555);
		int num5 = num2 - 114;
		Color color = RouteColor(c);
		Link(40 + num5, num, num2, num, color, 0, strong: false);
		int num6 = (40 + num5 + num2) / 2;
		Box(num6 - 23, num - 12, 46, 24, 12, bg, Color.FromArgb(140, color));
		T((c.Base == 60) ? "PCH" : "PCIe", num6 - 23, num - 12, 46, 24, color, 11, bold: false, wrap: false, center: true);
		int num7 = 0;
		foreach (Node row in rows)
		{
			Port p3 = row.P;
			row.Y = top + num7++ * 60 + 25;
			row.X = num4 + Math.Min(3, p3.Depth) * 46;
			bool likelyMouse = p3.LikelyMouse;
			Color c2 = (row.Best ? green : ((row.S != null) ? gray : ((p3.Depth > 0) ? red : (likelyMouse ? green : color))));
			if (row.Parent != null)
			{
				Link(row.Parent.X + 23, row.Parent.Y + 25, row.X, row.Y, c2, p3.Hz, likelyMouse);
			}
			else
			{
				Link(num2 + num3, num, row.X, row.Y, c2, p3.Hz, likelyMouse || row.Best);
			}
		}
		Box(40, num - 47, num5, 94, 11, bg, Hex(1338929));
		Box(54, num - 28, 10, 10, 2, Color.Transparent, green);
		Box(57, num - 25, 4, 4, 1, green, Color.Transparent);
		using (Pen pen = new Pen(green))
		{
			for (int i = 0; i < 3; i++)
			{
				int num8 = i * 3 + 2;
				g.DrawLine(pen, 54 + num8, num - 30, 54 + num8, num - 28);
				g.DrawLine(pen, 54 + num8, num - 18, 54 + num8, num - 16);
				g.DrawLine(pen, 52, num - 28 + num8, 54, num - 28 + num8);
				g.DrawLine(pen, 64, num - 28 + num8, 66, num - 28 + num8);
			}
		}
		string text = cpu.Replace("(R)", "").Replace("(TM)", "").Replace("12th Gen ", "")
			.Replace("13th Gen ", "")
			.Replace("14th Gen ", "");
		T("CPU", 71, num - 35, 80, 24, green, 12, bold: true);
		T(text, 51, num - 12, num5 - 19, 24, white, 12, bold: true);
		T("PCIe Root", 51, num + 12, num5 - 18, 22, gray);
		Bind(40, num - 47, num5, 94, delegate
		{
			Inspect("CPU • PCIe root", cpu + "\n\n" + data.Controllers.Count + " USB host controllers detected.\nUSB selective suspend on AC power is " + data.Suspend.ToLowerInvariant() + ".\nRouting labels are inferred from PCI location and ancestry.");
		});
		Box(num2, num - 38, num3, 76, 11, bg, Color.FromArgb(140, color));
		controllerSlots.Add(Tuple.Create(c.Key, new Rectangle(num2, num - 38, num3, 76), c.Devices.Any((Port d) => d.Mouse)));
		T(c.Route, num2 + 11, num - 32, num3 - 98, 23, color, 12, bold: true);
		T(c.PciId, num2 + num3 - 84, num - 32, 80, 23, gray, 11);
		T(c.Route + " xHCI", num2 + 11, num - 9, num3 - 18, 21, white, 12, bold: true);
		List<Port> list = c.All.Where((Port p) => p.Status == 1).ToList();
		string power = ((list.Count > 0 && list.All((Port p) => p.Ma >= 0)) ? (list.Sum((Port p) => p.Ma) + " mA") : "");
		T(Join(c.Count + " devices", data.Ranked.Count((Socket s) => s.C == c) + " open", power, c.Partial ? "Partial" : c.Label), num2 + 11, num + 9, num3 - 16, 20, gray, 11);
		int totalMa = list.Where((Port p) => p.Ma > 0).Sum((Port p) => p.Ma);
		int budgetMa = Math.Max(900, Math.Max(1, c.Ports.Count) * 500);
		float pRatio = Math.Min(1f, (float)totalMa / (float)budgetMa);
		int barW = num3 - 22;
		Box(num2 + 11, num + 30, barW, 4, 2, line, Color.Transparent);
		if (pRatio > 0.01f)
		{
			Color pCol = (pRatio >= 0.8f) ? red : ((pRatio >= 0.55f) ? amber : green);
			Box(num2 + 11, num + 30, Math.Max(4, (int)(barW * pRatio)), 4, 2, pCol, Color.Transparent);
		}
		Bind(num2, num - 38, num3, 76, delegate
		{
			Inspect(c.Key + "   " + c.Route, c.Name + "\n" + Join(c.PciId, c.Basis) + "\n\n" + c.Count + " devices, " + c.Iso + " isochronous, " + c.High + " with high-rate interrupt endpoints.\n" + (c.Partial ? "Incomplete scan." : (c.Label + " load. This rating is a weighted count, not measured utilization.")) + "\n" + ((power != "") ? (power + " declared including hubs. Actual current is not measured.") : ""));
		});
		foreach (Node row2 in rows)
		{
			Port p2 = row2.P;
			Socket s2 = row2.S;
			int x = row2.X;
			int y = row2.Y;
			int num9 = right - x - 26;
			bool likelyMouse2 = p2.LikelyMouse;
			bool isRecent = !string.IsNullOrEmpty(p2.Path) && recentChanges.TryGetValue(p2.Path, out double recExp) && clock.Elapsed.TotalSeconds < recExp;
			string drift = (s2 == null) ? prefs.CheckDrift(p2) : "";
			string nick = prefs.GetNickname(p2.Path);
			Color color2 = (isRecent ? green : (row2.Best ? green : ((s2 != null) ? gray : ((p2.Depth > 0) ? red : (likelyMouse2 ? green : ((p2.Hub || p2.Iso) ? amber : gray))))));
			bool searchMatch = !string.IsNullOrEmpty(searchQuery) && (
				(p2.Name != null && p2.Name.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
				(p2.Id != null && p2.Id.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
				(p2.Path != null && p2.Path.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
				(p2.Speed != null && p2.Speed.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
				(!string.IsNullOrEmpty(nick) && nick.IndexOf(searchQuery, StringComparison.OrdinalIgnoreCase) >= 0));
			Color borderCol = searchMatch ? blue : (isRecent ? green : (likelyMouse2 ? Color.FromArgb(170, color2) : line));
			Box(x, y - 25, num9, 50, 8, searchMatch ? Color.FromArgb(26, blue) : bg, borderCol);
			if (!string.IsNullOrEmpty(p2.Path))
			{
				portRightHits.Add(Tuple.Create(p2.Path, new Rectangle(x, y - 25, num9, 50)));
				if (pendingScrollPort == p2.Path)
				{
					pendingScrollPort = "";
					offset = Math.Max(0, (int)((y - 180) * scale));
				}
			}
			string text2 = ((p2.Depth > 0) ? "H" : "P") + p2.Number + ((s2 != null && s2.B != null) ? ("/" + s2.B.Number) : "");
			int num10 = Math.Max(25, (int)g.MeasureString(text2, F(11, bold: true)).Width + 9);
			Box(x + 12, y - 12, num10, 24, 4, Color.FromArgb(34, color2), Color.Transparent);
			T(text2, x + 12, y - 12, num10, 24, white, 11, bold: true, wrap: false, center: true);
			string text3 = (isRecent ? "Just plugged in" : ((drift != "") ? drift : (row2.Best ? "Best Open" : ((s2 != null) ? s2.State : (likelyMouse2 ? ("Mouse · " + Grade(p2, c)) : (p2.Hub ? "Hub" : (p2.Iso ? "Audio / Stream" : "")))))));
			Color badgeCol = (isRecent ? green : ((drift != "") ? amber : color2));
			int num11 = x + num9 - 9;
			if (text3 != "")
			{
				num11 = Badge(text3, num11, y, badgeCol) - 5;
			}
			if (s2 == null && p2.IsUsb2Fallback)
			{
				num11 = Badge("USB 2.0 Fallback", num11, y, red) - 5;
			}
			if (s2 == null && HasRfInterference(c, p2))
			{
				num11 = Badge("2.4G RF Risk", num11, y, amber) - 5;
			}
			if (s2 == null && p2.AudioLowQuality)
			{
				num11 = Badge("16kHz Hands-Free", num11, y, amber) - 5;
			}
			else if (s2 == null && HasAudioStorageContention(c, p2))
			{
				num11 = Badge("Audio Contention", num11, y, amber) - 5;
			}
			if (s2 == null && p2.Depth >= 4)
			{
				num11 = Badge("Tier " + p2.Depth + "/5", num11, y, red) - 5;
			}
			int num12 = x + num10 + 20;
			string baseName = (s2 != null) ? "Open Port" : ((p2.Name == "") ? "Unavailable" : p2.Name);
			string displayName = string.IsNullOrEmpty(nick) ? baseName : ("[" + nick + "]  " + baseName);
			T(displayName, num12, y - 21, num11 - num12, 21, (s2 != null) ? gray : white, 12, bold: true);
			T((s2 != null) ? Join(c.Route, "0 hub hops", s2.Eligible ? (s2.Score + " pts") : s2.State) : Join(Place(p2), Speed(p2), Rate(p2), Power(p2)), num12, y - 1, num11 - num12, 21, gray);
			Bind(x, y - 25, num9, 50, delegate
			{
				if (s2 == null)
				{
					DeviceDetails(c, p2);
				}
				else
				{
					Inspect("Root port " + s2.Path, Join(c.Name, c.Route) + "\n" + Join(s2.State, s2.Fast ? "USB 3.x capable" : "USB 2 or unknown speed") + "\n\n" + (s2.Eligible ? ("Ranking score   " + s2.Score + " points\n" + c.Base + " base − " + 3 * c.Count + " for connected devices − " + 8 * c.Iso + " for isochronous devices" + (s2.Fast ? " + 5 for USB 3.x" : "") + ".") : "No ranking for this connector.") + "\nA slash joins the two logical sides of a single physical socket.");
				}
			});
		}
	}

	private void Guide(int y)
	{
		Box(15, y, right - 15, 218, 12, bg, line);
		T("Quick Guide", 31, y + 11, 200, 28, white, 14, bold: true);
		string[] array = new string[4] { "1. CPU Direct Root Port", "2. Chipset (PCH) Root Port", "3. External USB Hubs", "4. Audio & Webcam Contention" };
		string[] array2 = new string[4] { "Best", "Good", "Hub hop", "Pro tip" };
		string[] array3 = new string[4]
		{
			"CPU-integrated ports skip the chipset uplink. " + (data.Controllers.Any((Controller c) => c.Base == 100) ? "Look for a direct, open socket on that controller." : "No CPU-direct controller was identified on this scan."),
			"A root port on the chipset avoids external hubs. Ports on the same controller share its resources.",
			"Each external hub adds a hop. Try a motherboard port for a high-polling mouse or receiver.",
			"Audio and video can reserve periodic bandwidth. If you have several controllers, try separating those devices from your mouse."
		};
		Color[] array4 = new Color[4] { green, blue, red, amber };
		int num = (right - 36) / 4;
		for (int i = 0; i < 4; i++)
		{
			int num2 = 31 + i * num;
			Box(num2, y + 48, num - 10, 153, 8, card, line);
			T(array[i], num2 + 10, y + 56, num - 24, 23, white, 12, bold: true);
			T(array3[i], num2 + 10, y + 84, num - 28, 86, gray, 12, bold: false, wrap: true);
			Badge(array2[i], num2 + num - 21, y + 181, array4[i]);
		}
	}

	public void Frame()
	{
		Ticks++;
		if (status != "" && clock.Elapsed.TotalSeconds > expire)
		{
			status = "";
			Invalidate();
		}
		if (scene != null && detail == "")
		{
			Invalidate();
		}
	}

	private void DrawLiveSpeedOverlay(double seconds)
	{
		if (data == null || right <= 0)
		{
			return;
		}
		bool totalActive = speeds.TotalWriteBps >= 10240.0;
		string headerPill = totalActive
			? ("USB Write   " + UsbSpeedMonitor.FormatSpeed(speeds.TotalWriteBps))
			: "USB Write   0.0 MB/s · Idle";
		Badge(headerPill, right, 31, totalActive ? green : gray);

		// Per-controller live bandwidth & mouse contention badge
		foreach (Tuple<string, Rectangle, bool> cslot in controllerSlots)
		{
			double cw = speeds.ControllerWriteBps.TryGetValue(cslot.Item1, out double wv) ? wv : 0.0;
			double cr = speeds.ControllerReadBps.TryGetValue(cslot.Item1, out double rv) ? rv : 0.0;
			double ctot = cw + cr;
			if (ctot >= 100.0 * 1024.0)
			{
				Rectangle crRect = cslot.Item2;
				bool contention = cslot.Item3 && ctot >= 5.0 * 1024.0 * 1024.0;
				string cBadge = contention
					? ("Contention · " + UsbSpeedMonitor.FormatSpeed(ctot))
					: ("I/O " + UsbSpeedMonitor.FormatSpeed(ctot));
				Badge(cBadge, crRect.Right - 4, crRect.Bottom + 13, contention ? amber : green);
			}
		}

		if (speedCardY < 0)
		{
			return;
		}

		if (speeds.Drives.Count == 0)
		{
			Badge("No USB Drive", right - 16, speedCardY + 27, gray);
			string msg = !string.IsNullOrEmpty(speeds.Note)
				? speeds.Note
				: "No USB storage drive detected. Plug in a USB drive and write files to see live write speed (MB/s).";
			T(msg, 36, speedCardY + 56, width - 90, 56, gray, 13);
			return;
		}

		string cardPill = totalActive
			? ("Writing · " + UsbSpeedMonitor.FormatSpeed(speeds.TotalWriteBps))
			: "Idle · 0.0 MB/s";
		Badge(cardPill, right - 16, speedCardY + 27, totalActive ? green : gray);

		foreach (Tuple<string, Rectangle> entry in speedSlots)
		{
			UsbDriveSpeed d = speeds.Drives.FirstOrDefault((UsbDriveSpeed x) => x.Key == entry.Item1);
			if (d == null)
			{
				continue;
			}
			Rectangle r = entry.Item2;
			bool writing = d.WriteBps >= 10240.0;
			Color accent = writing ? green : blue;

			string tag = !string.IsNullOrEmpty(d.Letters)
				? d.Letters.Split(',')[0].Split(' ')[0]
				: ("Disk " + d.DiskIndex);
			int tagW = Math.Max(34, (int)g.MeasureString(tag, F(11, bold: true)).Width + 14);
			Box(r.X + 14, r.Y + 28, tagW, 28, 5, Color.FromArgb(40, accent), Color.Transparent);
			T(tag, r.X + 14, r.Y + 28, tagW, 28, writing ? green : white, 11, bold: true, wrap: false, center: true);

			// Cable grade pill next to drive letter
			int gradeW = 30;
			Color gCol = (d.CableGrade == "A+" || d.CableGrade == "A") ? green : ((d.CableGrade == "B" || d.CableGrade == "C") ? blue : ((d.CableGrade == "D") ? amber : red));
			Box(r.X + 14 + tagW + 6, r.Y + 28, gradeW, 28, 5, Color.FromArgb(40, gCol), Color.Transparent);
			T(string.IsNullOrEmpty(d.CableGrade) ? "—" : d.CableGrade, r.X + 14 + tagW + 6, r.Y + 28, gradeW, 28, gCol, 11, bold: true, wrap: false, center: true);

			int benchReserve = string.IsNullOrEmpty(d.FirstRoot) ? 66 : 230;
			int metricsW = 192;
			int sparkW = Math.Max(95, Math.Min(165, r.Width - 700));
			int metricsX = r.Right - benchReserve - metricsW - 10;
			int sparkX = metricsX - sparkW - 12;
			int textX = r.X + 14 + tagW + 6 + gradeW + 10;
			int textW = Math.Max(120, sparkX - textX - 10);

			string portTag = string.IsNullOrEmpty(d.PortPath) ? "" : (d.PortPath + " " + d.LinkSpeed);
			string tempTag = d.TempC > 0 ? (d.TempC + "°C") : "";
			T(d.Model, textX, r.Y + 10, textW, 22, white, 13, bold: true);
			T(Join(d.Letters, d.Capacity, d.Protocol, portTag, d.WriteCachePolicy, tempTag), textX, r.Y + 34, textW, 20, gray, 11);

			string subLine = !string.IsNullOrEmpty(d.ScanSummary)
				? d.ScanSummary
				: (!string.IsNullOrEmpty(d.VerifySummary)
					? d.VerifySummary
					: (!string.IsNullOrEmpty(d.BenchSummary)
						? d.BenchSummary
						: (!string.IsNullOrEmpty(d.Bottleneck) ? ("⚠ " + d.Bottleneck) : "")));
			if (!string.IsNullOrEmpty(subLine))
			{
				Color subCol = (d.ScanThreat || subLine.Contains("CORRUPTION") || subLine.Contains("THREAT"))
					? red
					: (d.ScanRunning
						? blue
						: (!string.IsNullOrEmpty(d.ScanSummary)
							? (subLine.StartsWith("⚠") ? amber : green)
							: (!string.IsNullOrEmpty(d.VerifySummary) ? green : (!string.IsNullOrEmpty(d.BenchSummary) ? blue : amber))));
				T(subLine, textX, r.Y + 56, textW, 20, subCol, 11, bold: true);
			}

			// Live 30s write speed sparkline
			int sparkY = r.Y + 14;
			int sparkH = 56;
			Box(sparkX, sparkY, sparkW, sparkH, 6, bg, Hex(2368551));
			if (d.History != null && d.History.Length >= 2)
			{
				double maxVal = 1024.0 * 1024.0;
				for (int i = 0; i < d.History.Length; i++)
				{
					if (d.History[i] > maxVal)
					{
						maxVal = d.History[i];
					}
				}
				maxVal *= 1.15;
				int n = d.History.Length;
				PointF[] pts = new PointF[n];
				float innerX = sparkX + 4;
				float innerW = sparkW - 8;
				float innerBottom = sparkY + sparkH - 4;
				float innerH = sparkH - 10;
				for (int i = 0; i < n; i++)
				{
					float px = innerX + (float)i * innerW / Math.Max(1, n - 1);
					float ratio = (float)Math.Min(1.0, Math.Max(0.0, d.History[i] / maxVal));
					float py = innerBottom - ratio * innerH;
					pts[i] = new PointF(px, py);
				}
				using (GraphicsPath fillPath = new GraphicsPath())
				{
					fillPath.AddLines(pts);
					fillPath.AddLine(pts[n - 1].X, innerBottom, pts[0].X, innerBottom);
					fillPath.CloseFigure();
					using SolidBrush fillBrush = new SolidBrush(Color.FromArgb(writing ? 48 : 26, green));
					g.FillPath(fillBrush, fillPath);
				}
				using Pen linePen = new Pen(writing ? green : Color.FromArgb(140, green), 1.6f);
				g.DrawLines(linePen, pts);
			}

			// Live Write / Read / Peak readout
			T("WRITE  " + UsbSpeedMonitor.FormatSpeed(d.WriteBps), metricsX, r.Y + 14, metricsW, 28, writing ? green : white, 15, bold: true);
			T("Read " + UsbSpeedMonitor.FormatSpeed(d.ReadBps) + "  ·  Peak " + UsbSpeedMonitor.FormatSpeed(d.PeakWriteBps), metricsX, r.Y + 46, metricsW, 22, gray, 11);
		}
	}

	private void Render(Graphics canvas, double seconds)
	{
		g = canvas;
		g.Clear(bg);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
		Point point = new Point(0, -offset);
		if (scene != null)
		{
			g.DrawImageUnscaled(scene, point.X, point.Y);
		}
		GraphicsState gstate = g.Save();
		g.TranslateTransform(point.X, point.Y);
		g.ScaleTransform(scale, scale);
		foreach (Wire wire in wires)
		{
			double num = 0.26 + 0.065 * Math.Log(1 + wire.Hz, 2.0);
			double num2 = (seconds * num + (double)wire.Offset) % 1.0;
			PointF pointF = Along(wire, num2);
			for (int i = 1; i <= 6; i++)
			{
				PointF pointF2 = Along(wire, Math.Max(0.0, num2 - (double)i * 0.008));
				Dot(pointF2.X, pointF2.Y, 1.8f, Color.FromArgb(105 - i * 15, wire.C));
			}
			Dot(pointF.X, pointF.Y, 5.7f, Color.FromArgb(40, wire.C));
			Dot(pointF.X, pointF.Y, wire.Focus ? 3f : 2.4f, wire.C);
		}
		DrawLiveSpeedOverlay(seconds);
		if (hoveredHit != Rectangle.Empty && detail == "")
		{
			int rad = hoveredHit.Height <= 34 ? 6 : 8;
			Box(hoveredHit.X, hoveredHit.Y, hoveredHit.Width, hoveredHit.Height, rad, Color.FromArgb(20, 255, 255, 255), Color.FromArgb(88, 255, 255, 255));
		}
		g.Restore(gstate);
		if (Limit > 0)
		{
			int num3 = Math.Max(2, (int)Math.Round((double)scale * ((hovering || grab >= 0) ? 4.0 : 2.5)));
			Box(base.ClientSize.Width - (int)(8f * scale) - num3, ThumbTop, num3 * 2, Thumb, num3, (grab >= 0) ? green : (hovering ? Hex(7566462) : Hex(4276809)), Color.Transparent);
		}
		g.ScaleTransform(scale, scale);
		int num4 = (int)((float)base.ClientSize.Width / scale);
		int num5 = (int)((float)base.ClientSize.Height / scale);
		if (status != "")
		{
			Box(num4 / 2 - 220, num5 - 56, 440, 37, 10, Hex(1516317), green);
			T(status, num4 / 2 - 212, num5 - 56, 424, 37, green, 13, bold: true, wrap: false, center: true);
		}
		if (detail != "")
		{
			using (SolidBrush brush = new SolidBrush(Color.FromArgb(182, Color.Black)))
			{
				g.FillRectangle(brush, 0, 0, num4, num5);
			}
			int mw = Math.Min(600, num4 - 40);
			int mh = Math.Min(360, num5 - 40);
			int num6 = (num4 - mw) / 2;
			int num7 = (num5 - mh) / 2;
			Box(num6, num7, mw, mh, 14, card, Hex(4868692));
			T(detailTitle, num6 + 22, num7 + 16, mw - 72, 30, white, 17, bold: true);
			T("×", num6 + mw - 42, num7 + 10, 32, 32, gray, 22);
			T(detail, num6 + 22, num7 + 56, mw - 44, mh - 102, white, 13, bold: false, wrap: true);
			T("Click anywhere or press Esc to return", num6 + 22, num7 + mh - 36, mw - 44, 24, green, 12);
		}
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Render(e.Graphics, clock.Elapsed.TotalSeconds);
	}

	public void Snapshot(string file, double time)
	{
		using Bitmap bitmap = new Bitmap(base.ClientSize.Width, base.ClientSize.Height);
		using Graphics canvas = Graphics.FromImage(bitmap);
		Render(canvas, time);
		bitmap.Save(file, ImageFormat.Png);
	}

}

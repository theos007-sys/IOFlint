using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal class EthernetMonitorForm : DarkWindow
{
	public sealed class NetSummary
	{
		public string PillText = "Net: —";
		public bool Warning;
	}

	private sealed class WifiMeta
	{
		public string InterfaceName = "";
		public string Description = "";
		public string Ssid = "";
		public string RadioType = "";
		public string WifiGen = "";
		public string Band = "";
		public int Channel;
		public int SignalPct = -1;
		public double RxMbps;
		public double TxMbps;
		public bool IsWarning;
	}

	private sealed class NicItem
	{
		public string Id;
		public string Name;
		public string Description;
		public bool IsUsb;
		public bool IsWifi;
		public bool IsUp;
		public long LinkSpeedBps;
		public string Ipv4;
		public string Gateway;
		public string Mac;
		public string EeeStatus = "Checking…";
		public bool EeeEnabled;
		public WifiMeta Wifi;

		public override string ToString()
		{
			string tag = IsWifi ? (IsUsb ? "[USB Wi-Fi] " : "[Wi-Fi] ") : (IsUsb ? "[USB] " : "");
			string state = IsUp ? FormatLinkSpeed(LinkSpeedBps) : "Down";
			return tag + Name + " (" + state + ") — " + Description;
		}
	}

	private sealed class PingStats
	{
		public string Target = "—";
		public double LastMs = -1;
		public double AvgMs;
		public double JitterMs;
		public double LossPct;
		public int Sent;
		public int Lost;
		public readonly Queue<double> History = new Queue<double>(60);
	}

	private static readonly Color Bg = Color.FromArgb(13, 13, 15);
	private static readonly Color Card = Color.FromArgb(20, 20, 22);
	private static readonly Color Edge = Color.FromArgb(32, 32, 36);
	private static readonly Color White = Color.FromArgb(242, 242, 244);
	private static readonly Color Gray = Color.FromArgb(146, 146, 153);
	private static readonly Color Green = Color.FromArgb(89, 219, 136);
	private static readonly Color Amber = Color.FromArgb(255, 182, 46);
	private static readonly Color Red = Color.FromArgb(255, 92, 92);
	private static readonly Color Blue = Color.FromArgb(66, 156, 250);

	private readonly ComboBox nicPicker = new ComboBox();
	private readonly System.Windows.Forms.Timer sampleTimer = new System.Windows.Forms.Timer { Interval = 500 };

	private readonly List<NicItem> adapters = new List<NicItem>();
	private NicItem selected;

	// Live throughput & error counters
	private long prevRxBytes = -1;
	private long prevTxBytes = -1;
	private long prevTicks;
	private long baseRxErr, baseRxDisc, baseTxErr, baseTxDisc;
	private long curRxErr, curRxDisc, curTxErr, curTxDisc;
	private bool baseCountersSet;

	private double downMbps;
	private double upMbps;
	private double peakDownMbps;
	private double peakUpMbps;
	private readonly Queue<double> downHistory = new Queue<double>(90);
	private readonly Queue<double> upHistory = new Queue<double>(90);

	// Background ping worker
	private readonly object pingLock = new object();
	private readonly PingStats gwPing = new PingStats();
	private readonly PingStats netPing = new PingStats { Target = "1.1.1.1" };
	private Thread pingThread;
	private volatile bool stopPing;
	private volatile string pingGatewayTarget = "";

	private Rectangle refreshRect;
	private Rectangle resetRect;
	private int wifiRefreshTick;

	public EthernetMonitorForm()
	{
		Text = "IOFlint   ·   Network (Ethernet & Wi-Fi) Live Link & Diagnostics";
		BackColor = Bg;
		DoubleBuffered = true;
		ClientSize = new Size(720, 565);
		MinimumSize = new Size(660, 520);
		StartPosition = FormStartPosition.CenterParent;
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;

		nicPicker.DropDownStyle = ComboBoxStyle.DropDownList;
		nicPicker.FlatStyle = FlatStyle.Flat;
		nicPicker.BackColor = Card;
		nicPicker.ForeColor = White;
		nicPicker.Font = new Font("Segoe UI", 9.5f);
		nicPicker.SetBounds(18, 46, 515, 26);
		nicPicker.SelectedIndexChanged += delegate
		{
			if (nicPicker.SelectedItem is NicItem item)
			{
				SelectAdapter(item);
			}
		};
		Controls.Add(nicPicker);

		LoadAdapters();
		StartPingWorker();

		sampleTimer.Tick += delegate
		{
			SampleSelectedAdapter();
			wifiRefreshTick++;
			if (selected != null && selected.IsWifi && wifiRefreshTick % 6 == 0)
			{
				QueryWifiAsync(selected);
			}
			Invalidate();
		};
		sampleTimer.Start();
	}

	private static bool IsSupportedNetworkAdapter(NetworkInterface ni, out bool isWifi)
	{
		isWifi = false;
		if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
		{
			return false;
		}
		if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
		{
			isWifi = true;
			return true;
		}
		if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet
			|| ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet
			|| ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT
			|| ni.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx
			|| ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet3Megabit)
		{
			return true;
		}
		string d = (ni.Name + " " + ni.Description).ToLowerInvariant();
		if (d.Contains("wi-fi") || d.Contains("wireless") || d.Contains("802.11"))
		{
			isWifi = true;
			return true;
		}
		return d.Contains("ethernet") || d.Contains("realtek usb") || d.Contains("asix") || d.Contains("ax88") || d.Contains("rtl815") || d.Contains("gbe");
	}

	private static List<WifiMeta> QueryAllWifiMeta()
	{
		List<WifiMeta> list = new List<WifiMeta>();
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo
			{
				FileName = "netsh",
				Arguments = "wlan show interfaces",
				UseShellExecute = false,
				RedirectStandardOutput = true,
				CreateNoWindow = true
			};
			using Process p = Process.Start(psi);
			if (p == null) return list;
			string output = p.StandardOutput.ReadToEnd();
			p.WaitForExit(2000);

			WifiMeta cur = null;
			foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
			{
				int colon = rawLine.IndexOf(':');
				if (colon <= 0) continue;
				string key = rawLine.Substring(0, colon).Trim().ToLowerInvariant();
				string val = rawLine.Substring(colon + 1).Trim();
				if (key == "name")
				{
					cur = new WifiMeta { InterfaceName = val };
					list.Add(cur);
					continue;
				}
				if (cur == null) continue;
				if (key == "description") cur.Description = val;
				else if (key == "ssid") cur.Ssid = val;
				else if (key == "radio type") cur.RadioType = val;
				else if (key == "band") cur.Band = val;
				else if (key == "channel")
				{
					int ch;
					if (int.TryParse(val, out ch)) cur.Channel = ch;
				}
				else if (key == "signal")
				{
					Match m = Regex.Match(val, @"\d+");
					if (m.Success && int.TryParse(m.Value, out int sig)) cur.SignalPct = sig;
				}
				else if (key.StartsWith("receive rate"))
				{
					Match m = Regex.Match(val, @"[\d\.]+");
					if (m.Success && double.TryParse(m.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double r)) cur.RxMbps = r;
				}
				else if (key.StartsWith("transmit rate"))
				{
					Match m = Regex.Match(val, @"[\d\.]+");
					if (m.Success && double.TryParse(m.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double t)) cur.TxMbps = t;
				}
			}

			foreach (WifiMeta w in list)
			{
				if (string.IsNullOrEmpty(w.Band) && w.Channel > 0)
				{
					if (w.Channel <= 14) w.Band = "2.4 GHz";
					else if (w.Channel <= 177) w.Band = "5 GHz";
					else w.Band = "6 GHz";
				}
				string rt = (w.RadioType ?? "").ToLowerInvariant();
				if (rt.Contains("be")) w.WifiGen = "Wi-Fi 7";
				else if (rt.Contains("ax")) w.WifiGen = (w.Band.Contains("6") ? "Wi-Fi 6E" : "Wi-Fi 6");
				else if (rt.Contains("ac")) w.WifiGen = "Wi-Fi 5";
				else if (rt.Contains("n")) w.WifiGen = "Wi-Fi 4";
				else if (!string.IsNullOrEmpty(w.RadioType)) w.WifiGen = w.RadioType;
				else w.WifiGen = "Wi-Fi";

				bool is24 = w.Band.Contains("2.4");
				bool weak = w.SignalPct >= 0 && w.SignalPct < 60;
				w.IsWarning = is24 || weak;
			}
		}
		catch
		{
		}
		return list;
	}

	private static WifiMeta MatchWifi(List<WifiMeta> metas, string name, string desc)
	{
		if (metas == null || metas.Count == 0) return null;
		return metas.FirstOrDefault(w => string.Equals(w.InterfaceName, name, StringComparison.OrdinalIgnoreCase))
			?? metas.FirstOrDefault(w => string.Equals(w.Description, desc, StringComparison.OrdinalIgnoreCase))
			?? metas[0];
	}

	public static NetSummary GetSummary()
	{
		try
		{
			List<Tuple<NetworkInterface, bool>> upList = new List<Tuple<NetworkInterface, bool>>();
			foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
			{
				if (ni.OperationalStatus != OperationalStatus.Up) continue;
				if (IsSupportedNetworkAdapter(ni, out bool isWifi))
				{
					string dl = (ni.Description ?? "").ToLowerInvariant();
					if (dl.Contains("virtual") || dl.Contains("hyper-v") || dl.Contains("vmware") || dl.Contains("vbox") || dl.Contains("wsl") || dl.Contains("tap-") || dl.Contains("wintun") || dl.Contains("wireguard") || dl.Contains("openvpn") || dl.Contains("tailscale") || dl.Contains("zerotier") || dl.Contains("nordlynx") || dl.Contains("bluetooth") || dl.Contains("hamachi") || dl.Contains("radmin"))
					{
						continue;
					}
					upList.Add(Tuple.Create(ni, isWifi));
				}
			}

			if (upList.Count == 0)
			{
				return new NetSummary { PillText = "Net: Offline", Warning = true };
			}

			// Prefer active Ethernet over Wi-Fi, then highest link speed
			var best = upList
				.OrderBy(t => t.Item2 ? 1 : 0)
				.ThenByDescending(t => t.Item1.Speed)
				.First();

			NetworkInterface bestNi = best.Item1;
			bool bestWifi = best.Item2;
			if (!bestWifi)
			{
				bool drop = bestNi.Speed > 0 && bestNi.Speed <= 100_000_000L;
				string spd = FormatLinkSpeed(bestNi.Speed);
				return new NetSummary
				{
					PillText = drop ? ("Net: " + spd + " ⚠") : ("Net: " + spd),
					Warning = drop
				};
			}
			else
			{
				List<WifiMeta> metas = QueryAllWifiMeta();
				WifiMeta wm = MatchWifi(metas, bestNi.Name, bestNi.Description);
				if (wm != null)
				{
					string gen = string.IsNullOrEmpty(wm.WifiGen) ? "Wi-Fi" : wm.WifiGen;
					string rate = wm.RxMbps > 0 ? (wm.RxMbps.ToString("0") + "M") : FormatLinkSpeed(bestNi.Speed);
					if (wm.IsWarning)
					{
						string reason = wm.Band.Contains("2.4") ? "2.4G" : (wm.SignalPct + "%");
						return new NetSummary { PillText = gen + " " + reason + " ⚠", Warning = true };
					}
					return new NetSummary { PillText = gen + " · " + rate, Warning = false };
				}
				return new NetSummary { PillText = "Wi-Fi: " + FormatLinkSpeed(bestNi.Speed), Warning = false };
			}
		}
		catch
		{
			return new NetSummary { PillText = "Net: —" };
		}
	}

	private static HashSet<string> FindUsbNicNames()
	{
		HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			using ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, NetConnectionID, PNPDeviceID FROM Win32_NetworkAdapter WHERE PNPDeviceID LIKE 'USB%'");
			foreach (ManagementObject mo in s.Get())
			{
				string n1 = Convert.ToString(mo["Name"] ?? "");
				string n2 = Convert.ToString(mo["NetConnectionID"] ?? "");
				if (!string.IsNullOrEmpty(n1)) set.Add(n1);
				if (!string.IsNullOrEmpty(n2)) set.Add(n2);
			}
		}
		catch
		{
		}
		return set;
	}

	private void LoadAdapters()
	{
		string prevId = selected?.Id;
		adapters.Clear();
		nicPicker.Items.Clear();

		HashSet<string> usbNics = FindUsbNicNames();
		List<WifiMeta> wifiMetas = QueryAllWifiMeta();
		try
		{
			foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
			{
				if (!IsSupportedNetworkAdapter(ni, out bool isWifi))
				{
					continue;
				}
				string descLower = (ni.Description ?? "").ToLowerInvariant();
				bool isUsb = usbNics.Contains(ni.Description) || usbNics.Contains(ni.Name)
					|| descLower.Contains("usb") || descLower.Contains("rtl815") || descLower.Contains("ax88") || descLower.Contains("asix");

				IPInterfaceProperties ipProps = ni.GetIPProperties();
				string ipv4 = "—";
				foreach (UnicastIPAddressInformation ua in ipProps.UnicastAddresses)
				{
					if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
					{
						ipv4 = ua.Address.ToString();
						break;
					}
				}
				string gw = "";
				foreach (GatewayIPAddressInformation ga in ipProps.GatewayAddresses)
				{
					if (ga.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(ga.Address))
					{
						gw = ga.Address.ToString();
						break;
					}
				}
				string mac = "—";
				try
				{
					byte[] b = ni.GetPhysicalAddress().GetAddressBytes();
					if (b != null && b.Length > 0)
					{
						mac = string.Join(":", b.Select(x => x.ToString("X2")));
					}
				}
				catch
				{
				}

				adapters.Add(new NicItem
				{
					Id = ni.Id,
					Name = ni.Name,
					Description = ni.Description,
					IsUsb = isUsb,
					IsWifi = isWifi,
					IsUp = ni.OperationalStatus == OperationalStatus.Up,
					LinkSpeedBps = ni.Speed,
					Ipv4 = ipv4,
					Gateway = gw,
					Mac = mac,
					Wifi = isWifi ? MatchWifi(wifiMetas, ni.Name, ni.Description) : null
				});
			}
		}
		catch
		{
		}

		// Sort: active adapters first, then Ethernet before Wi-Fi, then USB adapters, then highest link speed
		adapters.Sort((a, b) =>
		{
			int c = b.IsUp.CompareTo(a.IsUp);
			if (c != 0) return c;
			c = a.IsWifi.CompareTo(b.IsWifi);
			if (c != 0) return c;
			c = b.IsUsb.CompareTo(a.IsUsb);
			if (c != 0) return c;
			return b.LinkSpeedBps.CompareTo(a.LinkSpeedBps);
		});

		foreach (NicItem item in adapters)
		{
			nicPicker.Items.Add(item);
		}

		if (adapters.Count > 0)
		{
			int idx = 0;
			if (!string.IsNullOrEmpty(prevId))
			{
				int found = adapters.FindIndex(a => a.Id == prevId);
				if (found >= 0) idx = found;
			}
			nicPicker.SelectedIndex = idx;
		}
		else
		{
			selected = null;
			pingGatewayTarget = "";
		}
	}

	private void SelectAdapter(NicItem item)
	{
		selected = item;
		ResetCounters();
		pingGatewayTarget = item.Gateway ?? "";
		lock (pingLock)
		{
			gwPing.Target = string.IsNullOrEmpty(pingGatewayTarget) ? "No Gateway" : pingGatewayTarget;
			gwPing.LastMs = -1;
			gwPing.AvgMs = 0;
			gwPing.JitterMs = 0;
			gwPing.LossPct = 0;
			gwPing.Sent = 0;
			gwPing.Lost = 0;
			gwPing.History.Clear();
		}
		if (item.IsWifi)
		{
			QueryWifiAsync(item);
		}
		else
		{
			QueryEeeAsync(item);
		}
		SampleSelectedAdapter();
		Invalidate();
	}

	private void QueryWifiAsync(NicItem target)
	{
		ThreadPool.QueueUserWorkItem(delegate
		{
			List<WifiMeta> metas = QueryAllWifiMeta();
			target.Wifi = MatchWifi(metas, target.Name, target.Description);
			try
			{
				if (!IsDisposed && IsHandleCreated)
				{
					BeginInvoke((Action)Invalidate);
				}
			}
			catch
			{
			}
		});
	}

	private void ResetCounters()
	{
		prevRxBytes = -1;
		prevTxBytes = -1;
		prevTicks = 0;
		baseCountersSet = false;
		downMbps = 0;
		upMbps = 0;
		peakDownMbps = 0;
		peakUpMbps = 0;
		downHistory.Clear();
		upHistory.Clear();
		lock (pingLock)
		{
			foreach (PingStats ps in new[] { gwPing, netPing })
			{
				ps.LastMs = -1;
				ps.AvgMs = 0;
				ps.JitterMs = 0;
				ps.LossPct = 0;
				ps.Sent = 0;
				ps.Lost = 0;
				ps.History.Clear();
			}
		}
	}

	private void QueryEeeAsync(NicItem target)
	{
		target.EeeStatus = "Checking…";
		target.EeeEnabled = false;
		ThreadPool.QueueUserWorkItem(delegate
		{
			string status = "Not exposed by driver";
			bool enabled = false;
			try
			{
				ManagementScope scope = new ManagementScope(@"\\.\root\StandardCimv2");
				scope.Connect();
				string escaped = target.Name.Replace("'", "''");
				ObjectQuery q = new ObjectQuery("SELECT DisplayName, DisplayValue, RegistryKeyword FROM MSFT_NetAdapterAdvancedPropertySettingData WHERE Name = '" + escaped + "'");
				using ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope, q);
				List<string> enabledFlags = new List<string>();
				bool foundAny = false;
				foreach (ManagementObject mo in searcher.Get())
				{
					string dn = Convert.ToString(mo["DisplayName"] ?? "");
					string rk = Convert.ToString(mo["RegistryKeyword"] ?? "");
					string dv = Convert.ToString(mo["DisplayValue"] ?? "");
					string combined = (dn + " " + rk).ToLowerInvariant();
					if (combined.Contains("eee") || combined.Contains("energy") || combined.Contains("green ethernet") || combined.Contains("power saving"))
					{
						foundAny = true;
						string vl = dv.ToLowerInvariant();
						if (vl.Contains("enable") || vl == "on" || vl == "1" || vl.Contains("auto") || vl.Contains("max"))
						{
							enabled = true;
							enabledFlags.Add(string.IsNullOrEmpty(dn) ? rk : dn);
						}
					}
				}
				if (enabled)
				{
					status = "ON (" + string.Join(", ", enabledFlags.Take(2)) + ")";
				}
				else if (foundAny)
				{
					status = "Disabled (Optimal for low jitter)";
				}
			}
			catch
			{
				status = "Unavailable";
			}

			target.EeeStatus = status;
			target.EeeEnabled = enabled;
			try
			{
				if (!IsDisposed && IsHandleCreated)
				{
					BeginInvoke((Action)Invalidate);
				}
			}
			catch
			{
			}
		});
	}

	private void SampleSelectedAdapter()
	{
		if (selected == null)
		{
			return;
		}
		try
		{
			NetworkInterface ni = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.Id == selected.Id);
			if (ni == null)
			{
				return;
			}
			selected.IsUp = ni.OperationalStatus == OperationalStatus.Up;
			selected.LinkSpeedBps = ni.Speed;

			IPInterfaceStatistics st = ni.GetIPStatistics();
			long now = Stopwatch.GetTimestamp();
			long rx = st.BytesReceived;
			long tx = st.BytesSent;

			if (prevRxBytes >= 0 && prevTicks > 0)
			{
				double dt = (double)(now - prevTicks) / Stopwatch.Frequency;
				if (dt > 0.05)
				{
					long dRx = Math.Max(0, rx - prevRxBytes);
					long dTx = Math.Max(0, tx - prevTxBytes);
					downMbps = dRx * 8.0 / dt / 1_000_000.0;
					upMbps = dTx * 8.0 / dt / 1_000_000.0;
					if (downMbps > peakDownMbps) peakDownMbps = downMbps;
					if (upMbps > peakUpMbps) peakUpMbps = upMbps;

					downHistory.Enqueue(downMbps);
					upHistory.Enqueue(upMbps);
					while (downHistory.Count > 90) downHistory.Dequeue();
					while (upHistory.Count > 90) upHistory.Dequeue();
				}
			}
			prevRxBytes = rx;
			prevTxBytes = tx;
			prevTicks = now;

			curRxErr = st.IncomingPacketsWithErrors;
			curRxDisc = st.IncomingPacketsDiscarded;
			curTxErr = st.OutgoingPacketsWithErrors;
			curTxDisc = st.OutgoingPacketsDiscarded;
			if (!baseCountersSet)
			{
				baseRxErr = curRxErr;
				baseRxDisc = curRxDisc;
				baseTxErr = curTxErr;
				baseTxDisc = curTxDisc;
				baseCountersSet = true;
			}
		}
		catch
		{
		}
	}

	private void StartPingWorker()
	{
		pingThread = new Thread((ThreadStart)delegate
		{
			using Ping pinger = new Ping();
			while (!stopPing)
			{
				string gw = pingGatewayTarget;
				if (!string.IsNullOrEmpty(gw))
				{
					RunSinglePing(pinger, gw, gwPing);
				}
				if (stopPing) break;

				bool ok = RunSinglePing(pinger, netPing.Target, netPing);
				if (!ok && netPing.Sent <= 2 && netPing.Target == "1.1.1.1")
				{
					netPing.Target = "8.8.8.8";
				}

				for (int i = 0; i < 10 && !stopPing; i++)
				{
					Thread.Sleep(100);
				}
			}
		});
		pingThread.IsBackground = true;
		pingThread.Name = "IOFlintNetPing";
		pingThread.Start();
	}

	private bool RunSinglePing(Ping pinger, string host, PingStats stats)
	{
		bool success = false;
		double rtt = -1;
		try
		{
			PingReply reply = pinger.Send(host, 900);
			if (reply != null && reply.Status == IPStatus.Success)
			{
				success = true;
				rtt = reply.RoundtripTime;
			}
		}
		catch
		{
		}

		lock (pingLock)
		{
			stats.Target = host;
			stats.Sent++;
			if (success)
			{
				stats.LastMs = rtt;
				stats.History.Enqueue(rtt);
				while (stats.History.Count > 60) stats.History.Dequeue();
				double[] arr = stats.History.ToArray();
				double mean = arr.Average();
				double varSum = 0;
				for (int i = 0; i < arr.Length; i++)
				{
					double d = arr[i] - mean;
					varSum += d * d;
				}
				stats.AvgMs = mean;
				stats.JitterMs = arr.Length > 1 ? Math.Sqrt(varSum / arr.Length) : 0;
			}
			else
			{
				stats.Lost++;
				stats.LastMs = -1;
			}
			stats.LossPct = stats.Sent > 0 ? (stats.Lost * 100.0 / stats.Sent) : 0;
		}
		return success;
	}

	private static string FormatLinkSpeed(long bps)
	{
		if (bps <= 0) return "Unknown";
		if (bps >= 1_000_000_000L)
		{
			double gbps = bps / 1_000_000_000.0;
			return (Math.Abs(gbps - Math.Round(gbps)) < 0.05 ? Math.Round(gbps).ToString("0") : gbps.ToString("0.0")) + " Gbps";
		}
		return (bps / 1_000_000.0).ToString("0") + " Mbps";
	}

	private static string FormatMbps(double mbps)
	{
		if (mbps >= 1000.0) return (mbps / 1000.0).ToString("0.00") + " Gbps";
		if (mbps >= 10.0) return mbps.ToString("0.0") + " Mbps";
		return mbps.ToString("0.00") + " Mbps";
	}

	protected override void OnMouseDown(MouseEventArgs e)
	{
		base.OnMouseDown(e);
		if (refreshRect.Contains(e.Location))
		{
			LoadAdapters();
			Invalidate();
		}
		else if (resetRect.Contains(e.Location))
		{
			ResetCounters();
			Invalidate();
		}
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		Cursor = (refreshRect.Contains(e.Location) || resetRect.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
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
		using Font fBig = new Font("Segoe UI", 28f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fMed = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Pixel);
		using Font fSub = new Font("Segoe UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fTiny = new Font("Segoe UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel);
		using Font fBold = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
		using SolidBrush bWhite = new SolidBrush(White);
		using SolidBrush bGray = new SolidBrush(Gray);
		using SolidBrush bGreen = new SolidBrush(Green);
		using SolidBrush bAmber = new SolidBrush(Amber);
		using SolidBrush bRed = new SolidBrush(Red);
		using SolidBrush bBlue = new SolidBrush(Blue);
		using SolidBrush bCard = new SolidBrush(Card);
		using Pen pEdge = new Pen(Edge);
		using StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

		g.DrawString("Network (Ethernet & Wi-Fi) Live Link, Packet Health & Ping", fTitle, bWhite, 18, 14);

		refreshRect = new Rectangle(w - 172, 44, 74, 28);
		resetRect = new Rectangle(w - 92, 44, 74, 28);
		FillRoundRect(g, bCard, pEdge, refreshRect, 6);
		g.DrawString("Refresh", fBold, bWhite, refreshRect, sfCenter);
		FillRoundRect(g, bCard, pEdge, resetRect, 6);
		g.DrawString("Reset", fBold, bWhite, resetRect, sfCenter);

		if (selected == null)
		{
			g.DrawString("No Ethernet or Wi-Fi adapters detected. Connect an adapter and click Refresh.", fSub, bAmber, 18, 96);
			return;
		}

		// Card 1: Negotiated Link Speed, Speed-Drop / Wi-Fi Band Warning, & EEE / Wi-Fi Radio
		Rectangle linkCard = new Rectangle(18, 84, w - 36, 108);
		FillRoundRect(g, bCard, pEdge, linkCard, 10);

		int infoX = w - 260;

		if (selected.IsWifi)
		{
			WifiMeta wm = selected.Wifi;
			string linkText = !selected.IsUp
				? "Wi-Fi Disconnected"
				: (wm != null && wm.RxMbps > 0 ? (wm.RxMbps.ToString("0") + " / " + wm.TxMbps.ToString("0") + " Mbps") : FormatLinkSpeed(selected.LinkSpeedBps));
			bool warn = selected.IsUp && wm != null && wm.IsWarning;
			Brush linkBrush = !selected.IsUp ? bRed : (warn ? bAmber : bGreen);
			g.DrawString(linkText, fBig, linkBrush, 32, 94);

			string badgeText;
			if (!selected.IsUp)
			{
				badgeText = "Wireless interface disconnected or radio off";
			}
			else if (wm != null)
			{
				string bandWarn = wm.Band.Contains("2.4") ? "⚠ 2.4 GHz Band (high interference — switch to 5/6 GHz)" : (wm.SignalPct >= 0 && wm.SignalPct < 60 ? "⚠ Weak Signal (" + wm.SignalPct + "%) — move closer to AP" : "✓ Optimal " + wm.WifiGen + " · " + wm.Band + " Link");
				badgeText = bandWarn;
			}
			else
			{
				badgeText = "✓ Active Wireless Link";
			}
			g.DrawString(badgeText, fBold, linkBrush, 34, 134);

			string radioLine = wm != null
				? string.Format("{0} · Band: {1} · Ch {2} · Signal: {3}",
					wm.WifiGen,
					string.IsNullOrEmpty(wm.Band) ? "—" : wm.Band,
					wm.Channel > 0 ? wm.Channel.ToString() : "—",
					wm.SignalPct >= 0 ? (wm.SignalPct + "%") : "—")
				: "Querying Wi-Fi radio info…";
			g.DrawString(radioLine, fSub, warn ? bAmber : bGray, 34, 158);

			string ssidLabel = (wm != null && !string.IsNullOrEmpty(wm.Ssid)) ? wm.Ssid : "Wi-Fi";
			if (ssidLabel.Length > 20) ssidLabel = ssidLabel.Substring(0, 19) + "…";
			g.DrawString("SSID:      " + ssidLabel, fBold, bBlue, infoX, 96);
		}
		else
		{
			bool speedDrop = selected.IsUp && selected.LinkSpeedBps > 0 && selected.LinkSpeedBps <= 100_000_000L;
			string linkText = selected.IsUp ? FormatLinkSpeed(selected.LinkSpeedBps) : "Link Down";
			Brush linkBrush = !selected.IsUp ? bRed : (speedDrop ? bAmber : bGreen);
			g.DrawString(linkText, fBig, linkBrush, 32, 94);

			string badgeText = !selected.IsUp
				? "Cable unplugged or interface disabled"
				: (speedDrop
					? "⚠ 100 Mbps Speed Drop — Check Cat5e/Cat6 cable or port pins"
					: (selected.LinkSpeedBps >= 2_500_000_000L ? "✓ Multi-Gigabit Ethernet Link" : "✓ Full Gigabit Ethernet Link"));
			g.DrawString(badgeText, fBold, linkBrush, 34, 134);
			g.DrawString("EEE / Power Saving: " + selected.EeeStatus, fSub, selected.EeeEnabled ? bAmber : bGray, 34, 158);
			g.DrawString("Adapter:  " + (selected.IsUsb ? "USB Ethernet" : "Onboard / PCIe"), fBold, selected.IsUsb ? bBlue : bWhite, infoX, 96);
		}

		g.DrawString("IPv4:       " + selected.Ipv4, fSub, bWhite, infoX, 118);
		g.DrawString("Gateway:  " + (string.IsNullOrEmpty(selected.Gateway) ? "—" : selected.Gateway), fSub, bGray, infoX, 138);
		g.DrawString("MAC:       " + selected.Mac, fSub, bGray, infoX, 158);

		// Card 2 (Left): Packet Errors & Drops | Card 3 (Right): Gateway vs Internet Ping & Jitter
		int halfW = (w - 48) / 2;
		Rectangle errCard = new Rectangle(18, 204, halfW, 132);
		FillRoundRect(g, bCard, pEdge, errCard, 10);
		g.DrawString("Packet Errors & Drops (Cable / NIC Health)", fBold, bWhite, errCard.X + 12, errCard.Y + 10);

		long dRxErr = Math.Max(0, curRxErr - baseRxErr);
		long dRxDisc = Math.Max(0, curRxDisc - baseRxDisc);
		long dTxErr = Math.Max(0, curTxErr - baseTxErr);
		long dTxDisc = Math.Max(0, curTxDisc - baseTxDisc);
		long totalDelta = dRxErr + dRxDisc + dTxErr + dTxDisc;

		g.DrawString("Rx Errors:    +" + dRxErr + "  (total " + curRxErr + ")", fSub, dRxErr > 0 ? bRed : bGray, errCard.X + 14, errCard.Y + 36);
		g.DrawString("Rx Discards: +" + dRxDisc + "  (total " + curRxDisc + ")", fSub, dRxDisc > 0 ? bAmber : bGray, errCard.X + 14, errCard.Y + 56);
		g.DrawString("Tx Errors:    +" + dTxErr + "  (total " + curTxErr + ")", fSub, dTxErr > 0 ? bRed : bGray, errCard.X + 14, errCard.Y + 76);
		g.DrawString("Tx Discards: +" + dTxDisc + "  (total " + curTxDisc + ")", fSub, dTxDisc > 0 ? bAmber : bGray, errCard.X + 14, errCard.Y + 96);
		g.DrawString(totalDelta == 0 ? "✓ Zero session packet errors" : "⚠ Packet errors detected — check cable/signal",
			fTiny, totalDelta == 0 ? bGreen : bAmber, errCard.X + 14, errCard.Y + 114);

		Rectangle pingCard = new Rectangle(30 + halfW, 204, halfW, 132);
		FillRoundRect(g, bCard, pEdge, pingCard, 10);
		g.DrawString("Router vs. Internet Ping & Jitter", fBold, bWhite, pingCard.X + 12, pingCard.Y + 10);

		string gwLine, netLine, verdict;
		Brush verdictBrush;
		lock (pingLock)
		{
			gwLine = gwPing.Sent == 0
				? "Router (" + gwPing.Target + "): Waiting…"
				: string.Format("Router ({0}): {1} · σ {2:0.0} ms · Loss {3:0.0}%",
					gwPing.Target,
					gwPing.LastMs >= 0 ? (gwPing.LastMs.ToString("0") + " ms") : "Timeout",
					gwPing.JitterMs,
					gwPing.LossPct);
			netLine = netPing.Sent == 0
				? "Internet (" + netPing.Target + "): Waiting…"
				: string.Format("Internet ({0}): {1} · σ {2:0.0} ms · Loss {3:0.0}%",
					netPing.Target,
					netPing.LastMs >= 0 ? (netPing.LastMs.ToString("0") + " ms") : "Timeout",
					netPing.JitterMs,
					netPing.LossPct);

			if (gwPing.Sent > 0 && (gwPing.LossPct > 0 || gwPing.JitterMs > 5.0 || gwPing.LastMs < 0))
			{
				verdict = selected.IsWifi
					? "⚠ Router jitter/loss — Wi-Fi interference or weak signal"
					: "⚠ Router jitter/loss — local cable, hub, or router issue";
				verdictBrush = bRed;
			}
			else if (netPing.Sent > 0 && (netPing.LossPct > 0 || netPing.JitterMs > 15.0 || netPing.LastMs < 0))
			{
				verdict = "⚠ Router clean · Internet lag — ISP / upstream issue";
				verdictBrush = bAmber;
			}
			else if (gwPing.Sent > 0 && netPing.Sent > 0)
			{
				verdict = "✓ Local LAN & Internet latency stable";
				verdictBrush = bGreen;
			}
			else
			{
				verdict = "Sampling latency every 1s…";
				verdictBrush = bGray;
			}
		}

		g.DrawString(gwLine, fSub, bWhite, pingCard.X + 12, pingCard.Y + 38);
		g.DrawString(netLine, fSub, bWhite, pingCard.X + 12, pingCard.Y + 64);
		g.DrawString(verdict, fBold, verdictBrush, pingCard.X + 12, pingCard.Y + 98);

		// Card 4: Live Throughput & Dual Sparkline
		Rectangle graphCard = new Rectangle(18, 348, w - 36, h - 364);
		FillRoundRect(g, bCard, pEdge, graphCard, 10);

		g.DrawString("Down: " + FormatMbps(downMbps) + "  (Peak " + FormatMbps(peakDownMbps) + ")", fMed, bGreen, graphCard.X + 14, graphCard.Y + 10);
		g.DrawString("Up: " + FormatMbps(upMbps) + "  (Peak " + FormatMbps(peakUpMbps) + ")", fMed, bBlue, graphCard.X + 350, graphCard.Y + 10);

		double[] dHist = downHistory.ToArray();
		double[] uHist = upHistory.ToArray();
		double maxVal = Math.Max(10.0, Math.Max(peakDownMbps, peakUpMbps) * 1.15);

		float gx = graphCard.X + 12;
		float gwPx = graphCard.Width - 24;
		float gBottom = graphCard.Bottom - 12;
		float gh = graphCard.Height - 54;

		using (Pen pGrid = new Pen(Color.FromArgb(40, 40, 46)) { DashStyle = DashStyle.Dot })
		{
			g.DrawLine(pGrid, gx, gBottom - gh, gx + gwPx, gBottom - gh);
			g.DrawLine(pGrid, gx, gBottom - gh * 0.5f, gx + gwPx, gBottom - gh * 0.5f);
			g.DrawString(FormatMbps(maxVal), fTiny, bGray, gx + gwPx - 68, gBottom - gh - 14);
			g.DrawString(FormatMbps(maxVal * 0.5), fTiny, bGray, gx + gwPx - 68, gBottom - gh * 0.5f - 14);
		}

		DrawSeries(g, dHist, maxVal, gx, gwPx, gBottom, gh, Green);
		DrawSeries(g, uHist, maxVal, gx, gwPx, gBottom, gh, Blue);
	}

	private static void DrawSeries(Graphics g, double[] hist, double maxVal, float gx, float gw, float gBottom, float gh, Color color)
	{
		if (hist.Length < 2) return;
		PointF[] pts = new PointF[hist.Length];
		for (int i = 0; i < hist.Length; i++)
		{
			float px = gx + (float)i * gw / Math.Max(1, hist.Length - 1);
			float ratio = (float)Math.Min(1.0, Math.Max(0.0, hist[i] / maxVal));
			pts[i] = new PointF(px, gBottom - ratio * gh);
		}
		using (GraphicsPath fill = new GraphicsPath())
		{
			fill.AddLines(pts);
			fill.AddLine(pts[pts.Length - 1].X, gBottom, pts[0].X, gBottom);
			fill.CloseFigure();
			using SolidBrush b = new SolidBrush(Color.FromArgb(30, color));
			g.FillPath(b, fill);
		}
		using Pen p = new Pen(color, 1.8f);
		g.DrawLines(p, pts);
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			stopPing = true;
			sampleTimer.Dispose();
			if (pingThread != null && pingThread.IsAlive)
			{
				pingThread.Join(300);
			}
		}
		base.Dispose(disposing);
	}
}
